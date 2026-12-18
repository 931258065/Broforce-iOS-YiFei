using System;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

namespace BroforceAndroid
{
    /// <summary>
    /// Networking configuration for the ported game.
    ///
    /// Two modes:
    ///   direct (default) - pure device-to-device: no matchmaking server. The host
    ///                      opens a local FuckNet room on DirectPort and the joiner
    ///                      connects straight to the host's IP; see NetDirect.
    ///   server           - legacy fallback: point the matchmaking getters at a
    ///                      standalone server (Tools/mp-server / build/multiplayer_plan.md).
    ///
    /// Values come from (in order):
    ///   1. environment variables:
    ///        BROFORCE_DIRECT=0|1, BROFORCE_DIRECT_PORT, BROFORCE_DIRECT_IP
    ///        BROFORCE_MM_ADDR, BROFORCE_MM_PORT
    ///   2. Application.persistentDataPath/net.cfg  (key=value, one per line):
    ///        mode=direct|server
    ///        directPort=1050
    ///        advertise=100.x.y.z        # this device's address that the peer can reach
    ///        server=matchmaking.broforcegame.com
    ///        port=10007
    ///   3. defaults: direct mode, DirectPort=1050, server address = the original host.
    /// </summary>
    public static class NetConfig
    {
        public const string DefaultServer = "matchmaking.broforcegame.com";
        public const int DefaultServerPort = 10007;
        public const int DefaultDirectPort = 1050;
        public const int DefaultDiscoveryPort = LanDiscovery.DefaultPort;

        const string ConfigFileName = "net.cfg";

        static bool loaded;
        static bool directMode = true;
        static int directPort = DefaultDirectPort;
        static int discoveryPort = DefaultDiscoveryPort;
        static string advertiseAddress = "";
        static string server = DefaultServer;
        static int serverPort = DefaultServerPort;

        static object cachedServerId;
        static string cachedServerKey;

        // --- matchmaking server fallback (mp-address / mp-server-id patches) -----

        public static string MatchmakingAddress
        {
            get { EnsureLoaded(); return server; }
        }

        public static int MatchmakingPort
        {
            get { EnsureLoaded(); return serverPort; }
        }

        public static object MatchmakingServerID()
        {
            EnsureLoaded();
            string key = server + ":" + serverPort;
            if (cachedServerId != null && cachedServerKey == key) return cachedServerId;
            object id = BuildServerId();
            cachedServerId = id;
            cachedServerKey = key;
            return id;
        }

        public static void ResetCache()
        {
            cachedServerId = null;
            cachedServerKey = null;
        }

        public static void SetAddress(string newServer, int newPort)
        {
            if (string.IsNullOrEmpty(newServer)) return;
            server = newServer.Trim();
            serverPort = newPort > 0 && newPort <= 65535 ? newPort : DefaultServerPort;
            loaded = true;
            ResetCache();
            Save();
        }

        // --- direct mode ----------------------------------------------------------

        /// <summary>Pure device-to-device mode (default). Set mode=server in net.cfg to disable.</summary>
        public static bool DirectMode
        {
            get { EnsureLoaded(); return directMode; }
        }

        /// <summary>Host/reach-back UDP port; both devices use this port by default.</summary>
        public static int DirectPort
        {
            get { EnsureLoaded(); return directPort; }
        }

        /// <summary>UDP port used by the LAN room discovery protocol (unicast subnet scan).</summary>
        public static int DiscoveryPort
        {
            get { EnsureLoaded(); return discoveryPort; }
        }

        /// <summary>This device's address as reachable by the peer (Tailscale 100.x or LAN). Empty = auto-detect.</summary>
        public static string DirectAdvertiseIP
        {
            get { EnsureLoaded(); return advertiseAddress; }
        }

        public static void SetDirect(bool enabled, int newDirectPort, string advertise)
        {
            directMode = enabled;
            if (newDirectPort > 0 && newDirectPort <= 65535) directPort = newDirectPort;
            if (advertise != null) advertiseAddress = advertise.Trim();
            loaded = true;
            Save();
        }

        public static void SetDirectAdvertise(string address)
        {
            if (address == null) return;
            advertiseAddress = address.Trim();
            EnsureLoaded();
            Save();
        }

        // --- config load/save -----------------------------------------------------

        static string ConfigPath
        {
            get { return Path.Combine(Application.persistentDataPath, ConfigFileName); }
        }

        static void EnsureLoaded()
        {
            if (loaded) return;
            loaded = true;

            try
            {
                string env = Environment.GetEnvironmentVariable("BROFORCE_DIRECT");
                if (!string.IsNullOrEmpty(env))
                    directMode = !(env == "0" || env.ToLowerInvariant() == "false" || env.ToLowerInvariant() == "server");

                int parsed;
                string envPort = Environment.GetEnvironmentVariable("BROFORCE_DIRECT_PORT");
                if (!string.IsNullOrEmpty(envPort) && int.TryParse(envPort, out parsed)) directPort = parsed;

                string envIp = Environment.GetEnvironmentVariable("BROFORCE_DIRECT_IP");
                if (!string.IsNullOrEmpty(envIp)) advertiseAddress = envIp.Trim();

                string envDiscovery = Environment.GetEnvironmentVariable("BROFORCE_DISCOVERY_PORT");
                if (!string.IsNullOrEmpty(envDiscovery) && int.TryParse(envDiscovery, out parsed)) discoveryPort = parsed;

                string envServer = Environment.GetEnvironmentVariable("BROFORCE_MM_ADDR");
                if (!string.IsNullOrEmpty(envServer)) server = envServer.Trim();
                string envServerPort = Environment.GetEnvironmentVariable("BROFORCE_MM_PORT");
                if (!string.IsNullOrEmpty(envServerPort) && int.TryParse(envServerPort, out parsed)) serverPort = parsed;
            }
            catch (Exception) { }

            try
            {
                if (File.Exists(ConfigPath))
                {
                    string[] lines = File.ReadAllLines(ConfigPath);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        string line = lines[i];
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                        string value = line.Substring(eq + 1).Trim();
                        int parsed;
                        if (key == "mode")
                            directMode = !(value == "server" || value == "0" || value == "false");
                        else if (key == "directport")
                        {
                            if (int.TryParse(value, out parsed)) directPort = parsed;
                        }
                        else if (key == "advertise") advertiseAddress = value;
                        else if (key == "discoveryport")
                        {
                            if (int.TryParse(value, out parsed)) discoveryPort = parsed;
                        }
                        else if (key == "server" || key == "address") server = value;
                        else if (key == "port")
                        {
                            if (int.TryParse(value, out parsed)) serverPort = parsed;
                        }
                    }
                }
            }
            catch (Exception) { }
        }

        static void Save()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("mode=" + (directMode ? "direct" : "server"));
                sb.AppendLine("directPort=" + directPort);
                sb.AppendLine("advertise=" + advertiseAddress);
                sb.AppendLine("discoveryPort=" + discoveryPort);
                sb.AppendLine("server=" + server);
                sb.AppendLine("port=" + serverPort);
                File.WriteAllText(ConfigPath, sb.ToString());
            }
            catch (Exception e)
            {
                Debug.Log("[BroforceNet] cannot write " + ConfigPath + ": " + e.Message);
            }
        }

        // --- address helpers ------------------------------------------------------

        /// <summary>
        /// Best guess for "the address the peer should use to reach us": a Tailscale
        /// CGNAT address (100.64.0.0/10) if present, else the best private IPv4, else
        /// Unity's primary interface address.
        /// </summary>
        public static string BestLocalAddress()
        {
            try
            {
                string best = "";
                NetworkInterface[] interfaces = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < interfaces.Length; i++)
                {
                    NetworkInterface ni = interfaces[i];
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (UnicastIPAddressInformation info in ni.GetIPProperties().UnicastAddresses)
                    {
                        IPAddress address = info.Address;
                        if (address == null || address.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (IPAddress.IsLoopback(address)) continue;
                        string text = address.ToString();
                        // LAN direct mode: prefer the real private LAN address (192.168/10/172.16-31)
                        // over a Tailscale 100.x address; Tailscale stays as a fallback only.
                        if (IsPrivate(address) && !IsTailscaleAddress(address)) return text;
                        if (string.IsNullOrEmpty(best) && (IsPrivate(address) || IsTailscaleAddress(address))) best = text;
                    }
                }
                if (!string.IsNullOrEmpty(best)) return best;
            }
            catch (Exception) { }

            try { return Network.player.ipAddress; }
            catch (Exception) { return "127.0.0.1"; }
        }

        /// <summary>
        /// Ask the OS which local address it would use to send to <paramref name="remote"/>.
        /// On Tailscale this is the 100.x address even when Wi-Fi is the primary interface.
        /// </summary>
        public static string LocalAddressForRemote(string remote, int port)
        {
            try
            {
                IPAddress target;
                if (!IPAddress.TryParse(remote, out target)) return null;
                using (Socket socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    socket.Connect(new IPEndPoint(target, port));
                    IPEndPoint local = socket.LocalEndPoint as IPEndPoint;
                    return local == null ? null : local.Address.ToString();
                }
            }
            catch (Exception) { return null; }
        }

        static bool IsTailscaleAddress(IPAddress address)
        {
            byte[] bytes = address.GetAddressBytes();
            // 100.64.0.0/10 (RFC 6598, used by Tailscale)
            return bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127;
        }

        static bool IsPrivate(IPAddress address)
        {
            byte[] bytes = address.GetAddressBytes();
            if (bytes[0] == 10) return true;
            if (bytes[0] == 192 && bytes[1] == 168) return true;
            if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) return true;
            return false;
        }

        // --- matchmaking server id (reflection) ----------------------------------

        static object BuildServerId()
        {
            try
            {
                Type idType = FindGameType("FuckNetID");
                if (idType == null) return null;
                System.Reflection.ConstructorInfo ctor = idType.GetConstructor(
                    new Type[] { typeof(IPEndPoint), typeof(IPEndPoint) });
                if (ctor == null) return null;
                IPAddress remote = Resolve(server);
                if (remote == null)
                {
                    Debug.Log("[BroforceNet] cannot resolve matchmaking server: " + server);
                    return null;
                }
                // Match the original layout: the game's MatchMakingServer getter used
                // "localhost" as the local endpoint, and FuckNetID equality is string based.
                return ctor.Invoke(new object[]
                {
                    new IPEndPoint(IPAddress.Loopback, serverPort),
                    new IPEndPoint(remote, serverPort)
                });
            }
            catch (Exception e)
            {
                Debug.Log("[BroforceNet] cannot build MatchMakingServer id: " + e.Message);
                return null;
            }
        }

        static IPAddress Resolve(string hostOrIp)
        {
            try
            {
                IPAddress parsed;
                if (IPAddress.TryParse(hostOrIp, out parsed)) return parsed;
                IPHostEntry entry = Dns.GetHostEntry(hostOrIp);
                for (int i = 0; i < entry.AddressList.Length; i++)
                    if (entry.AddressList[i].AddressFamily == AddressFamily.InterNetwork)
                        return entry.AddressList[i];
            }
            catch (Exception) { }
            return null;
        }

        internal static Type FindGameType(string name)
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Type t = assemblies[i].GetType(name);
                if (t != null) return t;
            }
            return null;
        }

        // --- diagnostics for DevLink / NetDirect.State() --------------------------

        public static string StateDescription()
        {
            EnsureLoaded();
            StringBuilder sb = new StringBuilder();
            sb.Append("mode=").Append(directMode ? "direct" : "server");
            sb.Append(" directPort=").Append(directPort);
            sb.Append(" advertise='").Append(advertiseAddress).Append("'");
            sb.Append(" discoveryPort=").Append(discoveryPort);
            sb.Append(" server=").Append(server).Append(":").Append(serverPort);

            object serverId = MatchmakingServerID();
            sb.Append(" serverID=").Append(serverId == null ? "null" : serverId.ToString());

            try
            {
                Type connect = FindGameType("Connect");
                if (connect != null)
                {
                    var layerProperty = connect.GetProperty("Layer",
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                    object layer = layerProperty == null ? null : layerProperty.GetValue(null, null);
                    sb.Append(" layer=").Append(layer == null ? "null" : layer.GetType().Name);
                    if (layer != null)
                    {
                        sb.Append(" offline=").Append(Property(layer, "IsOffline"));
                        sb.Append(" host=").Append(Property(layer, "IsHost"));
                        object room = Property(layer, "Room");
                        sb.Append(" room=");
                        if (room == null) sb.Append("null");
                        else
                        {
                            sb.Append(Field(room, "id"));
                            object members = Field(room, "members");
                            if (members is System.Collections.ICollection)
                                sb.Append("/members=").Append(((System.Collections.ICollection)members).Count);
                        }
                    }
                }
            }
            catch (Exception e) { sb.Append(" layerErr=").Append(e.GetType().Name); }

            try
            {
                Type fuckNet = FindGameType("FuckNet");
                if (fuckNet != null)
                {
                    var clientProperty = fuckNet.GetProperty("netClient",
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                    object client = clientProperty == null ? null : clientProperty.GetValue(null, null);
                    if (client != null)
                    {
                        object peer = Field(client, "peer");
                        if (peer != null)
                        {
                            sb.Append(" udp=").Append(Property(peer, "Port"));
                            object connections = Property(peer, "Connections");
                            if (connections is System.Collections.ICollection)
                                sb.Append(" conns=").Append(((System.Collections.ICollection)connections).Count);
                        }
                    }
                }
            }
            catch (Exception e) { sb.Append(" peerErr=").Append(e.GetType().Name); }

            return sb.ToString();
        }

        internal static object Property(object target, string name)
        {
            if (target == null) return null;
            var property = target.GetType().GetProperty(name,
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            return property == null ? null : property.GetValue(target, null);
        }

        internal static object Field(object target, string name)
        {
            if (target == null) return null;
            var field = target.GetType().GetField(name,
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            return field == null ? null : field.GetValue(target);
        }
    }
}
