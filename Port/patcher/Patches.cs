using Mono.Cecil;
using Mono.Cecil.Cil;

namespace BroforceAndroid.Patcher;

/// <summary>
/// Every change we make to the game's code. Each patch names its target exactly
/// and throws if it can't find it, so a game update can't be silently mis-patched.
/// See docs/adr/0001-patching-strategy.md.
/// </summary>
static class Patches
{
    public static readonly Patch[] All =
    {
        // --- Steam (#6) ---------------------------------------------------------
        // Steamworks.NET P/Invokes into CSteamworks, which doesn't exist on Android:
        // every call throws DllNotFoundException instead of reporting "no Steam".
        new("steam-init", "Assembly-CSharp-firstpass", "Steamworks.SteamAPI", "Init",
            "SteamAPI.Init() returns false",
            ctx => ReturnConstant(ctx.Method, false)),

        new("steam-running", "Assembly-CSharp-firstpass", "Steamworks.SteamAPI", "IsSteamRunning",
            "SteamAPI.IsSteamRunning() returns false",
            ctx => ReturnConstant(ctx.Method, false)),

        new("steam-enabled", "Assembly-CSharp", "SteamController", "IsSteamEnabled",
            "SteamController.IsSteamEnabled() returns false (28 call sites, including saves and language)",
            ctx => ReturnConstant(ctx.Method, false)),

        // --- Saves (#9) ---------------------------------------------------------
        new("save-path", "Assembly-CSharp", "FileIO", "GetPlatformDataPath",
            "FileIO.GetPlatformDataPath(path) resolves under Application.persistentDataPath",
            ctx =>
            {
                var hook = ctx.Hook("GetPlatformDataPath");
                ReplaceBody(ctx.Method, il =>
                {
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Call, hook);
                    il.Emit(OpCodes.Ret);
                });
            }),

        // --- Input (#16) --------------------------------------------------------
        new("rewired-platform", "Assembly-CSharp", "Rewired.InputManager", "DetectPlatform",
            "Rewired.InputManager.DetectPlatform() asks the runtime instead of hardcoding Windows",
            ctx =>
            {
                // Original ends with: this.platform = Platform.Windows (ldarg.0; ldc.i4.1; stfld platform)
                var il = ctx.Method.Body.GetILProcessor();
                var store = ctx.Method.Body.Instructions.LastOrDefault(i =>
                    i.OpCode == OpCodes.Stfld && ((FieldReference)i.Operand).Name == "platform");
                if (store?.Previous is not { } load || load.OpCode != OpCodes.Ldc_I4_1)
                    throw new PatchException("expected 'platform = Platform.Windows' (ldc.i4.1; stfld platform)");
                il.Replace(load, il.Create(OpCodes.Call, ctx.Hook("GetRewiredPlatform")));
            }),

        new("skip-touch", "Assembly-CSharp", "InputReader", "SkipPressed",
            "InputReader.SkipPressed() also returns true on a screen tap, so cutscenes can be skipped by touch",
            ctx =>
            {
                var hook = ctx.Hook("SkipPressedTouch");
                var il = ctx.Method.Body.GetILProcessor();
                var first = ctx.Method.Body.Instructions.First();
                // Prepend: if (Hooks.SkipPressedTouch()) return true;  (original logic preserved)
                il.InsertBefore(first, il.Create(OpCodes.Call, hook));
                il.InsertBefore(first, il.Create(OpCodes.Brfalse_S, first));
                il.InsertBefore(first, il.Create(OpCodes.Ldc_I4_1));
                il.InsertBefore(first, il.Create(OpCodes.Ret));
            }),

        new("infinite-lives", "Assembly-CSharp", "Player", "RemoveLife",
            "Player.RemoveLife() is a no-op while the infinite-lives cheat is enabled",
            ctx =>
            {
                var hook = ctx.Hook("GetInfiniteLives");
                var il = ctx.Method.Body.GetILProcessor();
                var first = ctx.Method.Body.Instructions.First();
                // if (Hooks.GetInfiniteLives()) return;
                il.InsertBefore(first, il.Create(OpCodes.Call, hook));
                il.InsertBefore(first, il.Create(OpCodes.Brfalse_S, first));
                il.InsertBefore(first, il.Create(OpCodes.Ret));
            }),

        new("infinite-fuel", "Assembly-CSharp", "Unit", "GetFuel",
            "Unit.GetFuel() returns 1 while the infinite-fuel cheat is enabled",
            ctx =>
            {
                var hook = ctx.Hook("GetInfiniteFuel");
                var il = ctx.Method.Body.GetILProcessor();
                var first = ctx.Method.Body.Instructions.First();
                il.InsertBefore(first, il.Create(OpCodes.Call, hook));
                il.InsertBefore(first, il.Create(OpCodes.Brfalse_S, first));
                il.InsertBefore(first, il.Create(OpCodes.Ldc_R4, 1f));
                il.InsertBefore(first, il.Create(OpCodes.Ret));
            }),

        new("infinite-fuel-warning", "Assembly-CSharp", "Unit", "GetFuelWarning",
            "Unit.GetFuelWarning() returns false while the infinite-fuel cheat is enabled",
            ctx =>
            {
                var hook = ctx.Hook("GetInfiniteFuel");
                var il = ctx.Method.Body.GetILProcessor();
                var first = ctx.Method.Body.Instructions.First();
                il.InsertBefore(first, il.Create(OpCodes.Call, hook));
                il.InsertBefore(first, il.Create(OpCodes.Brfalse_S, first));
                il.InsertBefore(first, il.Create(OpCodes.Ldc_I4_0));
                il.InsertBefore(first, il.Create(OpCodes.Ret));
            }),

        new("infinite-fuel-mech", "Assembly-CSharp", "MookArmouredGuy", "GetFuel",
            "MookArmouredGuy.GetFuel() (flying mech) returns 1 while infinite fuel is on",
            ctx =>
            {
                var hook = ctx.Hook("GetInfiniteFuel");
                var il = ctx.Method.Body.GetILProcessor();
                var first = ctx.Method.Body.Instructions.First();
                il.InsertBefore(first, il.Create(OpCodes.Call, hook));
                il.InsertBefore(first, il.Create(OpCodes.Brfalse_S, first));
                il.InsertBefore(first, il.Create(OpCodes.Ldc_R4, 1f));
                il.InsertBefore(first, il.Create(OpCodes.Ret));
            }),

        new("infinite-fuel-mech-warning", "Assembly-CSharp", "MookArmouredGuy", "GetFuelWarning",
            "MookArmouredGuy.GetFuelWarning() returns false while infinite fuel is on",
            ctx =>
            {
                var hook = ctx.Hook("GetInfiniteFuel");
                var il = ctx.Method.Body.GetILProcessor();
                var first = ctx.Method.Body.Instructions.First();
                il.InsertBefore(first, il.Create(OpCodes.Call, hook));
                il.InsertBefore(first, il.Create(OpCodes.Brfalse_S, first));
                il.InsertBefore(first, il.Create(OpCodes.Ldc_I4_0));
                il.InsertBefore(first, il.Create(OpCodes.Ret));
            }),

        new("hit-react-invincible", "Assembly-CSharp", "TestVanDammeAnim", "Damage",
            "while infinite health is on, clamp a hero's health to >= 1 after damage so hits still animate but never kill",
            ctx =>
            {
                var hook = ctx.Hook("ClampHealth");
                var il = ctx.Method.Body.GetILProcessor();
                var targets = ctx.Method.Body.Instructions
                    .Where(i => i.OpCode == OpCodes.Stfld && i.Operand is FieldReference f && f.Name == "health")
                    .ToList();
                if (targets.Count == 0) throw new PatchException("health stfld not found in Damage");
                foreach (var stf in targets)
                {
                    var ld = il.Create(OpCodes.Ldarg_0);
                    var call = il.Create(OpCodes.Call, hook);
                    il.InsertAfter(stf, ld);
                    il.InsertAfter(ld, call);
                }
            }),

        new("invincible-no-gib", "Assembly-CSharp", "TestVanDammeAnim", "Gib",
            "while infinite health is on, a player hero skips Gib (fall/crush/out-of-bounds) instead of dying",
            ctx =>
            {
                var hook = ctx.Hook("SkipGibPlayer");
                var il = ctx.Method.Body.GetILProcessor();
                var first = ctx.Method.Body.Instructions[0];
                il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
                il.InsertBefore(first, il.Create(OpCodes.Call, hook));
                il.InsertBefore(first, il.Create(OpCodes.Brfalse, first));
                il.InsertBefore(first, il.Create(OpCodes.Ret));
            }) { ParamCount = 3 },

        new("flex-all-typed", "Assembly-CSharp", "Player", "HasFlexPower",
            "HasFlexPower(PickupType) returns true for all flex powers while flex-all is on",
            ctx =>
            {
                var hook = ctx.Hook("FlexAllows");
                var il = ctx.Method.Body.GetILProcessor();
                var first = ctx.Method.Body.Instructions[0];
                var pickupType = ctx.Method.Parameters[0].ParameterType;
                il.InsertBefore(first, il.Create(OpCodes.Ldarg_1));
                il.InsertBefore(first, il.Create(OpCodes.Box, pickupType));
                il.InsertBefore(first, il.Create(OpCodes.Call, hook));
                il.InsertBefore(first, il.Create(OpCodes.Brfalse_S, first));
                il.InsertBefore(first, il.Create(OpCodes.Ldc_I4_1));
                il.InsertBefore(first, il.Create(OpCodes.Ret));
            }) { ParamCount = 1 },

        new("flex-all-any", "Assembly-CSharp", "Player", "HasFlexPower",
            "HasFlexPower() returns true while flex-all is on",
            ctx =>
            {
                var hook = ctx.Hook("FlexAllActive");
                var il = ctx.Method.Body.GetILProcessor();
                var first = ctx.Method.Body.Instructions[0];
                il.InsertBefore(first, il.Create(OpCodes.Call, hook));
                il.InsertBefore(first, il.Create(OpCodes.Brfalse_S, first));
                il.InsertBefore(first, il.Create(OpCodes.Ldc_I4_1));
                il.InsertBefore(first, il.Create(OpCodes.Ret));
            }) { ParamCount = 0 },

        new("infinite-ammo", "Assembly-CSharp", "TestVanDammeAnim", "get_SpecialAmmo",
            "TestVanDammeAnim.SpecialAmmo getter returns full ammo while the infinite-ammo cheat is enabled",
            ctx =>
            {
                var hook = ctx.Hook("GetInfiniteAmmo");
                var field = ctx.Method.DeclaringType.Fields.Single(f => f.Name == "originalSpecialAmmo");
                var il = ctx.Method.Body.GetILProcessor();
                var first = ctx.Method.Body.Instructions.First();
                // if (Hooks.GetInfiniteAmmo()) return this.originalSpecialAmmo;
                il.InsertBefore(first, il.Create(OpCodes.Call, hook));
                il.InsertBefore(first, il.Create(OpCodes.Brfalse_S, first));
                il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
                il.InsertBefore(first, il.Create(OpCodes.Ldfld, field));
                il.InsertBefore(first, il.Create(OpCodes.Ret));
            }),

        new("cutscene-fit", "Assembly-CSharp", "IntroCutsceneController", "UpdateOrthoSize",
            "IntroCutsceneController camera widened ~20% so cutscene text/art is not cropped at the screen edge",
            ctx =>
            {
                var constant = ctx.Method.Body.Instructions.FirstOrDefault(i =>
                    i.OpCode == OpCodes.Ldc_R4 && (float)i.Operand == 0.8f);
                if (constant == null) throw new PatchException("0.8f ortho constant not found");
                constant.Operand = 0.96f; // 0.8 * 1.2: widen view so the whole cutscene fits
            }),

        // --- Windows-only features (#8) -----------------------------------------
        new("alienfx", "Assembly-CSharp", "AlienFXControllerManaged", "Start",
            "AlienFXControllerManaged.Start() marks LightFX as unsupported instead of calling LightFX.dll",
            ctx =>
            {
                var flag = ctx.Method.DeclaringType.Fields.SingleOrDefault(f => f.Name == "LightFXNotSupportedOnThisMachine")
                    ?? throw new PatchException("field LightFXNotSupportedOnThisMachine not found");
                ReplaceBody(ctx.Method, il =>
                {
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Ldc_I4_1);
                    il.Emit(OpCodes.Stfld, flag);
                    il.Emit(OpCodes.Ret);
                });
            }),

        new("quickcapture", "Assembly-CSharp", "QuickCapture", "LateUpdate",
            "QuickCapture.LateUpdate() does nothing (NatCorder dev capture tool, runs every frame)",
            ctx => ReplaceBody(ctx.Method, il => il.Emit(OpCodes.Ret))),

        // --- Editor-time safety -------------------------------------------------
        new("sprite-mesh", "Assembly-CSharp", "SpriteBase", "Awake",
            "SpriteBase.Awake() only destroys its old mesh while playing (not an asset during builds)",
            ctx =>
            {
                var calls = ctx.Method.Body.Instructions.Where(i =>
                    (i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt)
                    && i.Operand is MethodReference m && m.Name == "DestroyImmediate"
                    && m.DeclaringType.FullName == "UnityEngine.Object" && m.Parameters.Count == 1).ToList();
                if (calls.Count != 1)
                    throw new PatchException($"expected 1 Object.DestroyImmediate(Object) call, found {calls.Count}");
                calls[0].OpCode = OpCodes.Call;
                calls[0].Operand = ctx.Hook("DestroyImmediateAtRuntime");
            }),

        // --- Diagnostics (#14, #17) ---------------------------------------------
        new("startup-log", "Assembly-CSharp", "Startup", "Start",
            "Startup.Start() first logs device, graphics API, save path and joystick names",
            ctx =>
            {
                var il = ctx.Method.Body.GetILProcessor();
                il.InsertBefore(ctx.Method.Body.Instructions[0], il.Create(OpCodes.Call, ctx.Hook("OnStartup")));
            }),

        new("rewired-errors", "Rewired_Core", "Rewired.InputManager_Base", "HandleException",
            "InputManager_Base.HandleException() also writes the exception to Unity's log",
            ctx =>
            {
                // HandleException(ExceptionPoint location, string message, Exception exception)
                if (ctx.Method.Parameters.Count != 3)
                    throw new PatchException($"expected 3 parameters, found {ctx.Method.Parameters.Count}");
                var il = ctx.Method.Body.GetILProcessor();
                var first = ctx.Method.Body.Instructions[0];
                il.InsertBefore(first, il.Create(OpCodes.Ldarg_2));
                il.InsertBefore(first, il.Create(OpCodes.Ldarg_3));
                il.InsertBefore(first, il.Create(OpCodes.Call, ctx.Hook("LogRewiredException")));
            }),

        new("tick-log", "Assembly-CSharp", "Utility.Platforms.Platform", "Update",
            "Platform.Update() calls a 5-second diagnostic log (scene, fader, cameras)",
            ctx =>
            {
                var il = ctx.Method.Body.GetILProcessor();
                il.InsertBefore(ctx.Method.Body.Instructions[0], il.Create(OpCodes.Call, ctx.Hook("Tick")));
            }),

        // --- Graphics (#10, #19) ------------------------------------------------
        // Standard Assets image effects (bloom, vignetting, SSAO, DOF, ...) are too heavy
        // for mobile and their shaders are placeholders. Every one of them calls
        // CheckSupport(needDepth) and disables itself when it returns false.
        new("image-effects", "Assembly-UnityScript-firstpass", "PostEffectsBase", "CheckSupport",
            "PostEffectsBase.CheckSupport(bool) reports unsupported on Android (effects disable themselves)",
            ctx =>
            {
                var notSupported = ctx.Method.DeclaringType.Methods.SingleOrDefault(m => m.Name == "NotSupported" && !m.HasParameters)
                    ?? throw new PatchException("PostEffectsBase.NotSupported() not found");
                var il = ctx.Method.Body.GetILProcessor();
                var original = ctx.Method.Body.Instructions[0];
                // if (!Hooks.ImageEffectsAllowed()) { NotSupported(); return false; }
                il.InsertBefore(original, il.Create(OpCodes.Call, ctx.Hook("ImageEffectsAllowed")));
                il.InsertBefore(original, il.Create(OpCodes.Brtrue, original));
                il.InsertBefore(original, il.Create(OpCodes.Ldarg_0));
                il.InsertBefore(original, il.Create(OpCodes.Callvirt, notSupported));
                il.InsertBefore(original, il.Create(OpCodes.Ldc_I4_0));
                il.InsertBefore(original, il.Create(OpCodes.Ret));
            }) { ParamCount = 1 },

        new("save-thumbnail", "Assembly-CSharp", "SaveSlotsMenu", "SaveDefaultThumbnail",
            "SaveSlotsMenu.SaveDefaultThumbnail() copies the thumbnail via a RenderTexture (works with ETC2)",
            ctx =>
            {
                var ins = ctx.Method.Body.Instructions;
                var get = ins.Where(i => i.Operand is MethodReference m && m.Name == "GetRawTextureData").ToList();
                var load = ins.Where(i => i.Operand is MethodReference m && m.Name == "LoadRawTextureData").ToList();
                if (get.Count != 1 || load.Count != 1)
                    throw new PatchException($"expected one GetRawTextureData and one LoadRawTextureData, found {get.Count}/{load.Count}");
                // Stack before: target, source.GetRawTextureData()  ->  target, source
                get[0].OpCode = OpCodes.Nop;
                get[0].Operand = null;
                load[0].OpCode = OpCodes.Call;
                load[0].Operand = ctx.Hook("CopyTexture");
            }),

        new("amplify-color", "Assembly-CSharp", "AmplifyColorBase", "OnRenderImage",
            "AmplifyColorBase.OnRenderImage() passes the image through on Android (no color grading)",
            ctx => GuardImageEffect(ctx)),

        // An opaque image effect on the world map camera: on GLES it blacks out every
        // opaque object (globe, water, props), leaving only the transparent borders.
        new("ssao", "Assembly-CSharp", "UnityStandardAssets.ImageEffects.ScreenSpaceAmbientObscurance", "OnRenderImage",
            "ScreenSpaceAmbientObscurance.OnRenderImage() passes the image through on Android (no SSAO)",
            ctx => GuardImageEffect(ctx)),

        // --- Networking: point the client at a locally hosted server (#multiplayer) --
        // The official matchmaking host is dead (see build/multiplayer_plan.md §1.2),
        // so FuckNetID.MatchMakingAddress is redirected to BroforceAndroid.NetConfig.
        // That getter is the only place the address is read (both the MatchMakingServer
        // and RelayServer getters read it). The original implementation also returns
        // "localhost" when Connect.RunMatchMakingServer is set and otherwise reads
        // GameSystems.FnServerUrl; both branches are intentionally bypassed: the iOS
        // build cannot write DebugConfig.txt and runs no in-process server.
        new("mp-address", "Assembly-CSharp", "FuckNetID", "get_MatchMakingAddress",
            "FuckNetID.MatchMakingAddress returns BroforceAndroid.NetConfig.MatchmakingAddress()",
            ctx => ReplaceBody(ctx.Method, il =>
            {
                il.Emit(OpCodes.Call, ctx.Hook("MatchMakingAddress"));
                il.Emit(OpCodes.Ret);
            })),

        // Replace the MatchMakingServer getter too: the original resolves "localhost"
        // with NetUtility.Resolve, which can return null on iOS; the resulting exception
        // is swallowed (SRC:10395-10397) and every server bound packet is silently lost.
        // NetConfig builds the same (loopback:port, configured:port) FuckNetID from
        // IPAddress.Loopback + the configured address and caches it. The original
        // private static fields FuckNetID.matchMakingServer / relayServer are unused
        // after this patch; NetConfig.ResetCache() is the new invalidation point.
        new("mp-server-id", "Assembly-CSharp", "FuckNetID", "get_MatchMakingServer",
            "FuckNetID.MatchMakingServer builds (127.0.0.1:port, configured:port) without a localhost DNS lookup",
            ctx =>
            {
                var hook = ctx.Method.Module.ImportReference(ctx.Hook("MatchMakingServerID"));
                ReplaceBody(ctx.Method, il =>
                {
                    il.Emit(OpCodes.Call, hook);
                    il.Emit(OpCodes.Castclass, ctx.Method.ReturnType);
                    il.Emit(OpCodes.Ret);
                });
            }),

        // --- Direct device-to-device mode (no matchmaking server) -------------------
        // Every patch below is a no-op unless BroforceAndroid.NetConfig.DirectMode is
        // true (default; set mode=server in net.cfg to restore the server fallback).
        // The hooks live in BroforceAndroid.Hooks and drive NetDirect via reflection.
        new("mp-direct-init", "Assembly-CSharp", "FuckNet", "Init",
            "FuckNet.Init() in direct mode advertises this device's peer-reachable IP",
            ctx => InsertDirectHook(ctx, "DirectInit", passFirstArg: false)),

        // Clients bind a fixed port (NetConfig.DirectPort, default 1050) so the host can
        // advertise/enter it. Replaces "DebugConfig.Port + new Random().Next(0,10)".
        new("mp-direct-netclient-port", "Assembly-CSharp", "FuckNet", "get_netClient",
            "FuckNet.netClient uses the configured direct UDP port instead of a random one",
            PatchDirectClientPort),

        new("mp-direct-request-punch", "Assembly-CSharp", "FuckNet", "RequestPunch",
            "FuckNet.RequestPunch() does nothing in direct mode (there is no server to punch through)",
            ctx => InsertDirectReturn(ctx)),
        new("mp-direct-set-lobby-data", "Assembly-CSharp", "FuckNet", "SetLobbyData",
            "FuckNet.SetLobbyData() does nothing in direct mode (no lobby server)",
            ctx => InsertDirectReturn(ctx)),
        new("mp-direct-request-list", "Assembly-CSharp", "FuckNet", "RequestLobbyList",
            "FuckNet.RequestLobbyList() in direct mode starts a LAN scan and feeds rooms into the official JOIN list",
            ctx => InsertDirectHook(ctx, "DirectRequestLobbyList", false)) { ParamCount = 0 },
        new("mp-direct-join-lobby", "Assembly-CSharp", "FuckNet", "JoinLobby",
            "FuckNet.JoinLobby(FuckNetLobby) in direct mode joins the LAN host of the selected room",
            ctx => InsertDirectHook(ctx, "DirectJoinLobby", true)) { ParamCount = 1 },
        new("mp-direct-leave-lobby", "Assembly-CSharp", "FuckNet", "LeaveLobby",
            "FuckNet.LeaveLobby() does nothing in direct mode (no lobby server)",
            ctx => InsertDirectReturn(ctx)),
        new("mp-direct-request-create", "Assembly-CSharp", "FuckNet", "RequestLobbyCreate",
            "FuckNet.RequestLobbyCreate() in direct mode creates the room locally via NetDirect",
            ctx => InsertDirectHook(ctx, "DirectCreateLobby", passFirstArg: false)),

        // The transport: a DataPipe starts on relay by default and only tries direct
        // connections after the relay ack. In direct mode it must start direct instead.
        new("mp-direct-datapipe-init", "Assembly-CSharp", "TwoWayPeer/DataPipe", "Init",
            "TwoWayPeer.DataPipe.Init() starts a direct connection instead of the relay",
            PatchDirectDataPipeInit),
        new("mp-direct-datapipe-send", "Assembly-CSharp", "TwoWayPeer/DataPipe", "Send",
            "TwoWayPeer.DataPipe.Send() never sends through the relay in direct mode",
            PatchDirectDataPipeSend),

        // Host side: a joiner's first contact must be added to Room.members and get a
        // PID; the response re-sends the host FuckNetID so both sides see each other.
        new("mp-direct-first-contact", "Assembly-CSharp", "FuckNetLayer", "RecieveFirstContact",
            "FuckNetLayer.RecieveFirstContact() in direct mode registers the peer locally",
            ctx => InsertDirectHook(ctx, "DirectOnFirstContact", passFirstArg: true)),

        // --- Direct-mode sync fixes (handshake / RPC gate / ownership / map state) ---
        // In direct mode there is no lobby server handshake round-trip, so the "has the
        // peer finished its initial sync?" gate drops SetUpHero / state RPCs forever.
        new("mp-direct-rpc-gate", "Assembly-CSharp", "IDWrapper", "get_HaveSentSyncStateToPlayer",
            "in direct mode, do not drop non-admin RPCs before an initial sync state was sent",
            ctx => InsertDirectReturnTrue(ctx)),
        new("mp-direct-handshake-flag", "Assembly-CSharp", "ConnectionLayer", "get_InitialHandshakesRequested",
            "in direct mode, allow the original handshake machinery to run",
            ctx => InsertDirectReturnTrue(ctx)),
        new("mp-direct-rekey", "Assembly-CSharp", "PID", "SetMyID",
            "when direct mode allocates a real PID, re-key the already-created local players/PIDS",
            ctx =>
            {
                var hook = ctx.Hook("OnSetMyID");
                var il = ctx.Method.Body.GetILProcessor();
                var rets = ctx.Method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToList();
                if (rets.Count == 0) throw new PatchException("no ret in PID.SetMyID");
                foreach (var ret in rets)
                {
                    il.InsertBefore(ret, il.Create(OpCodes.Ldarg_0));
                    il.InsertBefore(ret, il.Create(OpCodes.Call, hook));
                }
            }),
        new("mp-direct-gameapply", "Assembly-CSharp", "GameState", "Apply",
            "when a networked GameState is applied in direct mode, reset stale LevelSelectionController state",
            ctx =>
            {
                var il = ctx.Method.Body.GetILProcessor();
                var ins = ctx.Method.Body.Instructions;
                // Run after "instance = this;" so the hook sees the new GameState.
                Instruction anchor = ins[0];
                for (int i = 0; i < ins.Count; i++)
                {
                    if (ins[i].OpCode == OpCodes.Stsfld && ins[i].Operand is FieldReference fr && fr.Name == "instance")
                    {
                        anchor = ins[i];
                        break;
                    }
                }
                il.InsertAfter(anchor, il.Create(OpCodes.Call, ctx.Hook("OnNetworkGameStateApplied")));
            }),
        new("mp-direct-hero-sync", "Assembly-CSharp", "BroBase", "Start",
            "local heroes always join input-state sync (remote players need InputBits to animate)",
            ctx =>
            {
                var il = ctx.Method.Body.GetILProcessor();
                var ins = ctx.Method.Body.Instructions;
                for (int i = 0; i + 1 < ins.Count; i++)
                {
                    var call = ins[i + 1];
                    if ((call.OpCode == OpCodes.Callvirt || call.OpCode == OpCodes.Call)
                        && call.Operand is MethodReference mr && mr.Name == "SetSyncingInternal"
                        && ins[i].OpCode == OpCodes.Ldc_I4_0)
                    {
                        ins[i].OpCode = OpCodes.Ldc_I4_1;
                        break;
                    }
                }
            }),

        // --- diagnostics: who tears the session down? (logged as NETDISC) -----------
        new("dbg-connect-disconnect", "Assembly-CSharp", "Connect", "Disconnect",
            "logs Connect.Disconnect() (and its caller) so direct-mode disconnects can be traced",
            ctx => InsertCallAtStart(ctx, "OnConnectDisconnect")) { ParamCount = 0 },
        new("dbg-layer-leavematch", "Assembly-CSharp", "FuckNetLayer", "LeaveMatch",
            "logs FuckNetLayer.LeaveMatch()",
            ctx => InsertCallAtStart(ctx, "OnLayerLeaveMatch")) { ParamCount = 1 },
        new("dbg-layer-shutdown", "Assembly-CSharp", "FuckNetLayer", "ShutDown",
            "logs FuckNetLayer.ShutDown()",
            ctx => InsertCallAtStart(ctx, "OnLayerShutDown")) { ParamCount = 0 },
    };

    // --- helpers for the multiplayer patches -----------------------------------

    /// <summary>if (Hooks.DirectMode()) return true; at the start of the method.</summary>
    static void InsertDirectReturnTrue(PatchContext ctx)
    {
        var il = ctx.Method.Body.GetILProcessor();
        var first = ctx.Method.Body.Instructions[0];
        il.InsertBefore(first, il.Create(OpCodes.Call, ctx.Hook("DirectMode")));
        il.InsertBefore(first, il.Create(OpCodes.Brfalse, first));
        il.InsertBefore(first, il.Create(OpCodes.Ldc_I4_1));
        il.InsertBefore(first, il.Create(OpCodes.Ret));
    }

    /// <summary>if (Hooks.DirectMode()) return; at the start of the method.</summary>
    static void InsertDirectReturn(PatchContext ctx)
    {
        var il = ctx.Method.Body.GetILProcessor();
        var first = ctx.Method.Body.Instructions[0];
        var ret = il.Create(OpCodes.Ret);
        il.InsertBefore(first, il.Create(OpCodes.Call, ctx.Hook("DirectMode")));
        il.InsertBefore(first, il.Create(OpCodes.Brfalse, first));
        il.InsertBefore(first, ret);
    }

    /// <summary>if (Hooks.DirectMode()) { [ldarg.0;] Hooks.Hook(); return; } at the start.</summary>
    static void InsertDirectHook(PatchContext ctx, string hook, bool passFirstArg)
    {
        var il = ctx.Method.Body.GetILProcessor();
        var first = ctx.Method.Body.Instructions[0];
        il.InsertBefore(first, il.Create(OpCodes.Call, ctx.Hook("DirectMode")));
        il.InsertBefore(first, il.Create(OpCodes.Brfalse, first));
        if (passFirstArg) il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first, il.Create(OpCodes.Call, ctx.Hook(hook)));
        il.InsertBefore(first, il.Create(OpCodes.Ret));
    }

    /// <summary>
    /// DataPipe.Init(): in direct mode set up the heartbeat timer, force useRelay=false
    /// and start connecting. The original body is kept for server mode.
    /// </summary>
    static void PatchDirectDataPipeInit(PatchContext ctx)
    {
        var type = ctx.Method.DeclaringType;
        var peerField = type.Fields.SingleOrDefault(f => f.Name == "peer")
            ?? throw new PatchException("DataPipe.peer not found");
        var heartbeatField = type.Fields.SingleOrDefault(f => f.Name == "lastHeartbeatReceived")
            ?? throw new PatchException("DataPipe.lastHeartbeatReceived not found");
        var relayField = type.Fields.SingleOrDefault(f => f.Name == "useRelay")
            ?? throw new PatchException("DataPipe.useRelay not found");
        var attempt = type.Methods.SingleOrDefault(m => m.Name == "AttemptConnections" && !m.HasParameters)
            ?? throw new PatchException("DataPipe.AttemptConnections not found");
        var twoWay = ctx.Method.Module.GetType("TwoWayPeer")
            ?? throw new PatchException("TwoWayPeer type not found");
        var upTime = twoWay.Properties.SingleOrDefault(p => p.Name == "UpTime")
            ?? throw new PatchException("TwoWayPeer.UpTime not found");

        var il = ctx.Method.Body.GetILProcessor();
        var first = ctx.Method.Body.Instructions[0];
        il.InsertBefore(first, il.Create(OpCodes.Call, ctx.Hook("DirectMode")));
        il.InsertBefore(first, il.Create(OpCodes.Brfalse, first));
        il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first, il.Create(OpCodes.Ldfld, peerField));
        il.InsertBefore(first, il.Create(OpCodes.Callvirt, ctx.Method.Module.ImportReference(upTime.GetMethod)));
        il.InsertBefore(first, il.Create(OpCodes.Stfld, heartbeatField));
        il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first, il.Create(OpCodes.Ldc_I4_0));
        il.InsertBefore(first, il.Create(OpCodes.Stfld, relayField));
        il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first, il.Create(OpCodes.Call, attempt));
        il.InsertBefore(first, il.Create(OpCodes.Ret));
    }

    /// <summary>DataPipe.Send(bytes, relayImmediately): force relayImmediately=false in direct mode.</summary>
    static void PatchDirectDataPipeSend(PatchContext ctx)
    {
        if (ctx.Method.Parameters.Count != 2)
            throw new PatchException("expected Send(byte[], bool), found " + ctx.Method.Parameters.Count + " parameters");
        var il = ctx.Method.Body.GetILProcessor();
        var first = ctx.Method.Body.Instructions[0];
        il.InsertBefore(first, il.Create(OpCodes.Call, ctx.Hook("DirectMode")));
        il.InsertBefore(first, il.Create(OpCodes.Brfalse, first));
        il.InsertBefore(first, il.Create(OpCodes.Ldc_I4_0));
        il.InsertBefore(first, il.Create(OpCodes.Starg, ctx.Method.Parameters[1]));
    }

    /// <summary>
    /// FuckNet.netClient getter: replace the port expression
    ///   DebugConfig.Port + new Random().Next(0, 10)
    /// with Hooks.DirectClientPort().
    /// </summary>
    static void PatchDirectClientPort(PatchContext ctx)
    {
        var instructions = ctx.Method.Body.Instructions;
        int portCall = -1;
        for (int i = 0; i < instructions.Count; i++)
        {
            if (instructions[i].OpCode == OpCodes.Call
                && instructions[i].Operand is MethodReference method
                && method.Name == "get_Port"
                && method.DeclaringType.Name == "DebugConfig")
            {
                portCall = i;
                break;
            }
        }
        if (portCall < 0) throw new PatchException("DebugConfig.Port load not found");
        if (portCall + 4 >= instructions.Count
            || instructions[portCall + 1].OpCode != OpCodes.Newobj
            || instructions[portCall + 2].OpCode != OpCodes.Ldc_I4_0
            || (instructions[portCall + 3].OpCode != OpCodes.Ldc_I4_S && instructions[portCall + 3].OpCode != OpCodes.Ldc_I4)
            || instructions[portCall + 4].OpCode != OpCodes.Callvirt)
            throw new PatchException("unexpected port jitter sequence (want newobj Random; ldc.i4.0; ldc.i4 10; callvirt Next)");

        int addIndex = -1;
        for (int i = portCall + 5; i < Math.Min(instructions.Count, portCall + 8); i++)
        {
            if (instructions[i].OpCode == OpCodes.Add) { addIndex = i; break; }
        }
        if (addIndex < 0) throw new PatchException("add after Random.Next not found");

        var il = ctx.Method.Body.GetILProcessor();
        var removed = new System.Collections.Generic.List<Instruction>();
        for (int i = portCall + 1; i <= addIndex; i++) removed.Add(instructions[i]);
        instructions[portCall].OpCode = OpCodes.Call;
        instructions[portCall].Operand = ctx.Hook("DirectClientPort");
        foreach (var instruction in removed) il.Remove(instruction);
    }

    /// <summary>Call a no-arg hooks method at the very start of the method (instrumentation).</summary>
    static void InsertCallAtStart(PatchContext ctx, string hook)
    {
        var il = ctx.Method.Body.GetILProcessor();
        il.InsertBefore(ctx.Method.Body.Instructions[0], il.Create(OpCodes.Call, ctx.Hook(hook)));
    }

    /// <summary>if (Hooks.SkipImageEffect(source, destination)) return; at the start of OnRenderImage.</summary>
    static void GuardImageEffect(PatchContext ctx)
    {
        if (ctx.Method.Parameters.Count != 2)
            throw new PatchException($"expected OnRenderImage(source, destination), found {ctx.Method.Parameters.Count} parameters");
        var il = ctx.Method.Body.GetILProcessor();
        var first = ctx.Method.Body.Instructions[0];
        var ret = il.Create(OpCodes.Ret);
        il.InsertBefore(first, il.Create(OpCodes.Ldarg_1));
        il.InsertBefore(first, il.Create(OpCodes.Ldarg_2));
        il.InsertBefore(first, il.Create(OpCodes.Call, ctx.Hook("SkipImageEffect")));
        il.InsertBefore(first, il.Create(OpCodes.Brfalse, first));
        il.InsertBefore(first, ret);
    }

    static void ReturnConstant(MethodDefinition method, bool value)
    {
        if (method.ReturnType.FullName != "System.Boolean")
            throw new PatchException($"expected bool return type, found {method.ReturnType.FullName}");
        ReplaceBody(method, il =>
        {
            il.Emit(value ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ret);
        });
    }

    static void ReplaceBody(MethodDefinition method, Action<ILProcessor> emit)
    {
        var body = method.Body;
        body.Instructions.Clear();
        body.ExceptionHandlers.Clear();
        body.Variables.Clear();
        emit(body.GetILProcessor());
    }
}

record Patch(string Id, string Assembly, string Type, string Method, string Description, Action<PatchContext> Apply)
{
    /// <summary>Picks one overload by parameter count when the method name is overloaded.</summary>
    public int? ParamCount { get; init; }
}

class PatchContext(MethodDefinition method, ModuleDefinition module, TypeDefinition hooks)
{
    public MethodDefinition Method { get; } = method;

    /// <summary>Imports a public static method of BroforceAndroid.Hooks into the patched module.</summary>
    public MethodReference Hook(string name) =>
        module.ImportReference(hooks.Methods.SingleOrDefault(m => m.Name == name && m.IsStatic)
            ?? throw new PatchException($"runtime hook BroforceAndroid.Hooks.{name} not found"));
}

class PatchException(string message) : Exception(message);
