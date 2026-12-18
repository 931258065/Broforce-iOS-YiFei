using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using Lidgren.Network;

// Protocol smoke test for the standalone matchmaking/relay server.
//
// It drives exactly the messages a real Broforce client sends (see
// build/multiplayer_plan.md §2.6):
//
//   A: LobbyCreateRequest -> ResponseWithPublicIP + LobbyCreateResponse
//       RPC MatchMaking.SetMatchData -> LobbyDataUpdate
//   B: LobbylistRequest   -> ResponseWithPublicIP + LobbylistResponse
//       RPC MatchMaking.RequestLobbyJoin -> LobbyJoinResponse +
//            PlayerHasJoinedNotification on both A and B
//   A: MatchMakingServerRequest(ReceiveRelayMessageFromClient) -> forwarded to B
//
// Raw Lidgren NetPeers are used instead of FuckNetLayer because the point is the
// server protocol, not the client UI. Each message is serialized with the game's
// own TypeSerializer, so the wire format is identical to the real client.

internal static class TestClient
{
    static string host = "127.0.0.1";
    static int port = 10007;
    static int failures;
    static int checks;

    static int Main(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--host":
                    if (i + 1 < args.Length) host = args[++i];
                    break;
                case "--port":
                    if (i + 1 >= args.Length || !int.TryParse(args[++i], out port))
                    {
                        Console.Error.WriteLine("invalid --port");
                        return 2;
                    }
                    break;
                case "--help":
                case "-h":
                    Console.WriteLine("usage: TestClient.exe [--host 127.0.0.1] [--port 10007]");
                    return 0;
                default:
                    Console.Error.WriteLine("unknown argument: " + args[i]);
                    return 2;
            }
        }

        // Keep the game's TypeSerializer on the plain-.NET path: its AOT pre-generation
        // calls UnityEngine.Application.platform, which does not exist outside Unity.
        Utils.IsRunningInsideOfUnity = false;

        Console.WriteLine("[test] server " + host + ":" + port);
        NetPeer peerA, peerB;
        NetConnection connA, connB;
        try
        {
            peerA = Connect("A", out connA);
            peerB = Connect("B", out connB);
        }
        catch (Exception e)
        {
            Console.WriteLine("RESULT: FAIL (connect: " + e.Message + ")");
            return 1;
        }

        FuckNetID idA = MakeId(peerA.Port);
        FuckNetID idB = MakeId(peerB.Port);

        // ---- A: create a lobby -------------------------------------------------
        SendRequest(connA, Request(MatchMakingServerRequest.RequestType.LobbyCreateRequest, idA, null));
        List<MatchMakingServerRequest> aStart = Collect(peerA, 2500);
        MatchMakingServerRequest publicIp = Find(aStart, MatchMakingServerRequest.RequestType.ResponseWithPublicIP);
        MatchMakingServerRequest created = Find(aStart, MatchMakingServerRequest.RequestType.LobbyCreateResponse);
        Check("A receives ResponseWithPublicIP", publicIp != null && publicIp.releventID != null);
        Check("A receives LobbyCreateResponse", created != null && created.lobby != null);
        int lobbyId = created != null && created.lobby != null ? created.lobby.id : -1;

        // ---- A: fill in lobby data (normally Room.RefreshInfo on the host) ----
        FuckNetLobby hostLobby = new FuckNetLobby();
        hostLobby.id = lobbyId;
        hostLobby.members.Add(idA);
        hostLobby.GameName = "MPTEST";
        hostLobby.HostName = "HOST-A";
        hostLobby.campaignName = "Default";
        hostLobby.gameMode = "Campaign";
        hostLobby.levelNumber = 3;
        hostLobby.VersAppendage = "1000";
        hostLobby.CurrentSceneName = "TestScene";
        SendRpc(connA, "SetMatchData", typeof(MatchMaking),
            new Type[] { typeof(FuckNetLobby) }, new object[] { hostLobby });

        List<MatchMakingServerRequest> aUpdate = Collect(peerA, 2000);
        MatchMakingServerRequest update = Find(aUpdate, MatchMakingServerRequest.RequestType.LobbyDataUpdate);
        Check("A receives LobbyDataUpdate after SetMatchData",
            update != null && update.lobby != null && update.lobby.GameName == "MPTEST");

        // ---- B: list lobbies ---------------------------------------------------
        SendRequest(connB, Request(MatchMakingServerRequest.RequestType.LobbylistRequest, idB, null));
        List<MatchMakingServerRequest> bStart = Collect(peerB, 2500);
        Check("B receives ResponseWithPublicIP",
            Find(bStart, MatchMakingServerRequest.RequestType.ResponseWithPublicIP) != null);
        MatchMakingServerRequest list = Find(bStart, MatchMakingServerRequest.RequestType.LobbylistResponse);
        Check("B receives LobbylistResponse", list != null && list.lobbyList != null && list.lobbyList.Length == 1);

        FuckNetLobby joinedLobby = list != null && list.lobbyList != null && list.lobbyList.Length > 0
            ? list.lobbyList[0] : hostLobby;
        Check("listed lobby carries host data",
            joinedLobby.GameName == "MPTEST" && joinedLobby.members.Count == 1);

        // ---- B: join the lobby (uses an RPC, not LobbyJoinRequest) -------------
        SendRpc(connB, "RequestLobbyJoin", typeof(MatchMaking),
            new Type[] { typeof(FuckNetID), typeof(FuckNetLobby) },
            new object[] { idB, joinedLobby });

        List<MatchMakingServerRequest> bJoin = Collect(peerB, 3000);
        MatchMakingServerRequest joinResponse = Find(bJoin, MatchMakingServerRequest.RequestType.LobbyJoinResponse);
        MatchMakingServerRequest bNotice = Find(bJoin, MatchMakingServerRequest.RequestType.PlayerHasJoinedNotification);
        Check("B receives LobbyJoinResponse with 2 members",
            joinResponse != null && joinResponse.lobby != null && joinResponse.lobby.members.Count == 2);
        Check("B receives PlayerHasJoinedNotification", bNotice != null);

        List<MatchMakingServerRequest> aNotice = Collect(peerA, 2000);
        MatchMakingServerRequest aJoined = Find(aNotice, MatchMakingServerRequest.RequestType.PlayerHasJoinedNotification);
        Check("A receives PlayerHasJoinedNotification",
            aJoined != null && aJoined.lobby != null && aJoined.lobby.members.Count == 2);

        // ---- relay: A asks the server to forward an opaque payload to B --------
        FuckNetLobby relayedLobby = new FuckNetLobby();
        relayedLobby.id = lobbyId;
        relayedLobby.GameName = "RELAY";
        relayedLobby.members.Add(idA);
        MatchMakingServerRequest inner = new MatchMakingServerRequest();
        inner.type = MatchMakingServerRequest.RequestType.LobbyDataUpdate;
        inner.lobby = relayedLobby;
        byte[] innerBytes = TypeSerializer.ObjectToByteArray(inner);

        MatchMakingServerRequest relay = new MatchMakingServerRequest();
        relay.type = MatchMakingServerRequest.RequestType.ReceiveRelayMessageFromClient;
        relay.sender = idA;
        relay.releventID = idB;
        relay.byteData = innerBytes;
        SendRequest(connA, relay);

        List<MatchMakingServerRequest> bRelay = Collect(peerB, 3000);
        MatchMakingServerRequest relayed = Find(bRelay, MatchMakingServerRequest.RequestType.LobbyDataUpdate);
        Check("B receives relayed LobbyDataUpdate",
            relayed != null && relayed.lobby != null && relayed.lobby.GameName == "RELAY");

        // ---- report ------------------------------------------------------------
        Console.WriteLine("[test] checks=" + checks + " failures=" + failures);
        if (failures == 0)
        {
            Console.WriteLine("RESULT: PASS");
            return 0;
        }
        Console.WriteLine("RESULT: FAIL (" + failures + " of " + checks + " checks failed)");
        return 1;
    }

    static NetPeer Connect(string name, out NetConnection connection)
    {
        NetPeerConfiguration config = new NetPeerConfiguration("game");
        config.AcceptIncomingConnections = true;
        config.EnableMessageType(NetIncomingMessageType.Data);
        config.EnableMessageType(NetIncomingMessageType.UnconnectedData);
        config.EnableMessageType(NetIncomingMessageType.NatIntroductionSuccess);
        config.MaximumHandshakeAttempts = 3;
        config.Port = 0;
        NetPeer peer = new NetPeer(config);
        peer.Start();

        IPAddress address;
        if (!IPAddress.TryParse(host, out address))
        {
            IPHostEntry entry = Dns.GetHostEntry(host);
            address = IPAddress.Loopback;
            for (int i = 0; i < entry.AddressList.Length; i++)
                if (entry.AddressList[i].AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                    address = entry.AddressList[i];
        }
        connection = peer.Connect(new IPEndPoint(address, port));

        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && connection.Status != NetConnectionStatus.Connected)
        {
            Drain(peer, null);
            Thread.Sleep(10);
        }
        if (connection.Status != NetConnectionStatus.Connected)
            throw new Exception(name + " could not connect (status " + connection.Status + ")");
        Console.WriteLine("[test] " + name + " connected from udp/" + peer.Port);
        return peer;
    }

    static FuckNetID MakeId(int udpPort)
    {
        IPEndPoint endpoint = new IPEndPoint(IPAddress.Loopback, udpPort);
        return new FuckNetID(endpoint, endpoint);
    }

    static MatchMakingServerRequest Request(MatchMakingServerRequest.RequestType type,
        FuckNetID sender, FuckNetLobby lobby)
    {
        MatchMakingServerRequest request = new MatchMakingServerRequest();
        request.type = type;
        request.sender = sender;
        request.lobby = lobby;
        return request;
    }

    static void SendRequest(NetConnection connection, MatchMakingServerRequest request)
    {
        byte[] bytes = TypeSerializer.ObjectToByteArray(request);
        NetOutgoingMessage message = connection.Peer.CreateMessage();
        message.Write(bytes);
        connection.SendMessage(message, NetDeliveryMethod.ReliableOrdered, 0);
    }

    static void SendRpc(NetConnection connection, string method, Type declaringType,
        Type[] parameterTypes, object[] parameters)
    {
        StaticRPCObject rpc = new StaticRPCObject();
        rpc.methodName = method;
        rpc.classType = declaringType;
        rpc.sessionID = SID.IgnoreID;
        rpc.parametersasBytes = TypeSerializer.SerializeParameterList(parameterTypes, parameters);
        rpc.messageInfo = new MessageInfo(PID.MatchMakingServer, 0.0);

        UnityStream stream = new UnityStream();
        stream.Serialize(rpc);
        byte[] bytes = stream.ByteArray;
        NetOutgoingMessage message = connection.Peer.CreateMessage();
        message.Write(bytes);
        connection.SendMessage(message, NetDeliveryMethod.ReliableOrdered, 0);
    }

    static MatchMakingServerRequest Find(List<MatchMakingServerRequest> messages,
        MatchMakingServerRequest.RequestType type)
    {
        for (int i = 0; i < messages.Count; i++)
            if (messages[i].type == type) return messages[i];
        return null;
    }

    static List<MatchMakingServerRequest> Collect(NetPeer peer, int milliseconds)
    {
        List<MatchMakingServerRequest> messages = new List<MatchMakingServerRequest>();
        int steps = System.Math.Max(1, milliseconds / 10);
        for (int i = 0; i < steps; i++)
        {
            Drain(peer, messages);
            Thread.Sleep(10);
        }
        return messages;
    }

    static void Drain(NetPeer peer, List<MatchMakingServerRequest> messages)
    {
        NetIncomingMessage message;
        while ((message = peer.ReadMessage()) != null)
        {
            if (message.MessageType == NetIncomingMessageType.Data
                || message.MessageType == NetIncomingMessageType.UnconnectedData)
            {
                byte[] bytes = message.ReadBytes(message.LengthBytes);
                if (messages != null)
                {
                    try
                    {
                        object parsed = TypeSerializer.BytesToObject(bytes);
                        MatchMakingServerRequest request = parsed as MatchMakingServerRequest;
                        if (request != null) messages.Add(request);
                        else if (parsed != null)
                            Console.WriteLine("[test]   (ignored " + parsed.GetType().Name + ")");
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine("[test]   (unparsed " + bytes.Length + "B: " + e.GetType().Name + ")");
                    }
                }
            }
            peer.Recycle(message);
        }
    }

    static void Check(string name, bool ok)
    {
        checks++;
        if (ok) Console.WriteLine("CHECK " + name + ": OK");
        else { failures++; Console.WriteLine("CHECK " + name + ": FAIL"); }
    }
}
