using System;
using System.Collections.Generic;

namespace MiliConfig.Core.Models
{
    public enum EngineKind
    {
        Xray,
        Mihomo,
        Concord,
        Aether,
        Tor
    }

    public enum CaptureMode
    {
        WholeSystemTun,
        SystemProxy
    }

    public enum ConnectionStatus
    {
        Disconnected,
        Connecting,
        Connected,
        Disconnecting,
        Error
    }

    public enum WorkerProtocol
    {
        VlessWs,
        VlessXhttp,
        TrojanWs,
        ShadowsocksWs
    }

    public sealed class ProxyNode
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "Node";
        public string Protocol { get; set; } = "vless";
        public string Server { get; set; } = string.Empty;
        public int Port { get; set; } = 443;
        public string RawUri { get; set; } = string.Empty;
        public string SubscriptionId { get; set; } = string.Empty;
        public Dictionary<string, string> Params { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public int? LastPingMs { get; set; }
    }

    public sealed class SubscriptionItem
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "Subscription";
        public string Url { get; set; } = string.Empty;
        public DateTime? LastUpdatedUtc { get; set; }
        public int NodeCount { get; set; }
    }

    public sealed class WorkerProfile
    {
        public string Host { get; set; } = string.Empty;
        public string CustomDomain { get; set; } = string.Empty;
        public string Uuid { get; set; } = string.Empty;
        public WorkerProtocol Protocol { get; set; } = WorkerProtocol.VlessWs;
        public List<string> CleanIps { get; set; } = new List<string>();
        public List<string> ProxyIps { get; set; } = new List<string>();
        public bool EnableEch { get; set; } = false;
        public string EchDns { get; set; } = "1.1.1.1";
        public bool EnableFragment { get; set; } = false;
        public string TlsFingerprint { get; set; } = "chrome";
        public string DialMode { get; set; } = "auto";

        public string EffectiveHost => !string.IsNullOrWhiteSpace(CustomDomain) ? CustomDomain.Trim() : Host.Trim();
        public bool IsConfigured => !string.IsNullOrWhiteSpace(EffectiveHost) && !string.IsNullOrWhiteSpace(Uuid);
    }

    public sealed class AetherProfile
    {
        /// <summary>smart, h3_turbo, stealth, double_hop, worker_hybrid, custom</summary>
        public string Preset { get; set; } = "smart";
        /// <summary>masque, wg, gool, mim, gool-classic</summary>
        public string Protocol { get; set; } = "masque";
        /// <summary>auto, h2, h3</summary>
        public string Transport { get; set; } = "auto";
        /// <summary>balanced, turbo, thorough, verified, ironclad</summary>
        public string ScanMode { get; set; } = "balanced";
        /// <summary>v4, v6, both</summary>
        public string IpMode { get; set; } = "v4";
        public bool QuickReconnect { get; set; } = true;
        public bool AiSafeExit { get; set; } = true;
        public string ExitLocation { get; set; } = "AUTO";
        public string ManualPeer { get; set; } = string.Empty;
        public bool UpstreamWorker { get; set; } = false;
        public string ExtraArgs { get; set; } = string.Empty;
    }

    public sealed class AppSettings
    {
        public string Language { get; set; } = "fa";
        public bool DarkTheme { get; set; } = true;
        public EngineKind ActiveEngine { get; set; } = EngineKind.Xray;
        public CaptureMode CaptureMode { get; set; } = CaptureMode.SystemProxy;
        public bool BypassIran { get; set; } = true;
        public bool BlockAds { get; set; } = true;
        public bool AllowLan { get; set; } = false;
        public string RemoteDns { get; set; } = "https://1.1.1.1/dns-query";
        public string LocalDns { get; set; } = "8.8.8.8";
        public string? SelectedNodeId { get; set; }
        public WorkerProfile Worker { get; set; } = new WorkerProfile();
        public AetherProfile Aether { get; set; } = new AetherProfile();
        public List<SubscriptionItem> Subscriptions { get; set; } = new List<SubscriptionItem>();
        public List<ProxyNode> Nodes { get; set; } = new List<ProxyNode>();
    }
}
