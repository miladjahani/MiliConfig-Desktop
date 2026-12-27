using System;
using System.Net;
using System.Net.Sockets;

namespace MiliConfig.Core.Network
{
    /// <summary>
    /// Dynamically allocates guaranteed-free loopback TCP ports so MiliConfig Desktop
    /// never collides with v2rayN (10808), Clash (7890), Hiddify, or orphan processes.
    /// </summary>
    public static class PortAllocator
    {
        public static int AllocateFreePort(int preferredStart = 10858)
        {
            for (var port = preferredStart; port < preferredStart + 64; port++)
            {
                if (IsPortFree(port)) return port;
            }
            var listener = new TcpListener(IPAddress.Loopback, 0);
            try
            {
                listener.Start();
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            finally
            {
                listener.Stop();
            }
        }

        public static bool IsPortFree(int port)
        {
            TcpListener? listener = null;
            try
            {
                listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                return true;
            }
            catch (SocketException)
            {
                return false;
            }
            finally
            {
                try { listener?.Stop(); } catch { }
            }
        }
    }
}
