using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace BroforceAndroid
{
    /// <summary>A room found on the local network.</summary>
    public sealed class LanRoom
    {
        public string Name;
        public string IP;
        public int Port;
        public long LastSeenTicks;
        // Metadata advertised by R48+ hosts (BRFR2 replies); defaults keep older hosts usable.
        public string HostName = "";
        public string GameMode = "Online";
        public string CampaignName = "LAN";
        public int Players = 1;
        public int Capacity = 4;
        public int LevelNumber = 0;
        public bool ReturnToWorldMap;
        public bool HardMode;
        public bool HardcoreMode;
        public string Password = "";

        public override string ToString()
        {
            return Name + " (" + IP + ":" + Port + ")";
        }
    }

    /// <summary>
    /// LAN room discovery without a server, designed for iOS 16+ where UDP broadcast /
    /// multicast needs Apple's restricted multicast entitlement.
    ///
    /// Instead of broadcasting, the joining device probes the local subnet with **unicast**
    /// UDP packets (allowed with just the local-network permission) and the host answers.
    /// The host's game socket stays on the normal FuckNet port (1050 by default); this
    /// discovery protocol uses its own port (47777 by default):
    ///
    ///   client -> host:47777   "BRFR1?"
    ///   host   -> client       "BRFR1OK &lt;roomName&gt; &lt;gamePort&gt;"
    ///
    /// A best-effort broadcast probe is also sent (it is ignored if iOS denies it), so
    /// devices/OS versions that do allow broadcast still discover faster. Broadcast is
    /// never required: if it fails, the unicast scan still works.
    ///
    /// Everything here is plain .NET (no UnityEngine), which also makes it testable from
    /// Mono on the Mac: see Tools/mp-server/lan_test.sh.
    /// </summary>
    public static class LanDiscovery
    {
        public const int DefaultPort = 47777;
        const string Magic = "BRFR1";
        const string ReplyMagic = "BRFR2";
        const int RoomTtlMs = 6000;
        const int MaxScanAddresses = 1024;

        static readonly object Gate = new object();
        static readonly Dictionary<string, LanRoom> Rooms = new Dictionary<string, LanRoom>();

        static volatile bool hostRunning;
        /// <summary>Test-only: allow listing rooms hosted by this same machine (default false,
        /// so the game never shows the host its own room).</summary>
        public static volatile bool IncludeLocalRooms;
        static volatile bool scanRunning;
        static volatile int discoveryPort = DefaultPort;
        static volatile int gamePort = 1050;
        static volatile string roomName = "BROFORCE";
        static volatile string hostAdvertiseIp = "";
        /// <summary>Extra reply tokens advertised by the host (players/capacity/level/mode/...):
        /// "players capacity level retWM hard hardcore campaign gameMode hostName password".
        /// Set by NetDirect.RefreshHostMeta(); empty -> neutral defaults.</summary>
        static volatile string hostMeta = "";
        static readonly object MetaGate = new object();

        public static void SetHostMeta(string meta)
        {
            hostMeta = meta ?? "";
        }
        static volatile string lastError = "";
        static Thread hostThread;
        static Thread scanThread;

        /// <summary>Start answering discovery probes. Call after the host room exists.</summary>
        public static void StartHost(string name, int roomGamePort, int discoveryPortValue)
        {
            StartHost(name, roomGamePort, discoveryPortValue, null);
        }

        public static void StartHost(string name, int roomGamePort, int discoveryPortValue, string hostIp)
        {
            StopHost();
            if (discoveryPortValue > 0 && discoveryPortValue <= 65535) discoveryPort = discoveryPortValue;
            if (roomGamePort > 0 && roomGamePort <= 65535) gamePort = roomGamePort;
            roomName = SanitizeName(name);
            hostAdvertiseIp = ResolveAdvertiseIp(hostIp);
            PrimeLocalNetwork();
            hostRunning = true;
            hostThread = new Thread(HostLoop);
            hostThread.IsBackground = true;
            hostThread.Name = "BroforceLanHost";
            hostThread.Start();
        }

        /// <summary>Best IP to put into discovery replies: the caller's advertise IP, else
        /// the socket-selected local address, else a private interface address.</summary>
        static string ResolveAdvertiseIp(string preferred)
        {
            if (!string.IsNullOrEmpty(preferred))
            {
                IPAddress parsed;
                if (IPAddress.TryParse(preferred, out parsed) && IsUsableIp(parsed)) return parsed.ToString();
            }
            try
            {
                IPAddress sock = LocalAddressViaSocket();
                if (sock != null && IsUsableIp(sock)) return sock.ToString();
            }
            catch (Exception) { }
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (UnicastIPAddressInformation info in ni.GetIPProperties().UnicastAddresses)
                    {
                        IPAddress a = info.Address;
                        if (a != null && a.AddressFamily == AddressFamily.InterNetwork && IsUsableIp(a)) return a.ToString();
                    }
                }
            }
            catch (Exception) { }
            return "";
        }

        /// <summary>Reject addresses a peer can never reach (0.x, loopback, link-local, multicast, broadcast).</summary>
        public static bool IsUsableIp(IPAddress addr)
        {
            if (addr == null) return false;
            if (addr.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] b = addr.GetAddressBytes();
            if (b[0] == 0) return false;
            if (b[0] == 127) return false;
            if (b[0] == 169 && b[1] == 254) return false;
            if (b[0] >= 224) return false;
            return true;
        }

        /// <summary>
        /// Send a few unicast/broadcast probes once, so iOS shows its "Local Network"
        /// permission prompt on the host too (receiving alone may not trigger it).
        /// </summary>
        public static void PrimeLocalNetwork()
        {
            try
            {
                using (UdpClient socket = new UdpClient(new IPEndPoint(IPAddress.Any, 0)))
                {
                    socket.EnableBroadcast = true;
                    byte[] probe = Encoding.UTF8.GetBytes(Magic + "?");
                    List<IPAddress> targets = CandidateAddresses();
                    int sent = 0;
                    for (int i = 0; i < targets.Count && sent < 8; i++)
                    {
                        try { socket.Send(probe, probe.Length, new IPEndPoint(targets[i], discoveryPort)); sent++; }
                        catch (Exception) { }
                    }
                    try { socket.Send(probe, probe.Length, new IPEndPoint(IPAddress.Broadcast, discoveryPort)); }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
        }

        public static void StopHost()
        {
            hostRunning = false;
            Thread thread = hostThread;
            hostThread = null;
            if (thread != null)
            {
                try { thread.Join(600); } catch (Exception) { }
            }
        }

        /// <summary>Start scanning (idempotent, keeps the last result until TTL expires).</summary>
        public static LanRoom[] Discover()
        {
            return Discover(DefaultPort);
        }

        public static LanRoom[] Discover(int discoveryPortValue)
        {
            if (discoveryPortValue > 0 && discoveryPortValue <= 65535)
            {
                if (scanRunning && discoveryPortValue != discoveryPort)
                    StopScan();
                discoveryPort = discoveryPortValue;
            }
            if (!scanRunning)
            {
                scanRunning = true;
                scanThread = new Thread(ScanLoop);
                scanThread.IsBackground = true;
                scanThread.Name = "BroforceLanScan";
                scanThread.Start();
            }
            return Snapshot();
        }

        public static void Stop()
        {
            StopHost();
            StopScan();
            lock (Gate) Rooms.Clear();
        }

        public static void StopScan()
        {
            scanRunning = false;
            Thread thread = scanThread;
            scanThread = null;
            if (thread != null)
            {
                try { thread.Join(600); } catch (Exception) { }
            }
        }

        public static string Status()
        {
            int count;
            lock (Gate) count = Rooms.Count;
            return "hosting=" + hostRunning + " scanning=" + scanRunning
                + " local=" + LocalAddressSummary()
                + " discoveryPort=" + discoveryPort + " gamePort=" + gamePort
                + " room='" + roomName + "' rooms=" + count
                + (string.IsNullOrEmpty(lastError) ? "" : " lastError=" + lastError);
        }

        /// <summary>
        /// iOS often reports no usable unicast addresses through NetworkInterface, so derive
        /// the local address by "connecting" a UDP socket to a public address (no packet is
        /// sent) and reading the chosen local endpoint.
        /// </summary>
        public static IPAddress LocalAddressViaSocket()
        {
            string[] probes = { "8.8.8.8", "1.1.1.1", "114.114.114.114" };
            for (int i = 0; i < probes.Length; i++)
            {
                try
                {
                    using (Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                    {
                        s.Connect(new IPEndPoint(IPAddress.Parse(probes[i]), 53));
                        IPEndPoint ep = s.LocalEndPoint as IPEndPoint;
                        if (ep != null && ep.Address != null && !IPAddress.IsLoopback(ep.Address))
                        {
                            string ip = ep.Address.ToString();
                            if (!ip.StartsWith("127.")) return ep.Address;
                        }
                    }
                }
                catch (Exception) { }
            }
            return null;
        }

        public static string LocalAddressSummary()
        {
            try
            {
                List<string> parts = new List<string>();
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (UnicastIPAddressInformation info in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (info.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = info.Address.ToString();
                        if (ip.StartsWith("127.")) continue;
                        parts.Add(ip);
                    }
                }
                IPAddress socketIp = LocalAddressViaSocket();
                if (socketIp != null && !parts.Contains(socketIp.ToString())) parts.Add(socketIp.ToString());
                return parts.Count == 0 ? "none" : string.Join(",", parts.ToArray());
            }
            catch (Exception) { return "?"; }
        }

        /// <summary>Send one discovery probe to a specific host and report the reply (diagnostics).</summary>
        public static string Probe(string ip, int port)
        {
            try
            {
                using (UdpClient socket = new UdpClient(new IPEndPoint(IPAddress.Any, 0)))
                {
                    socket.Client.ReceiveTimeout = 900;
                    byte[] probe = Encoding.UTF8.GetBytes(Magic + "?");
                    IPAddress addr;
                    if (!IPAddress.TryParse(ip, out addr)) return "probe bad ip " + ip;
                    socket.Send(probe, probe.Length, new IPEndPoint(addr, port));
                    IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    byte[] data = socket.Receive(ref remote);
                    return "probe " + ip + ":" + port + " -> " + Encoding.UTF8.GetString(data);
                }
            }
            catch (Exception e) { return "probe " + ip + ":" + port + " no reply (" + e.GetType().Name + ")"; }
        }

        // --- host -------------------------------------------------------------

        static void HostLoop()
        {
            UdpClient socket = null;
            try
            {
                socket = new UdpClient(new IPEndPoint(IPAddress.Any, discoveryPort));
                socket.Client.ReceiveTimeout = 500;
                socket.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                while (hostRunning)
                {
                    try
                    {
                        IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                        byte[] data = socket.Receive(ref remote);
                        if (!IsProbe(data)) continue;
                        string advertised = ResolveAdvertiseIp(hostAdvertiseIp);
                        string meta;
                        lock (MetaGate) { meta = hostMeta; }
                        string replyText;
                        if (string.IsNullOrEmpty(advertised))
                        {
                            // No usable address -> old-style reply; client falls back to the UDP source.
                            replyText = Magic + "OK " + roomName + " " + gamePort;
                        }
                        else
                        {
                            if (string.IsNullOrEmpty(meta)) meta = "1 4 0 0 0 0 LAN Online - -";
                            replyText = ReplyMagic + "OK " + roomName + " " + gamePort + " " + advertised + " " + meta;
                        }
                        byte[] reply = Encoding.UTF8.GetBytes(replyText);
                        try { socket.Send(reply, reply.Length, remote); }
                        catch (Exception e) { lastError = "reply: " + e.GetType().Name; }
                    }
                    catch (SocketException e)
                    {
                        if (e.SocketErrorCode != SocketError.TimedOut)
                        {
                            lastError = "host: " + e.SocketErrorCode;
                            Thread.Sleep(300);
                        }
                    }
                    catch (ObjectDisposedException) { break; }
                    catch (Exception e)
                    {
                        lastError = "host: " + e.GetType().Name + ": " + e.Message;
                        Thread.Sleep(300);
                    }
                }
            }
            catch (Exception e)
            {
                lastError = "host bind " + discoveryPort + ": " + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                if (socket != null) { try { socket.Close(); } catch (Exception) { } }
                hostRunning = false;
            }
        }

        // --- scanner ----------------------------------------------------------

        static void ScanLoop()
        {
            UdpClient socket = null;
            try
            {
                // Bind IPv4 explicitly: new UdpClient(0) can create a dual-mode IPv6 socket on
                // iOS, whose Receive() reported a bogus source address (e.g. 0.0.4.26 = port
                // bytes) and made the room un-joinable.
                socket = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
                socket.Client.ReceiveTimeout = 120;
                socket.EnableBroadcast = true;
                while (scanRunning)
                {
                    List<IPAddress> targets = CandidateAddresses();
                    byte[] probe = Encoding.UTF8.GetBytes(Magic + "?");

                    for (int i = 0; i < targets.Count; i++)
                    {
                        try { socket.Send(probe, probe.Length, new IPEndPoint(targets[i], discoveryPort)); }
                        catch (Exception e) { if (string.IsNullOrEmpty(lastError)) lastError = "send: " + e.GetType().Name; }
                    }
                    // Optional: helps when the OS/entitlement allows broadcast. Ignored
                    // otherwise (broadcast is not required for discovery).
                    try { socket.Send(probe, probe.Length, new IPEndPoint(IPAddress.Broadcast, discoveryPort)); }
                    catch (Exception) { }

                    DateTime until = DateTime.UtcNow.AddMilliseconds(700);
                    while (scanRunning && DateTime.UtcNow < until)
                    {
                        try
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] data = socket.Receive(ref remote);
                            // ParseReply filters out our own room using the IP in the reply
                            // (the raw UDP source can be unreliable on iOS). It also accepts a
                            // valid source address when talking to an older host.
                            ParseReply(data, remote.Address);
                        }
                        catch (SocketException e)
                        {
                            if (e.SocketErrorCode != SocketError.TimedOut) { Thread.Sleep(100); break; }
                        }
                        catch (ObjectDisposedException) { return; }
                    }
                    Thread.Sleep(600);
                }
            }
            catch (Exception e)
            {
                lastError = "scan: " + e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                if (socket != null) { try { socket.Close(); } catch (Exception) { } }
                scanRunning = false;
            }
        }

        /// <summary>True when addr is one of this device's own IPv4 addresses.</summary>
        public static bool IsLocalAddress(IPAddress addr)
        {
            if (addr == null) return false;
            try
            {
                NetworkInterface[] interfaces = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < interfaces.Length; i++)
                {
                    NetworkInterface ni = interfaces[i];
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    IPInterfaceProperties properties;
                    try { properties = ni.GetIPProperties(); }
                    catch (Exception) { continue; }
                    foreach (UnicastIPAddressInformation info in properties.UnicastAddresses)
                    {
                        if (info.Address != null && info.Address.AddressFamily == AddressFamily.InterNetwork
                            && info.Address.Equals(addr)) return true;
                    }
                }
            }
            catch (Exception) { }
            try
            {
                IPAddress sock = LocalAddressViaSocket();
                if (sock != null && sock.Equals(addr)) return true;
            }
            catch (Exception) { }
            return false;
        }

        static void ParseReply(byte[] data, IPAddress source)
        {
            if (data == null || data.Length < 12) return;
            string text = Encoding.UTF8.GetString(data);
            bool v2 = text.StartsWith(ReplyMagic);
            if (!v2 && !text.StartsWith(Magic)) return;
            string rest = text.Substring(5);
            if (!rest.StartsWith("OK")) return;
            rest = rest.Substring(2).Trim();
            string[] tokens = rest.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 2) return;

            IPAddress payloadIp = null;
            int port = 0;
            string name = "";
            LanRoom room = new LanRoom();
            bool parsed = false;

            if (v2)
            {
                // BRFR2OK <room name ...> <gamePort> <hostIp> <players> <capacity> <level>
                //          <retWM> <hard> <hardcore> <campaign> <gameMode> <hostName> <password>
                // The 10 metadata tokens + ip + port are fixed; the room name may contain spaces.
                if (tokens.Length < 13) return;
                int metaStart = tokens.Length - 10;
                int portIndex = metaStart - 2;
                int ipIndex = metaStart - 1;
                int players, capacity, level, retWM, hard, hardcore;
                if (portIndex >= 1
                    && IPAddress.TryParse(tokens[ipIndex], out payloadIp)
                    && int.TryParse(tokens[portIndex], out port)
                    && int.TryParse(tokens[metaStart], out players)
                    && int.TryParse(tokens[metaStart + 1], out capacity)
                    && int.TryParse(tokens[metaStart + 2], out level)
                    && int.TryParse(tokens[metaStart + 3], out retWM)
                    && int.TryParse(tokens[metaStart + 4], out hard)
                    && int.TryParse(tokens[metaStart + 5], out hardcore))
                {
                    name = string.Join(" ", tokens, 0, portIndex).Trim();
                    room.CampaignName = TokenOr(tokens[metaStart + 6], "LAN");
                    room.GameMode = TokenOr(tokens[metaStart + 7], "Online");
                    room.HostName = TokenOr(tokens[metaStart + 8], "");
                    string password = TokenOr(tokens[metaStart + 9], "");
                    if (password.Length > 0)
                    {
                        try { room.Password = Uri.UnescapeDataString(password); }
                        catch (Exception) { room.Password = ""; }
                    }
                    room.Players = players < 0 ? 0 : players;
                    room.Capacity = capacity < 1 ? 4 : (capacity > 4 ? 4 : capacity);
                    room.LevelNumber = level < 0 ? 0 : level;
                    room.ReturnToWorldMap = retWM != 0;
                    room.HardMode = hard != 0;
                    room.HardcoreMode = hardcore != 0;
                    parsed = true;
                }
                if (!parsed) return;
            }
            else
            {
                // BRFR1OK <room name ...> <gamePort> [hostIp] (older hosts; no metadata)
                int portIndex = tokens.Length - 1;
                IPAddress parsedLast;
                if (tokens.Length >= 3 && IPAddress.TryParse(tokens[tokens.Length - 1], out parsedLast))
                {
                    payloadIp = parsedLast;
                    portIndex = tokens.Length - 2;
                }
                if (!int.TryParse(tokens[portIndex], out port)) return;
                name = string.Join(" ", tokens, 0, portIndex).Trim();
            }

            if (port <= 0 || port > 65535) return;
            if (string.IsNullOrEmpty(name)) name = "BROFORCE";
            if (string.IsNullOrEmpty(room.HostName)) room.HostName = name;

            // Choose the host address: prefer a candidate that shares our /24 (the LAN the
            // game runs on — handles multi-interface hosts & iPhone hotspots), then the UDP
            // source (the packet's real origin), then the address the host put in the payload.
            IPAddress ip = PickHostAddress(source, payloadIp);
            if (ip == null) return;
            if (!IncludeLocalRooms && IsLocalAddress(ip)) return;      // never list our own room

            room.Name = SanitizeName(name);
            room.IP = ip.ToString();
            room.Port = port;
            room.LastSeenTicks = Environment.TickCount;

            lock (Gate)
            {
                string key = room.IP + ":" + room.Port;
                Rooms[key] = room;
            }
        }

        static string TokenOr(string token, string fallback)
        {
            if (string.IsNullOrEmpty(token) || token == "-") return fallback;
            return token;
        }

        /// <summary>Pick which of (source, payload) is the reachable host address.
        /// Candidates in the same /24 as one of our own IPv4 addresses win; then the UDP
        /// source (actual packet origin); then the host-advertised payload IP.</summary>
        static IPAddress PickHostAddress(IPAddress source, IPAddress payload)
        {
            List<IPAddress> locals = LocalIpv4List();
            IPAddress[] candidates = new IPAddress[] { source, payload };
            for (int c = 0; c < candidates.Length; c++)
            {
                IPAddress cand = candidates[c];
                if (cand == null || !IsUsableIp(cand)) continue;
                if (!IncludeLocalRooms && IsLocalAddress(cand)) continue;
                byte[] cb = cand.GetAddressBytes();
                for (int i = 0; i < locals.Count; i++)
                {
                    byte[] lb = locals[i].GetAddressBytes();
                    if (cb[0] == lb[0] && cb[1] == lb[1] && cb[2] == lb[2]) return cand;
                }
            }
            bool allowLocal = IncludeLocalRooms;
            if (source != null && IsUsableIp(source) && (allowLocal || !IsLocalAddress(source))) return source;
            if (payload != null && IsUsableIp(payload) && (allowLocal || !IsLocalAddress(payload))) return payload;
            return null;
        }

        static List<IPAddress> LocalIpv4List()
        {
            List<IPAddress> list = new List<IPAddress>();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    IPInterfaceProperties properties;
                    try { properties = ni.GetIPProperties(); }
                    catch (Exception) { continue; }
                    foreach (UnicastIPAddressInformation info in properties.UnicastAddresses)
                    {
                        IPAddress a = info.Address;
                        if (a != null && a.AddressFamily == AddressFamily.InterNetwork && IsUsableIp(a) && !list.Contains(a)) list.Add(a);
                    }
                }
            }
            catch (Exception) { }
            try
            {
                IPAddress sock = LocalAddressViaSocket();
                if (sock != null && IsUsableIp(sock) && !list.Contains(sock)) list.Add(sock);
            }
            catch (Exception) { }
            return list;
        }

        static LanRoom[] Snapshot()
        {
            List<LanRoom> result = new List<LanRoom>();
            int now = Environment.TickCount;
            lock (Gate)
            {
                List<string> expired = new List<string>();
                foreach (KeyValuePair<string, LanRoom> pair in Rooms)
                {
                    if (unchecked(now - (int)pair.Value.LastSeenTicks) > RoomTtlMs) expired.Add(pair.Key);
                    else result.Add(pair.Value);
                }
                for (int i = 0; i < expired.Count; i++) Rooms.Remove(expired[i]);
            }
            result.Sort(delegate(LanRoom a, LanRoom b)
            {
                int byName = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                return byName != 0 ? byName : string.Compare(a.IP, b.IP, StringComparison.Ordinal);
            });
            return result.ToArray();
        }

        // --- subnet scan targets ---------------------------------------------

        static List<IPAddress> CandidateAddresses()
        {
            List<IPAddress> result = new List<IPAddress>();
            HashSet<string> seen = new HashSet<string>();

            try
            {
                NetworkInterface[] interfaces = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < interfaces.Length; i++)
                {
                    NetworkInterface ni = interfaces[i];
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    IPInterfaceProperties properties;
                    try { properties = ni.GetIPProperties(); }
                    catch (Exception) { continue; }

                    foreach (UnicastIPAddressInformation info in properties.UnicastAddresses)
                    {
                        IPAddress address = info.Address;
                        if (address == null || address.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (IPAddress.IsLoopback(address)) continue;
                        AddSubnetTargets(result, seen, address, SafeMask(info));
                    }
                    foreach (GatewayIPAddressInformation gateway in properties.GatewayAddresses)
                    {
                        IPAddress address = gateway.Address;
                        if (address == null || address.AddressFamily != AddressFamily.InterNetwork) continue;
                        Add(result, seen, address);
                    }
                }
            }
            catch (Exception) { }

            if (result.Count == 0)
            {
                IPAddress socketLocal = LocalAddressViaSocket();
                if (socketLocal != null) AddSubnetTargets(result, seen, socketLocal, null);
            }
            if (result.Count == 0)
            {
                // Common private ranges (home Wi-Fi, iPhone hotspot): probe them even when the
                // OS hides interface addresses from NetworkInterface.
                string[] prefixes = { "192.168.1.", "192.168.0.", "192.168.10.", "192.168.2.", "172.20.10.", "10.0.0." };
                for (int p = 0; p < prefixes.Length; p++)
                {
                    for (int host = 1; host < 255; host++)
                    {
                        IPAddress addr;
                        if (IPAddress.TryParse(prefixes[p] + host, out addr)) Add(result, seen, addr);
                    }
                }
            }
            if (result.Count == 0)
            {
                // Last-resort fallback without UnityEngine: the machine's own IPv4.
                IPAddress local = null;
                try
                {
                    IPHostEntry entry = Dns.GetHostEntry(Dns.GetHostName());
                    for (int i = 0; i < entry.AddressList.Length; i++)
                    {
                        IPAddress address = entry.AddressList[i];
                        if (address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address))
                        {
                            local = address;
                            break;
                        }
                    }
                }
                catch (Exception) { }
                if (local == null) local = IPAddress.Parse("192.168.1.1");
                AddSubnetTargets(result, seen, local, null);
            }
            return result;
        }

        static IPAddress SafeMask(UnicastIPAddressInformation info)
        {
            try { return info.IPv4Mask; }
            catch (Exception) { return null; }
        }

        static void AddSubnetTargets(List<IPAddress> result, HashSet<string> seen, IPAddress local, IPAddress mask)
        {
            uint localValue = ToUInt(local);
            uint maskValue = mask == null ? 0xFFFFFF00u : ToUInt(mask); // default /24
            if (maskValue == 0) maskValue = 0xFFFFFF00u;

            uint network = localValue & maskValue;
            uint broadcast = network | ~maskValue;
            long count = (long)broadcast - (long)network;
            if (count > MaxScanAddresses || count < 0)
            {
                // Very large subnet (or a weird mask): just scan the local /24.
                maskValue = 0xFFFFFF00u;
                network = localValue & maskValue;
                broadcast = network | ~maskValue;
            }

            uint first = network + 1;
            uint last = broadcast - 1;
            for (uint value = first; value <= last; value++)
            {
                Add(result, seen, ToAddress(value));
                if (result.Count >= MaxScanAddresses) break;
            }
            Add(result, seen, local);
        }

        static void Add(List<IPAddress> list, HashSet<string> seen, IPAddress address)
        {
            string text = address.ToString();
            if (seen.Add(text)) list.Add(address);
        }

        static uint ToUInt(IPAddress address)
        {
            byte[] bytes = address.GetAddressBytes();
            return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
        }

        static IPAddress ToAddress(uint value)
        {
            return new IPAddress(new byte[]
            {
                (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value
            });
        }

        static bool IsProbe(byte[] data)
        {
            if (data == null || data.Length < Magic.Length + 1) return false;
            string text = Encoding.UTF8.GetString(data);
            return text.StartsWith(Magic) && text.IndexOf('?') >= 0;
        }

        static string SanitizeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "BROFORCE";
            StringBuilder sb = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length && sb.Length < 32; i++)
            {
                char c = name[i];
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.') sb.Append(c);
                else if (c == ' ') sb.Append('_');
            }
            return sb.Length == 0 ? "BROFORCE" : sb.ToString();
        }
    }
}
