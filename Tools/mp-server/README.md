# Broforce matchmaking / relay server (standalone)

> **Updated for the LAN direct-connect build:** the primary multiplayer mode is now
> pure device-to-device (`BroforceAndroid.NetDirect`): the host creates a local room,
> the joiner discovers it with a unicast subnet scan or enters the host IP manually.
> No server is needed. This directory is kept as the **optional fallback**
> (`mode=server` in `net.cfg`) and as the protocol regression test.

A small Mono process that lets Broforce clients use their **native** UDP networking
without the official (dead) matchmaking service. It does **not** reimplement the
Broforce protocol: it loads the original `Assembly-CSharp.dll` from the player's game
installation and runs the server-side code that already exists in the game:

```
FuckNet.netClient (Lidgren NetPeer, UDP 10007)
  → FuckNet.IncomingClientMessageHandler / FuckNet.ProcessRequest
  → MatchMaking.RequestLobbyCreate / RequestLobbyJoin / SetMatchData / LeaveLobby
  → MatchMakingServerRequest (ResponseWithPublicIP / LobbyCreateResponse /
    LobbylistResponse / LobbyJoinResponse / PlayerHasJoinedNotification / ...)
  → ReceiveRelayMessageFromClient → peer.Send(byteData, target)
```

Background and protocol details: `build/multiplayer_plan.md` §2.6/§3.3.

## Requirements

- macOS (the repo's `Tools/UnityPortable` Mono is used automatically).
- The original game files, by default:
  `OriginalGame/Broforce/Broforce_beta_Data/Managed`
  (override with `BROFORCE_MANAGED=/path/to/Managed`).
- No Unity, no Xcode, no iOS SDK involvement.

## Build

```bash
Tools/mp-server/build.sh
```

This copies a clean set of DLLs into `lib/` (Unity engine modules + game assemblies;
`mscorlib`/`System.*` are deliberately excluded) and compiles `build/Matchmaker.exe`
and `build/TestClient.exe`. `lib/` and `build/` are generated, git-ignored.

## Run

```bash
# local / same machine
Tools/mp-server/run.sh --address 127.0.0.1

# iPhone(s) on the same Wi-Fi
Tools/mp-server/run.sh --address <LAN-IP>

# iPhone(s) over Tailscale
Tools/mp-server/run.sh --address 100.x.y.z
```

`--address` is the address the **clients** use to reach this machine; the server puts
it into the `FuckNetID` it advertises (it is used for the public endpoint in
`ResponseWithPublicIP` and for heartbeat matching). The UDP socket itself binds all
interfaces (this Lidgren version has no bind-address option); use the firewall /
Tailscale ACLs to restrict access.

Options:

| option | default | meaning |
|---|---|---|
| `--port N` | 10007 | UDP port. Must match the clients' `MatchMakingAddress` port. |
| `--address IP` | 127.0.0.1 | advertised address (Tailscale 100.x or LAN 192.168.x) |
| `--verbose` | off | also log ignored/unparsed datagrams |

Log lines look like:

```
[mp] listening on udp/10007
[mp] server up; port=10007 advertised=100.x.y.z pid=1234 (ctrl-c to stop)
[mp] <- 127.0.0.1:55859 LobbyCreateRequest
[mp] lobby id=1453178009 name='' members=1/4 scene=''
[mp] <- 127.0.0.1:55859 RPC SetMatchData
[mp] execute RPC SetMatchData
[mp] <- 127.0.0.1:57723 LobbylistRequest
[mp] <- 127.0.0.1:57723 RPC RequestLobbyJoin
[mp] lobby id=1453178009 name='MPTEST' members=2/4 scene='TestScene'
[mp] <- 127.0.0.1:55859 ReceiveRelayMessageFromClient target=... payload=398B
```

## Test

```bash
Tools/mp-server/test.sh       # matchmaking/relay protocol (needs no device)
Tools/mp-server/lan_test.sh   # LAN room discovery (host responder + subnet scanner)
```

It starts a server on a scratch port (`MP_TEST_PORT`, default 10017), runs
`TestClient.exe`, and prints `RESULT: PASS` when all of the following hold:

- A receives `ResponseWithPublicIP` and `LobbyCreateResponse`
- A receives `LobbyDataUpdate` after the `SetMatchData` RPC
- B receives `LobbylistResponse` with the host's encoded lobby data (`MPTEST`)
- B receives `LobbyJoinResponse` with 2 members + `PlayerHasJoinedNotification`
- A receives `PlayerHasJoinedNotification`
- B receives the opaque payload forwarded through `ReceiveRelayMessageFromClient`
- the server log contains the corresponding control-plane evidence

Exit code 0 = PASS, 1 = FAIL. Logs: `build/server.log`, `build/testclient.log`.

## Ports

| socket | port | notes |
|---|---|---|
| server | UDP 10007 | matchmaking **and** relay: clients send relay traffic to `MatchMakingServer:10007` (`FuckNet.SendThroughRelay`) |
| clients | UDP 1050–1059 | chosen by `FuckNet.Init`; incoming connections from the server must be allowed |

UDP 12000 (`RELAY_PORT`) is not needed: the shipped client never connects to it.

## Device side

The client must resolve `matchmaking.broforcegame.com` (or the patched address) to this
machine. Two options:

1. **No app patch:** point the iPhone's DNS (or Tailscale split DNS) at a resolver that
   maps `matchmaking.broforcegame.com` to the server address, then restart the app.
2. **Patched build:** `Port/patcher/Patches.cs` redirects
   `FuckNetID.MatchMakingAddress`/`MatchMakingServer` to `BroforceAndroid.NetConfig`.
   The address is read from (in order) the `BROFORCE_MM_ADDR` environment variable, a
   `net.cfg` file in `Application.persistentDataPath` (`server=...`, `port=...`), or the
   compile-time default. Details in `build/multiplayer_impl_report.md`.

Host/join in the game itself uses the normal menus (`PLAY → ONLINE → HOST` and
`JOIN ONLINE ^`).

## Troubleshooting

| symptom | cause | fix |
|---|---|---|
| `bind failed` / no "listening" line | UDP 10007 already in use | `lsof -nP -iUDP:10007`, stop the other server |
| server starts, no `<--` lines when the phone tries | phone not resolving to this machine, wrong network, firewall/Tailscale ACL | `sudo tcpdump -n -i any udp port 10007`; check DNS/Tailscale |
| clients see each other in the lobby but cannot join a level | client-side networking (first contact / PID / relay) — not this server's protocol | see `build/multiplayer_impl_report.md` device steps |
| `Runtime critical type System.RuntimeType not found` | game's `mscorlib`/`System.dll` leaked into `MONO_PATH` | rebuild with `build.sh` (it creates a clean `lib/`), do not point `MONO_PATH` at the raw Managed folder |
| server stalls | macOS App Nap on a background process | run under `caffeinate -dimsu ...` |
| high CPU / no packets | Unity build/xcodebuild hogging the machine | run the server after the build finishes |

## Notes / limitations

- No authentication: anyone who can reach UDP 10007 can create/join lobbies or use the
  relay. Keep it on a Tailscale tailnet / trusted LAN.
- Lobby state is in memory and disappears with the process.
- The server loads game code that was compiled for Unity 5.x/2017; it runs fine on the
  repo's Mono, but it is not a Unity player. If a future game build changes
  `MatchMaking`/`FuckNet`, rebuild against that build's `Assembly-CSharp.dll`.
- The official matchmaking hostname still resolves but does not answer (see
  `multiplayer_plan.md`). This server exists to replace it.
