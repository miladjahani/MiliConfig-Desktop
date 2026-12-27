using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MiliConfig.Core.Config;
using MiliConfig.Core.Engines;
using MiliConfig.Core.Models;
using MiliConfig.Core.Network;
using MiliConfig.Core.Services;
using Localization = MiliConfig.Desktop.UI.Localization;

namespace MiliConfig.Desktop
{
    public sealed class NodeViewItem
    {
        public ProxyNode Model { get; }
        public string Id => Model.Id;
        public string Name => Model.Name;
        public string Protocol => Model.Protocol.ToUpperInvariant();
        public string Server => Model.Server;
        public int Port => Model.Port;
        public string PingDisplay => Model.LastPingMs.HasValue ? $"{Model.LastPingMs.Value} ms" : "—";

        public NodeViewItem(ProxyNode model) => Model = model;
    }

    public partial class MainWindow : Window
    {
        private readonly SettingsStore _store;
        private readonly EngineManager _engine;
        private readonly TrafficMeter _meter = new TrafficMeter();
        private readonly DispatcherTimer _trafficTimer;
        private readonly ObservableCollection<NodeViewItem> _nodeItems = new ObservableCollection<NodeViewItem>();
        private readonly StringBuilder _logBuffer = new StringBuilder();

        private AppSettings _settings;
        private CancellationTokenSource? _connectCts;
        private bool _isInitializing = true;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public MainWindow()
        {
            InitializeComponent();

            _store = new SettingsStore();
            _settings = _store.Load();
            _engine = new EngineManager(AppDomain.CurrentDomain.BaseDirectory, _store.RuntimeDirectory);
            App.SharedEngine = _engine;

            _engine.LogReceived += OnEngineLog;
            _engine.StatusChanged += OnEngineStatusChanged;

            ListNodes.ItemsSource = _nodeItems;

            _trafficTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _trafficTimer.Tick += TrafficTimer_Tick;

            SourceInitialized += (_, _) => ApplyDarkTitleBar(_settings.DarkTheme);

            App.ApplyTheme(_settings.DarkTheme);
            LoadSettingsIntoUi();
            ApplyLocalization();
            RefreshNodesList();
            UpdateEngineButtons();
            UpdateCaptureModeButtons();
            UpdateActiveTargetLabel();
            UpdateOsBadges();

            _isInitializing = false;
            _ = RefreshDiagnosticsAsync();
        }

        private void ApplyDarkTitleBar(bool dark)
        {
            if (WindowsOsInfo.IsWindows7Or8) return;
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;
                int val = dark ? 1 : 0;
                DwmSetWindowAttribute(hwnd, 20, ref val, sizeof(int));
            }
            catch { }
        }

        private void UpdateOsBadges()
        {
            TxtOsBadge.Text = WindowsOsInfo.FriendlyName;
            var isAdmin = WindowsOsInfo.IsAdministrator();
            TxtAdminBadge.Text = isAdmin ? "Administrator (TUN Ready)" : "Standard User (System Proxy)";
            BtnRelaunchAdmin.Visibility = isAdmin ? Visibility.Collapsed : Visibility.Visible;
        }

        private void LoadSettingsIntoUi()
        {
            ChkBypassIran.IsChecked = _settings.BypassIran;
            ChkBlockAds.IsChecked = _settings.BlockAds;
            ChkAllowLan.IsChecked = _settings.AllowLan;

            SelectComboByText(CmbAetherPreset, _settings.Aether.Preset);
            SelectComboByText(CmbAetherProto, _settings.Aether.Protocol);
            SelectComboByText(CmbAetherTransport, _settings.Aether.Transport);
            SelectComboByText(CmbAetherScan, _settings.Aether.ScanMode);
            TxtAetherExitLoc.Text = _settings.Aether.ExitLocation;
            TxtAetherPeer.Text = _settings.Aether.ManualPeer;
            ChkAetherQuickReconnect.IsChecked = _settings.Aether.QuickReconnect;
            ChkAetherAiSafe.IsChecked = _settings.Aether.AiSafeExit;

            TxtWorkerHost.Text = _settings.Worker.Host;
            TxtWorkerCustomDomain.Text = _settings.Worker.CustomDomain;
            TxtWorkerUuid.Text = _settings.Worker.Uuid;
            TxtWorkerCleanIps.Text = string.Join(Environment.NewLine, _settings.Worker.CleanIps);
            TxtWorkerProxyIps.Text = string.Join(Environment.NewLine, _settings.Worker.ProxyIps);
            ChkWorkerEch.IsChecked = _settings.Worker.EnableEch;
            SelectComboByTag(CmbWorkerProto, _settings.Worker.Protocol.ToString());
        }

        private void ApplyLocalization()
        {
            var l = _settings.Language;
            RootGrid.FlowDirection = Localization.DirectionFor(l);
            TxtTagline.Text = Localization.T("Tagline", l);
            NavDashboardBtn.Content = Localization.T("NavDashboard", l);
            NavNodesBtn.Content = Localization.T("NavNodes", l);
            NavAetherBtn.Content = Localization.T("NavAether", l);
            NavWorkerBtn.Content = Localization.T("NavWorker", l);
            NavDiagBtn.Content = Localization.T("NavDiagnostics", l);
            TxtDashTitle.Text = Localization.T("NavDashboard", l);
            TxtNodesTitle.Text = Localization.T("NavNodes", l);
            BtnModeProxy.Content = Localization.T("ModeProxy", l);
            BtnModeTun.Content = Localization.T("ModeTun", l);
            BtnRelaunchAdmin.Content = Localization.T("BtnRunAdmin", l);
            BtnCopyError.Content = Localization.T("BtnCopyError", l);
            LblDown.Text = Localization.T("SpeedDownload", l);
            LblUp.Text = Localization.T("SpeedUpload", l);
            LblLatency.Text = Localization.T("Latency", l);
            LblExitIp.Text = Localization.T("ExitIp", l);
            ChkBypassIran.Content = Localization.T("BypassIran", l);
            ChkBlockAds.Content = Localization.T("BlockAds", l);
            ChkAllowLan.Content = Localization.T("AllowLan", l);
            BtnImportClip.Content = Localization.T("ImportClipboard", l);
            BtnAddSub.Content = Localization.T("AddSub", l);
            BtnPingAll.Content = Localization.T("PingAll", l);
            BtnDeleteNode.Content = Localization.T("DeleteSelected", l);
            BtnSaveAether.Content = Localization.T("SaveSettings", l);
            BtnSaveWorker.Content = Localization.T("SaveSettings", l);
            BtnRefreshDiag.Content = Localization.T("RefreshDiag", l);
            BtnCopyLogs.Content = Localization.T("CopyLogs", l);
            BtnClearLogs.Content = Localization.T("ClearLogs", l);
            BtnTheme.Content = Localization.T("ThemeToggle", l);
            BtnLang.Content = Localization.T("LangToggle", l);
            UpdateStatusUi(_engine.Status, null);
        }

        private void Nav_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string page) return;
            PageDashboard.Visibility = page == "Dashboard" ? Visibility.Visible : Visibility.Collapsed;
            PageNodes.Visibility = page == "Nodes" ? Visibility.Visible : Visibility.Collapsed;
            PageAether.Visibility = page == "Aether" ? Visibility.Visible : Visibility.Collapsed;
            PageWorker.Visibility = page == "Worker" ? Visibility.Visible : Visibility.Collapsed;
            PageDiagnostics.Visibility = page == "Diagnostics" ? Visibility.Visible : Visibility.Collapsed;
            if (page == "Diagnostics") _ = RefreshDiagnosticsAsync();
        }

        private void Engine_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string tag) return;
            if (Enum.TryParse<EngineKind>(tag, out var kind))
            {
                _settings.ActiveEngine = kind;
                _store.Save(_settings);
                UpdateEngineButtons();
                UpdateActiveTargetLabel();
            }
        }

        private void CaptureMode_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string tag) return;
            _settings.CaptureMode = tag == "Tun" ? CaptureMode.WholeSystemTun : CaptureMode.SystemProxy;
            _store.Save(_settings);
            UpdateCaptureModeButtons();
        }

        private void UpdateEngineButtons()
        {
            HighlightPill(BtnEngXray, _settings.ActiveEngine == EngineKind.Xray);
            HighlightPill(BtnEngMihomo, _settings.ActiveEngine == EngineKind.Mihomo);
            HighlightPill(BtnEngConcord, _settings.ActiveEngine == EngineKind.Concord);
            HighlightPill(BtnEngAether, _settings.ActiveEngine == EngineKind.Aether);
            HighlightPill(BtnEngTor, _settings.ActiveEngine == EngineKind.Tor);
        }

        private void UpdateCaptureModeButtons()
        {
            HighlightPill(BtnModeProxy, _settings.CaptureMode == CaptureMode.SystemProxy);
            HighlightPill(BtnModeTun, _settings.CaptureMode == CaptureMode.WholeSystemTun);
        }

        private void HighlightPill(Button btn, bool active)
        {
            btn.Background = (Brush)Application.Current.Resources[active ? "AccentSoftBrush" : "BgCardElevated"];
            btn.BorderBrush = (Brush)Application.Current.Resources[active ? "AccentBrush" : "BorderSubtle"];
            btn.Foreground = (Brush)Application.Current.Resources[active ? "AccentBrush" : "TextPrimary"];
        }

        private void UpdateActiveTargetLabel()
        {
            var node = _settings.Nodes.FirstOrDefault(n => n.Id == _settings.SelectedNodeId);
            if (_settings.ActiveEngine == EngineKind.Aether)
            {
                TxtActiveTarget.Text = $"Aether • Preset: {_settings.Aether.Preset}";
            }
            else if (_settings.ActiveEngine == EngineKind.Tor)
            {
                TxtActiveTarget.Text = "Tor Native Engine (tor.exe)";
            }
            else if (node != null)
            {
                TxtActiveTarget.Text = $"{_settings.ActiveEngine} • {node.Name} ({node.Server}:{node.Port})";
            }
            else if (_settings.Worker.IsConfigured)
            {
                TxtActiveTarget.Text = $"{_settings.ActiveEngine} • Worker: {_settings.Worker.EffectiveHost}";
            }
            else
            {
                TxtActiveTarget.Text = Localization.T("NoNodeSelected", _settings.Language);
            }
        }

        private async void BtnConnect_Click(object sender, RoutedEventArgs e)
        {
            if (_engine.Status == ConnectionStatus.Connecting)
            {
                _connectCts?.Cancel();
                return;
            }

            if (_engine.Status == ConnectionStatus.Connected)
            {
                _trafficTimer.Stop();
                await _engine.DisconnectAsync();
                TxtDownSpeed.Text = "0 B/s";
                TxtUpSpeed.Text = "0 B/s";
                TxtLatency.Text = "—";
                TxtExitIp.Text = "—";
                TxtLocalPort.Text = string.Empty;
                WarningCard.Visibility = Visibility.Collapsed;
                return;
            }

            ErrorCard.Visibility = Visibility.Collapsed;
            WarningCard.Visibility = Visibility.Collapsed;
            _connectCts?.Dispose();
            _connectCts = new CancellationTokenSource();

            var res = await _engine.ConnectAsync(_settings, _connectCts.Token);
            if (res.Success)
            {
                TxtLatency.Text = res.LatencyMs.HasValue ? $"{res.LatencyMs.Value} ms" : "OK";
                TxtExitIp.Text = string.IsNullOrWhiteSpace(res.ExitIp) ? "Verified" : res.ExitIp;
                TxtLocalPort.Text = res.UsingTun
                    ? $"TUN Active (127.0.0.1:{res.LocalPort})"
                    : $"Proxy 127.0.0.1:{res.LocalPort}";

                if (!string.IsNullOrWhiteSpace(res.WarningMessage))
                {
                    TxtWarning.Text = res.WarningMessage;
                    WarningCard.Visibility = Visibility.Visible;
                }

                _meter.Reset();
                _trafficTimer.Start();
            }
            else if (!string.IsNullOrWhiteSpace(res.ErrorMessage))
            {
                TxtErrorFull.Text = res.ErrorMessage;
                ErrorCard.Visibility = Visibility.Visible;
            }
        }

        private void OnEngineStatusChanged(ConnectionStatus status, string? error)
        {
            Dispatcher.BeginInvoke(new Action(() => UpdateStatusUi(status, error)));
        }

        private void UpdateStatusUi(ConnectionStatus status, string? error)
        {
            var l = _settings.Language;
            switch (status)
            {
                case ConnectionStatus.Connected:
                    TxtStatusBadge.Text = Localization.T("StatusConnected", l);
                    StatusDot.Fill = (Brush)Application.Current.Resources["AccentBrush"];
                    BtnConnect.Content = Localization.T("BtnDisconnect", l);
                    break;
                case ConnectionStatus.Connecting:
                    TxtStatusBadge.Text = Localization.T("StatusConnecting", l);
                    StatusDot.Fill = (Brush)Application.Current.Resources["WarnBrush"];
                    BtnConnect.Content = Localization.T("BtnCancel", l);
                    break;
                case ConnectionStatus.Error:
                    TxtStatusBadge.Text = Localization.T("StatusError", l);
                    StatusDot.Fill = (Brush)Application.Current.Resources["DangerBrush"];
                    BtnConnect.Content = Localization.T("BtnConnect", l);
                    if (!string.IsNullOrWhiteSpace(error))
                    {
                        TxtErrorFull.Text = error;
                        ErrorCard.Visibility = Visibility.Visible;
                    }
                    break;
                default:
                    TxtStatusBadge.Text = Localization.T("StatusDisconnected", l);
                    StatusDot.Fill = (Brush)Application.Current.Resources["TextSecondary"];
                    BtnConnect.Content = Localization.T("BtnConnect", l);
                    break;
            }
        }

        private void TrafficTimer_Tick(object? sender, EventArgs e)
        {
            var sample = _meter.Sample();
            TxtDownSpeed.Text = FormatSpeed(sample.DownBytesPerSec);
            TxtUpSpeed.Text = FormatSpeed(sample.UpBytesPerSec);
        }

        private static string FormatSpeed(long bytesPerSec)
        {
            if (bytesPerSec < 1024) return $"{bytesPerSec} B/s";
            if (bytesPerSec < 1024 * 1024) return $"{bytesPerSec / 1024.0:0.0} KB/s";
            return $"{bytesPerSec / (1024.0 * 1024.0):0.00} MB/s";
        }

        private void OnEngineLog(string line)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _logBuffer.Append('[').Append(DateTime.Now.ToString("HH:mm:ss")).Append("] ").AppendLine(line);
                if (_logBuffer.Length > 48000)
                    _logBuffer.Remove(0, _logBuffer.Length - 32000);
                TxtLiveLogs.Text = _logBuffer.ToString();
                TxtLiveLogs.ScrollToEnd();
            }));
        }

        private void QuickOption_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            _settings.BypassIran = ChkBypassIran.IsChecked == true;
            _settings.BlockAds = ChkBlockAds.IsChecked == true;
            _settings.AllowLan = ChkAllowLan.IsChecked == true;
            _store.Save(_settings);
        }

        private void BtnTheme_Click(object sender, RoutedEventArgs e)
        {
            _settings.DarkTheme = !_settings.DarkTheme;
            _store.Save(_settings);
            App.ApplyTheme(_settings.DarkTheme);
            ApplyDarkTitleBar(_settings.DarkTheme);
            UpdateEngineButtons();
            UpdateCaptureModeButtons();
        }

        private void BtnLang_Click(object sender, RoutedEventArgs e)
        {
            _settings.Language = _settings.Language == "fa" ? "en" : "fa";
            _store.Save(_settings);
            ApplyLocalization();
            UpdateActiveTargetLabel();
        }

        private void BtnRelaunchAdmin_Click(object sender, RoutedEventArgs e)
        {
            var exe = Process.GetCurrentProcess().MainModule?.FileName;
            if (!string.IsNullOrWhiteSpace(exe) && WindowsOsInfo.RelaunchAsAdministrator(exe!))
            {
                _engine.ForceCleanupOnExit();
                Application.Current.Shutdown();
            }
        }

        private void BtnCopyError_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(TxtErrorFull.Text))
                Clipboard.SetText(TxtErrorFull.Text);
        }

        private async void BtnAddSub_Click(object sender, RoutedEventArgs e)
        {
            var url = TxtSubUrl.Text.Trim();
            if (string.IsNullOrWhiteSpace(url)) return;
            BtnAddSub.IsEnabled = false;
            try
            {
                var sub = new SubscriptionItem { Name = new Uri(url).Host, Url = url, LastUpdatedUtc = DateTime.UtcNow };
                var parsed = await SubscriptionFetcher.FetchAsync(url, sub.Id);
                sub.NodeCount = parsed.Count;
                _settings.Subscriptions.Add(sub);
                _settings.Nodes.AddRange(parsed);
                if (string.IsNullOrWhiteSpace(_settings.SelectedNodeId) && parsed.Count > 0)
                    _settings.SelectedNodeId = parsed[0].Id;
                _store.Save(_settings);
                RefreshNodesList();
                UpdateActiveTargetLabel();
                TxtSubUrl.Clear();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Subscription Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                BtnAddSub.IsEnabled = true;
            }
        }

        private void BtnImportClip_Click(object sender, RoutedEventArgs e)
        {
            if (!Clipboard.ContainsText()) return;
            var parsed = ProxyUriParser.ParseBundle(Clipboard.GetText());
            if (parsed.Count == 0)
            {
                MessageBox.Show("No valid proxy URIs found in clipboard.", "Import", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            _settings.Nodes.AddRange(parsed);
            if (string.IsNullOrWhiteSpace(_settings.SelectedNodeId))
                _settings.SelectedNodeId = parsed[0].Id;
            _store.Save(_settings);
            RefreshNodesList();
            UpdateActiveTargetLabel();
        }

        private async void BtnPingAll_Click(object sender, RoutedEventArgs e)
        {
            BtnPingAll.IsEnabled = false;
            try
            {
                await SubscriptionFetcher.PingAllAsync(_settings.Nodes);
                _store.Save(_settings);
                RefreshNodesList();
            }
            finally
            {
                BtnPingAll.IsEnabled = true;
            }
        }

        private void BtnDeleteNode_Click(object sender, RoutedEventArgs e)
        {
            if (ListNodes.SelectedItem is not NodeViewItem item) return;
            _settings.Nodes.RemoveAll(n => n.Id == item.Id);
            if (_settings.SelectedNodeId == item.Id)
                _settings.SelectedNodeId = _settings.Nodes.FirstOrDefault()?.Id;
            _store.Save(_settings);
            RefreshNodesList();
            UpdateActiveTargetLabel();
        }

        private void ListNodes_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing) return;
            if (ListNodes.SelectedItem is NodeViewItem item)
            {
                _settings.SelectedNodeId = item.Id;
                _store.Save(_settings);
                UpdateActiveTargetLabel();
            }
        }

        private void RefreshNodesList()
        {
            _nodeItems.Clear();
            foreach (var n in _settings.Nodes)
                _nodeItems.Add(new NodeViewItem(n));
            var sel = _nodeItems.FirstOrDefault(x => x.Id == _settings.SelectedNodeId);
            if (sel != null) ListNodes.SelectedItem = sel;
        }

        private void BtnSaveAether_Click(object sender, RoutedEventArgs e)
        {
            _settings.Aether.Preset = GetComboText(CmbAetherPreset, "smart");
            _settings.Aether.Protocol = GetComboText(CmbAetherProto, "masque");
            _settings.Aether.Transport = GetComboText(CmbAetherTransport, "auto");
            _settings.Aether.ScanMode = GetComboText(CmbAetherScan, "balanced");
            _settings.Aether.ExitLocation = string.IsNullOrWhiteSpace(TxtAetherExitLoc.Text) ? "AUTO" : TxtAetherExitLoc.Text.Trim();
            _settings.Aether.ManualPeer = TxtAetherPeer.Text.Trim();
            _settings.Aether.QuickReconnect = ChkAetherQuickReconnect.IsChecked == true;
            _settings.Aether.AiSafeExit = ChkAetherAiSafe.IsChecked == true;
            _store.Save(_settings);
            UpdateActiveTargetLabel();
            MessageBox.Show(Localization.T("AetherSaved", _settings.Language), "Aether", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnSaveWorker_Click(object sender, RoutedEventArgs e)
        {
            _settings.Worker.Host = TxtWorkerHost.Text.Trim();
            _settings.Worker.CustomDomain = TxtWorkerCustomDomain.Text.Trim();
            _settings.Worker.Uuid = TxtWorkerUuid.Text.Trim();
            _settings.Worker.CleanIps = TxtWorkerCleanIps.Text
                .Split(new[] { '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            _settings.Worker.ProxyIps = TxtWorkerProxyIps.Text
                .Split(new[] { '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            _settings.Worker.EnableEch = ChkWorkerEch.IsChecked == true;
            if (CmbWorkerProto.SelectedItem is ComboBoxItem ci && ci.Tag is string pt && Enum.TryParse<WorkerProtocol>(pt, out var wp))
                _settings.Worker.Protocol = wp;
            _store.Save(_settings);
            UpdateActiveTargetLabel();
            MessageBox.Show(Localization.T("WorkerSaved", _settings.Language), "Worker", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private async void BtnRefreshDiag_Click(object sender, RoutedEventArgs e) => await RefreshDiagnosticsAsync();

        private async Task RefreshDiagnosticsAsync()
        {
            var d = await _engine.RunDiagnosticsAsync();
            var sb = new StringBuilder();
            sb.AppendLine($"OS:            {d.OsName} (Win7 Legacy Mode: {d.IsLegacyWindows7})");
            sb.AppendLine($"Privileges:    {(d.IsAdmin ? "Administrator (TUN Supported)" : "Standard User (System Proxy Mode)")}");
            sb.AppendLine($"WinTun DLL:    {(d.HasWintun ? "Present" : "Missing")}");
            sb.AppendLine($"Xray Core:     {d.XrayPath ?? "Missing"}");
            sb.AppendLine($"Mihomo Core:   {d.MihomoPath ?? "Missing"}");
            sb.AppendLine($"Concord Core:  {d.ConcordPath ?? "Missing"}");
            sb.AppendLine($"Aether Core:   {d.AetherPath ?? "Not bundled (Win10/11 build only)"}");
            sb.AppendLine($"Tor Core:      {d.TorPath ?? "Missing"}");
            sb.AppendLine($"TUN Adapter:   {(d.TunAdapter.Exists ? $"{d.TunAdapter.Name} (Up={d.TunAdapter.IsUp})" : "Not active")}");
            sb.AppendLine($"System Proxy:  {(d.SystemProxyActive ? $"Active (127.0.0.1:{d.ActiveLocalPort})" : "Inactive")}");
            if (d.LiveProbe != null)
            {
                sb.AppendLine($"Live Probe:    {(d.LiveProbe.Ok ? $"OK ({d.LiveProbe.LatencyMs} ms, Exit IP: {d.LiveProbe.ExitIp ?? "n/a"})" : $"FAILED ({d.LiveProbe.Error})")}");
            }
            TxtDiagSummary.Text = sb.ToString().TrimEnd();
        }

        private void BtnCopyLogs_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(TxtLiveLogs.Text))
                Clipboard.SetText(TxtLiveLogs.Text);
        }

        private void BtnClearLogs_Click(object sender, RoutedEventArgs e)
        {
            _logBuffer.Clear();
            TxtLiveLogs.Clear();
        }

        private static string GetComboText(ComboBox cmb, string fallback) =>
            (cmb.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? fallback;

        private static void SelectComboByText(ComboBox cmb, string value)
        {
            foreach (var item in cmb.Items.OfType<ComboBoxItem>())
            {
                if (string.Equals(item.Content?.ToString(), value, StringComparison.OrdinalIgnoreCase))
                {
                    cmb.SelectedItem = item;
                    return;
                }
            }
        }

        private static void SelectComboByTag(ComboBox cmb, string tag)
        {
            foreach (var item in cmb.Items.OfType<ComboBoxItem>())
            {
                if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
                {
                    cmb.SelectedItem = item;
                    return;
                }
            }
        }
    }
}
