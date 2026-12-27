using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace MiliConfig.Core.Network
{
    public sealed class AdapterStatus
    {
        public string Name { get; set; } = string.Empty;
        public bool Exists { get; set; }
        public bool IsUp { get; set; }
        public string Description { get; set; } = string.Empty;
    }

    public static class WindowsOsInfo
    {
        public static Version OsVersion => Environment.OSVersion.Version;

        public static bool IsWindows7 =>
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows) &&
            OsVersion.Major == 6 && OsVersion.Minor == 1;

        public static bool IsWindows7Or8 =>
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows) &&
            (OsVersion.Major < 10);

        public static bool IsWindows11 =>
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows) &&
            OsVersion.Major >= 10 && OsVersion.Build >= 22000;

        public static string FriendlyName
        {
            get
            {
                if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    return RuntimeInformation.OSDescription;
                var v = OsVersion;
                if (v.Major >= 10 && v.Build >= 22000) return $"Windows 11 (Build {v.Build})";
                if (v.Major >= 10) return $"Windows 10 (Build {v.Build})";
                if (v.Major == 6 && v.Minor == 3) return $"Windows 8.1 (Build {v.Build})";
                if (v.Major == 6 && v.Minor == 2) return $"Windows 8 (Build {v.Build})";
                if (v.Major == 6 && v.Minor == 1) return $"Windows 7 SP1 (Build {v.Build})";
                return $"Windows {v.Major}.{v.Minor} (Build {v.Build})";
            }
        }

        public static bool IsAdministrator()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return false;
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                var principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        public static bool RelaunchAsAdministrator(string executablePath)
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return false;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = executablePath,
                    Arguments = "--elevated",
                    UseShellExecute = true,
                    Verb = "runas"
                };
                Process.Start(psi);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Instant native check for Windows TUN adapters (MiliConfig, MiliMihomo, MiliConcord)
        /// without spawning PowerShell. Works on Windows 7, 10, and 11.
        /// </summary>
        public static AdapterStatus CheckAdapter(params string[] adapterNames)
        {
            try
            {
                var nics = NetworkInterface.GetAllNetworkInterfaces();
                foreach (var target in adapterNames)
                {
                    var match = nics.FirstOrDefault(n =>
                        string.Equals(n.Name, target, StringComparison.OrdinalIgnoreCase) ||
                        (n.Description != null && n.Description.IndexOf("Wintun", StringComparison.OrdinalIgnoreCase) >= 0 &&
                         n.Name.IndexOf(target, StringComparison.OrdinalIgnoreCase) >= 0));
                    if (match != null)
                    {
                        return new AdapterStatus
                        {
                            Name = match.Name,
                            Exists = true,
                            IsUp = match.OperationalStatus == OperationalStatus.Up,
                            Description = match.Description ?? string.Empty
                        };
                    }
                }
            }
            catch
            {
                // Ignore enumeration errors
            }
            return new AdapterStatus
            {
                Name = adapterNames.FirstOrDefault() ?? "MiliConfig",
                Exists = false,
                IsUp = false
            };
        }

        public static string? FindBundledBinary(string appDir, params string[] relativePaths)
        {
            foreach (var rel in relativePaths)
            {
                var full = Path.Combine(appDir, rel);
                if (File.Exists(full)) return full;
            }
            return null;
        }
    }
}
