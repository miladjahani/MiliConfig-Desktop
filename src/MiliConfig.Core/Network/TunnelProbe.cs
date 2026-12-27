using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace MiliConfig.Core.Network
{
    public sealed class ProbeResult
    {
        public bool Ok { get; set; }
        public int? LatencyMs { get; set; }
        public string? ExitIp { get; set; }
        public string? Error { get; set; }
    }

    public sealed class TrafficSample
    {
        public long UpBytesPerSec { get; set; }
        public long DownBytesPerSec { get; set; }
        public long TotalUpBytes { get; set; }
        public long TotalDownBytes { get; set; }
    }

    public static class TunnelProbe
    {
        public static async Task<bool> WaitForTcpPortAsync(int port, TimeSpan timeout, CancellationToken ct)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
            {
                try
                {
                    using var client = new TcpClient();
                    var connectTask = client.ConnectAsync("127.0.0.1", port);
                    var completed = await Task.WhenAny(connectTask, Task.Delay(350, ct)).ConfigureAwait(false);
                    if (completed == connectTask && client.Connected)
                        return true;
                }
                catch
                {
                    // Retry until deadline
                }
                await Task.Delay(200, ct).ConfigureAwait(false);
            }
            return false;
        }

        public static async Task<int?> TcpPingAsync(string host, int port, int timeoutMs = 2500)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using var client = new TcpClient();
                var task = client.ConnectAsync(host, port);
                var done = await Task.WhenAny(task, Task.Delay(timeoutMs)).ConfigureAwait(false);
                if (done == task && client.Connected)
                {
                    sw.Stop();
                    return Math.Max(1, (int)sw.ElapsedMilliseconds);
                }
            }
            catch
            {
                // Timeout or unreachable
            }
            return null;
        }

        public static async Task<ProbeResult> VerifyHttpProxyAsync(int localPort, int timeoutSeconds = 10)
        {
            try
            {
                var handler = new HttpClientHandler
                {
                    Proxy = new WebProxy($"http://127.0.0.1:{localPort}"),
                    UseProxy = true
                };
                using var http = new HttpClient(handler)
                {
                    Timeout = TimeSpan.FromSeconds(timeoutSeconds)
                };

                var sw = Stopwatch.StartNew();
                using var resp = await http.GetAsync("https://cp.cloudflare.com/generate_204").ConfigureAwait(false);
                sw.Stop();
                if (!resp.IsSuccessStatusCode && (int)resp.StatusCode != 204)
                {
                    return new ProbeResult { Ok = false, Error = $"HTTP {(int)resp.StatusCode}" };
                }

                string? exitIp = null;
                try
                {
                    var trace = await http.GetStringAsync("https://1.1.1.1/cdn-cgi/trace").ConfigureAwait(false);
                    foreach (var line in trace.Split('\n'))
                    {
                        if (line.StartsWith("ip=", StringComparison.OrdinalIgnoreCase))
                        {
                            exitIp = line.Substring(3).Trim();
                            break;
                        }
                    }
                }
                catch
                {
                    // Exit IP is optional
                }

                return new ProbeResult
                {
                    Ok = true,
                    LatencyMs = Math.Max(1, (int)sw.ElapsedMilliseconds),
                    ExitIp = exitIp
                };
            }
            catch (Exception ex)
            {
                return new ProbeResult { Ok = false, Error = ex.Message };
            }
        }
    }

    public sealed class TrafficMeter
    {
        private long _baseUp;
        private long _baseDown;
        private long _lastUp;
        private long _lastDown;
        private DateTime _lastAt;
        private bool _initialized;

        public void Reset()
        {
            _initialized = false;
        }

        public TrafficSample Sample()
        {
            var (up, down) = ReadTotals();
            var now = DateTime.UtcNow;
            if (!_initialized)
            {
                _baseUp = _lastUp = up;
                _baseDown = _lastDown = down;
                _lastAt = now;
                _initialized = true;
                return new TrafficSample();
            }

            var secs = Math.Max(0.2, (now - _lastAt).TotalSeconds);
            var upRate = Math.Max(0, (long)((up - _lastUp) / secs));
            var downRate = Math.Max(0, (long)((down - _lastDown) / secs));
            _lastUp = up;
            _lastDown = down;
            _lastAt = now;

            return new TrafficSample
            {
                UpBytesPerSec = upRate,
                DownBytesPerSec = downRate,
                TotalUpBytes = Math.Max(0, up - _baseUp),
                TotalDownBytes = Math.Max(0, down - _baseDown)
            };
        }

        private static (long Up, long Down) ReadTotals()
        {
            long up = 0, down = 0;
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var name = nic.Name ?? string.Empty;
                    if (name.IndexOf("MiliConfig", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("MiliMihomo", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("MiliConcord", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;

                    var stats = nic.GetIPv4Statistics();
                    up += stats.BytesSent;
                    down += stats.BytesReceived;
                }
            }
            catch
            {
                // Ignore transient NIC enumeration errors
            }
            return (up, down);
        }
    }
}
