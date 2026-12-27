using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MiliConfig.Core.Network
{
    /// <summary>
    /// Native Win32 System Proxy manager (HKCU Internet Settings + wininet.dll refresh).
    /// Works identically on Windows 7 SP1, Windows 10, and Windows 11 with automatic restore.
    /// </summary>
    public sealed class SystemProxyManager
    {
        private const string RegPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
        private const int INTERNET_OPTION_SETTINGS_CHANGED = 39;
        private const int INTERNET_OPTION_REFRESH = 37;
        private const string BypassList = "localhost;127.*;10.*;172.16.*;172.17.*;172.18.*;172.19.*;172.20.*;172.21.*;172.22.*;172.23.*;172.24.*;172.25.*;172.26.*;172.27.*;172.28.*;172.29.*;172.30.*;172.31.*;192.168.*;<local>";

        private bool _active;
        private int _prevEnable;
        private string? _prevServer;
        private string? _prevOverride;

        [DllImport("wininet.dll", SetLastError = true)]
        private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

        public bool IsActive => _active;

        public void Enable(int localPort)
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;
            using var key = Registry.CurrentUser.OpenSubKey(RegPath, writable: true);
            if (key == null) return;

            if (!_active)
            {
                _prevEnable = Convert.ToInt32(key.GetValue("ProxyEnable") ?? 0);
                _prevServer = key.GetValue("ProxyServer") as string;
                _prevOverride = key.GetValue("ProxyOverride") as string;
            }

            key.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
            key.SetValue("ProxyServer", $"127.0.0.1:{localPort}", RegistryValueKind.String);
            key.SetValue("ProxyOverride", BypassList, RegistryValueKind.String);
            _active = true;
            NotifyWinInet();
        }

        public void Restore()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;
            if (!_active) return;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RegPath, writable: true);
                if (key != null)
                {
                    key.SetValue("ProxyEnable", _prevEnable, RegistryValueKind.DWord);
                    if (_prevServer != null) key.SetValue("ProxyServer", _prevServer, RegistryValueKind.String);
                    else key.DeleteValue("ProxyServer", throwOnMissingValue: false);

                    if (_prevOverride != null) key.SetValue("ProxyOverride", _prevOverride, RegistryValueKind.String);
                    else key.DeleteValue("ProxyOverride", throwOnMissingValue: false);
                }
                NotifyWinInet();
            }
            catch
            {
                // Best effort restore
            }
            finally
            {
                _active = false;
            }
        }

        private static void NotifyWinInet()
        {
            try
            {
                InternetSetOption(IntPtr.Zero, INTERNET_OPTION_SETTINGS_CHANGED, IntPtr.Zero, 0);
                InternetSetOption(IntPtr.Zero, INTERNET_OPTION_REFRESH, IntPtr.Zero, 0);
            }
            catch
            {
                // Ignore on non-Win32
            }
        }
    }
}
