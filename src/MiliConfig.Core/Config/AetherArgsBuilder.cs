using System;
using System.Collections.Generic;
using MiliConfig.Core.Models;

namespace MiliConfig.Core.Config
{
    /// <summary>
    /// Builds native Windows `aether.exe` (CluvexStudio/Aether Rust + quiche) CLI arguments.
    /// </summary>
    public static class AetherArgsBuilder
    {
        public static List<string> BuildArgs(AetherProfile profile, int bindPort, int? upstreamSocksPort = null)
        {
            var (protocol, transport, scan, _) = ResolvePreset(profile);

            var args = new List<string>
            {
                "--bind", $"127.0.0.1:{bindPort}",
                "--stats",
                "--stats-secs", "10"
            };

            switch (protocol)
            {
                case "wg": args.Add("--wg"); break;
                case "gool": args.Add("--gool"); break;
                case "mim": args.Add("--mim"); break;
                case "gool-classic": args.Add("--gool-classic"); break;
                default: args.Add("--masque"); break;
            }

            if (upstreamSocksPort.HasValue)
            {
                args.Add("--upstream");
                args.Add($"socks5://127.0.0.1:{upstreamSocksPort.Value}");
                if (protocol == "masque" || protocol == "gool" || protocol == "mim")
                    args.Add("--h2");
            }
            else if (transport == "h2")
            {
                args.Add("--h2");
            }
            else if (transport == "h3")
            {
                args.Add("--h3");
            }

            switch (scan)
            {
                case "turbo": args.Add("--turbo"); break;
                case "thorough": args.Add("--thorough"); break;
                case "verified": args.Add("--verified"); break;
                case "ironclad": args.Add("--ironclad"); break;
                default: args.Add("--balanced"); break;
            }

            switch ((profile.IpMode ?? "v4").ToLowerInvariant())
            {
                case "v6": args.Add("-6"); break;
                case "both": args.Add("--dual"); break;
                default: args.Add("-4"); break;
            }

            args.Add(profile.QuickReconnect ? "--quick-reconnect" : "--no-quick-reconnect");

            var region = (profile.ExitLocation ?? "AUTO").Trim().ToUpperInvariant();
            var canChangeGeo = upstreamSocksPort.HasValue || protocol == "gool" || protocol == "mim" || protocol == "gool-classic";
            if (!string.IsNullOrEmpty(region) && region != "AUTO")
            {
                args.Add("--exit-loc");
                args.Add(region);
            }
            else if (profile.AiSafeExit && canChangeGeo)
            {
                args.Add("--exit-loc");
                args.Add("!IR");
            }

            if (!string.IsNullOrWhiteSpace(profile.ManualPeer))
            {
                args.Add("--peer");
                args.Add(profile.ManualPeer.Trim());
            }

            if (!string.IsNullOrWhiteSpace(profile.ExtraArgs))
            {
                foreach (var token in profile.ExtraArgs.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                    args.Add(token);
            }

            return args;
        }

        public static (string Protocol, string Transport, string Scan, bool UpstreamWorker) ResolvePreset(AetherProfile p)
        {
            switch ((p.Preset ?? "smart").ToLowerInvariant())
            {
                case "smart": return ("masque", "auto", "balanced", false);
                case "h3_turbo": return ("masque", "h3", "balanced", false);
                case "stealth": return ("masque", "h2", "verified", false);
                case "double_hop": return ("gool", "h2", "balanced", false);
                case "worker_hybrid": return ("masque", "h2", "turbo", true);
                default:
                    return (
                        string.IsNullOrWhiteSpace(p.Protocol) ? "masque" : p.Protocol,
                        string.IsNullOrWhiteSpace(p.Transport) ? "auto" : p.Transport,
                        string.IsNullOrWhiteSpace(p.ScanMode) ? "balanced" : p.ScanMode,
                        p.UpstreamWorker
                    );
            }
        }
    }
}
