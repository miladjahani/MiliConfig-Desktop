using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using MiliConfig.Core.Models;

namespace MiliConfig.Core.Config
{
    /// <summary>
    /// Unified YAML builder for both Mihomo (MiliMihomo) and Concord (MiliConcord).
    /// Eliminates duplicate parser bugs: never forces ech-opts / ech: true on .workers.dev / .pages.dev
    /// unless explicitly enabled by the user or URI ech=1.
    /// </summary>
    public static class ClashYamlGenerator
    {
        public const string MihomoAdapter = "MiliMihomo";
        public const string ConcordAdapter = "MiliConcord";

        public static string Build(
            AppSettings settings,
            int mixedPort,
            int controllerPort,
            bool enableTun,
            bool isConcord,
            ProxyNode? selectedNode = null)
        {
            var proxies = new List<(string Name, string YamlBlock)>();

            if (selectedNode != null)
            {
                var block = RenderNodeProxy(selectedNode, isConcord, settings.Worker.EnableEch);
                if (block != null)
                    proxies.Add((SanitizeName(selectedNode.Name), block));
            }

            foreach (var n in settings.Nodes.Take(40))
            {
                if (selectedNode != null && n.Id == selectedNode.Id) continue;
                var name = SanitizeName(n.Name);
                if (proxies.Any(p => p.Name == name)) name = $"{name} #{proxies.Count + 1}";
                var block = RenderNodeProxy(n, isConcord, settings.Worker.EnableEch, nameOverride: name);
                if (block != null)
                    proxies.Add((name, block));
            }

            if (settings.Worker.IsConfigured)
            {
                var workerName = isConcord ? "CONCORD-WORKER-1" : "MILI-WORKER-1";
                proxies.Insert(0, (workerName, RenderWorkerProxy(settings.Worker, workerName, isConcord)));
            }

            if (proxies.Count == 0)
                throw new InvalidOperationException("No proxy nodes or Cloudflare Worker configured.");

            var sb = new StringBuffer();
            sb.AppendLine($"mixed-port: {mixedPort}");
            sb.AppendLine($"allow-lan: {(settings.AllowLan ? "true" : "false")}");
            sb.AppendLine("mode: rule");
            sb.AppendLine("log-level: warning");
            sb.AppendLine($"external-controller: 127.0.0.1:{controllerPort}");
            sb.AppendLine("ipv6: false");
            sb.AppendLine();

            sb.AppendLine("dns:");
            sb.AppendLine("  enable: true");
            sb.AppendLine("  enhanced-mode: fake-ip");
            sb.AppendLine("  fake-ip-range: 198.18.0.1/16");
            sb.AppendLine("  nameserver:");
            sb.AppendLine("    - https://1.1.1.1/dns-query");
            sb.AppendLine("    - https://8.8.8.8/dns-query");
            sb.AppendLine("  default-nameserver:");
            sb.AppendLine("    - 8.8.8.8");
            sb.AppendLine("    - 1.1.1.1");
            sb.AppendLine();

            if (enableTun)
            {
                var adapter = isConcord ? ConcordAdapter : MihomoAdapter;
                sb.AppendLine("tun:");
                sb.AppendLine("  enable: true");
                sb.AppendLine("  stack: system");
                sb.AppendLine($"  device: {adapter}");
                sb.AppendLine("  mtu: 1500");
                sb.AppendLine("  auto-route: true");
                sb.AppendLine("  auto-detect-interface: true");
                sb.AppendLine("  dns-hijack:");
                sb.AppendLine("    - any:53");
                sb.AppendLine();
            }

            sb.AppendLine("proxies:");
            foreach (var p in proxies)
                sb.Append(p.YamlBlock);
            sb.AppendLine();

            sb.AppendLine("proxy-groups:");
            sb.AppendLine("  - name: MILI-PROXY");
            sb.AppendLine("    type: select");
            sb.AppendLine("    proxies:");
            sb.AppendLine("      - MILI-AUTO");
            foreach (var p in proxies)
                sb.AppendLine($"      - {YamlQuote(p.Name)}");
            sb.AppendLine("  - name: MILI-AUTO");
            sb.AppendLine("    type: url-test");
            sb.AppendLine("    url: https://cp.cloudflare.com/generate_204");
            sb.AppendLine("    interval: 300");
            sb.AppendLine("    tolerance: 80");
            sb.AppendLine("    proxies:");
            foreach (var p in proxies)
                sb.AppendLine($"      - {YamlQuote(p.Name)}");
            sb.AppendLine();

            sb.AppendLine("rules:");
            sb.AppendLine("  - IP-CIDR,127.0.0.0/8,DIRECT,no-resolve");
            sb.AppendLine("  - IP-CIDR,10.0.0.0/8,DIRECT,no-resolve");
            sb.AppendLine("  - IP-CIDR,172.16.0.0/12,DIRECT,no-resolve");
            sb.AppendLine("  - IP-CIDR,192.168.0.0/16,DIRECT,no-resolve");
            if (settings.BypassIran)
            {
                sb.AppendLine("  - DOMAIN-SUFFIX,ir,DIRECT");
            }
            sb.AppendLine("  - MATCH,MILI-PROXY");

            return sb.ToString();
        }

        private static string RenderWorkerProxy(WorkerProfile w, string name, bool isConcord)
        {
            var host = w.EffectiveHost;
            var addr = w.CleanIps.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim() ?? host;
            var pip = w.ProxyIps.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim();
            var pipQuery = string.IsNullOrEmpty(pip) ? string.Empty : "&proxyip=" + Uri.EscapeDataString(pip);
            var sb = new StringBuffer();

            sb.AppendLine($"  - name: {YamlQuote(name)}");
            if (w.Protocol == WorkerProtocol.TrojanWs)
            {
                sb.AppendLine("    type: trojan");
                sb.AppendLine($"    password: {YamlQuote(w.Uuid.Trim())}");
                sb.AppendLine($"    sni: {YamlQuote(host.ToLowerInvariant())}");
            }
            else
            {
                sb.AppendLine("    type: vless");
                sb.AppendLine($"    uuid: {YamlQuote(w.Uuid.Trim())}");
                sb.AppendLine("    tls: true");
                sb.AppendLine($"    servername: {YamlQuote(host.ToLowerInvariant())}");
            }
            sb.AppendLine($"    server: {YamlQuote(addr)}");
            sb.AppendLine("    port: 443");
            sb.AppendLine("    udp: true");
            sb.AppendLine("    network: ws");
            sb.AppendLine("    alpn:");
            sb.AppendLine("      - http/1.1");
            sb.AppendLine($"    client-fingerprint: {YamlQuote(string.IsNullOrWhiteSpace(w.TlsFingerprint) ? "chrome" : w.TlsFingerprint)}");
            sb.AppendLine("    skip-cert-verify: false");
            if (w.EnableEch)
            {
                if (isConcord)
                {
                    sb.AppendLine("    ech: true");
                }
                else
                {
                    sb.AppendLine("    ech-opts:");
                    sb.AppendLine("      enable: true");
                    sb.AppendLine("      query-server-name: cloudflare-ech.com");
                }
            }
            sb.AppendLine("    ws-opts:");
            sb.AppendLine($"      path: {YamlQuote("/ws?ed=2560" + pipQuery)}");
            sb.AppendLine("      headers:");
            sb.AppendLine($"        Host: {YamlQuote(host)}");
            return sb.ToString();
        }

        private static string? RenderNodeProxy(ProxyNode node, bool isConcord, bool globalEch, string? nameOverride = null)
        {
            string? P(string k) => node.Params.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

            var name = nameOverride ?? SanitizeName(node.Name);
            var type = (P("type") ?? "tcp").ToLowerInvariant();
            var security = (P("security") ?? string.Empty).ToLowerInvariant();
            var host = P("host");
            var sni = P("sni") ?? host ?? node.Server;
            var path = P("path") ?? "/";
            var allowInsecure = P("allowInsecure") == "1" || string.Equals(P("allowInsecure"), "true", StringComparison.OrdinalIgnoreCase);
            var explicitEch = P("ech") == "1" || string.Equals(P("ech"), "true", StringComparison.OrdinalIgnoreCase);
            var enableEch = explicitEch || globalEch;

            if (node.Protocol != "vless" && node.Protocol != "vmess" && node.Protocol != "trojan" && node.Protocol != "shadowsocks")
                return null;

            var sb = new StringBuffer();
            sb.AppendLine($"  - name: {YamlQuote(name)}");
            sb.AppendLine($"    type: {(node.Protocol == "shadowsocks" ? "ss" : node.Protocol)}");
            sb.AppendLine($"    server: {YamlQuote(node.Server)}");
            sb.AppendLine($"    port: {node.Port}");
            sb.AppendLine("    udp: true");

            switch (node.Protocol)
            {
                case "vless":
                    sb.AppendLine($"    uuid: {YamlQuote(P("uuid") ?? string.Empty)}");
                    if (P("flow") != null) sb.AppendLine($"    flow: {YamlQuote(P("flow")!)}");
                    sb.AppendLine($"    tls: {(security == "tls" || security == "reality" ? "true" : "false")}");
                    sb.AppendLine($"    servername: {YamlQuote(sni)}");
                    break;
                case "vmess":
                    sb.AppendLine($"    uuid: {YamlQuote(P("uuid") ?? string.Empty)}");
                    sb.AppendLine($"    alterId: {(int.TryParse(P("aid"), out var aid) ? aid : 0)}");
                    sb.AppendLine("    cipher: auto");
                    sb.AppendLine($"    tls: {(security == "tls" ? "true" : "false")}");
                    sb.AppendLine($"    servername: {YamlQuote(sni)}");
                    break;
                case "trojan":
                    sb.AppendLine($"    password: {YamlQuote(P("password") ?? string.Empty)}");
                    sb.AppendLine($"    sni: {YamlQuote(sni)}");
                    break;
                case "shadowsocks":
                    sb.AppendLine($"    cipher: {YamlQuote(P("method") ?? "aes-256-gcm")}");
                    sb.AppendLine($"    password: {YamlQuote(P("password") ?? string.Empty)}");
                    return sb.ToString();
            }

            sb.AppendLine($"    skip-cert-verify: {(allowInsecure ? "true" : "false")}");
            if (P("fp") != null)
                sb.AppendLine($"    client-fingerprint: {YamlQuote(P("fp")!)}");

            if (security == "reality")
            {
                sb.AppendLine("    reality-opts:");
                sb.AppendLine($"      public-key: {YamlQuote(P("pbk") ?? string.Empty)}");
                if (P("sid") != null)
                    sb.AppendLine($"      short-id: {YamlQuote(P("sid")!)}");
            }
            else if (enableEch && (security == "tls" || node.Protocol == "trojan"))
            {
                if (isConcord)
                {
                    sb.AppendLine("    ech: true");
                }
                else
                {
                    sb.AppendLine("    ech-opts:");
                    sb.AppendLine("      enable: true");
                    sb.AppendLine("      query-server-name: cloudflare-ech.com");
                }
            }

            if (type == "ws" || type == "httpupgrade")
            {
                sb.AppendLine("    network: ws");
                if (security == "tls" || node.Protocol == "trojan")
                {
                    sb.AppendLine("    alpn:");
                    sb.AppendLine("      - http/1.1");
                }
                sb.AppendLine("    ws-opts:");
                sb.AppendLine($"      path: {YamlQuote(path)}");
                if (!string.IsNullOrEmpty(host))
                {
                    sb.AppendLine("      headers:");
                    sb.AppendLine($"        Host: {YamlQuote(host!)}");
                }
            }
            else if (type == "grpc")
            {
                sb.AppendLine("    network: grpc");
                sb.AppendLine("    grpc-opts:");
                sb.AppendLine($"      grpc-service-name: {YamlQuote(P("serviceName") ?? string.Empty)}");
            }

            return sb.ToString();
        }

        private static string SanitizeName(string raw)
        {
            var cleaned = (raw ?? "Node").Replace("\r", " ").Replace("\n", " ").Trim();
            return string.IsNullOrEmpty(cleaned) ? "Node" : cleaned;
        }

        private static string YamlQuote(string value)
        {
            var escaped = value.Replace("\\", "\\\\").Replace("\"", "\\\"");
            return "\"" + escaped + "\"";
        }

        private sealed class StringBuffer
        {
            private readonly StringBuilder _sb = new StringBuilder();
            public void AppendLine(string line = "") { _sb.Append(line); _sb.Append('\n'); }
            public void Append(string text) => _sb.Append(text);
            public override string ToString() => _sb.ToString();
        }
    }
}
