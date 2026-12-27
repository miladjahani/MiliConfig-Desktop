using System.Collections.Generic;
using System.Windows;

namespace MiliConfig.Desktop.UI
{
    public static class Localization
    {
        private static readonly Dictionary<string, string> Fa = new Dictionary<string, string>
        {
            ["AppTitle"] = "MiliConfig Desktop",
            ["Tagline"] = "کلاینت چندموتوره بومی ویندوز",
            ["NavDashboard"] = "داشبورد",
            ["NavNodes"] = "نودها و اشتراک",
            ["NavAether"] = "هسته Aether",
            ["NavWorker"] = "ورکر کلودفلر",
            ["NavDiagnostics"] = "بررسی تونل و لاگ",
            ["StatusDisconnected"] = "آفلاین",
            ["StatusConnecting"] = "در حال اتصال...",
            ["StatusConnected"] = "متصل",
            ["StatusError"] = "خطا در اتصال",
            ["BtnConnect"] = "اتصال",
            ["BtnDisconnect"] = "قطع اتصال",
            ["BtnCancel"] = "لغو اتصال",
            ["BtnRunAdmin"] = "اجرا به عنوان ادمین (TUN)",
            ["BtnCopyError"] = "کپی متن کامل خطا",
            ["ModeTun"] = "تونل کل سیستم (TUN)",
            ["ModeProxy"] = "پروکسی سیستم ویندوز",
            ["SpeedDownload"] = "دانلود",
            ["SpeedUpload"] = "آپلود",
            ["Latency"] = "پینگ واقعی",
            ["ExitIp"] = "آی‌پی خروجی",
            ["ActivePort"] = "پورت محلی",
            ["ImportClipboard"] = "افزودن از کلیپ‌بورد",
            ["AddSub"] = "افزودن لینک اشتراک",
            ["PingAll"] = "تست پینگ همه",
            ["DeleteSelected"] = "حذف نود انتخابی",
            ["SaveSettings"] = "ذخیره تنظیمات",
            ["RefreshDiag"] = "بررسی دوباره",
            ["CopyLogs"] = "کپی لاگ زنده",
            ["ClearLogs"] = "پاک‌کردن لاگ",
            ["BypassIran"] = "عبور مستقیم سایت‌های ایران (Bypass IR)",
            ["BlockAds"] = "مسدودسازی تبلیغات (Block Ads)",
            ["AllowLan"] = "اشتراک‌گذاری در شبکه محلی (Allow LAN)",
            ["ThemeToggle"] = "تغییر تم",
            ["LangToggle"] = "EN / فا",
            ["WorkerSaved"] = "تنظیمات ورکر ذخیره شد.",
            ["AetherSaved"] = "تنظیمات Aether ذخیره شد.",
            ["NoNodeSelected"] = "هیچ نودی انتخاب نشده (از ورکر یا Aether/Tor استفاده می‌شود)"
        };

        private static readonly Dictionary<string, string> En = new Dictionary<string, string>
        {
            ["AppTitle"] = "MiliConfig Desktop",
            ["Tagline"] = "Native Multi-Core Windows VPN",
            ["NavDashboard"] = "Dashboard",
            ["NavNodes"] = "Nodes & Subs",
            ["NavAether"] = "Aether Core",
            ["NavWorker"] = "CF Worker",
            ["NavDiagnostics"] = "Tunnel & Logs",
            ["StatusDisconnected"] = "Offline",
            ["StatusConnecting"] = "Connecting...",
            ["StatusConnected"] = "Connected",
            ["StatusError"] = "Connection Error",
            ["BtnConnect"] = "Connect",
            ["BtnDisconnect"] = "Disconnect",
            ["BtnCancel"] = "Cancel",
            ["BtnRunAdmin"] = "Relaunch as Admin (TUN)",
            ["BtnCopyError"] = "Copy Full Error",
            ["ModeTun"] = "Whole-System TUN",
            ["ModeProxy"] = "Windows System Proxy",
            ["SpeedDownload"] = "Download",
            ["SpeedUpload"] = "Upload",
            ["Latency"] = "Real Latency",
            ["ExitIp"] = "Exit IP",
            ["ActivePort"] = "Local Port",
            ["ImportClipboard"] = "Import from Clipboard",
            ["AddSub"] = "Add Subscription URL",
            ["PingAll"] = "Ping All Nodes",
            ["DeleteSelected"] = "Delete Selected",
            ["SaveSettings"] = "Save Settings",
            ["RefreshDiag"] = "Re-check Tunnel",
            ["CopyLogs"] = "Copy Live Logs",
            ["ClearLogs"] = "Clear Logs",
            ["BypassIran"] = "Bypass Iran Sites & IPs",
            ["BlockAds"] = "Block Ads & Trackers",
            ["AllowLan"] = "Allow LAN Sharing",
            ["ThemeToggle"] = "Theme",
            ["LangToggle"] = "فا / EN",
            ["WorkerSaved"] = "Worker settings saved.",
            ["AetherSaved"] = "Aether settings saved.",
            ["NoNodeSelected"] = "No node selected (using Worker or Aether/Tor)"
        };

        public static string T(string key, string lang)
        {
            var dict = string.Equals(lang, "en", System.StringComparison.OrdinalIgnoreCase) ? En : Fa;
            return dict.TryGetValue(key, out var val) ? val : key;
        }

        public static FlowDirection DirectionFor(string lang) =>
            string.Equals(lang, "en", System.StringComparison.OrdinalIgnoreCase)
                ? FlowDirection.LeftToRight
                : FlowDirection.RightToLeft;
    }
}
