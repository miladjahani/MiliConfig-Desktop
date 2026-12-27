using System;
using System.Collections.Generic;
using System.Text;
using MiliConfig.Core.Models;
using Newtonsoft.Json.Linq;

namespace MiliConfig.Core.Config
{
    public static class ProxyUriParser
    {
        private static readonly HashSet<string> SupportedSchemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "vless", "vmess", "trojan", "ss", "socks", "socks5", "http", "hysteria2", "hy2", "tuic", "wireguard", "wg"
        };

        public static List<ProxyNode> ParseBundle(string raw, string subscriptionId = "")
        {
            var result = new List<ProxyNode>();
            if (string.IsNullOrWhiteSpace(raw)) return result;

            var text = raw.Trim();
            if (!text.Contains("://"))
            {
                var decoded = TryDecodeBase64(text);
                if (!string.IsNullOrWhiteSpace(decoded) && decoded!.Contains("://"))
                    text = decoded;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                var node = TryParse(line, subscriptionId);
                if (node != null && seen.Add(line))
                {
                    result.Add(node);
                }
            }
            return result;
        }

        public static ProxyNode? TryParse(string input, string subscriptionId = "")
        {
            try
            {
                return Parse(input, subscriptionId);
            }
            catch
            {
                return null;
            }
        }

        public static ProxyNode Parse(string input, string subscriptionId = "")
        {
            var text = input.Trim();
            var schemeIdx = text.IndexOf("://", StringComparison.Ordinal);
            if (schemeIdx <= 0) throw new FormatException("Not a proxy URI");

            var scheme = text.Substring(0, schemeIdx).ToLowerInvariant();
            if (!SupportedSchemes.Contains(scheme))
                throw new FormatException("Unsupported protocol: " + scheme);

            var body = text.Substring(schemeIdx + 3);
            var remark = string.Empty;
            var hashIdx = body.IndexOf('#');
            if (hashIdx >= 0)
            {
                remark = SafeUnescape(body.Substring(hashIdx + 1));
                body = body.Substring(0, hashIdx);
            }

            if (scheme == "vmess")
                return ParseVmess(body, remark, text, subscriptionId);

            if (scheme == "wireguard" || scheme == "wg")
                body = body.Replace("+", "%2B");

            if (scheme == "ss" && !body.Contains("@"))
            {
                var q = body.IndexOf('?');
                var encoded = q >= 0 ? body.Substring(0, q) : body;
                var decoded = DecodeBase64Loose(encoded);
                body = decoded + (q >= 0 ? body.Substring(q) : string.Empty);
            }

            var uri = new Uri(scheme + "://" + body);
            if (string.IsNullOrWhiteSpace(uri.Host) || uri.Port <= 0)
                throw new FormatException("Missing host or port");

            var queryParams = ParseQuery(uri.Query);
            var userInfo = SafeUnescape(uri.UserInfo);
            var protocol = NormalizeProtocol(scheme);

            switch (protocol)
            {
                case "vless":
                    queryParams["uuid"] = userInfo;
                    break;
                case "trojan":
                    queryParams["password"] = userInfo;
                    break;
                case "hysteria2":
                    queryParams["auth"] = userInfo;
                    break;
                case "tuic":
                {
                    var sep = userInfo.IndexOf(':');
                    if (sep >= 0)
                    {
                        queryParams["uuid"] = userInfo.Substring(0, sep);
                        queryParams["password"] = userInfo.Substring(sep + 1);
                    }
                    break;
                }
                case "wireguard":
                    queryParams["privateKey"] = userInfo;
                    break;
                case "shadowsocks":
                {
                    var creds = userInfo.Contains(":") ? userInfo : DecodeBase64Loose(userInfo);
                    var sep = creds.IndexOf(':');
                    if (sep < 0) throw new FormatException("Invalid shadowsocks credentials");
                    queryParams["method"] = creds.Substring(0, sep);
                    queryParams["password"] = creds.Substring(sep + 1);
                    break;
                }
                case "socks":
                case "http":
                {
                    if (!string.IsNullOrEmpty(userInfo))
                    {
                        var sep = userInfo.IndexOf(':');
                        queryParams["user"] = sep < 0 ? userInfo : userInfo.Substring(0, sep);
                        if (sep >= 0) queryParams["pass"] = userInfo.Substring(sep + 1);
                    }
                    break;
                }
            }

            var host = uri.Host.Trim('[', ']');
            var displayName = !string.IsNullOrWhiteSpace(remark) ? remark : $"{protocol.ToUpperInvariant()} · {host}:{uri.Port}";

            return new ProxyNode
            {
                Name = displayName,
                Protocol = protocol,
                Server = host,
                Port = uri.Port,
                RawUri = text,
                SubscriptionId = subscriptionId,
                Params = queryParams
            };
        }

        private static ProxyNode ParseVmess(string body, string remark, string rawUri, string subscriptionId)
        {
            var json = JObject.Parse(DecodeBase64Loose(body));
            string S(string k) => json[k]?.ToString() ?? string.Empty;

            var server = S("add").Trim();
            var port = int.TryParse(S("port"), out var p) ? p : 443;
            if (string.IsNullOrEmpty(server) || port <= 0)
                throw new FormatException("Invalid VMess host/port");

            var name = !string.IsNullOrWhiteSpace(remark) ? remark : S("ps");
            if (string.IsNullOrWhiteSpace(name)) name = $"VMESS · {server}:{port}";

            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["uuid"] = S("id"),
                ["aid"] = S("aid"),
                ["type"] = S("net"),
                ["headerType"] = S("type"),
                ["path"] = S("path"),
                ["host"] = S("host"),
                ["security"] = S("tls"),
                ["sni"] = S("sni"),
                ["fp"] = S("fp"),
                ["alpn"] = S("alpn"),
                ["serviceName"] = S("path"),
            };

            return new ProxyNode
            {
                Name = name,
                Protocol = "vmess",
                Server = server,
                Port = port,
                RawUri = rawUri,
                SubscriptionId = subscriptionId,
                Params = dict
            };
        }

        private static string NormalizeProtocol(string scheme)
        {
            switch (scheme)
            {
                case "ss": return "shadowsocks";
                case "socks5": return "socks";
                case "hy2": return "hysteria2";
                case "wg": return "wireguard";
                default: return scheme;
            }
        }

        private static Dictionary<string, string> ParseQuery(string query)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(query)) return dict;
            var trimmed = query.StartsWith("?", StringComparison.Ordinal) ? query.Substring(1) : query;
            foreach (var part in trimmed.Split('&'))
            {
                if (string.IsNullOrEmpty(part)) continue;
                var eq = part.IndexOf('=');
                if (eq < 0)
                {
                    dict[SafeUnescape(part)] = string.Empty;
                }
                else
                {
                    var key = SafeUnescape(part.Substring(0, eq));
                    var val = SafeUnescape(part.Substring(eq + 1));
                    if (!string.IsNullOrEmpty(key))
                        dict[key] = val;
                }
            }
            return dict;
        }

        private static string SafeUnescape(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            try
            {
                return Uri.UnescapeDataString(value.Replace("+", "%20"));
            }
            catch
            {
                return value;
            }
        }

        public static string? TryDecodeBase64(string input)
        {
            try
            {
                return DecodeBase64Loose(input);
            }
            catch
            {
                return null;
            }
        }

        public static string DecodeBase64Loose(string input)
        {
            var sb = new StringBuilder(input.Length);
            foreach (var ch in input)
            {
                if (char.IsWhiteSpace(ch)) continue;
                if (ch == '-') sb.Append('+');
                else if (ch == '_') sb.Append('/');
                else sb.Append(ch);
            }
            var mod = sb.Length % 4;
            if (mod == 1) throw new FormatException("Invalid base64 length");
            if (mod > 0) sb.Append('=', 4 - mod);
            var bytes = Convert.FromBase64String(sb.ToString());
            return Encoding.UTF8.GetString(bytes);
        }
    }
}
