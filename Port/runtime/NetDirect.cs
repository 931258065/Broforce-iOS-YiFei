using System;
using System.Collections;
using System.Net;
using System.Text;

namespace BroforceAndroid
{
    /// <summary>
    /// Pure device-to-device multiplayer for two iPhones (Tailscale / same Wi-Fi),
    /// no matchmaking server. This is the API the ModPanel "联机" page should call.
    ///
    ///   NetDirect.Host()                         - host: create a local room
    ///   NetDirect.Host("100.x.y.z")              - host, advertise this address
    ///   NetDirect.Join("100.x.y.z", 1050)        - join a host over Tailscale/LAN
    ///   NetDirect.Join("100.x.y.z", 1050, "100.a.b.c")  - join, advertise own address
    ///   NetDirect.State()                        - human readable status for the UI
    ///   NetDirect.Stop()                         - leave/close the session
    ///
    /// It drives the game's own FuckNetLayer/FuckNet through reflection:
    ///   * OnCreatedLobby / OnJoinedLobby create the local FuckNetLobby and PID mapping
    ///   * SendFirstContactByte + FuckNetLayer.RecieveFirstContact exchange FuckNetIDs
    ///   * the direct transport patches (Tools/mp-server / Port/patcher) remove the
    ///     matchmaking/relay dependency from TwoWayPeer.DataPipe
    ///
    /// Everything here is reflection because the runtime assembly cannot reference the
    /// game assembly; every entry point catches exceptions and returns "ERR ..." so the
    /// UI never has to worry about crashes.
    /// </summary>
    public static class NetDirect
    {
        const System.Reflection.BindingFlags AnyInstance =
            System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.NonPublic;

        const System.Reflection.BindingFlags AnyStatic =
            System.Reflection.BindingFlags.Static |
            System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.NonPublic;

        /// <summary>True while a direct host/join session is active (set by Host/Join, cleared by Stop).</summary>
        public static bool SessionActive;
        /// <summary>True when this device created the room.</summary>
        public static bool IsHostRole;

        // --- public API -----------------------------------------------------------

        public static string Host()
        {
            return Host(null, null);
        }

        public static string Host(string advertiseIp)
        {
            return Host(null, advertiseIp);
        }

        /// <summary>Host a room; roomName is shown in discovery lists (null = game name).</summary>
        public static string Host(string roomName, string advertiseIp)
        {
            try
            {
                if (!NetConfig.DirectMode) return "ERR direct mode disabled (net.cfg mode=server)";
                object layer = GetLayer();
                if (layer == null) return "ERR no FuckNetLayer";

                string advertise = string.IsNullOrEmpty(advertiseIp) ? NetConfig.DirectAdvertiseIP : advertiseIp.Trim();
                if (string.IsNullOrEmpty(advertise)) advertise = NetConfig.BestLocalAddress();
                if (string.IsNullOrEmpty(advertise)) return "ERR cannot detect local address; pass it explicitly";
                SetLocalId(advertise);
                if (!string.IsNullOrEmpty(advertiseIp)) NetConfig.SetDirectAdvertise(advertise);

                if (GetRoom(layer) != null)
                {
                    if (IsHostRole && SessionActive)
                    {
                        StartDiscovery(roomName, advertise);
                        RefreshHostMeta();
                        return "ALREADY " + State();
                    }
                    // Stale client/half-open room (e.g. returned to menu while joined):
                    // tear it down and create a fresh room instead of reporting ALREADY.
                    Stop();
                    layer = GetLayer();
                    if (layer == null) return "ERR no FuckNetLayer after Stop";
                    SetLocalId(advertise);
                }

                System.Reflection.MethodInfo create = layer.GetType().GetMethod("CreateMatch", AnyInstance);
                if (create == null) return "ERR FuckNetLayer.CreateMatch not found";
                // Flags must be set BEFORE OnCreatedLobby runs: it allocates the host PID
                // (PID.SetMyID) and our rekey hook checks SessionActive/IsHostRole.
                SessionActive = true;
                IsHostRole = true;
                create.Invoke(layer, null);   // patched: base.CreateMatch + local lobby (no server)
                StartDiscovery(roomName, advertise);
                RefreshHostMeta();
                DevLink.Send("NETHOST advertise=" + advertise + " discovery=" + LanDiscovery.Status());
                return State();
            }
            catch (Exception e)
            {
                return "ERR Host: " + Unwrap(e);
            }
        }

        public static string Join(string hostIp, int port)
        {
            return Join(hostIp, port, null);
        }

        public static string Join(string hostIp, int port, string advertiseIp)
        {
            try
            {
                if (!NetConfig.DirectMode) return "ERR direct mode disabled (net.cfg mode=server)";
                if (string.IsNullOrEmpty(hostIp)) return "ERR host IP is empty";
                if (port <= 0 || port > 65535) port = NetConfig.DirectPort;
                IPAddress targetAddress = Resolve(hostIp);
                if (targetAddress == null) return "ERR 房主 IP 格式不对: " + hostIp;
                if (!LanDiscovery.IsUsableIp(targetAddress))
                    return "ERR 房主 IP 无效 (" + targetAddress + ")：请让房主刷新房间，或手动输入房主状态栏 local= 的 IP";
                if (LanDiscovery.IsLocalAddress(targetAddress))
                    return "ERR 不能加入自己的房间（本机 IP " + targetAddress + "）：请在另一台设备上加入，或让房主改用刷新/手动加入";

                object layer = GetLayer();
                if (layer == null) return "ERR no FuckNetLayer";
                if (GetRoom(layer) != null)
                {
                    Stop();
                    layer = GetLayer();
                    if (layer == null) return "ERR no FuckNetLayer after Stop";
                }
                LanDiscovery.Stop();
                LanDiscovery.PrimeLocalNetwork();   // make iOS show the local-network prompt

                string advertise = string.IsNullOrEmpty(advertiseIp) ? NetConfig.DirectAdvertiseIP : advertiseIp.Trim();
                if (string.IsNullOrEmpty(advertise)) advertise = NetConfig.LocalAddressForRemote(hostIp, port);
                if (string.IsNullOrEmpty(advertise)) advertise = NetConfig.BestLocalAddress();
                if (string.IsNullOrEmpty(advertise)) advertise = "127.0.0.1";
                SetLocalId(advertise);
                if (!string.IsNullOrEmpty(advertiseIp)) NetConfig.SetDirectAdvertise(advertise);

                object hostId = MakeId(hostIp, port);
                object ownId = GetOwnId();
                if (hostId == null || ownId == null) return "ERR cannot build FuckNetID";

                object lobby = NewLobby(1, "DIRECT-HOST", "DIRECT", new object[] { hostId, ownId });
                IsHostRole = false;
                SessionActive = true;
                InvokeProtected(layer, "OnJoinedLobby", lobby, ownId);
                string joined = State();
                DevLink.Send("NETJOIN ip=" + targetAddress + ":" + port + " advertise=" + advertise + " -> " + joined);
                return joined;
            }
            catch (Exception e)
            {
                return "ERR Join: " + Unwrap(e);
            }
        }

        public static string Stop()
        {
            SessionActive = false;
            IsHostRole = false;
            officialJoinAt = 0f;
            try { LanDiscovery.SetHostMeta(""); } catch (Exception) { }
            try
            {
                LanDiscovery.Stop();
                Type connect = NetConfig.FindGameType("Connect");
                if (connect == null) return "STOPPED";
                System.Reflection.MethodInfo disconnect = connect.GetMethod("Disconnect", AnyStatic);
                if (disconnect != null) disconnect.Invoke(null, null);
                return "STOPPED";
            }
            catch (Exception e)
            {
                return "ERR Stop: " + Unwrap(e);
            }
        }

        /// <summary>
        /// Rooms seen on the LAN (name + IP + game port). Starts/keeps a background
        /// unicast subnet scan; call it from the UI every ~1 s and render the result.
        /// </summary>
        public static LanRoom[] DiscoverRooms()
        {
            try
            {
                LanRoom[] all = LanDiscovery.Discover(NetConfig.DiscoveryPort);
                if (all == null || all.Length == 0) return new LanRoom[0];
                System.Collections.Generic.List<LanRoom> list = new System.Collections.Generic.List<LanRoom>();
                for (int i = 0; i < all.Length; i++)
                {
                    LanRoom r = all[i];
                    if (r == null || string.IsNullOrEmpty(r.IP)) continue;
                    IPAddress parsed;
                    if (!IPAddress.TryParse(r.IP, out parsed)) continue;
                    if (!LanDiscovery.IsUsableIp(parsed)) continue;
                    if (LanDiscovery.IsLocalAddress(parsed)) continue;
                    list.Add(r);
                }
                return list.ToArray();
            }
            catch (Exception) { return new LanRoom[0]; }
        }

        /// <summary>Our own advertised LAN IPv4 (e.g. "192.168.10.50"), or null.</summary>
        static string OwnRoomIp()
        {
            try
            {
                object ownId = GetOwnId();
                string text = ownId != null ? ownId.ToString() : null;
                if (!string.IsNullOrEmpty(text))
                {
                    int colon = text.IndexOf(':');
                    string ip = colon > 0 ? text.Substring(0, colon) : text;
                    IPAddress parsed;
                    if (IPAddress.TryParse(ip, out parsed)) return parsed.ToString();
                }
            }
            catch (Exception) { }
            try { return NetConfig.BestLocalAddress(); } catch (Exception) { return null; }
        }

        // --- official HOST / JOIN menu bridge -------------------------------------

        static bool lobbyListPending;
        static float lobbyListStartedAt;
        static int lobbyListPolls;

        /// <summary>Hooks.DirectRequestLobbyList: FuckNet.RequestLobbyList() in direct mode.
        /// Start a LAN scan; NetDirect.Tick() feeds the rooms into the game's own
        /// ConnectionLayer.LobbyList via FuckNet.recieveLobbyList_CallBack so the stock
        /// JOIN menu lists LAN rooms and joins them through FuckNet.JoinLobby.</summary>
        public static void RequestLobbyList()
        {
            try
            {
                lobbyListPending = true;
                lobbyListStartedAt = UnityEngine.Time.realtimeSinceStartup;
                lobbyListPolls = 0;
                LanDiscovery.Discover(NetConfig.DiscoveryPort);
                DevLink.Send("LOBBYLIST requested");
            }
            catch (Exception e) { DevLink.Send("LOBBYLIST req fail " + e.GetType().Name); }
        }

        /// <summary>Called from CheatLoop (~0.4 s) to finish a pending official JOIN list.</summary>
        public static void Tick()
        {
            try
            {
                if (IsHostRole && SessionActive) RefreshHostMeta();
                if (officialJoinAt > 0f && SessionActive && !IsHostRole)
                {
                    if (UnityEngine.Time.realtimeSinceStartup - officialJoinAt > 7f)
                    {
                        officialJoinAt = 0f;
                        if (CurrentMyId() == 5)
                        {
                            // Host never answered first contact: unblock the JOIN menu instead of
                            // leaving the player stuck on "Joining GAME" forever.
                            DevLink.Send("LOBBYJOIN timeout myID=5");
                            FireJoinFailed();
                            Stop();
                        }
                    }
                }
            }
            catch (Exception) { }
            if (!lobbyListPending) return;
            try
            {
                LanDiscovery.Discover(NetConfig.DiscoveryPort);
                float elapsed = UnityEngine.Time.realtimeSinceStartup - lobbyListStartedAt;
                if (elapsed < 1.8f) return;
                LanRoom[] rooms = DiscoverRooms();
                if (rooms.Length == 0 && elapsed < 3.8f && lobbyListPolls < 3) { lobbyListPolls++; return; }
                lobbyListPending = false;
                DeliverLobbyList(rooms);
            }
            catch (Exception e)
            {
                lobbyListPending = false;
                DevLink.Send("LOBBYLIST tick fail " + e.GetType().Name + " " + Unwrap(e));
            }
        }

        static float officialJoinAt;

        static int CurrentMyId()
        {
            try
            {
                Type pidType = NetConfig.FindGameType("PID");
                object myId = StaticMember(pidType, "MyID");
                if (myId == null) return 5;
                var idField = myId.GetType().GetField("ID",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
                    | System.Reflection.BindingFlags.NonPublic);
                object value = idField != null ? idField.GetValue(myId) : null;
                if (value is byte) return (byte)value;
                if (value is int) return (int)value;
            }
            catch (Exception) { }
            return 5;
        }

        static void FireJoinFailed()
        {
            try
            {
                object layer = GetLayer();
                if (layer == null) return;
                var method = layer.GetType().GetMethod("OnFailedToJoinGame",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
                if (method != null) method.Invoke(layer, null);
            }
            catch (Exception) { }
        }

        /// <summary>Build the metadata tokens appended to BRFR2 discovery replies from the live
        /// room + GameState, and hand them to LanDiscovery.</summary>
        public static void RefreshHostMeta()
        {
            try
            {
                object layer = GetLayer();
                object room = layer == null ? null : GetRoom(layer);
                int players = 1;
                if (room != null)
                {
                    IList members = NetConfig.Field(room, "members") as IList;
                    if (members != null && members.Count > 0) players = members.Count;
                }
                int capacity = ConnectNumber("PlayerLimit", 4);
                if (capacity < 1 || capacity > 4) capacity = 4;

                string gameMode = "Online";
                string campaign = "LAN";
                int level = 0;
                bool returnToMap = false, hard = false, hardcore = false;
                object gs = StaticMember(NetConfig.FindGameType("GameState"), "instance");
                if (gs != null)
                {
                    string gm = InstanceText(gs, "gameMode");
                    if (!string.IsNullOrEmpty(gm) && gm != "NotSet") gameMode = gm;
                    string cn = InstanceText(gs, "campaignName");
                    if (!string.IsNullOrEmpty(cn)) campaign = cn;
                    returnToMap = InstanceBool(gs, "returnToWorldMap");
                    hard = InstanceBool(gs, "hardMode");
                    hardcore = InstanceBool(gs, "hardCoreMode");
                }
                object lscCurrent = StaticMember(NetConfig.FindGameType("LevelSelectionController"), "CurrentLevelNum");
                if (lscCurrent is int) level = (int)lscCurrent;

                string hostName = ConnectText("PlayerName");
                if (string.IsNullOrEmpty(hostName)) hostName = "HOST";
                string password = ConnectText("Password") ?? string.Empty;
                string pwToken = "-";
                if (password.Length > 0)
                {
                    if (password.Length > 64) password = password.Substring(0, 64);
                    pwToken = Uri.EscapeDataString(password);
                }
                string meta = players + " " + capacity + " " + level + " "
                    + (returnToMap ? "1" : "0") + " " + (hard ? "1" : "0") + " " + (hardcore ? "1" : "0")
                    + " " + MetaToken(campaign, "LAN")
                    + " " + MetaToken(gameMode, "Online")
                    + " " + MetaToken(hostName, "HOST")
                    + " " + pwToken;
                LanDiscovery.SetHostMeta(meta);
            }
            catch (Exception) { }
        }

        static string InstanceText(object target, string name)
        {
            try
            {
                object value = InstanceMember(target, name);
                return value == null ? null : value.ToString();
            }
            catch (Exception) { return null; }
        }

        static bool InstanceBool(object target, string name)
        {
            try
            {
                object value = InstanceMember(target, name);
                if (value is bool) return (bool)value;
            }
            catch (Exception) { }
            return false;
        }

        static object InstanceMember(object target, string name)
        {
            if (target == null) return null;
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            Type type = target.GetType();
            var field = type.GetField(name, flags);
            if (field != null) return field.GetValue(target);
            var property = type.GetProperty(name, flags);
            if (property != null && property.CanRead) return property.GetValue(target, null);
            return null;
        }

        static string MetaToken(string value, string fallback)
        {
            if (string.IsNullOrEmpty(value)) return fallback;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < value.Length && sb.Length < 24; i++)
            {
                char c = value[i];
                sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.' ? c : '_');
            }
            return sb.Length == 0 ? fallback : sb.ToString();
        }

        static void DeliverLobbyList(LanRoom[] rooms)
        {
            try
            {
                Type lobbyType = NetConfig.FindGameType("FuckNetLobby");
                Type fuckNet = NetConfig.FindGameType("FuckNet");
                if (lobbyType == null || fuckNet == null) return;
                Type listType = typeof(System.Collections.Generic.List<>).MakeGenericType(lobbyType);
                IList list = (IList)Activator.CreateInstance(listType);
                for (int i = 0; i < rooms.Length; i++)
                {
                    object lobby = BuildLanLobby(lobbyType, rooms[i], i);
                    if (lobby != null) list.Add(lobby);
                }
                var callbackField = fuckNet.GetField("recieveLobbyList_CallBack",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public
                    | System.Reflection.BindingFlags.NonPublic);
                Delegate callback = callbackField == null ? null : callbackField.GetValue(null) as Delegate;
                if (callback != null) callback.DynamicInvoke(new object[] { list });
                DevLink.Send("LOBBYLIST delivered=" + list.Count + " cb=" + (callback != null));
            }
            catch (Exception e) { DevLink.Send("LOBBYLIST deliver fail " + e.GetType().Name + " " + Unwrap(e)); }
        }

        /// <summary>Build a FuckNetLobby for a LAN room as the official room list expects.</summary>
        static object BuildLanLobby(Type lobbyType, LanRoom room, int index)
        {
            if (lobbyType == null || room == null) return null;
            object hostId = MakeId(room.IP, room.Port);
            if (hostId == null) return null;
            object lobby = Activator.CreateInstance(lobbyType);
            SetInstanceField(lobby, "id", 7000 + index);
            SetInstanceField(lobby, "HostName", string.IsNullOrEmpty(room.HostName) ? room.Name : room.HostName);
            SetInstanceField(lobby, "GameName", room.Name);
            SetInstanceField(lobby, "Password", room.Password ?? string.Empty);
            SetInstanceField(lobby, "gameMode", string.IsNullOrEmpty(room.GameMode) ? "Online" : room.GameMode);
            SetInstanceField(lobby, "campaignName", string.IsNullOrEmpty(room.CampaignName) ? "LAN" : room.CampaignName);
            SetInstanceField(lobby, "VersAppendage", StaticIntText("VersionNumber", "networkVersion", "1000"));
            SetInstanceField(lobby, "Version", StaticInt("VersionNumber", "version", 0));
            SetInstanceField(lobby, "capacity", room.Capacity >= 1 && room.Capacity <= 4 ? room.Capacity : 4);
            SetInstanceField(lobby, "returnToWorldMap", room.ReturnToWorldMap);
            SetInstanceField(lobby, "levelNumber", room.LevelNumber);
            SetInstanceField(lobby, "totalLevels", 0);
            SetInstanceField(lobby, "liberatedAreas", 0);
            SetInstanceField(lobby, "worldMapProgress", 0f);
            SetInstanceField(lobby, "CurrentSceneName", "newJoin");
            SetInstanceField(lobby, "invalidInfo", false);
            SetInstanceField(lobby, "forceRelayServer", false);
            SetInstanceField(lobby, "hardMode", room.HardMode);
            SetInstanceField(lobby, "hardcoreMode", room.HardcoreMode);
            object membersObject = NetConfig.Field(lobby, "members");
            IList members = membersObject as IList;
            if (members != null) members.Add(hostId);
            int playerCount = room.Players < 1 ? 1 : room.Players;
            if (playerCount > 4) playerCount = 4;
            SetFieldAny(lobby, "_playerCount", playerCount);   // RoomInfo.HasSpace / OpenSlots
            return lobby;
        }

        /// <summary>Hooks.DirectJoinLobby: FuckNet.JoinLobby(lobby) in direct mode.
        /// The official JOIN list click ends up here; join the LAN host the room points at.</summary>
        public static string JoinLobby(object lobby)
        {
            try
            {
                if (lobby == null) return "ERR lobby null";
                object hostId = NetConfig.Property(lobby, "hostID");
                if (hostId == null)
                {
                    IList members = NetConfig.Field(lobby, "members") as IList;
                    if (members != null && members.Count > 0) hostId = members[0];
                }
                if (hostId == null) return "ERR lobby has no host id";
                IPEndPoint endpoint = NetConfig.Property(hostId, "LocalEndpoint") as IPEndPoint;
                if (endpoint == null)
                {
                    string text = hostId.ToString();
                    int colon = text.IndexOf(':');
                    string ipText = colon > 0 ? text.Substring(0, colon) : text;
                    IPAddress address;
                    if (!IPAddress.TryParse(ipText, out address)) return "ERR lobby host id bad: " + text;
                    endpoint = new IPEndPoint(address, NetConfig.DirectPort);
                }
                string ip = endpoint.Address.ToString();
                int port = endpoint.Port > 0 ? endpoint.Port : NetConfig.DirectPort;
                string result = Join(ip, port);
                if (result.StartsWith("ERR"))
                {
                    DevLink.Send("LOBBYJOIN host=" + ip + ":" + port + " -> " + result);
                    FireJoinFailed();       // unblock the JOIN menu ("Joining GAME" overlay)
                    return result;
                }
                officialJoinAt = UnityEngine.Time.realtimeSinceStartup;
                DevLink.Send("LOBBYJOIN host=" + ip + ":" + port + " -> " + result);
                return result;
            }
            catch (Exception e) { return "ERR JoinLobby " + Unwrap(e); }
        }

        /// <summary>DevLink test: emulate the stock HOST flow (CreateMatch -> RequestLobbyCreate).</summary>
        public static string OfficialHost(string roomName)
        {
            try
            {
                if (!string.IsNullOrEmpty(roomName))
                {
                    Type connect = NetConfig.FindGameType("Connect");
                    const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Public
                        | System.Reflection.BindingFlags.Static;
                    var field = connect == null ? null : connect.GetField("GameName", flags);
                    if (field != null) field.SetValue(null, roomName);
                }
            }
            catch (Exception) { }
            CreateHostLobby();
            return State();
        }

        /// <summary>DevLink test: build a LAN lobby for ip:port and run the official JoinLobby path.</summary>
        public static string JoinLobbyAt(string ip, int port)
        {
            LanRoom room = new LanRoom();
            room.IP = ip;
            room.Port = port > 0 ? port : NetConfig.DirectPort;
            room.Name = "DIRECT";
            object lobby = BuildLanLobby(NetConfig.FindGameType("FuckNetLobby"), room, 0);
            return JoinLobby(lobby);
        }

        /// <summary>Diagnostics: what the game's own ConnectionLayer.LobbyList currently holds.</summary>
        public static string OfficialLobbyList()
        {
            try
            {
                Type layerType = NetConfig.FindGameType("ConnectionLayer");
                if (layerType == null) return "no ConnectionLayer";
                var field = layerType.GetField("LobbyList",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                IList list = field == null ? null : field.GetValue(null) as IList;
                if (list == null) return "no LobbyList";
                string text = "count=" + list.Count;
                for (int i = 0; i < list.Count && i < 8; i++)
                {
                    object room = list[i];
                    text += " | " + NetConfig.Field(room, "GameName") + "/" + NetConfig.Field(room, "HostName")
                        + " v=" + NetConfig.Field(room, "VersAppendage")
                        + " slots=" + NetConfig.Property(room, "OpenSlots")
                        + " pw='" + NetConfig.Field(room, "Password") + "'";
                }
                return text;
            }
            catch (Exception e) { return "ERR " + e.GetType().Name; }
        }

        /// <summary>Compact one-line status for the panel (the full State can overflow the card).</summary>
        public static string ShortState()
        {
            try
            {
                object layer = GetLayer();
                if (layer == null) return "no layer";
                object isHostValue = NetConfig.Property(layer, "IsHost");
                object room = GetRoom(layer);
                string host = room == null ? "no-room" : (isHostValue != null ? isHostValue.ToString() : "?");
                string members = "?";
                if (room != null)
                {
                    object m = NetConfig.Field(room, "members");
                    IList list = m as IList;
                    members = list == null ? "?" : list.Count.ToString();
                }
                string ip = OwnRoomIp() ?? "?";
                return "host=" + host + " members=" + members + " ip=" + ip + " port=" + GetPeerPort();
            }
            catch (Exception) { return "state err"; }
        }

        public static string State()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("mode=").Append(NetConfig.DirectMode ? "direct" : "server");
            sb.Append(" port=").Append(NetConfig.DirectPort);
            sb.Append(" advertise='").Append(NetConfig.DirectAdvertiseIP).Append('\'');
            try { sb.Append(" localIP=").Append(NetConfig.BestLocalAddress()); } catch (Exception) { }

            try
            {
                object ownId = GetOwnId();
                sb.Append(" localID=").Append(ownId == null ? "null" : ownId.ToString());
            }
            catch (Exception) { sb.Append(" localID=?"); }

            try
            {
                object layer = GetLayer();
                sb.Append(" layer=").Append(layer == null ? "null" : layer.GetType().Name);
                if (layer != null)
                {
                    sb.Append(" offline=").Append(NetConfig.Property(layer, "IsOffline"));
                    sb.Append(" host=").Append(NetConfig.Property(layer, "IsHost"));
                    object room = GetRoom(layer);
                    if (room == null) sb.Append(" room=null");
                    else
                    {
                        sb.Append(" room=").Append(NetConfig.Field(room, "id"));
                        object members = NetConfig.Field(room, "members");
                        IList list = members as IList;
                        sb.Append("/members=").Append(list == null ? "?" : list.Count.ToString());
                        if (list != null)
                        {
                            sb.Append('[');
                            for (int i = 0; i < list.Count; i++)
                            {
                                if (i > 0) sb.Append(',');
                                sb.Append(list[i]);
                            }
                            sb.Append(']');
                        }
                    }
                    object pairs = NetConfig.Property(layer, "PlayerIDPairs");
                    IDictionary pairDict = pairs as IDictionary;
                    sb.Append(" pids=").Append(pairDict == null ? "?" : pairDict.Count.ToString());
                }
            }
            catch (Exception e) { sb.Append(" layerErr=").Append(e.GetType().Name); }

            try
            {
                object client = GetNetClient();
                if (client != null)
                {
                    object peer = NetConfig.Field(client, "peer");
                    if (peer != null)
                    {
                        sb.Append(" udp=").Append(NetConfig.Property(peer, "Port"));
                        object connections = NetConfig.Property(peer, "Connections");
                        ICollection conns = connections as ICollection;
                        sb.Append(" conns=").Append(conns == null ? "?" : conns.Count.ToString());
                    }
                    object pipes = NetConfig.Field(client, "dataPipes");
                    IDictionary pipeDict = pipes as IDictionary;
                    if (pipeDict != null)
                    {
                        sb.Append(" pipes=").Append(pipeDict.Count);
                        int shown = 0;
                        foreach (DictionaryEntry entry in pipeDict)
                        {
                            if (shown++ >= 4) break;
                            object pipe = entry.Value;
                            object established = NetConfig.Field(pipe, "connectioneEstablished");
                            object relay = PrivateField(pipe, "useRelay");
                            sb.Append(" {").Append(entry.Key).Append(":relay=").Append(relay)
                              .Append(",connected=").Append(established).Append('}');
                        }
                    }
                }
            }
            catch (Exception e) { sb.Append(" peerErr=").Append(e.GetType().Name); }

            sb.Append(" discovery=").Append(LanDiscovery.Status());
            return sb.ToString();
        }

        // --- hooks called by the patched game code --------------------------------

        /// <summary>Hooks.DirectInit: FuckNet.Init() in direct mode. Advertise our reachable IP.</summary>
        public static void InitializeLocalId()
        {
            try
            {
                string advertise = NetConfig.DirectAdvertiseIP;
                if (string.IsNullOrEmpty(advertise)) advertise = NetConfig.BestLocalAddress();
                SetLocalId(advertise);
            }
            catch (Exception) { }
        }

        /// <summary>Hooks.DirectCreateLobby: FuckNet.RequestLobbyCreate() in direct mode.</summary>
        public static void CreateHostLobby()
        {
            try
            {
                object layer = GetLayer();
                if (layer == null) return;
                object existing = GetRoom(layer);
                if (existing != null)
                {
                    if (IsHostRole && SessionActive)
                    {
                        // Already hosting (e.g. stock HOST menu pressed twice): keep the room.
                        RefreshHostMeta();
                        return;
                    }
                    // Stale client/half-open room left over from a previous session.
                    Stop();
                    layer = GetLayer();
                    if (layer == null) return;
                }

                // Refresh the local FuckNetID from the real LAN address. FuckNet.Init may have
                // run before Wi-Fi/DHCP settled, leaving a stale or loopback id.
                string advertise = NetConfig.DirectAdvertiseIP;
                if (string.IsNullOrEmpty(advertise)) advertise = NetConfig.BestLocalAddress();
                IPAddress advertiseAddr;
                if (string.IsNullOrEmpty(advertise) || !IPAddress.TryParse(advertise, out advertiseAddr)
                    || !LanDiscovery.IsUsableIp(advertiseAddr))
                {
                    advertise = NetConfig.BestLocalAddress();
                }
                SetLocalId(advertise);
                object ownId = GetOwnId();
                if (ownId == null) ownId = MakeId(advertise, NetConfig.DirectPort);
                if (ownId == null) return;
                string ownIp = HostIpOf(ownId);
                if (!string.IsNullOrEmpty(ownIp)) advertise = ownIp;

                // Official "HOST" menu sets Connect.GameName/Password/PlayerLimit/PlayerName;
                // use them for the room so the LAN list shows the same room the host typed.
                string hostName = ConnectText("PlayerName");
                if (string.IsNullOrEmpty(hostName)) hostName = "HOST";
                string gameName = ConnectText("GameName");
                if (string.IsNullOrEmpty(gameName)) gameName = "DIRECT";
                string password = ConnectText("Password") ?? string.Empty;
                int limit = ConnectNumber("PlayerLimit", 4);
                object lobby = NewLobby(1, hostName, gameName, new object[] { ownId }, password, limit);
                SessionActive = true;
                IsHostRole = true;
                InvokeProtected(layer, "OnCreatedLobby", lobby, ownId);
                // Advertise rooms created through the stock HOST menu too, not only our tab.
                StartDiscovery(gameName, advertise);
                RefreshHostMeta();
                DevLink.Send("NETHOSTAPI room=" + gameName + " host=" + hostName + " advertise=" + advertise);
            }
            catch (Exception e) { DevLink.Send("NETHOSTAPI fail " + Unwrap(e)); }
        }

        /// <summary>Hooks.DirectOnFirstContact: FuckNetLayer.RecieveFirstContact() in direct mode.</summary>
        public static void OnFirstContact(object contactId)
        {
            try
            {
                if (contactId == null) return;
                object layer = GetLayer();
                if (layer == null) return;
                object room = GetRoom(layer);
                if (room == null) return;
                object membersObject = NetConfig.Field(room, "members");
                IList members = membersObject as IList;
                if (members == null) return;

                bool isNew = !members.Contains(contactId);
                if (isNew)
                {
                    members.Add(contactId);
                    if (IsHostRole) RefreshHostMeta();   // update slot count in discovery replies
                }

                // Only the host assigns a PID and answers the first contact. The joiner
                // already has the host in its member list, so this cannot ping-pong.
                object isHost = NetConfig.Property(layer, "IsHost");
                DevLink.Send("NETFC contact=" + contactId + " new=" + isNew + " host=" + isHost + " members=" + members.Count);
                if (isNew && isHost is bool && (bool)isHost)
                {
                    InvokePlayerHasJoinedMatch(contactId);
                    InvokeSendFirstContact(contactId);
                    // Start the original sync handshake and push the player slots (PIDS/controllers)
                    // so the joiner replays players with the correct owners and gets SetUpHero.
                    InvokeDirectHandshake(layer);
                    InvokeRequestAllPlayerData();
                }
            }
            catch (Exception) { }
        }

        // --- internals ------------------------------------------------------------

        static void StartDiscovery(string roomName)
        {
            StartDiscovery(roomName, null);
        }

        static void StartDiscovery(string roomName, string hostIp)
        {
            try
            {
                string name = string.IsNullOrEmpty(roomName) ? GetGameName() : roomName;
                if (string.IsNullOrEmpty(hostIp)) hostIp = OwnRoomIp();
                LanDiscovery.StartHost(name, GetPeerPort(), NetConfig.DiscoveryPort, hostIp);
            }
            catch (Exception) { }
        }

        static string GetGameName()
        {
            try
            {
                Type connect = NetConfig.FindGameType("Connect");
                if (connect != null)
                {
                    var field = connect.GetField("GameName",
                        System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
                    string name = field == null ? null : field.GetValue(null) as string;
                    if (!string.IsNullOrEmpty(name)) return name;
                }
            }
            catch (Exception) { }
            return "BROFORCE";
        }

        static object GetLayer()
        {
            try
            {
                Type connect = NetConfig.FindGameType("Connect");
                if (connect == null) return null;
                var property = connect.GetProperty("Layer",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
                return property == null ? null : property.GetValue(null, null);
            }
            catch (Exception) { return null; }
        }

        static object GetRoom(object layer)
        {
            return NetConfig.Property(layer, "Room");
        }

        static object GetNetClient()
        {
            try
            {
                Type fuckNet = NetConfig.FindGameType("FuckNet");
                if (fuckNet == null) return null;
                var property = fuckNet.GetProperty("netClient",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
                return property == null ? null : property.GetValue(null, null);
            }
            catch (Exception) { return null; }
        }

        static object GetOwnId()
        {
            try
            {
                Type fuckNet = NetConfig.FindGameType("FuckNet");
                if (fuckNet == null) return null;
                var field = fuckNet.GetField("_fuckNetID",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
                if (field == null)
                    field = fuckNet.GetField("_fuckNetID", AnyStatic);
                return field == null ? null : field.GetValue(null);
            }
            catch (Exception) { return null; }
        }

        static int GetPeerPort()
        {
            try
            {
                object client = GetNetClient();
                object peer = NetConfig.Field(client, "peer");
                object port = NetConfig.Property(peer, "Port");
                return port is int ? (int)port : NetConfig.DirectPort;
            }
            catch (Exception) { return NetConfig.DirectPort; }
        }

        /// <summary>Point FuckNet.fuckNetID at (advertise:port, advertise:port).</summary>
        static void SetLocalId(string advertise)
        {
            if (string.IsNullOrEmpty(advertise)) return;
            try
            {
                Type fuckNet = NetConfig.FindGameType("FuckNet");
                Type idType = NetConfig.FindGameType("FuckNetID");
                if (fuckNet == null || idType == null) return;
                int port = GetPeerPort();
                object id = MakeId(advertise, port);
                if (id == null) return;

                var field = fuckNet.GetField("_fuckNetID",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
                if (field == null) field = fuckNet.GetField("_fuckNetID", AnyStatic);
                if (field != null) field.SetValue(null, id);
            }
            catch (Exception) { }
        }

        static object MakeId(string hostOrIp, int port)
        {
            try
            {
                IPAddress address = Resolve(hostOrIp);
                if (address == null) return null;
                Type idType = NetConfig.FindGameType("FuckNetID");
                if (idType == null) return null;
                var ctor = idType.GetConstructor(new Type[] { typeof(IPEndPoint), typeof(IPEndPoint) });
                if (ctor == null) return null;
                IPEndPoint endpoint = new IPEndPoint(address, port);
                return ctor.Invoke(new object[] { endpoint, endpoint });
            }
            catch (Exception) { return null; }
        }

        static IPAddress Resolve(string hostOrIp)
        {
            try
            {
                IPAddress parsed;
                if (IPAddress.TryParse(hostOrIp, out parsed)) return parsed;
                IPHostEntry entry = Dns.GetHostEntry(hostOrIp);
                for (int i = 0; i < entry.AddressList.Length; i++)
                    if (entry.AddressList[i].AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                        return entry.AddressList[i];
            }
            catch (Exception) { }
            return null;
        }

        static object NewLobby(int id, string hostName, string gameName, object[] members)
        {
            return NewLobby(id, hostName, gameName, members, string.Empty, 4);
        }

        static object NewLobby(int id, string hostName, string gameName, object[] members, string password, int capacity)
        {
            Type lobbyType = NetConfig.FindGameType("FuckNetLobby");
            if (lobbyType == null) return null;
            object lobby = Activator.CreateInstance(lobbyType);
            SetInstanceField(lobby, "id", id);
            SetInstanceField(lobby, "HostName", hostName);
            SetInstanceField(lobby, "GameName", gameName);
            SetInstanceField(lobby, "Password", password ?? string.Empty);
            SetInstanceField(lobby, "gameMode", "Campaign");
            SetInstanceField(lobby, "campaignName", "VIETNAM");
            SetInstanceField(lobby, "VersAppendage", StaticIntText("VersionNumber", "networkVersion", "1000"));
            SetInstanceField(lobby, "Version", StaticInt("VersionNumber", "version", 0));
            SetInstanceField(lobby, "capacity", capacity >= 1 && capacity <= 4 ? capacity : 4);
            SetInstanceField(lobby, "returnToWorldMap", false);
            SetInstanceField(lobby, "invalidInfo", false);
            SetInstanceField(lobby, "CurrentSceneName", "newJoin");

            object membersObject = NetConfig.Field(lobby, "members");
            IList list = membersObject as IList;
            int count = 0;
            if (list != null)
            {
                for (int i = 0; i < members.Length; i++)
                    if (members[i] != null) { list.Add(members[i]); count++; }
            }
            SetFieldAny(lobby, "_playerCount", count);   // RoomInfo.HasSpace / OpenSlots
            return lobby;
        }

        static void SetInstanceField(object target, string name, object value)
        {
            if (target == null) return;
            var field = target.GetType().GetField(name,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
            if (field != null) field.SetValue(target, value);
        }

        static void SetFieldAny(object target, string name, object value)
        {
            if (target == null) return;
            for (Type type = target.GetType(); type != null; type = type.BaseType)
            {
                var field = type.GetField(name,
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
                    | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly);
                if (field != null) { field.SetValue(target, value); return; }
            }
        }

        static string HostIpOf(object id)
        {
            try
            {
                if (id == null) return null;
                IPEndPoint endpoint = NetConfig.Property(id, "LocalEndpoint") as IPEndPoint;
                if (endpoint != null && endpoint.Address != null) return endpoint.Address.ToString();
                string text = id.ToString();
                int colon = text.IndexOf(':');
                if (colon > 0) return text.Substring(0, colon);
            }
            catch (Exception) { }
            return null;
        }

        static object StaticMember(Type type, string name)
        {
            if (type == null) return null;
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var field = type.GetField(name, flags);
            if (field != null) return field.GetValue(null);
            var property = type.GetProperty(name, flags);
            if (property != null && property.CanRead) return property.GetValue(null, null);
            return null;
        }

        static string ConnectText(string name)
        {
            try { return StaticMember(NetConfig.FindGameType("Connect"), name) as string; }
            catch (Exception) { return null; }
        }

        static int ConnectNumber(string name, int fallback)
        {
            try
            {
                object value = StaticMember(NetConfig.FindGameType("Connect"), name);
                if (value is int) return (int)value;
            }
            catch (Exception) { }
            return fallback;
        }

        static int StaticInt(string typeName, string member, int fallback)
        {
            try
            {
                object value = StaticMember(NetConfig.FindGameType(typeName), member);
                if (value is int) return (int)value;
            }
            catch (Exception) { }
            return fallback;
        }

        static string StaticIntText(string typeName, string member, string fallback)
        {
            int value = StaticInt(typeName, member, int.MinValue);
            return value == int.MinValue ? fallback : value.ToString();
        }

        static object PrivateField(object target, string name)
        {
            if (target == null) return null;
            var field = target.GetType().GetField(name,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            return field == null ? null : field.GetValue(target);
        }

        static void InvokeProtected(object layer, string methodName, params object[] args)
        {
            if (layer == null) return;
            Type baseType = NetConfig.FindGameType("ConnectionLayer");
            if (baseType == null) return;
            var method = baseType.GetMethod(methodName, AnyInstance);
            if (method == null) throw new MissingMethodException("ConnectionLayer." + methodName);
            method.Invoke(layer, args);
        }

        static void InvokePlayerHasJoinedMatch(object id)
        {
            try
            {
                Type baseType = NetConfig.FindGameType("ConnectionLayer");
                if (baseType == null) return;
                var method = baseType.GetMethod("PlayerHasJoinedMatch", AnyStatic);
                if (method != null) method.Invoke(null, new object[] { id });
            }
            catch (Exception) { }
        }

        static void InvokeDirectHandshake(object layer)
        {
            try
            {
                if (layer == null) return;
                object targetOthers = null;
                Type pidType = NetConfig.FindGameType("PID");
                if (pidType != null)
                {
                    var f = pidType.GetField("TargetOthers", AnyStatic);
                    if (f != null) targetOthers = f.GetValue(null);
                }
                if (targetOthers == null) return;
                var m = layer.GetType().GetMethod("InitiateHandshakeForConnection", AnyInstance);
                if (m != null) m.Invoke(layer, new object[] { targetOthers });
            }
            catch (Exception) { }
        }

        static void InvokeRequestAllPlayerData()
        {
            try
            {
                Type hc = NetConfig.FindGameType("HeroController");
                Type pidType = NetConfig.FindGameType("PID");
                if (hc == null || pidType == null) return;
                var targetField = pidType.GetField("TargetOthers", AnyStatic);
                object targetOthers = targetField != null ? targetField.GetValue(null) : null;
                if (targetOthers == null) return;
                var m = hc.GetMethod("RequestAllPlayerData", AnyStatic);
                if (m != null) m.Invoke(null, new object[] { targetOthers, true });
            }
            catch (Exception) { }
        }

        static void InvokeSendFirstContact(object id)
        {
            try
            {
                Type layerType = NetConfig.FindGameType("FuckNetLayer");
                if (layerType == null) return;
                var method = layerType.GetMethod("SendFirstContactByte", AnyStatic);
                if (method != null) method.Invoke(null, new object[] { id });
            }
            catch (Exception) { }
        }

        static string Unwrap(Exception e)
        {
            while (e is System.Reflection.TargetInvocationException && e.InnerException != null) e = e.InnerException;
            return e.GetType().Name + ": " + e.Message;
        }
    }
}
