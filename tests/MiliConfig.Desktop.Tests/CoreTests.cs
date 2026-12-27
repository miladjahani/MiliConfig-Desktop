using System;
using System.Text;
using MiliConfig.Core.Config;
using MiliConfig.Core.Models;
using MiliConfig.Core.Network;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MiliConfig.Desktop.Tests
{
    public sealed class CoreTests
    {
        [Fact]
        public void ProxyUriParser_ParsesVlessWorkerUri_AndBase64Bundle()
        {
            var uri = "vless://11111111-2222-3333-4444-555555555555@104.18.1.1:443?encryption=none&security=tls&sni=my.workers.dev&type=ws&host=my.workers.dev&path=%2Fws%3Fed%3D2560#MiliNode";
            var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(uri));
            var nodes = ProxyUriParser.ParseBundle(b64);

            Assert.Single(nodes);
            Assert.Equal("vless", nodes[0].Protocol);
            Assert.Equal("104.18.1.1", nodes[0].Server);
            Assert.Equal(443, nodes[0].Port);
            Assert.Equal("MiliNode", nodes[0].Name);
            Assert.Equal("my.workers.dev", nodes[0].Params["sni"]);
        }

        [Fact]
        public void XrayConfigGenerator_NeverForcesMux_AndSetsWsAlpnHttp11()
        {
            var uri = "vless://11111111-2222-3333-4444-555555555555@sub.example.workers.dev:443?security=tls&type=ws&host=sub.example.workers.dev&path=/ws#CF";
            var node = ProxyUriParser.Parse(uri);
            var settings = new AppSettings();

            var jsonModern = XrayConfigGenerator.Build(settings, 10858, enableTun: false, isLegacyWindows7: false, node: node);
            var docModern = JObject.Parse(jsonModern);
            var proxyModern = (JObject)docModern["outbounds"]![0]!;

            Assert.Null(proxyModern["mux"]);
            Assert.Equal("sub.example.workers.dev", proxyModern["settings"]!["address"]!.ToString());
            Assert.Equal("http/1.1", proxyModern["streamSettings"]!["tlsSettings"]!["alpn"]![0]!.ToString());
            Assert.Contains("full:sub.example.workers.dev", jsonModern);

            var jsonWin7 = XrayConfigGenerator.Build(settings, 10858, enableTun: false, isLegacyWindows7: true, node: node);
            var docWin7 = JObject.Parse(jsonWin7);
            var proxyWin7 = (JObject)docWin7["outbounds"]![0]!;
            Assert.NotNull(proxyWin7["settings"]!["vnext"]);
            Assert.Null(proxyWin7["mux"]);
        }

        [Fact]
        public void ClashYamlGenerator_NeverForcesEchByDefault_ForMihomoAndConcord()
        {
            var uri = "vless://11111111-2222-3333-4444-555555555555@demo.workers.dev:443?security=tls&type=ws&host=demo.workers.dev&path=/ws#Demo";
            var node = ProxyUriParser.Parse(uri);
            var settings = new AppSettings();

            var mihomoYaml = ClashYamlGenerator.Build(settings, 10858, 10868, enableTun: true, isConcord: false, selectedNode: node);
            Assert.Contains("device: MiliMihomo", mihomoYaml);
            Assert.DoesNotContain("ech-opts:", mihomoYaml);
            Assert.Contains("- http/1.1", mihomoYaml);

            var concordYaml = ClashYamlGenerator.Build(settings, 10858, 10868, enableTun: true, isConcord: true, selectedNode: node);
            Assert.Contains("device: MiliConcord", concordYaml);
            Assert.DoesNotContain("ech: true", concordYaml);
        }

        [Fact]
        public void AetherArgsBuilder_BuildsValidArgsForPresetsAndUpstream()
        {
            var profile = new AetherProfile { Preset = "worker_hybrid", ExitLocation = "AUTO", AiSafeExit = true };
            var args = AetherArgsBuilder.BuildArgs(profile, 10940, upstreamSocksPort: 10920);

            Assert.Contains("--bind", args);
            Assert.Contains("127.0.0.1:10940", args);
            Assert.Contains("--masque", args);
            Assert.Contains("--upstream", args);
            Assert.Contains("socks5://127.0.0.1:10920", args);
            Assert.Contains("--h2", args);
            Assert.Contains("!IR", args);
        }

        [Fact]
        public void PortAllocator_ReturnsUsableLoopbackPort()
        {
            var port = PortAllocator.AllocateFreePort(10858);
            Assert.InRange(port, 1025, 65535);
            Assert.True(PortAllocator.IsPortFree(port));
        }
    }
}
