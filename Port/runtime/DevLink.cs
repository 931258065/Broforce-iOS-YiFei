using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using UnityEngine;

namespace BroforceAndroid
{
    /// <summary>
    /// Debug link to the Mac. The phone's app container cannot be pulled from this iOS
    /// version (installation lookup fails over USB, house_arrest drops over Wi-Fi) and
    /// Unity's log never reaches the system log, so the port reports everything through
    /// this socket instead: log lines, one-second status, screenshots captured by the
    /// game itself, plus a few commands (pause/resume/dump) so the Mac can drive tests.
    ///
    /// The connection is made by the game: it dials the Mac below every few seconds until
    /// it gets through. Listening on the phone would need an inbound connection from the
    /// LAN, which iOS refuses until the local-network prompt is accepted - dialing out
    /// gives the same prompt but is not blocked while it is pending.
    /// </summary>
    public sealed class DevLink : MonoBehaviour
    {
        [DllImport("__Internal")]
        static extern void UnitySetKeyState(int key, int state);

        // The Mac running Scripts/devlink.py.
        static readonly string MacHost = System.Environment.GetEnvironmentVariable("BROFORCE_MAC_HOST") ?? "192.168.1.100";
        const int MacPort = 9997;
        // Kept as a fallback for a Wi-Fi network without the Mac: the beacon tells the
        // Mac this phone's address so it can dial in on CommandPort.
        const int BeaconPort = 9999;
        const int CommandPort = 9998;

        static DevLink instance;
        static readonly Queue<string> outgoing = new Queue<string>();
        static readonly Queue<string> incoming = new Queue<string>();
        static readonly object outgoingLock = new object();
        static readonly object incomingLock = new object();
        static readonly object writeLock = new object();

        static volatile string state = "off";
        public static string State { get { return state; } }

        volatile bool running = true;
        volatile bool connected;
        TcpListener listener;
        NetworkStream activeStream;
        StreamWriter activeWriter;
        bool capturing;

        public static void Send(string line)
        {
            if (instance == null || line == null) return;
            lock (outgoingLock)
            {
                if (outgoing.Count > 500) outgoing.Dequeue();
                outgoing.Enqueue(line);
            }
        }

        void Awake()
        {
            instance = this;
            Application.logMessageReceived += OnLog;
            var dial = new Thread(DialLoop);
            dial.IsBackground = true;
            dial.Start();
            state = "dialing";
        }

        void OnApplicationQuit()
        {
            running = false;
        }

        void OnDestroy()
        {
            Application.logMessageReceived -= OnLog;
            running = false;
            try { if (listener != null) listener.Stop(); } catch { }
        }

        void OnLog(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Log) Send("LOG " + condition);
            else Send("LOG!" + type + " " + condition);
        }

        /// <summary>Dials the Mac until it answers, then serves the stream there.</summary>
        void DialLoop()
        {
            while (running)
            {
                if (connected)
                {
                    Thread.Sleep(200);
                    continue;
                }
                TcpClient client = null;
                try
                {
                    client = new TcpClient();
                    IAsyncResult pending = client.BeginConnect(MacHost, MacPort, null, null);
                    if (!pending.AsyncWaitHandle.WaitOne(2000))
                    {
                        client.Close();
                        state = "no-mac";
                        Thread.Sleep(2500);
                        continue;
                    }
                    client.EndConnect(pending);
                    client.NoDelay = true;
                    state = "up";
                    Serve(client);
                }
                catch (Exception e)
                {
                    state = "dial-err:" + e.GetType().Name;
                    try { if (client != null) client.Close(); } catch { }
                    Thread.Sleep(2500);
                }
            }
        }

        /// <summary>Streams the log to one connection until it drops.</summary>
        void Serve(TcpClient client)
        {
            NetworkStream stream = null;
            try
            {
                stream = client.GetStream();
                var writer = new StreamWriter(stream, new UTF8Encoding(false));
                writer.AutoFlush = true;
                lock (writeLock)
                {
                    activeStream = stream;
                    activeWriter = writer;
                }
                writer.WriteLine("HELLO Broforce " + Application.unityVersion
                    + " scene=" + Application.loadedLevelName + " screen=" + Screen.width + "x" + Screen.height);

                var readerThread = new Thread(delegate ()
                {
                    try
                    {
                        var reader = new StreamReader(stream, Encoding.UTF8);
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            lock (incomingLock) incoming.Enqueue(line.Trim());
                        }
                    }
                    catch (Exception) { }
                    connected = false;
                });
                readerThread.IsBackground = true;
                readerThread.Start();

                connected = true;
                state = "connected";
                while (running && connected)
                {
                    string line = null;
                    lock (outgoingLock)
                    {
                        if (outgoing.Count > 0) line = outgoing.Dequeue();
                    }
                    if (line == null)
                    {
                        Thread.Sleep(25);
                        continue;
                    }
                    try { writer.WriteLine(line); }
                    catch (Exception) { break; }
                }
            }
            catch (Exception e)
            {
                state = "stream-err:" + e.GetType().Name;
            }
            finally
            {
                connected = false;
                state = "dropped";
                lock (writeLock)
                {
                    activeStream = null;
                    activeWriter = null;
                }
                try { client.Close(); } catch { }
            }
        }

        void WriteLine(string line)
        {
            lock (writeLock)
            {
                if (activeWriter == null) return;
                try { activeWriter.WriteLine(line); }
                catch (Exception) { activeStream = null; activeWriter = null; }
            }
        }

        void WriteBytes(byte[] header, byte[] body)
        {
            lock (writeLock)
            {
                if (activeStream == null) return;
                try
                {
                    activeStream.Write(header, 0, header.Length);
                    activeStream.Write(body, 0, body.Length);
                    activeStream.Flush();
                }
                catch (Exception)
                {
                    activeStream = null;
                    activeWriter = null;
                }
            }
        }

        void Update()
        {
            while (true)
            {
                string command = null;
                lock (incomingLock)
                {
                    if (incoming.Count > 0) command = incoming.Dequeue();
                }
                if (command == null) break;
                if (command.Length == 0) continue;
                Execute(command);
            }
        }

        void Execute(string command)
        {
            try { ExecuteInner(command); }
            catch (System.Exception e) { Send("CMDFAIL " + command + " : " + e.GetType().Name + " " + e.Message); }
        }

        void ExecuteInner(string command)
        {
            string[] parts = command.Split(' ');
            string name = parts[0].ToLowerInvariant();
            if (name == "ping") Send("PONG " + Time.realtimeSinceStartup.ToString("F1"));
            else if (name == "shot") StartCoroutine(Capture());
            else if (name == "esc" || name == "pause") StartCoroutine(PressKey((int)KeyCode.Escape, 120));
            else if (name == "resume") StartCoroutine(PressKey((int)KeyCode.Return, 120));
            else if (name == "key" && parts.Length >= 2)
            {
                int code;
                int ms = 120;
                if (!int.TryParse(parts[1], out code)) return;
                if (parts.Length >= 3) int.TryParse(parts[2], out ms);
                StartCoroutine(PressKey(code, ms));
            }
            else if (name == "map")
            {
                Send("MAPDIAG " + Hooks.MapDiag());
            }
            else if (name == "state")
            {
                Send("STATE scene=" + Application.loadedLevelName
                    + " timeScale=" + Time.timeScale.ToString("F2")
                    + " screen=" + Screen.width + "x" + Screen.height
                    + " overlay=" + (FindObjectOfType<TouchControls>() != null ? "active" : "missing")
                    + " devlink=" + state
                    + " touches=" + Input.touchCount);
            }
            else if (name == "dump") DumpScene();
            else if (name == "meshdiag") MeshDiag(null);
            else if (name == "find") MeshDiag(parts.Length > 1 ? parts[1] : null);
            else if (name == "cams") DumpCameras();
            else if (name == "shaders") DumpShaders();
            else if (name == "probe") Probe(parts);
            else if (name == "panel") ModPanel.DebugCommand(parts.Length > 1 ? string.Join(" ", parts, 1, parts.Length - 1) : "state");
            else if (name == "layout") TouchControls.EditMode = !TouchControls.EditMode;
            else if (name == "cheat" && parts.Length >= 2) CheatCommand(parts);
            else if (name == "whites") ReportWhites();
            else if (name == "sprites") ReportSprites(parts.Length > 1 ? parts[1] : null);
            else if (name == "heroes") Send("HEROES " + ModPanel.DebugHeroNames());
            else if (name == "hero" && parts.Length > 1) ModPanel.DebugSwitchHero(parts[1]);
            else if (name == "badshader") ReportBadShaders();
            else if (name == "resolve") Send(ModPanel.DebugResolve());
            else if (name == "jump" && parts.Length > 2) ModPanel.DebugJump(parts[1], parts[2]);
            else if (name == "nulltex") ReportNullTextures();
            else if (name == "legacy")
            {
                float value;
                if (!float.TryParse(parts.Length > 1 ? parts[1] : "0", out value)) value = 0f;
                Shader.SetGlobalFloat("_LegacyTint", value);
                Send("LEGACY " + (value > 0.5f ? "old tint*alpha formula" : "new texture-alpha formula"));
            }
            else if (name == "net") NetCommand(parts);
        }

        /// <summary>
        /// Networking diagnostics and the device-side direct-connect test hooks:
        ///   net state                              config + layer/room/peer status
        ///   net host [advertiseIp]                 create a local direct room (NetDirect.Host)
        ///   net rooms                               list discovered LAN rooms (NetDirect.DiscoverRooms)
        ///   net join &lt;hostIp&gt; [port] [advIp]      join a host (NetDirect.Join)
        ///   net stop                               leave/close (NetDirect.Stop)
        ///   net direct &lt;advertiseIp&gt; [port]        persist direct advertise/port
        ///   net cache | net addr &lt;serverIp&gt; [port] legacy matchmaking-server fallback
        /// The ModPanel 联机 page calls the same NetDirect API directly.
        /// </summary>
        void NetCommand(string[] parts)
        {
            string sub = parts.Length > 1 ? parts[1].ToLowerInvariant() : "state";
            if (sub == "diag")
            {
                Send("NETDIAG " + Hooks.NetDiag());
                return;
            }
            if (sub == "state")
            {
                Send("NET " + NetConfig.StateDescription());
                Send("NETD " + NetDirect.State());
                return;
            }
            if (sub == "host")
            {
                string advertise = parts.Length >= 3 ? parts[2] : null;
                string room = parts.Length >= 4 ? parts[3] : null;
                Send("NETD " + NetDirect.Host(room, advertise));
                return;
            }
            if (sub == "ip")
            {
                Send("NET ip " + LanDiscovery.LocalAddressSummary());
                return;
            }
            if (sub == "status")
            {
                Send("NET lan " + LanDiscovery.Status());
                return;
            }
            if (sub == "probe" && parts.Length >= 3)
            {
                int probePort = parts.Length >= 4 ? 47777 : 47777;
                if (parts.Length >= 4) int.TryParse(parts[3], out probePort);
                Send("NET " + LanDiscovery.Probe(parts[2], probePort));
                return;
            }
            if (sub == "rooms" || sub == "scan")
            {
                LanRoom[] rooms = NetDirect.DiscoverRooms();
                Send("NETD rooms=" + rooms.Length);
                for (int i = 0; i < rooms.Length; i++)
                    Send("NETD room " + rooms[i].Name + " " + rooms[i].IP + ":" + rooms[i].Port);
                return;
            }
            if (sub == "join" && parts.Length >= 3)
            {
                int port = NetConfig.DirectPort;
                if (parts.Length >= 4) int.TryParse(parts[3], out port);
                Send("NETD " + NetDirect.Join(parts[2], port,
                    parts.Length >= 5 ? parts[4] : null));
                return;
            }
            if (sub == "stop")
            {
                Send("NETD " + NetDirect.Stop());
                return;
            }
            if (sub == "retry")
            {
                Send("NETD " + Hooks.DebugRetry());
                return;
            }
            if (sub == "hostapi")
            {
                string room = parts.Length >= 3 ? string.Join(" ", parts, 2, parts.Length - 2) : null;
                Send("NETD " + NetDirect.OfficialHost(room));
                return;
            }
            if (sub == "list")
            {
                NetDirect.RequestLobbyList();
                Send("NETD lobby list requested (watch LOBBYLIST / net lobbies)");
                return;
            }
            if (sub == "lobbies")
            {
                Send("LOBBYLIST " + NetDirect.OfficialLobbyList());
                return;
            }
            if (sub == "joinlobby" && parts.Length >= 3)
            {
                int jlPort = NetConfig.DirectPort;
                if (parts.Length >= 4) int.TryParse(parts[3], out jlPort);
                Send("NETD " + NetDirect.JoinLobbyAt(parts[2], jlPort));
                return;
            }
            if (sub == "direct" && parts.Length >= 3)
            {
                // net direct <advertiseIp> [port]
                int port = NetConfig.DirectPort;
                if (parts.Length >= 4) int.TryParse(parts[3], out port);
                NetConfig.SetDirect(true, port, parts[2]);
                Send("NETD direct advertise=" + NetConfig.DirectAdvertiseIP + " port=" + NetConfig.DirectPort
                    + " (restart or call net host/join)");
                return;
            }
            if (sub == "cache")
            {
                NetConfig.ResetCache();
                Send("NET cache cleared addr=" + NetConfig.MatchmakingAddress + ":" + NetConfig.MatchmakingPort);
                return;
            }
            if (sub == "addr" && parts.Length >= 3)
            {
                int port = NetConfig.MatchmakingPort;
                if (parts.Length >= 4) int.TryParse(parts[3], out port);
                NetConfig.SetAddress(parts[2], port);
                Send("NET addr=" + NetConfig.MatchmakingAddress + ":" + NetConfig.MatchmakingPort
                    + " (re-enter the ONLINE flow; server id cache cleared)");
                return;
            }
            Send("NET usage: net state | net host [advertiseIp] [roomName] | net hostapi [roomName] | net rooms | net join <hostIp> [port] [advertiseIp] | net list | net lobbies | net joinlobby <hostIp> [port] | net retry"
                + " | net stop | net direct <advertiseIp> [port] | net cache | net addr <serverIp> [port]");
        }

        IEnumerator PressKey(int key, int milliseconds)
        {
            UnitySetKeyState(key, 1);
            float until = Time.realtimeSinceStartup + milliseconds / 1000f;
            while (Time.realtimeSinceStartup < until) yield return null;
            UnitySetKeyState(key, 0);
            Send("KEY " + key + " released");
        }

        void DumpCameras()
        {
            Camera[] cameras = Camera.allCameras;
            for (int i = 0; i < cameras.Length; i++)
            {
                Camera c = cameras[i];
                var names = new StringBuilder();
                MonoBehaviour[] scripts = c.GetComponents<MonoBehaviour>();
                for (int j = 0; j < scripts.Length; j++)
                    if (scripts[j] != null) names.Append(scripts[j].GetType().Name).Append(' ');
                Send("CAM '" + c.name + "' depth=" + c.depth + " ortho=" + c.orthographic + "/" + c.orthographicSize
                    + " rect=" + c.rect + " px=" + c.pixelRect + " pos=" + c.transform.position
                    + " clear=" + c.clearFlags + " bg=" + c.backgroundColor
                    + " aspect=" + c.aspect
                    + " rt=" + (c.targetTexture != null ? c.targetTexture.width + "x" + c.targetTexture.height : "none")
                    + " scripts=[" + names.ToString().Trim() + "]");
            }
            Send("CAMEND " + cameras.Length);
        }

        void DumpShaders()
        {
            Renderer[] all = FindObjectsOfType<Renderer>();
            var counts = new Dictionary<string, int>();
            var sample = new Dictionary<string, string>();
            for (int i = 0; i < all.Length; i++)
            {
                Renderer r = all[i];
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                Material m = r.sharedMaterial;
                string key = m != null && m.shader != null ? m.shader.name : "none";
                int count;
                counts.TryGetValue(key, out count);
                counts[key] = count + 1;
                if (!sample.ContainsKey(key)) sample[key] = FullName(r.transform);
            }
            foreach (KeyValuePair<string, int> pair in counts)
                Send("SHADER " + pair.Value + "x '" + pair.Key + "' e.g. " + sample[pair.Key]);
            Send("SHADEREND " + all.Length);
        }

        static readonly string[] ProbeShaders =
        {
            "Unlit/Depth Cutout With ColouredImage",
            "Unlit/Depth Cutout With Image",
            "Unlit/Depth Cutout Zwrite Off",
            "Sprites/Default",
            "Unlit/Transparent",
        };

        void Probe(string[] parts)
        {
            string what = parts.Length > 1 ? parts[1].ToLowerInvariant() : "list";
            if (what == "list")
            {
                for (int i = 0; i < ProbeShaders.Length; i++)
                    Send("PROBE " + i + " " + ProbeShaders[i]);
                Send("PROBEEND");
                return;
            }
            if (what == "shader" && parts.Length > 2)
            {
                int index;
                if (!int.TryParse(parts[2], out index))
                {
                    ApplyProbeShader(ProbeShaders[0]);
                    return;
                }
                ApplyProbeShader(ProbeShaders[Mathf.Clamp(index, 0, ProbeShaders.Length - 1)]);
                return;
            }
            if (what == "lift" && parts.Length > 2)
            {
                float dy;
                if (!float.TryParse(parts[2], out dy)) dy = 0f;
                ApplyLift(dy);
                return;
            }
            Send("PROBE usage: probe list|shader <n>|lift <pixels>");
        }

        void ApplyProbeShader(string name)
        {
            Shader shader = Shader.Find(name);
            if (shader == null)
            {
                Send("PROBE missing shader '" + name + "'");
                return;
            }
            int count = 0;
            Renderer[] all = FindObjectsOfType<Renderer>();
            for (int i = 0; i < all.Length; i++)
            {
                Material m = all[i].sharedMaterial;
                if (m == null || m.shader == null) continue;
                bool known = false;
                for (int j = 0; j < ProbeShaders.Length; j++)
                    if (m.shader.name == ProbeShaders[j]) known = true;
                if (!known) continue;
                m.shader = shader;
                count++;
            }
            Send("PROBE shader '" + name + "' on " + count + " material(s)");
        }

        /// <summary>Shifts the sprite nearest the camera up/down by changing SpriteSM.offset.</summary>
        void ApplyLift(float dy)
        {
            Camera cam = Camera.main;
            Vector3 focus = cam != null ? cam.transform.position : Vector3.zero;
            MonoBehaviour target = null;
            float best = float.MaxValue;
            MonoBehaviour[] scripts = FindObjectsOfType<MonoBehaviour>();
            for (int i = 0; i < scripts.Length; i++)
            {
                MonoBehaviour mb = scripts[i];
                if (mb == null || mb.GetType().Name != "SpriteSM") continue;
                float d = Vector3.Distance(mb.transform.position, focus);
                if (d < best) { best = d; target = mb; }
            }
            if (target == null)
            {
                Send("PROBE no SpriteSM");
                return;
            }
            Type type = target.GetType();
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.NonPublic;
            var offsetField = type.GetField("offset", flags);
            if (offsetField == null)
            {
                Send("PROBE no offset field");
                return;
            }
            Vector3 offset = (Vector3)offsetField.GetValue(target);
            if (!liftInitialised)
            {
                liftOriginal = offset;
                liftInitialised = true;
            }
            offset.y = liftOriginal.y + dy;
            offsetField.SetValue(target, offset);
            var setSize = type.GetMethod("SetSize", new[] { typeof(float), typeof(float) });
            var width = type.GetField("width", flags);
            var height = type.GetField("height", flags);
            if (setSize != null && width != null && height != null)
                setSize.Invoke(target, new object[] { width.GetValue(target), height.GetValue(target) });
            Send("PROBE lift " + dy + " on '" + FullName(target.transform) + "' offset.y=" + offset.y);
        }

        static bool liftInitialised;
        static Vector3 liftOriginal;

        /// <summary>List SpriteBase/SpriteSM objects matching a name substring with their
        /// material/texture/UV data — used to debug invisible sprites (e.g. bridge ropes).</summary>
        void ReportSprites(string match)
        {
            try
            {
                System.Type spriteBase = null;
                foreach (System.Reflection.Assembly asm in System.AppDomain.CurrentDomain.GetAssemblies())
                {
                    try { spriteBase = asm.GetType("SpriteBase", false); } catch (Exception) { spriteBase = null; }
                    if (spriteBase != null) break;
                }
                if (spriteBase == null) { Send("SPRITES no SpriteBase"); return; }
                UnityEngine.Object[] all = FindObjectsOfType(spriteBase);
                System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                int n = 0;
                for (int i = 0; i < all.Length && n < 40; i++)
                {
                    MonoBehaviour mb = all[i] as MonoBehaviour;
                    if (mb == null) continue;
                    string path = FullName(mb.transform);
                    if (!string.IsNullOrEmpty(match) && path.IndexOf(match, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    Renderer r = mb.GetComponent<Renderer>();
                    Material m = r != null ? r.sharedMaterial : null;
                    Texture tex = m != null ? m.mainTexture : null;
                    string uv = "?";
                    var uvr = spriteBase.GetField("uvRect", flags);
                    if (uvr != null)
                    {
                        object v = uvr.GetValue(mb);
                        if (v is Rect) { Rect q = (Rect)v; uv = q.x.ToString("F3") + "," + q.y.ToString("F3") + " " + q.width.ToString("F3") + "x" + q.height.ToString("F3"); }
                    }
                    string puv = "?";
                    var puvf = spriteBase.GetField("pixelsPerUV", flags);
                    if (puvf != null)
                    {
                        object v = puvf.GetValue(mb);
                        if (v is Vector2) { Vector2 q = (Vector2)v; puv = q.x.ToString("F0") + "x" + q.y.ToString("F0"); }
                    }
                    Send("SPRITE '" + path + "' [" + mb.GetType().Name + "] active=" + mb.gameObject.activeInHierarchy
                        + " ren=" + (r != null && r.enabled) + " mat='" + (m != null ? m.name : "null")
                        + "' shader='" + (m != null && m.shader != null ? m.shader.name : "null")
                        + "' tex='" + (tex != null ? tex.name + " " + tex.width + "x" + tex.height : "null")
                        + "' puv=" + puv + " uv=" + uv);
                    n++;
                }
                Send("SPRITES " + n + " of " + all.Length + " match='" + (match ?? "*") + "'");
            }
            catch (Exception e) { Send("SPRITES fail " + e.GetType().Name + " " + e.Message); }
        }

        void ReportWhites()
        {
            Renderer[] all = FindObjectsOfType<Renderer>();
            int n = 0;
            for (int i = 0; i < all.Length; i++)
            {
                Renderer r = all[i];
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                Material m = r.sharedMaterial;
                if (m == null) continue;
                Texture tex = m.mainTexture;
                string tn = tex != null ? tex.name.ToLowerInvariant() : "null";
                string path = FullName(r.transform);
                string pn = path.ToLowerInvariant();
                bool interesting = tex == null
                    || tn.Contains("white") || tn.Contains("blob") || tn.Contains("glow") || tn.Contains("flash")
                    || pn.Contains("bubble") || pn.Contains("alien") || pn.Contains("spark");
                if (!interesting) continue;
                float dist = Vector3.Distance(r.bounds.center, Camera.main != null ? Camera.main.transform.position : Vector3.zero);
                if (dist > 60f) continue;
                Send("WHITE '" + path + "' mat='" + m.name + "' shader='" + (m.shader != null ? m.shader.name : "null") + "' tex='" + tn + "' col=" + m.color + " scale=" + r.transform.lossyScale.x.ToString("F1"));
                if (++n >= 30) break;
            }
            Send("WHITEEND " + n + " of " + all.Length);
        }

        void CheatCommand(string[] parts)
        {
            string sub = parts[1].ToLowerInvariant();
            if (sub == "flex" && parts.Length >= 3)
            {
                int p = 0; int.TryParse(parts[2], out p);
                Hooks.flexPower = p; Hooks.flexKeep = true; Hooks.GiveFlex(p);
                Send("CHEAT flex=" + p + " keep=true");
            }
            else if (sub == "flexall")
            {
                Hooks.flexAll = !Hooks.flexAll;
                Send("CHEAT flexAll=" + Hooks.flexAll);
            }
            else if (sub == "crate" && parts.Length >= 3)
            {
                Hooks.SpawnCrate(parts[2]);
            }
            else if (sub == "summon" && parts.Length >= 3)
            {
                if (parts[2] == "tank") Hooks.CheatSummonTank(); else Hooks.CheatSummonMech();
            }
            else if (sub == "health")
            {
                Hooks.infiniteHealth = !Hooks.infiniteHealth;
                Send("CHEAT infiniteHealth=" + Hooks.infiniteHealth);
            }
            else if (sub == "ts" && parts.Length >= 3)
            {
                float v = 1f; float.TryParse(parts[2], out v);
                PortSettings.Instance.timeScale = v; PortSettings.Instance.Save();
                Send("CHEAT timeScale=" + v);
            }
            else if (sub == "fps")
            {
                PortSettings.Instance.showFps = !PortSettings.Instance.showFps; PortSettings.Instance.Save();
                Send("CHEAT showFps=" + PortSettings.Instance.showFps);
            }
            else Send("CHEAT usage: flex|flexall|crate|summon|health|ts|fps");
        }

        void ReportBadShaders()
        {
            Renderer[] all = FindObjectsOfType<Renderer>();
            int bad = 0;
            for (int i = 0; i < all.Length; i++)
            {
                Renderer r = all[i];
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                Material m = r.sharedMaterial;
                if (m == null) { Send("BADSHADER nullmat '" + FullName(r.transform) + "'"); bad++; continue; }
                Shader sh = m.shader;
                string n = sh != null ? sh.name : "null";
                if (sh == null || n.IndexOf("InternalError", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Send("BADSHADER '" + FullName(r.transform) + "' mat='" + m.name + "' shader='" + n + "'");
                    bad++;
                }
            }
            Send("BADSHADEREND " + bad + " of " + all.Length);
        }

        void ReportNullTextures()
        {
            Renderer[] all = FindObjectsOfType<Renderer>();
            int bad = 0;
            for (int i = 0; i < all.Length; i++)
            {
                Renderer r = all[i];
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                Material m = r.sharedMaterial;
                if (m == null) continue;
                if (m.mainTexture == null)
                {
                    Send("NULLTEX '" + FullName(r.transform) + "' mat='" + m.name + "'");
                    bad++;
                }
            }
            Send("NULLTEXEND " + bad + " of " + all.Length);
        }

        void DumpScene()
        {
            Send("DUMP scene=" + Application.loadedLevelName + " screen=" + Screen.width + "x" + Screen.height
                + " t=" + Time.time.ToString("F1") + " scale=" + Time.timeScale.ToString("F2"));
            Camera cam = Camera.main;
            Vector3 focus = cam != null ? cam.transform.position : Vector3.zero;
            MeshRenderer[] all = FindObjectsOfType<MeshRenderer>();
            var near = new List<MeshRenderer>();
            var far = new List<float>();
            for (int i = 0; i < all.Length; i++)
            {
                MeshRenderer r = all[i];
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                float d = Vector3.Distance(r.bounds.center, focus);
                int slot = near.Count;
                for (int j = 0; j < far.Count; j++) if (d < far[j]) { slot = j; break; }
                if (slot >= 18) continue;
                near.Insert(slot, r);
                far.Insert(slot, d);
                if (near.Count > 18) { near.RemoveAt(near.Count - 1); far.RemoveAt(far.Count - 1); }
            }
            for (int i = 0; i < near.Count; i++) Describe(near[i], far[i]);
            Send("DUMPEND " + all.Length);
        }

        static System.Type sbType;
        static System.Reflection.FieldInfo sbMeshField;
        static System.Reflection.FieldInfo sbUvRectField;
        static bool sbResolved;

        /// <summary>
        /// Diagnostic: for every SpriteBase-derived instance, compare the 4 mesh identities
        /// (MeshFilter.sharedMesh, MeshFilter.mesh, the game's own SpriteBase.mesh field, and
        /// the active Renderer type) plus the live mesh.uv. This tells us whether the fixer is
        /// writing to a mesh that is NOT the one being rendered — which would explain why
        /// uvRect is correct but some sprites (body, flagpole) still sample one texel while
        /// others (flag, gun) look right.
        /// </summary>
        void MeshDiag(string nameFilter)
        {
            if (!sbResolved)
            {
                foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
                {
                    System.Type t = null;
                    try { t = asm.GetType("SpriteBase", false); } catch { t = null; }
                    if (t == null) continue;
                    sbType = t;
                    var flags = System.Reflection.BindingFlags.Instance
                        | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                    sbMeshField = t.GetField("mesh", flags);
                    sbUvRectField = t.GetField("uvRect", flags);
                    break;
                }
                sbResolved = true;
            }
            if (sbType == null) { Send("MESHDIAG spriteBase=MISSING"); return; }

            Camera cam = Camera.main;
            Vector3 focus = cam != null ? cam.transform.position : Vector3.zero;
            UnityEngine.Object[] all = FindObjectsOfType(sbType);
            // Sort by distance to camera, nearest first, cap output.
            var items = new List<System.Collections.Generic.KeyValuePair<float, MonoBehaviour>>();
            for (int i = 0; i < all.Length; i++)
            {
                MonoBehaviour mb = all[i] as MonoBehaviour;
                if (mb == null) continue;
                if (nameFilter != null && FullName(mb.transform).IndexOf(nameFilter, System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                float d = Vector3.Distance(mb.transform.position, focus);
                items.Add(new System.Collections.Generic.KeyValuePair<float, MonoBehaviour>(d, mb));
            }
            items.Sort((a, b) => a.Key.CompareTo(b.Key));
            Send("MESHDIAG total=" + items.Count + " scene=" + Application.loadedLevelName
                + (nameFilter != null ? " filter='" + nameFilter + "'" : ""));
            int cap = System.Math.Min(items.Count, 60);
            for (int i = 0; i < cap; i++)
            {
                MonoBehaviour mb = items[i].Value;
                GameObject go = mb.gameObject;
                var sb = new StringBuilder();
                sb.Append("M '").Append(FullName(mb.transform)).Append("' type=").Append(mb.GetType().Name);
                Renderer rr = go.GetComponent<Renderer>();
                sb.Append(" rtype=").Append(rr != null ? rr.GetType().Name : "none");
                sb.Append(" en=").Append(rr != null && rr.enabled ? 1 : 0);
                sb.Append(" act=").Append(go.activeInHierarchy ? 1 : 0);
                sb.Append(" vis=").Append(rr != null && rr.isVisible ? 1 : 0);
                sb.Append(" scale=").Append(mb.transform.lossyScale);
                sb.Append(" lpos=").Append(mb.transform.localPosition);
                if (rr != null && rr.sharedMaterial != null)
                {
                    sb.Append(" mat='").Append(rr.sharedMaterial.name).Append("' shader='")
                      .Append(rr.sharedMaterial.shader != null ? rr.sharedMaterial.shader.name : "-").Append("'");
                    Texture tex = rr.sharedMaterial.HasProperty("_MainTex") ? rr.sharedMaterial.mainTexture : null;
                    Texture2D tex2 = tex as Texture2D;
                    sb.Append(" tex='").Append(tex != null ? tex.name : "-").Append("' ")
                      .Append(tex != null ? tex.width + "x" + tex.height : "0x0")
                      .Append("/").Append(tex2 != null ? tex2.format.ToString() : "-");
                    if (rr.sharedMaterial.HasProperty("_Color"))
                        sb.Append(" mcol=").Append(rr.sharedMaterial.GetColor("_Color"));
                    if (rr.sharedMaterial.HasProperty("_TintColor"))
                        sb.Append(" tint=").Append(rr.sharedMaterial.GetColor("_TintColor"));
                }
                MeshFilter filter = go.GetComponent<MeshFilter>();
                int smId = -1, fId = -1;
                Mesh sharedM = null;
                if (filter != null)
                {
                    sharedM = filter.sharedMesh;
                    if (sharedM != null) smId = sharedM.GetInstanceID();
                    // NEVER read filter.mesh here: its getter instantiates a copy and repoints
                    // the renderer at that copy, freezing the sprite — the fixer keeps writing
                    // sharedMesh while the renderer draws the detached copy. That single read
                    // was itself corrupting rendering on every meshdiag run.
                }
                if (sbMeshField != null)
                {
                    Mesh fm = sbMeshField.GetValue(mb) as Mesh;
                    if (fm != null) fId = fm.GetInstanceID();
                }
                sb.Append(" sm=").Append(smId).Append(" field=").Append(fId);
                sb.Append(" same=").Append(smId == fId ? "Y" : "N");
                if (sharedM != null)
                {
                    Vector2[] uvs = sharedM.uv;
                    sb.Append(" v=").Append(sharedM.vertexCount).Append(" uvLen=").Append(uvs.Length);
                    for (int k = 0; k < 4 && k < uvs.Length; k++)
                        sb.Append(" uv").Append(k).Append("=(").Append(uvs[k].x.ToString("F3")).Append(',').Append(uvs[k].y.ToString("F3")).Append(')');
                    Vector3[] vv = sharedM.vertices;
                    for (int k = 0; k < 4 && k < vv.Length; k++)
                        sb.Append(" p").Append(k).Append("=(").Append(vv[k].x.ToString("F1")).Append(',').Append(vv[k].y.ToString("F1")).Append(',').Append(vv[k].z.ToString("F1")).Append(')');
                    Color32[] cols = sharedM.colors32;
                    sb.Append(" col0=").Append(cols.Length > 0 ? cols[0].ToString() : "-");
                    sb.Append(" uv2Len=").Append(sharedM.uv2.Length);
                }
                else sb.Append(" v=0 NO_MESH");
                if (sbUvRectField != null)
                {
                    object raw = sbUvRectField.GetValue(mb);
                    if (raw is Rect)
                    {
                        Rect r = (Rect)raw;
                        sb.Append(" uvRect=(").Append(r.x.ToString("F3")).Append(',').Append(r.y.ToString("F3"))
                          .Append(',').Append(r.width.ToString("F3")).Append(',').Append(r.height.ToString("F3")).Append(')');
                    }
                }
                // pixelsPerUV vs the material texture size: a mismatch means the game computed
                // uvRect against a stale texture (RecalcTexture did not run) -> wrong sampling.
                const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Instance
                    | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                System.Reflection.FieldInfo puvF = sbType.GetField("pixelsPerUV", F);
                if (puvF != null)
                {
                    object p = puvF.GetValue(mb);
                    if (p is Vector2) sb.Append(" puv=(").Append(((Vector2)p).x.ToString("F1")).Append(',').Append(((Vector2)p).y.ToString("F1")).Append(')');
                }
                System.Type inst = mb.GetType();
                System.Reflection.FieldInfo llpF = inst.GetField("lowerLeftPixel", F);
                if (llpF != null)
                {
                    object p = llpF.GetValue(mb);
                    if (p is Vector2) sb.Append(" llp=(").Append(((Vector2)p).x.ToString("F1")).Append(',').Append(((Vector2)p).y.ToString("F1")).Append(')');
                }
                System.Reflection.FieldInfo pdF = inst.GetField("pixelDimensions", F);
                if (pdF != null)
                {
                    object p = pdF.GetValue(mb);
                    if (p is Vector2) sb.Append(" pdim=(").Append(((Vector2)p).x.ToString("F1")).Append(',').Append(((Vector2)p).y.ToString("F1")).Append(')');
                }
                Send(sb.ToString());
            }
            Send("MESHDIAGEND shown=" + cap + " total=" + items.Count);
        }

        void Describe(MeshRenderer r, float distance)
        {
            var sb = new StringBuilder();
            sb.Append("R '").Append(FullName(r.transform)).Append("' d=").Append(distance.ToString("F1"))
              .Append(" pos=").Append(r.transform.position)
              .Append(" scale=").Append(r.transform.lossyScale)
              .Append(" visible=").Append(r.isVisible);
            Material m = r.sharedMaterial;
            if (m != null)
            {
                Texture t = m.HasProperty("_MainTex") ? m.mainTexture : null;
                Texture2D t2 = t as Texture2D;
                sb.Append(" mat='").Append(m.name).Append("' shader='").Append(m.shader != null ? m.shader.name : "-")
                  .Append("' queue=").Append(m.renderQueue)
                  .Append(" tex=").Append(t != null ? t.name + " " + t.width + "x" + t.height : "none")
                  .Append("/").Append(t2 != null ? t2.format.ToString() : "-");
            }
            MeshFilter filter = r.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh != null)
            {
                Vector3[] verts = mesh.vertices;
                Vector2[] uvs = mesh.uv;
                Vector2 umin = Vector2.zero, umax = Vector2.zero;
                if (uvs.Length > 0)
                {
                    umin = uvs[0]; umax = uvs[0];
                    for (int i = 1; i < uvs.Length; i++)
                    {
                        if (uvs[i].x < umin.x) umin.x = uvs[i].x;
                        if (uvs[i].y < umin.y) umin.y = uvs[i].y;
                        if (uvs[i].x > umax.x) umax.x = uvs[i].x;
                        if (uvs[i].y > umax.y) umax.y = uvs[i].y;
                    }
                }
                sb.Append(" mesh v=").Append(verts.Length)
                  .Append(" bounds=").Append(mesh.bounds.center).Append("/").Append(mesh.bounds.size)
                  .Append(" uv=").Append(umin).Append("..").Append(umax);
                float ymin = float.MaxValue, ymax = float.MinValue;
                for (int i = 0; i < verts.Length; i++)
                {
                    if (verts[i].y < ymin) ymin = verts[i].y;
                    if (verts[i].y > ymax) ymax = verts[i].y;
                }
                Color32[] colors = mesh.colors32;
                sb.Append(" y=").Append(ymin.ToString("F2")).Append("..").Append(ymax.ToString("F2"));
                if (colors.Length > 0) sb.Append(" vcol=").Append(colors[0]);
            }
            AppendSpriteFields(sb, r.gameObject);
            Send(sb.ToString());
        }

        /// <summary>SpriteSM/SpriteBase fields, read by reflection (this assembly has no game reference).</summary>
        static void AppendSpriteFields(StringBuilder sb, GameObject go)
        {
            MonoBehaviour[] scripts = go.GetComponents<MonoBehaviour>();
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.NonPublic;
            string[] wanted = { "offset", "width", "height", "anchor", "plane", "pixelPerfect",
                                "lowerLeftPixel", "uvRect", "bleedCompensation", "autoResize" };
            for (int i = 0; i < scripts.Length; i++)
            {
                MonoBehaviour mb = scripts[i];
                if (mb == null) continue;
                Type type = mb.GetType();
                if (type.Name.IndexOf("Sprite", StringComparison.Ordinal) < 0) continue;
                sb.Append(" ").Append(type.Name).Append("{");
                for (int j = 0; j < wanted.Length; j++)
                {
                    var field = type.GetField(wanted[j], flags);
                    if (field == null) continue;
                    object value = field.GetValue(mb);
                    if (value is Vector2)
                    {
                        Vector2 v = (Vector2)value;
                        sb.Append(wanted[j]).Append("=(").Append(v.x.ToString("F2")).Append(',').Append(v.y.ToString("F2")).Append(") ");
                    }
                    else if (value is Vector3)
                    {
                        Vector3 v = (Vector3)value;
                        sb.Append(wanted[j]).Append("=(").Append(v.x.ToString("F2")).Append(',')
                          .Append(v.y.ToString("F2")).Append(',').Append(v.z.ToString("F2")).Append(") ");
                    }
                    else sb.Append(wanted[j]).Append("=").Append(value).Append(" ");
                }
                sb.Append("}");
            }
        }

        static string FullName(Transform t)
        {
            string text = t.name;
            for (Transform p = t.parent; p != null; p = p.parent) text = p.name + "/" + text;
            return text;
        }

        IEnumerator Capture()
        {
            if (capturing) yield break;
            capturing = true;
            // Wait until the frame has been presented, then read the backbuffer directly.
            // Application.CaptureScreenshot is unreliable here (reflection kept failing with
            // "no file"); ReadPixels + EncodeToPNG needs no file and no extra permissions.
            yield return new WaitForEndOfFrame();

            Texture2D tex = null;
            byte[] bytes = null;
            string failure = null;
            try
            {
                int w = Screen.width, h = Screen.height;
                tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply();
                bytes = EncodePng(tex);
                if (bytes == null) failure = "EncodeToPNG unavailable";
            }
            catch (Exception e) { failure = e.Message; }
            finally { if (tex != null) UnityEngine.Object.Destroy(tex); }
            capturing = false;

            if (bytes == null || bytes.Length == 0)
            {
                Send("SHOTFAIL " + (failure ?? "empty"));
                yield break;
            }
            Send("SHOT " + bytes.Length);
            byte[] header = Encoding.UTF8.GetBytes("SHOTBODY " + bytes.Length + "\n");
            WriteBytes(header, bytes);
        }

        static long FileSize(string path)
        {
            try { return new FileInfo(path).Length; }
            catch (Exception) { return -1; }
        }

        // EncodeToPNG is an extension method in UnityEngine.ImageConversion; this runtime
        // profile does not reference that module at compile time, so bind it via reflection.
        // The module always ships with the player, so this resolves at runtime.
        static byte[] EncodePng(Texture2D tex)
        {
            try
            {
                Type ic = Type.GetType("UnityEngine.ImageConversion, UnityEngine.ImageConversionModule");
                if (ic == null) ic = Type.GetType("UnityEngine.ImageConversion, UnityEngine");
                if (ic == null) ic = typeof(Texture2D).Assembly.GetType("UnityEngine.ImageConversion");
                if (ic == null) return null;
                var m = ic.GetMethod("EncodeToPNG", new[] { typeof(Texture2D) });
                if (m == null) return null;
                return m.Invoke(null, new object[] { tex }) as byte[];
            }
            catch (Exception) { return null; }
        }
    }
}
