using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using MiliConfig.Core.Config;
using MiliConfig.Core.Models;
using MiliConfig.Core.Network;

namespace MiliConfig.Core.Services
{
    public static class SubscriptionFetcher
    {
        private static readonly HttpClient SharedHttp = CreateClient();

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(18) };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "MiliConfig-Desktop/1.0 (v2rayN; ClashMeta)");
            return client;
        }

        public static async Task<List<ProxyNode>> FetchAsync(string url, string subscriptionId)
        {
            var body = await SharedHttp.GetStringAsync(url.Trim()).ConfigureAwait(false);
            return ProxyUriParser.ParseBundle(body, subscriptionId);
        }

        public static async Task PingAllAsync(IEnumerable<ProxyNode> nodes, int maxConcurrency = 12)
        {
            using var gate = new SemaphoreSlim(Math.Max(1, maxConcurrency));
            var tasks = new List<Task>();
            foreach (var node in nodes)
            {
                var current = node;
                tasks.Add(Task.Run(async () =>
                {
                    await gate.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        current.LastPingMs = await TunnelProbe.TcpPingAsync(current.Server, current.Port, 2500).ConfigureAwait(false);
                    }
                    finally
                    {
                        gate.Release();
                    }
                }));
            }
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
    }
}
