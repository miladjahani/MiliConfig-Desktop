using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using MiliConfig.Core.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MiliConfig.Core.Config
{
    public static class XrayConfigGenerator
    {
        public const string WindowsTunAdapter = "MiliConfig";

        /// <summary>
        /// Builds an Xray JSON config for either a selected ProxyNode or the Cloudflare Worker profile.
        /// Automatically adapts schema for Windows 7 legacy Xray (v1.8.4) vs Windows 10/11 Xray v26.
        /// Never forces MUX on VLESS/VMess WS (prevents Mili Panel / CF Worker 0 B/s bug).
        /// </summary>
        public static string Build(
            AppSettings settings,
            int mixedPort,
            bool enableTun,
            bool isLegacyWindows7 = false,
            ProxyNode? node = null,
            int? aetherSocksPort = null)
        {
            var outbounds = new JArray();
            var bypassDomains = new List<string>();

            if (aetherSocksPort.HasValue)
            {
                outbounds.Add(BuildSocksBridgeOutbound("proxy", aetherSocksPort.Value, isLegacyWindows7));
            }
            else if (node != null)
            {
                outbounds.Add(BuildNodeOutbound(node, "proxy", isLegacyWindows7));
                if (IsDomain(node.Server))
                    bypassDomains.Add("full:" + node.Server.Trim());
            }
            else if (settings.Worker.IsConfigured)
            {
                outbounds.Add(BuildWorkerOutbound(settings.Worker, "proxy", isLegacyWindows7));
                var host = settings.Worker.EffectiveHost;
                if (IsDomain(host))
                    bypassDomains.Add("full:" + host);
            }
            else
            {
                throw new InvalidOperationException("No node selected and no Cloudflare Worker configured.");
            }

            outbounds.Add(new JObject
            {
                ["tag"] = "direct",
                ["protocol"] = "freedom"
            });
            outbounds.Add(new JObject
            {
                ["tag"] = "block",
                ["protocol"] = "blackhole",
                ["settings"] = new JObject { ["response"] = new JObject { ["type"] = "http" } }
            });
            outbounds.Add(new JObject
            {
                ["tag"] = "dns-out",
                ["protocol"] = "dns"
            });

            var inbounds = new JArray();
            var sniffing = new JObject
            {
                ["enabled"] = true,
                ["destOverride"] = new JArray("http", "tls"),
                ["routeOnly"] = true
            };

            if (enableTun)
            {
                var tunSettings = new JObject
                {
                    ["name"] = WindowsTunAdapter,
                    ["desc"] = "MiliConfig",
                    ["mtu"] = 1500,
                    ["gateway"] = new JArray("172.19.0.1/30"),
                    ["dns"] = new JArray("172.19.0.2"),
                    ["autoSystemRoutingTable"] = new JArray("0.0.0.0/0", "::/0"),
                    ["autoOutboundsInterface"] = "auto"
                };
                if (!isLegacyWindows7)
                {
                    tunSettings["autoSystemWfpBlockLeak"] = new JArray("dns", "misconfigtun");
                }
                inbounds.Add(new JObject
                {
                    ["tag"] = "tun",
                    ["protocol"] = "tun",
                    ["settings"] = tunSettings,
                    ["sniffing"] = sniffing.DeepClone()
                });
            }

            inbounds.Add(new JObject
            {
                ["tag"] = "mixed-in",
                ["listen"] = settings.AllowLan ? "0.0.0.0" : "127.0.0.1",
                ["port"] = mixedPort,
                ["protocol"] = "mixed",
                ["settings"] = new JObject { ["auth"] = "noauth", ["udp"] = true },
                ["sniffing"] = sniffing
            });

            var dnsServers = new JArray
            {
                new JObject
                {
                    ["address"] = string.IsNullOrWhiteSpace(settings.RemoteDns) ? "https://1.1.1.1/dns-query" : settings.RemoteDns,
                    ["tag"] = "remote-dns"
                }
            };

            if (bypassDomains.Count > 0 || settings.BypassIran)
            {
                var localDomains = new JArray();
                if (settings.BypassIran) localDomains.Add("geosite:ir");
                foreach (var d in bypassDomains.Distinct(StringComparer.OrdinalIgnoreCase))
                    localDomains.Add(d);

                dnsServers.Add(new JObject
                {
                    ["address"] = string.IsNullOrWhiteSpace(settings.LocalDns) ? "8.8.8.8" : settings.LocalDns,
                    ["domains"] = localDomains
                });
            }

            var rules = new JArray
            {
                new JObject
                {
                    ["type"] = "field",
                    ["inboundTag"] = new JArray("tun", "mixed-in"),
                    ["port"] = 53,
                    ["outboundTag"] = "dns-out"
                },
                new JObject
                {
                    ["type"] = "field",
                    ["inboundTag"] = new JArray("remote-dns"),
                    ["outboundTag"] = "proxy"
                },
                new JObject
                {
                    ["type"] = "field",
                    ["inboundTag"] = new JArray("dns"),
                    ["outboundTag"] = "direct"
                },
                new JObject
                {
                    ["type"] = "field",
                    ["ip"] = new JArray("geoip:private"),
                    ["outboundTag"] = "direct"
                }
            };

            if (settings.BlockAds)
            {
                rules.Add(new JObject
                {
                    ["type"] = "field",
                    ["domain"] = new JArray("geosite:category-ads-all"),
                    ["outboundTag"] = "block"
                });
            }

            if (settings.BypassIran)
            {
                rules.Add(new JObject
                {
                    ["type"] = "field",
                    ["domain"] = new JArray("geosite:ir"),
                    ["outboundTag"] = "direct"
                });
                rules.Add(new JObject
                {
                    ["type"] = "field",
                    ["ip"] = new JArray("geoip:ir"),
                    ["outboundTag"] = "direct"
                });
            }

            rules.Add(new JObject
            {
                ["type"] = "field",
                ["network"] = "tcp,udp",
                ["outboundTag"] = "proxy"
            });

            var root = new JObject
            {
                ["log"] = new JObject { ["loglevel"] = "warning" },
                ["dns"] = new JObject
                {
                    ["servers"] = dnsServers,
                    ["tag"] = "dns"
                },
                ["inbounds"] = inbounds,
                ["outbounds"] = outbounds,
                ["routing"] = new JObject
                {
                    ["domainStrategy"] = "IPIfNonMatch",
                    ["rules"] = rules
                }
            };

            return root.ToString(Formatting.Indented);
        }

        private static JObject BuildSocksBridgeOutbound(string tag, int socksPort, bool isLegacyWindows7)
        {
            JObject settings = isLegacyWindows7
                ? new JObject
                {
                    ["servers"] = new JArray
                    {
                        new JObject { ["address"] = "127.0.0.1", ["port"] = socksPort }
                    }
                }
                : new JObject
                {
                    ["address"] = "127.0.0.1",
                    ["port"] = socksPort
                };

            return new JObject
            {
                ["tag"] = tag,
                ["protocol"] = "socks",
                ["settings"] = settings
            };
        }

        public static JObject BuildNodeOutbound(ProxyNode node, string tag, bool isLegacyWindows7)
        {
            string? P(string key) => node.Params.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

            var rawType = (P("type") ?? "tcp").ToLowerInvariant();
            var network = rawType == "splithttp" ? "xhttp" : rawType;
            var security = (P("security") ?? string.Empty).ToLowerInvariant();
            var host = P("host");
            var sni = P("sni") ?? host ?? node.Server;
            var path = P("path") ?? "/";
            var fp = P("fp");
            var alpnRaw = P("alpn");
            var allowInsecure = P("allowInsecure") == "1" ||
                                string.Equals(P("allowInsecure"), "true", StringComparison.OrdinalIgnoreCase) ||
                                P("insecure") == "1";

            var stream = new JObject { ["network"] = network };
            switch (network)
            {
                case "ws":
                    var ws = new JObject { ["path"] = path };
                    if (!string.IsNullOrEmpty(host)) ws["host"] = host;
                    stream["wsSettings"] = ws;
                    break;
                case "httpupgrade":
                    var hu = new JObject { ["path"] = path };
                    if (!string.IsNullOrEmpty(host)) hu["host"] = host;
                    stream["httpupgradeSettings"] = hu;
                    break;
                case "xhttp":
                    var xh = new JObject { ["path"] = path, ["mode"] = P("mode") ?? "auto" };
                    if (!string.IsNullOrEmpty(host)) xh["host"] = host;
                    stream["xhttpSettings"] = xh;
                    break;
                case "grpc":
                    stream["grpcSettings"] = new JObject
                    {
                        ["serviceName"] = P("serviceName") ?? string.Empty,
                        ["multiMode"] = string.Equals(P("mode"), "multi", StringComparison.OrdinalIgnoreCase)
                    };
                    break;
            }

            if (security == "tls")
            {
                stream["security"] = "tls";
                var tls = new JObject { ["serverName"] = sni };
                if (!string.IsNullOrEmpty(fp)) tls["fingerprint"] = fp;
                if (!string.IsNullOrEmpty(alpnRaw))
                {
                    var items = alpnRaw!.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0);
                    tls["alpn"] = new JArray(items);
                }
                else if (network == "ws")
                {
                    tls["alpn"] = new JArray("http/1.1");
                }
                if (allowInsecure) tls["allowInsecure"] = true;
                stream["tlsSettings"] = tls;
            }
            else if (security == "reality")
            {
                stream["security"] = "reality";
                var reality = new JObject
                {
                    ["serverName"] = sni,
                    ["fingerprint"] = fp ?? "chrome",
                    ["publicKey"] = P("pbk") ?? string.Empty,
                    ["shortId"] = P("sid") ?? string.Empty,
                    ["spiderX"] = P("spx") ?? "/",
                    ["show"] = false
                };
                stream["realitySettings"] = reality;
            }

            JObject settings;
            switch (node.Protocol)
            {
                case "vless":
                    if (isLegacyWindows7)
                    {
                        var user = new JObject
                        {
                            ["id"] = P("uuid") ?? string.Empty,
                            ["encryption"] = P("encryption") ?? "none"
                        };
                        if (P("flow") != null) user["flow"] = P("flow");
                        settings = new JObject
                        {
                            ["vnext"] = new JArray
                            {
                                new JObject
                                {
                                    ["address"] = node.Server,
                                    ["port"] = node.Port,
                                    ["users"] = new JArray(user)
                                }
                            }
                        };
                    }
                    else
                    {
                        settings = new JObject
                        {
                            ["address"] = node.Server,
                            ["port"] = node.Port,
                            ["id"] = P("uuid") ?? string.Empty,
                            ["encryption"] = P("encryption") ?? "none"
                        };
                        if (P("flow") != null) settings["flow"] = P("flow");
                    }
                    break;

                case "vmess":
                    if (isLegacyWindows7)
                    {
                        settings = new JObject
                        {
                            ["vnext"] = new JArray
                            {
                                new JObject
                                {
                                    ["address"] = node.Server,
                                    ["port"] = node.Port,
                                    ["users"] = new JArray
                                    {
                                        new JObject
                                        {
                                            ["id"] = P("uuid") ?? string.Empty,
                                            ["security"] = "auto"
                                        }
                                    }
                                }
                            }
                        };
                    }
                    else
                    {
                        settings = new JObject
                        {
                            ["address"] = node.Server,
                            ["port"] = node.Port,
                            ["id"] = P("uuid") ?? string.Empty,
                            ["security"] = "auto"
                        };
                    }
                    break;

                case "trojan":
                    settings = isLegacyWindows7
                        ? new JObject
                        {
                            ["servers"] = new JArray
                            {
                                new JObject
                                {
                                    ["address"] = node.Server,
                                    ["port"] = node.Port,
                                    ["password"] = P("password") ?? string.Empty
                                }
                            }
                        }
                        : new JObject
                        {
                            ["address"] = node.Server,
                            ["port"] = node.Port,
                            ["password"] = P("password") ?? string.Empty
                        };
                    break;

                case "shadowsocks":
                    settings = isLegacyWindows7
                        ? new JObject
                        {
                            ["servers"] = new JArray
                            {
                                new JObject
                                {
                                    ["address"] = node.Server,
                                    ["port"] = node.Port,
                                    ["method"] = P("method") ?? "aes-256-gcm",
                                    ["password"] = P("password") ?? string.Empty
                                }
                            }
                        }
                        : new JObject
                        {
                            ["address"] = node.Server,
                            ["port"] = node.Port,
                            ["method"] = P("method") ?? "aes-256-gcm",
                            ["password"] = P("password") ?? string.Empty
                        };
                    break;

                default:
                    settings = new JObject
                    {
                        ["address"] = node.Server,
                        ["port"] = node.Port
                    };
                    if (P("user") != null) settings["user"] = P("user");
                    if (P("pass") != null) settings["pass"] = P("pass");
                    break;
            }

            var outbound = new JObject
            {
                ["tag"] = tag,
                ["protocol"] = node.Protocol,
                ["settings"] = settings,
                ["streamSettings"] = stream
            };

            // Opt-in MUX only: never force MUX on VLESS/VMess WS (fatal on Cloudflare Workers & Mili Panel).
            var explicitMux = P("mux") == "1" || string.Equals(P("mux"), "true", StringComparison.OrdinalIgnoreCase);
            if (explicitMux && (node.Protocol == "vless" || node.Protocol == "vmess") && security != "reality" && P("flow") == null)
            {
                outbound["mux"] = new JObject { ["enabled"] = true, ["concurrency"] = 8 };
            }

            return outbound;
        }

        public static JObject BuildWorkerOutbound(WorkerProfile worker, string tag, bool isLegacyWindows7)
        {
            var host = worker.EffectiveHost;
            var address = worker.CleanIps.FirstOrDefault(ip => !string.IsNullOrWhiteSpace(ip))?.Trim() ?? host;
            var pip = worker.ProxyIps.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p))?.Trim();
            var pipQuery = string.IsNullOrEmpty(pip) ? string.Empty : "&proxyip=" + Uri.EscapeDataString(pip);
            var pipOnly = string.IsNullOrEmpty(pip) ? string.Empty : "?proxyip=" + Uri.EscapeDataString(pip);

            var tls = new JObject
            {
                ["serverName"] = host.ToLowerInvariant(),
                ["fingerprint"] = string.IsNullOrWhiteSpace(worker.TlsFingerprint) ? "chrome" : worker.TlsFingerprint,
                ["alpn"] = worker.Protocol == WorkerProtocol.VlessXhttp
                    ? new JArray("h2", "http/1.1")
                    : new JArray("http/1.1")
            };
            if (worker.EnableEch && !worker.EnableFragment && !isLegacyWindows7)
            {
                tls["echConfigList"] = "cloudflare-ech.com+udp://" + (string.IsNullOrWhiteSpace(worker.EchDns) ? "1.1.1.1" : worker.EchDns.Trim());
            }

            var stream = new JObject
            {
                ["security"] = "tls",
                ["tlsSettings"] = tls
            };

            if (worker.Protocol == WorkerProtocol.VlessXhttp && !isLegacyWindows7)
            {
                stream["network"] = "xhttp";
                stream["xhttpSettings"] = new JObject
                {
                    ["host"] = host,
                    ["path"] = "/" + worker.Uuid.Trim() + "/xhttp/" + pipOnly,
                    ["mode"] = "stream-one"
                };
            }
            else
            {
                stream["network"] = "ws";
                var path = worker.Protocol == WorkerProtocol.ShadowsocksWs
                    ? "/" + worker.Uuid.Trim() + "/ss?ed=2560" + pipQuery
                    : "/ws?ed=2560" + pipQuery;
                stream["wsSettings"] = new JObject
                {
                    ["host"] = host,
                    ["path"] = path
                };
            }

            string proto;
            JObject settings;
            if (worker.Protocol == WorkerProtocol.TrojanWs)
            {
                proto = "trojan";
                settings = isLegacyWindows7
                    ? new JObject { ["servers"] = new JArray { new JObject { ["address"] = address, ["port"] = 443, ["password"] = worker.Uuid.Trim() } } }
                    : new JObject { ["address"] = address, ["port"] = 443, ["password"] = worker.Uuid.Trim() };
            }
            else if (worker.Protocol == WorkerProtocol.ShadowsocksWs)
            {
                proto = "shadowsocks";
                settings = isLegacyWindows7
                    ? new JObject { ["servers"] = new JArray { new JObject { ["address"] = address, ["port"] = 443, ["method"] = "aes-256-gcm", ["password"] = worker.Uuid.Trim() } } }
                    : new JObject { ["address"] = address, ["port"] = 443, ["method"] = "aes-256-gcm", ["password"] = worker.Uuid.Trim() };
            }
            else
            {
                proto = "vless";
                settings = isLegacyWindows7
                    ? new JObject
                    {
                        ["vnext"] = new JArray
                        {
                            new JObject
                            {
                                ["address"] = address,
                                ["port"] = 443,
                                ["users"] = new JArray { new JObject { ["id"] = worker.Uuid.Trim(), ["encryption"] = "none" } }
                            }
                        }
                    }
                    : new JObject
                    {
                        ["address"] = address,
                        ["port"] = 443,
                        ["id"] = worker.Uuid.Trim(),
                        ["encryption"] = "none"
                    };
            }

            return new JObject
            {
                ["tag"] = tag,
                ["protocol"] = proto,
                ["settings"] = settings,
                ["streamSettings"] = stream
            };
        }

        public static bool IsDomain(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;
            var s = value.Trim().Trim('[', ']');
            return !IPAddress.TryParse(s, out _) && s.Contains(".");
        }
    }
}
