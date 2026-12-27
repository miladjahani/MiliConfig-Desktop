using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MiliConfig.Core.Config;
using MiliConfig.Core.Models;
using MiliConfig.Core.Network;

namespace MiliConfig.Core.Engines
{
    public sealed class EngineDiagnostics
    {
        public string OsName { get; set; } = string.Empty;
        public bool IsAdmin { get; set; }
        public bool IsLegacyWindows7 { get; set; }
        public bool HasWintun { get; set; }
        public string? XrayPath { get; set; }
        public string? MihomoPath { get; set; }
        public string? ConcordPath { get; set; }
        public string? AetherPath { get; set; }
        public string? TorPath { get; set; }
        public AdapterStatus TunAdapter { get; set; } = new AdapterStatus();
        public bool SystemProxyActive { get; set; }
        public int ActiveLocalPort { get; set; }
        public ProbeResult? LiveProbe { get; set; }
    }

    public sealed class EngineConnectionResult
    {
        public bool Success { get; set; }
        public bool UsingTun { get; set; }
        public bool UsingSystemProxy { get; set; }
        public int LocalPort { get; set; }
        public int? LatencyMs { get; set; }
        public string? ExitIp { get; set; }
        public string? ErrorMessage { get; set; }
        public string? WarningMessage { get; set; }
    }

    /// <summary>
    /// Orchestrates all 5 VPN cores (Xray, Mihomo, Concord, Aether, Tor) on Windows 7/10/11:
    /// - Dynamic loopback port allocation (zero 10808 conflicts)
    /// - Win32 Job Object (zero orphan processes on exit/crash)
    /// - Automatic Win32 System Proxy backup/restore
    /// - Automatic TUN -> System Proxy fallback if non-admin
    /// - Real HTTPS traffic verification through the active local port
    /// </summary>
    public sealed class EngineManager : IDisposable
    {
        private readonly string _appDir;
        private readonly string _runtimeDir;
        private readonly SystemProxyManager _proxyManager = new SystemProxyManager();
        private readonly List<Process> _processes = new List<Process>();
        private readonly List<string> _recentOutput = new List<string>();
        private readonly object _sync = new object();

        private ChildJobObject? _job;
        private int _activeLocalPort;
        private bool _usingTun;
        private EngineKind _activeEngine;

        public event Action<string>? LogReceived;
        public event Action<ConnectionStatus, string?>? StatusChanged;

        public ConnectionStatus Status { get; private set; } = ConnectionStatus.Disconnected;
        public int ActiveLocalPort => _activeLocalPort;
        public bool UsingTun => _usingTun;
        public bool UsingSystemProxy => _proxyManager.IsActive;
        public EngineKind ActiveEngine => _activeEngine;

        public EngineManager(string appDirectory, string runtimeDirectory)
        {
            _appDir = appDirectory;
            _runtimeDir = runtimeDirectory;
            Directory.CreateDirectory(_runtimeDir);
        }

        public string? FindXrayBinary() => WindowsOsInfo.FindBundledBinary(
            _appDir,
            Path.Combine("cores", "xray.exe"),
            "xray.exe");

        public string? FindMihomoBinary() => WindowsOsInfo.FindBundledBinary(
            _appDir,
            Path.Combine("cores", "mihomo.exe"),
            "mihomo.exe");

        public string? FindConcordBinary() => WindowsOsInfo.FindBundledBinary(
            _appDir,
            Path.Combine("cores", "concord.exe"),
            "concord.exe");

        public string? FindAetherBinary() => WindowsOsInfo.FindBundledBinary(
            _appDir,
            Path.Combine("cores", "aether.exe"),
            "aether.exe");

        public string? FindTorBinary() => WindowsOsInfo.FindBundledBinary(
            _appDir,
            Path.Combine("cores", "tor", "tor.exe"),
            Path.Combine("cores", "tor.exe"),
            "tor.exe");

        public bool HasWintunDll() => WindowsOsInfo.FindBundledBinary(
            _appDir,
            Path.Combine("cores", "wintun.dll"),
            "wintun.dll") != null;

        public async Task<EngineConnectionResult> ConnectAsync(AppSettings settings, CancellationToken ct)
        {
            await DisconnectAsync().ConfigureAwait(false);
            SetStatus(ConnectionStatus.Connecting, null);
            lock (_sync) _recentOutput.Clear();

            _activeEngine = settings.ActiveEngine;
            var isLegacyWin7 = WindowsOsInfo.IsWindows7Or8;
            var isAdmin = WindowsOsInfo.IsAdministrator();
            var wantsTun = settings.CaptureMode == CaptureMode.WholeSystemTun;
            var canTun = wantsTun && isAdmin && HasWintunDll();
            string? fallbackWarning = null;

            if (wantsTun && !isAdmin)
            {
                fallbackWarning = "Whole-System TUN requires Administrator privileges; switched cleanly to System Proxy mode.";
                EmitLog("[MiliConfig] " + fallbackWarning);
            }
            else if (wantsTun && !HasWintunDll())
            {
                fallbackWarning = "wintun.dll not found beside core binaries; switched to System Proxy mode.";
                EmitLog("[MiliConfig] " + fallbackWarning);
            }

            try
            {
                _job = new ChildJobObject();
                var selectedNode = ResolveSelectedNode(settings);
                int localPort;

                switch (settings.ActiveEngine)
                {
                    case EngineKind.Xray:
                        localPort = await StartXrayAsync(settings, selectedNode, canTun, isLegacyWin7, ct).ConfigureAwait(false);
                        break;
                    case EngineKind.Mihomo:
                        localPort = await StartClashAsync(settings, selectedNode, canTun, isConcord: false, ct).ConfigureAwait(false);
                        break;
                    case EngineKind.Concord:
                        localPort = await StartClashAsync(settings, selectedNode, canTun, isConcord: true, ct).ConfigureAwait(false);
                        break;
                    case EngineKind.Aether:
                        localPort = await StartAetherAsync(settings, selectedNode, canTun, isLegacyWin7, ct).ConfigureAwait(false);
                        break;
                    case EngineKind.Tor:
                        localPort = await StartTorAsync(settings, canTun, isLegacyWin7, ct).ConfigureAwait(false);
                        break;
                    default:
                        throw new NotSupportedException($"Unsupported engine: {settings.ActiveEngine}");
                }

                _activeLocalPort = localPort;

                // Wait for the local mixed/HTTP port to open
                var portTimeout = settings.ActiveEngine == EngineKind.Tor || settings.ActiveEngine == EngineKind.Aether
                    ? TimeSpan.FromSeconds(28)
                    : TimeSpan.FromSeconds(12);

                var portReady = await TunnelProbe.WaitForTcpPortAsync(localPort, portTimeout, ct).ConfigureAwait(false);
                if (!portReady)
                {
                    var tail = GetRecentOutputSummary();
                    throw new InvalidOperationException(
                        $"Core did not open local port 127.0.0.1:{localPort} within {(int)portTimeout.TotalSeconds}s.\n{tail}");
                }

                // Verify TUN adapter if TUN was requested
                bool tunVerified = false;
                if (canTun)
                {
                    await Task.Delay(900, ct).ConfigureAwait(false);
                    var adapter = WindowsOsInfo.CheckAdapter(
                        XrayConfigGenerator.WindowsTunAdapter,
                        ClashYamlGenerator.MihomoAdapter,
                        ClashYamlGenerator.ConcordAdapter);
                    tunVerified = adapter.Exists && adapter.IsUp;
                    if (!tunVerified)
                    {
                        fallbackWarning = "TUN adapter did not come UP; enabled Windows System Proxy automatically so traffic works.";
                        EmitLog("[MiliConfig] " + fallbackWarning);
                    }
                }

                _usingTun = tunVerified;
                if (!tunVerified)
                {
                    _proxyManager.Enable(localPort);
                    EmitLog($"[MiliConfig] Windows System Proxy set to 127.0.0.1:{localPort}");
                }
                else
                {
                    EmitLog("[MiliConfig] Whole-System TUN adapter active.");
                }

                // Real end-to-end HTTPS probe through the active local proxy port
                var probe = await TunnelProbe.VerifyHttpProxyAsync(localPort, timeoutSeconds: 12).ConfigureAwait(false);
                if (!probe.Ok)
                {
                    // Allow one retry for cold Aether/Tor/Worker handshakes
                    await Task.Delay(1500, ct).ConfigureAwait(false);
                    probe = await TunnelProbe.VerifyHttpProxyAsync(localPort, timeoutSeconds: 12).ConfigureAwait(false);
                }

                if (!probe.Ok)
                {
                    var tail = GetRecentOutputSummary();
                    var detail = $"Local port 127.0.0.1:{localPort} is open, but HTTPS traffic verification failed: {probe.Error}";
                    if (!string.IsNullOrWhiteSpace(tail))
                        detail += "\n\nCore output:\n" + tail;
                    await DisconnectAsync().ConfigureAwait(false);
                    SetStatus(ConnectionStatus.Error, detail);
                    return new EngineConnectionResult { Success = false, ErrorMessage = detail };
                }

                SetStatus(ConnectionStatus.Connected, null);
                return new EngineConnectionResult
                {
                    Success = true,
                    UsingTun = _usingTun,
                    UsingSystemProxy = _proxyManager.IsActive,
                    LocalPort = localPort,
                    LatencyMs = probe.LatencyMs,
                    ExitIp = probe.ExitIp,
                    WarningMessage = fallbackWarning
                };
            }
            catch (OperationCanceledException)
            {
                await DisconnectAsync().ConfigureAwait(false);
                SetStatus(ConnectionStatus.Disconnected, null);
                return new EngineConnectionResult { Success = false, ErrorMessage = "Connection cancelled." };
            }
            catch (Exception ex)
            {
                var full = ex.Message;
                await DisconnectAsync().ConfigureAwait(false);
                SetStatus(ConnectionStatus.Error, full);
                return new EngineConnectionResult { Success = false, ErrorMessage = full };
            }
        }

        private async Task<int> StartXrayAsync(AppSettings settings, ProxyNode? node, bool enableTun, bool isLegacyWin7, CancellationToken ct)
        {
            var bin = FindXrayBinary();
            if (bin == null)
                throw new FileNotFoundException("xray.exe not found in cores/ directory.");

            var mixedPort = PortAllocator.AllocateFreePort(10858);
            var json = XrayConfigGenerator.Build(settings, mixedPort, enableTun, isLegacyWin7, node);
            var cfgPath = Path.Combine(_runtimeDir, "xray-config.json");
            File.WriteAllText(cfgPath, json, new UTF8Encoding(false));

            var env = new Dictionary<string, string>
            {
                ["XRAY_LOCATION_ASSET"] = Path.GetDirectoryName(bin) ?? _appDir
            };
            EmitLog($"[Xray] Starting on 127.0.0.1:{mixedPort} (TUN={enableTun}, Win7Legacy={isLegacyWin7})");
            SpawnCore(bin, $"run -c \"{cfgPath}\"", Path.GetDirectoryName(bin) ?? _appDir, "Xray", env);
            await Task.Delay(250, ct).ConfigureAwait(false);
            EnsureProcessesAlive("Xray");
            return mixedPort;
        }

        private async Task<int> StartClashAsync(AppSettings settings, ProxyNode? node, bool enableTun, bool isConcord, CancellationToken ct)
        {
            var label = isConcord ? "Concord" : "Mihomo";
            var bin = isConcord ? FindConcordBinary() : FindMihomoBinary();
            if (bin == null)
                throw new FileNotFoundException($"{(isConcord ? "concord.exe" : "mihomo.exe")} not found in cores/ directory.");

            var mixedPort = PortAllocator.AllocateFreePort(10858);
            var ctrlPort = PortAllocator.AllocateFreePort(mixedPort + 10);
            var yaml = ClashYamlGenerator.Build(settings, mixedPort, ctrlPort, enableTun, isConcord, node);
            var cfgPath = Path.Combine(_runtimeDir, isConcord ? "concord-config.yaml" : "mihomo-config.yaml");
            File.WriteAllText(cfgPath, yaml, new UTF8Encoding(false));

            var coreDir = Path.GetDirectoryName(bin) ?? _appDir;
            var args = isConcord
                ? $"-f \"{cfgPath}\""
                : $"-d \"{coreDir}\" -f \"{cfgPath}\"";

            EmitLog($"[{label}] Starting on 127.0.0.1:{mixedPort} (TUN={enableTun})");
            SpawnCore(bin, args, coreDir, label);
            await Task.Delay(300, ct).ConfigureAwait(false);
            EnsureProcessesAlive(label);
            return mixedPort;
        }

        private async Task<int> StartAetherAsync(AppSettings settings, ProxyNode? node, bool enableTun, bool isLegacyWin7, CancellationToken ct)
        {
            var aetherBin = FindAetherBinary();
            if (aetherBin == null)
                throw new FileNotFoundException("aether.exe not found in cores/ directory. (Windows 10/11 x64 required for Aether.)");
            var xrayBin = FindXrayBinary();
            if (xrayBin == null)
                throw new FileNotFoundException("xray.exe is required alongside aether.exe to bridge Windows HTTP Proxy / TUN.");

            var (_, _, _, needsUpstreamWorker) = AetherArgsBuilder.ResolvePreset(settings.Aether);
            int? upstreamSocksPort = null;

            if (needsUpstreamWorker && (settings.Worker.IsConfigured || node != null))
            {
                var upPort = PortAllocator.AllocateFreePort(10920);
                var upJson = XrayConfigGenerator.Build(settings, upPort, enableTun: false, isLegacyWin7, node);
                var upCfg = Path.Combine(_runtimeDir, "aether-upstream-xray.json");
                File.WriteAllText(upCfg, upJson, new UTF8Encoding(false));
                EmitLog($"[Aether] Starting upstream Xray bridge on 127.0.0.1:{upPort}");
                SpawnCore(xrayBin, $"run -c \"{upCfg}\"", Path.GetDirectoryName(xrayBin) ?? _appDir, "Xray-Upstream");
                var upReady = await TunnelProbe.WaitForTcpPortAsync(upPort, TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                if (!upReady)
                    throw new InvalidOperationException("Aether upstream Xray bridge failed to start.");
                upstreamSocksPort = upPort;
            }

            var aetherSocksPort = PortAllocator.AllocateFreePort(10940);
            var aetherArgs = AetherArgsBuilder.BuildArgs(settings.Aether, aetherSocksPort, upstreamSocksPort);
            var joinedArgs = string.Join(" ", aetherArgs.Select(QuoteArg));
            EmitLog($"[Aether] Starting aether.exe {joinedArgs}");
            SpawnCore(aetherBin, joinedArgs, _runtimeDir, "Aether");

            var aetherReady = await TunnelProbe.WaitForTcpPortAsync(aetherSocksPort, TimeSpan.FromSeconds(25), ct).ConfigureAwait(false);
            if (!aetherReady)
            {
                EnsureProcessesAlive("Aether");
                throw new InvalidOperationException($"Aether did not open SOCKS5 port 127.0.0.1:{aetherSocksPort}.\n{GetRecentOutputSummary()}");
            }

            // Bridge Aether SOCKS5 -> Xray Mixed HTTP/SOCKS + optional Whole-System TUN
            var mixedPort = PortAllocator.AllocateFreePort(10858);
            var bridgeJson = XrayConfigGenerator.Build(settings, mixedPort, enableTun, isLegacyWin7, node: null, aetherSocksPort: aetherSocksPort);
            var bridgeCfg = Path.Combine(_runtimeDir, "aether-bridge-xray.json");
            File.WriteAllText(bridgeCfg, bridgeJson, new UTF8Encoding(false));
            EmitLog($"[Aether] Bridging SOCKS5 :{aetherSocksPort} -> Local Mixed :{mixedPort} (TUN={enableTun})");
            SpawnCore(xrayBin, $"run -c \"{bridgeCfg}\"", Path.GetDirectoryName(xrayBin) ?? _appDir, "Xray-Bridge");
            await Task.Delay(250, ct).ConfigureAwait(false);
            EnsureProcessesAlive("Xray-Bridge");
            return mixedPort;
        }

        private async Task<int> StartTorAsync(AppSettings settings, bool enableTun, bool isLegacyWin7, CancellationToken ct)
        {
            var torBin = FindTorBinary();
            if (torBin == null)
                throw new FileNotFoundException("tor.exe not found in cores/tor/ directory.");
            var xrayBin = FindXrayBinary();
            if (xrayBin == null)
                throw new FileNotFoundException("xray.exe is required alongside tor.exe to bridge Windows HTTP Proxy / TUN.");

            var torSocksPort = PortAllocator.AllocateFreePort(10960);
            var torDataDir = Path.Combine(_runtimeDir, "tor-data");
            Directory.CreateDirectory(torDataDir);
            var torrcPath = Path.Combine(_runtimeDir, "torrc");
            var torrc = $"SocksPort 127.0.0.1:{torSocksPort}\nDataDirectory \"{torDataDir}\"\nClientOnly 1\n";
            File.WriteAllText(torrcPath, torrc, new UTF8Encoding(false));

            EmitLog($"[Tor] Starting tor.exe on SOCKS5 127.0.0.1:{torSocksPort}");
            SpawnCore(torBin, $"-f \"{torrcPath}\"", Path.GetDirectoryName(torBin) ?? _appDir, "Tor");

            var torReady = await TunnelProbe.WaitForTcpPortAsync(torSocksPort, TimeSpan.FromSeconds(25), ct).ConfigureAwait(false);
            if (!torReady)
            {
                EnsureProcessesAlive("Tor");
                throw new InvalidOperationException($"Tor did not open SOCKS5 port 127.0.0.1:{torSocksPort}.\n{GetRecentOutputSummary()}");
            }

            var mixedPort = PortAllocator.AllocateFreePort(10858);
            var bridgeJson = XrayConfigGenerator.Build(settings, mixedPort, enableTun, isLegacyWin7, node: null, aetherSocksPort: torSocksPort);
            var bridgeCfg = Path.Combine(_runtimeDir, "tor-bridge-xray.json");
            File.WriteAllText(bridgeCfg, bridgeJson, new UTF8Encoding(false));
            EmitLog($"[Tor] Bridging SOCKS5 :{torSocksPort} -> Local Mixed :{mixedPort} (TUN={enableTun})");
            SpawnCore(xrayBin, $"run -c \"{bridgeCfg}\"", Path.GetDirectoryName(xrayBin) ?? _appDir, "Xray-Bridge");
            await Task.Delay(250, ct).ConfigureAwait(false);
            EnsureProcessesAlive("Xray-Bridge");
            return mixedPort;
        }

        public async Task<EngineDiagnostics> RunDiagnosticsAsync()
        {
            var diag = new EngineDiagnostics
            {
                OsName = WindowsOsInfo.FriendlyName,
                IsAdmin = WindowsOsInfo.IsAdministrator(),
                IsLegacyWindows7 = WindowsOsInfo.IsWindows7Or8,
                HasWintun = HasWintunDll(),
                XrayPath = FindXrayBinary(),
                MihomoPath = FindMihomoBinary(),
                ConcordPath = FindConcordBinary(),
                AetherPath = FindAetherBinary(),
                TorPath = FindTorBinary(),
                TunAdapter = WindowsOsInfo.CheckAdapter(
                    XrayConfigGenerator.WindowsTunAdapter,
                    ClashYamlGenerator.MihomoAdapter,
                    ClashYamlGenerator.ConcordAdapter),
                SystemProxyActive = _proxyManager.IsActive,
                ActiveLocalPort = _activeLocalPort
            };

            if (_activeLocalPort > 0 && Status == ConnectionStatus.Connected)
            {
                diag.LiveProbe = await TunnelProbe.VerifyHttpProxyAsync(_activeLocalPort, 8).ConfigureAwait(false);
            }
            return diag;
        }

        public Task DisconnectAsync()
        {
            _proxyManager.Restore();
            _usingTun = false;
            _activeLocalPort = 0;

            List<Process> snapshot;
            lock (_sync)
            {
                snapshot = _processes.ToList();
                _processes.Clear();
            }

            foreach (var p in snapshot)
            {
                try
                {
                    if (!p.HasExited)
                    {
                        p.Kill();
                        p.WaitForExit(1500);
                    }
                }
                catch { }
                finally
                {
                    try { p.Dispose(); } catch { }
                }
            }

            try { _job?.Dispose(); } catch { }
            _job = null;

            if (Status != ConnectionStatus.Error)
                SetStatus(ConnectionStatus.Disconnected, null);

            return Task.CompletedTask;
        }

        public void ForceCleanupOnExit()
        {
            try { _proxyManager.Restore(); } catch { }
            try { DisconnectAsync().GetAwaiter().GetResult(); } catch { }
        }

        private void SpawnCore(string fileName, string arguments, string workingDir, string tag, Dictionary<string, string>? env = null)
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = workingDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            if (env != null)
            {
                foreach (var kv in env)
                    psi.EnvironmentVariables[kv.Key] = kv.Value;
            }

            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            proc.OutputDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data)) RecordLine($"[{tag}] {e.Data}");
            };
            proc.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data)) RecordLine($"[{tag}:err] {e.Data}");
            };

            if (!proc.Start())
                throw new InvalidOperationException($"Failed to start {tag} ({fileName}).");

            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            _job?.AddProcess(proc);

            lock (_sync) _processes.Add(proc);
        }

        private void EnsureProcessesAlive(string label)
        {
            lock (_sync)
            {
                foreach (var p in _processes)
                {
                    if (p.HasExited)
                    {
                        throw new InvalidOperationException(
                            $"{label} exited immediately (exit code {p.ExitCode}).\n{GetRecentOutputSummary()}");
                    }
                }
            }
        }

        private void RecordLine(string line)
        {
            lock (_sync)
            {
                _recentOutput.Add(line);
                if (_recentOutput.Count > 120)
                    _recentOutput.RemoveAt(0);
            }
            EmitLog(line);
        }

        private string GetRecentOutputSummary()
        {
            lock (_sync)
            {
                if (_recentOutput.Count == 0) return string.Empty;
                return string.Join("\n", _recentOutput.Skip(Math.Max(0, _recentOutput.Count - 15)));
            }
        }

        private static ProxyNode? ResolveSelectedNode(AppSettings settings)
        {
            if (!string.IsNullOrWhiteSpace(settings.SelectedNodeId))
            {
                var found = settings.Nodes.FirstOrDefault(n => n.Id == settings.SelectedNodeId);
                if (found != null) return found;
            }
            return settings.Worker.IsConfigured ? null : settings.Nodes.FirstOrDefault();
        }

        private void EmitLog(string line)
        {
            try { LogReceived?.Invoke(line); } catch { }
        }

        private void SetStatus(ConnectionStatus status, string? error)
        {
            Status = status;
            try { StatusChanged?.Invoke(status, error); } catch { }
        }

        private static string QuoteArg(string arg)
        {
            if (string.IsNullOrEmpty(arg)) return "\"\"";
            return arg.Contains(" ") || arg.Contains("\"") ? "\"" + arg.Replace("\"", "\\\"") + "\"" : arg;
        }

        public void Dispose()
        {
            ForceCleanupOnExit();
        }
    }
}
