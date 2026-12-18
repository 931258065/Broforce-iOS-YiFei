using System;
using System.Collections.Generic;
using System.Net;
using System.Reflection;
using System.Threading;

// Standalone Broforce matchmaking + relay server.
//
// This program does NOT reimplement the Broforce protocol. It loads the game's own
// Assembly-CSharp.dll and runs the server-side code that already exists there:
//
//   FuckNet.netClient (Lidgren NetPeer on MatchMaking.PORT)
//     -> FuckNet.IncomingClientMessageHandler / FuckNet.ProcessRequest
//     -> MatchMaking.RequestLobbyCreate / RequestLobbyJoin / SetMatchData / LeaveLobby
//     -> MatchMakingServerRequest (LobbyCreateResponse, LobbylistResponse, ...)
//     -> ReceiveRelayMessageFromClient -> peer.Send(byteData, target)
//
// That is exactly the protocol documented in build/multiplayer_plan.md §2.6.
//
// Build with ./build.sh, run with ./run.sh. See README.md.

internal static class Matchmaker
{
    static volatile bool running = true;
    static bool verbose;
    static string advertisedAddress = "127.0.0.1";
    static int port = 10007;
    static string lastLobbySignature = "";

    static int Main(string[] args)
    {
        if (!ParseArgs(args)) return 0;
        if (!Boot()) return 2;

        AppDomain.CurrentDomain.ProcessExit += delegate { running = false; };
        Console.CancelKeyPress += delegate(object sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            running = false;
        };

        Log("server up; port=" + port + " advertised=" + advertisedAddress
            + " pid=" + System.Diagnostics.Process.GetCurrentProcess().Id
            + " (ctrl-c to stop)");

        int lastLobbyDump = 0;
        while (running)
        {
            try
            {
                FuckNet.ProcessNetworkState();
                MatchMaking.Update();

                // Server-side game logic is RPC driven (join / leave / lobby data).
                RPCObject rpc;
                while ((rpc = ConnectionLayer.RecieveNext()) != null)
                {
                    Log("execute RPC " + rpc.methodName);
                    try { rpc.Execute(); }
                    catch (Exception e) { Log("RPC " + rpc.methodName + " failed: " + e.Message); }
                }

                if (Environment.TickCount - lastLobbyDump > 2000)
                {
                    lastLobbyDump = Environment.TickCount;
                    DumpLobbiesIfChanged();
                }
            }
            catch (Exception e)
            {
                Log("loop error: " + e.GetType().Name + ": " + e.Message);
            }
            Thread.Sleep(10);
        }

        Log("shutting down");
        try { FuckNet.ShutDown(); } catch (Exception) { }
        return 0;
    }

    static bool ParseArgs(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--port":
                    if (i + 1 >= args.Length || !int.TryParse(args[++i], out port) || port <= 0 || port > 65535)
                    {
                        Console.Error.WriteLine("invalid --port");
                        return false;
                    }
                    break;
                case "--address":
                    if (i + 1 >= args.Length) { Console.Error.WriteLine("--address needs a value"); return false; }
                    advertisedAddress = args[++i];
                    break;
                case "--verbose":
                    verbose = true;
                    break;
                case "--help":
                case "-h":
                    Console.WriteLine("usage: run.sh [--port N] [--address IP] [--verbose]");
                    Console.WriteLine("  --port N      UDP port to listen on (default 10007)");
                    Console.WriteLine("  --address IP  address clients use to reach this machine");
                    Console.WriteLine("                (Tailscale 100.x or LAN 192.168.x; default 127.0.0.1)");
                    Console.WriteLine("  --verbose     log every received control message");
                    return false;
                default:
                    Console.Error.WriteLine("unknown argument: " + args[i]);
                    return false;
            }
        }
        if (port != 10007)
            Log("note: non-default port " + port + " must match the clients' MatchMakingAddress port");
        return true;
    }

    static bool Boot()
    {
        // 1) Leave Unity's lifecycle: no Application.* / Time.* / DebugConfig.txt.
        var utilsType = typeof(Utils);
        var inside = utilsType.GetField("IsRunningInsideOfUnity",
            BindingFlags.Public | BindingFlags.Static);
        if (inside != null) inside.SetValue(null, false);

        // DebugConfig.PortForward defaults to true; TwoWayPeer would then enable UPnP,
        // which is unnecessary on a server and can throw while binding.
        SetStaticField(typeof(DebugConfig), "portForward", false);
        SetStaticField(typeof(DebugConfig), "useRelayServer", false);

        // 2) Put FuckNet into server mode and give it its identity.
        //    (FuckNet.Init() is intentionally not used: it overwrites the server ID
        //     with the local machine address; see multiplayer_plan.md §2.3.)
        MatchMaking.PORT = port;
        FuckNet.IsMatchmakingServer = true;
        FuckNet.IsRelayServer = true;

        string localIp = "127.0.0.1";
        FuckNet._fuckNetID = new FuckNetID(
            new IPEndPoint(IPAddress.Parse(localIp), port),
            new IPEndPoint(ResolveAddress(advertisedAddress), port));

        // 3) Create the two-way peer on the matchmaking port. The getter wires
        //    OnReceiveBytes to FuckNet.IncomingClientMessageHandler for us; we wrap
        //    it so the server log shows the control-plane messages it receives.
        TwoWayPeer peer;
        try { peer = FuckNet.netClient; }
        catch (Exception e) { Console.Error.WriteLine("mp: cannot create netClient: " + e); return false; }

        if (peer == null || peer.peer == null)
        {
            Console.Error.WriteLine("mp: cannot bind UDP " + port + " (is another server already running?)");
            return false;
        }

        TwoWayPeer.TwoWayPeerEvent gameHandler = FuckNet.IncomingClientMessageHandler;
        peer.OnReceiveBytes = delegate(byte[] bytes, IPEndPoint sender, TwoWayPeer p)
        {
            LogIncoming(bytes, sender);
            gameHandler(bytes, sender, p);
        };

        // 4) Start the game's own server lobby logic (wires the data-pipe timeout).
        MatchMaking.Initialize();

        Log("listening on udp/" + peer.peer.Port);
        return true;
    }

    static void SetStaticField(Type type, string name, object value)
    {
        var field = type.GetField(name, BindingFlags.NonPublic | BindingFlags.Static);
        if (field != null) field.SetValue(null, value);
    }

    static IPAddress ResolveAddress(string hostOrIp)
    {
        if (string.IsNullOrEmpty(hostOrIp) || hostOrIp == "0.0.0.0") return IPAddress.Loopback;
        IPAddress parsed;
        if (IPAddress.TryParse(hostOrIp, out parsed))
        {
            if (parsed.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                throw new ArgumentException("only IPv4 is supported: " + hostOrIp);
            return parsed;
        }
        IPHostEntry entry = Dns.GetHostEntry(hostOrIp.Trim());
        for (int i = 0; i < entry.AddressList.Length; i++)
            if (entry.AddressList[i].AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                return entry.AddressList[i];
        throw new ArgumentException("cannot resolve IPv4 address: " + hostOrIp);
    }

    static void LogIncoming(byte[] bytes, IPEndPoint sender)
    {
        try
        {
            object obj = TypeSerializer.BytesToObject(bytes);
            var request = obj as MatchMakingServerRequest;
            if (request != null)
            {
                string extra = "";
                if (request.releventID != null) extra += " target=" + request.releventID;
                if (request.byteData != null) extra += " payload=" + request.byteData.Length + "B";
                if (request.lobby != null) extra += " lobby=" + request.lobby.id;
                if (request.lobbyList != null) extra += " lobbies=" + request.lobbyList.Length;
                Log("<- " + sender + " " + request.type + extra);
                return;
            }
            var rpc = obj as RPCObject;
            if (rpc != null)
            {
                Log("<- " + sender + " RPC " + rpc.methodName);
                return;
            }
            var id = obj as FuckNetID;
            if (id != null)
            {
                Log("<- " + sender + " first-contact " + id);
                return;
            }
            if (verbose && obj != null) Log("<- " + sender + " " + obj.GetType().Name);
        }
        catch (Exception e)
        {
            if (verbose) Log("<- " + sender + " unparsed " + bytes.Length + "B (" + e.GetType().Name + ")");
        }
    }

    static void DumpLobbiesIfChanged()
    {
        var lobbies = MatchMaking.lobbies;
        var signature = "";
        for (int i = 0; i < lobbies.Count; i++)
            signature += lobbies[i].id + ":" + lobbies[i].members.Count + ";";
        if (signature == lastLobbySignature) return;
        lastLobbySignature = signature;

        if (lobbies.Count == 0)
        {
            Log("lobbies: none");
            return;
        }
        for (int i = 0; i < lobbies.Count; i++)
        {
            var lobby = lobbies[i];
            Log("lobby id=" + lobby.id + " name='" + lobby.GameName + "' members="
                + lobby.members.Count + "/" + lobby.Capacity + " scene='" + lobby.CurrentSceneName + "'");
        }
    }

    static void Log(string message)
    {
        Console.WriteLine("[mp] " + message);
        Console.Out.Flush();
    }
}
