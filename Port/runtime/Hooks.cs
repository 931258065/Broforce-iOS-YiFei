using System.IO;
using System.Text;
using UnityEngine;

namespace BroforceAndroid
{
    /// <summary>
    /// Entry points that patched game methods call into. Keep signatures stable:
    /// the patcher looks these up by name.
    /// </summary>
    public static class Hooks
    {
        /// <summary>
        /// Replaces FileIO.GetPlatformDataPath. The game passes paths relative to the
        /// working directory ("Saves/", "Levels/"), which is "/" on Android.
        /// </summary>
        public static string GetPlatformDataPath(string path)
        {
            if (string.IsNullOrEmpty(path) || Path.IsPathRooted(path))
                return path;
            return Path.Combine(Application.persistentDataPath, path);
        }

        // Values of Rewired.Platforms.Platform in the shipped Rewired_Core.
        const int RewiredPlatformWindows = 1;
        const int RewiredPlatformIOS = 5;
        const int RewiredPlatformAndroid = 7;

        /// <summary>
        /// Replaces the hardcoded Platform.Windows in Rewired.InputManager.DetectPlatform.
        /// Still reports Windows in the Editor so the PC workflow keeps working.
        /// </summary>
        public static int GetRewiredPlatform()
        {
            if (Application.platform == RuntimePlatform.IPhonePlayer)
                return RewiredPlatformIOS;
            return Application.platform == RuntimePlatform.Android
                ? RewiredPlatformAndroid
                : RewiredPlatformWindows;
        }

        /// <summary>
        /// True on a screen tap / mouse click. Injected at the top of
        /// InputReader.SkipPressed so cutscenes can be dismissed by touch, not only
        /// by a controller confirm/cancel button (which touch users cannot reach).
        /// </summary>
        public static float skipCutsceneTime = -10f;
        public static bool SkipPressedTouch()
        {
            if (Input.GetMouseButtonDown(0))
            {
                skipCutsceneTime = Time.realtimeSinceStartup;
                return true;
            }
            return false;
        }

        // --- In-game cheat menu ---------------------------------------------------
        // Toggles are read by the injected patches; actions call the game's own
        // methods via reflection so the runtime assembly needs no game reference.
        public static bool infiniteLives;
        public static bool infiniteAmmo;
        public static bool infiniteHealth;
        public static bool infiniteFuel;
        public static bool flexAll;
        public static bool flexKeep;
        public static int flexPower;

        public static bool GetInfiniteLives() { return infiniteLives; }
        public static bool GetInfiniteAmmo() { return infiniteAmmo; }
        public static bool GetInfiniteHealth() { return infiniteHealth; }
        public static bool GetInfiniteFuel() { return infiniteFuel; }
        public static bool GetFlexAll() { return flexAll; }

        // --- Flex (秀肌肉) powers --------------------------------------------------
        public static bool FlexAllows(object pickup)
        {
            if (!flexAll || pickup == null) return false;
            string n = pickup.ToString();
            return n == "FlexAirJump" || n == "FlexInvulnerability" || n == "FlexGoldenLight"
                || n == "FlexTeleport" || n == "FlexAlluring";
        }

        public static bool FlexAllActive() { return flexAll; }

        public static void GiveFlex(int power)
        {
            try
            {
                string[] types = { "FlexInvulnerability", "FlexAirJump", "FlexTeleport", "FlexGoldenLight" };
                string name = types[Mathf.Clamp(power, 0, types.Length - 1)];
                System.Type pt = FindGameType("PickupType");
                if (pt == null) return;
                object pickup = System.Enum.Parse(pt, name);
                System.Array players = Players();
                if (players == null) return;
                for (int i = 0; i < players.Length; i++)
                {
                    object p = players.GetValue(i);
                    if (p == null) continue;
                    var m = p.GetType().GetMethod("AddFlexPower", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                    if (m == null) continue;
                    var ps = m.GetParameters();
                    if (ps.Length >= 1)
                    {
                        object[] args = ps.Length >= 2 ? new object[] { pickup, true } : new object[] { pickup };
                        m.Invoke(p, args);
                    }
                }
            }
            catch (System.Exception e) { DevLink.Send("FLEX fail " + e.GetType().Name); }
        }

        // --- invincible but keep hit reactions: clamp player health to >= 1 ---------
        public static void ClampHealth(object unit)
        {
            if (!infiniteHealth || unit == null) return;
            try
            {
                System.Type t = unit.GetType();
                int pn = PlayerNumOf(unit);
                if (pn < 0) return;                           // not a player character
                System.Reflection.FieldInfo hf = FindField(t, "health");
                if (hf == null) return;
                object hv = hf.GetValue(unit);
                if (!(hv is int)) return;
                int health = (int)hv;
                if (health <= 0) hf.SetValue(unit, 1);
            }
            catch (System.Exception) { }
        }

        public static bool SkipGibPlayer(object unit)
        {
            if (!infiniteHealth || unit == null) return false;
            try
            {
                return PlayerNumOf(unit) >= 0;
            }
            catch (System.Exception) { return false; }
        }

        /// <summary>NetworkedUnit.playerNum is a property backed by the field _playerNum.</summary>
        static int PlayerNumOf(object unit)
        {
            if (unit == null) return -1;
            try
            {
                System.Type t = unit.GetType();
                while (t != null)
                {
                    System.Reflection.FieldInfo f = t.GetField("_playerNum", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly);
                    if (f != null)
                    {
                        object v = f.GetValue(unit);
                        return v is int ? (int)v : -1;
                    }
                    t = t.BaseType;
                }
                System.Reflection.PropertyInfo p = unit.GetType().GetProperty("playerNum", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (p != null)
                {
                    object v = p.GetValue(unit, null);
                    return v is int ? (int)v : -1;
                }
            }
            catch (System.Exception) { }
            return -1;
        }

        static System.Reflection.FieldInfo FindField(System.Type t, string name)
        {
            while (t != null)
            {
                System.Reflection.FieldInfo f = t.GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly);
                if (f != null) return f;
                t = t.BaseType;
            }
            return null;
        }

        public static System.Array Players()
        {
            System.Type hc = FindGameType("HeroController");
            if (hc == null) return null;
            var f = hc.GetField("players", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            return f != null ? f.GetValue(null) as System.Array : null;
        }

        // --- item crates ---------------------------------------------------------
        public static void SpawnCrate(string assetName)
        {
            try
            {
                System.Type mapType = FindGameType("Map");
                if (mapType == null) { DevLink.Send("CRATE no Map"); return; }
                System.Reflection.BindingFlags stat = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                object map = null;
                var instProp = mapType.GetProperty("Instance", stat);
                if (instProp != null) map = instProp.GetValue(null, null);
                if (map == null) { DevLink.Send("CRATE no map"); return; }
                object shared = null;
                var sf = mapType.GetField("sharedObjectsReference", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (sf != null) shared = sf.GetValue(map);
                if (shared == null) { DevLink.Send("CRATE no shared"); return; }
                object assets = null;
                var ap = shared.GetType().GetProperty("Asset", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (ap != null) assets = ap.GetValue(shared, null);
                if (assets == null)
                {
                    var af = shared.GetType().GetField("Asset", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                    if (af != null) assets = af.GetValue(shared);
                }
                // Crate prefabs live on SharedLevelObjectsHolder (sharedObjectsReference);
                // some items (mechDrop/tankBroTank) live on its Asset field instead.
                object prefab = null;
                var pf = shared.GetType().GetField(assetName, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (pf != null) prefab = pf.GetValue(shared);
                if (prefab == null && assets != null)
                {
                    var pf2 = assets.GetType().GetField(assetName, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                    if (pf2 != null) prefab = pf2.GetValue(assets);
                }
                if (prefab == null) { DevLink.Send("CRATE no prefab " + assetName + " (shared=" + (shared != null) + " assets=" + (assets != null) + ")"); return; }

                Vector3 pos = Vector3.zero;
                System.Array players = Players();
                if (players != null)
                {
                    for (int i = 0; i < players.Length; i++)
                    {
                        object p = players.GetValue(i);
                        if (p == null) continue;
                        var chProp = p.GetType().GetProperty("character", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                        object ch = chProp != null ? chProp.GetValue(p, null) : null;
                        if (ch is Component) { pos = ((Component)ch).transform.position + new Vector3(0f, 28f, 0f); break; }
                    }
                }
                UnityEngine.Object.Instantiate(prefab as UnityEngine.Object, pos, Quaternion.identity);
                DevLink.Send("CRATE " + assetName + " at " + pos.x.ToString("F0") + "," + pos.y.ToString("F0"));
            }
            catch (System.Exception e) { DevLink.Send("CRATE failed " + e.GetType().Name + " " + e.Message); }
        }

        // --- direct item effects (used by the 道具 tab) ---------------------------
        // Crates spawned via Object.Instantiate are not registered with the map grid and
        // never get collected, so apply the pickup's effect directly through the hero's
        // own methods (same calls Pickupable.Collect makes).
        public static void GivePickup(string kind)
        {
            try
            {
                System.Array players = Players();
                if (players == null) { DevLink.Send("ITEM no players"); return; }
                string log = "ITEM " + kind;
                for (int i = 0; i < players.Length; i++)
                {
                    object p = players.GetValue(i);
                    if (p == null) continue;
                    if (kind == "life")
                    {
                        Invoke(p, "AddLife", null, null);
                        continue;
                    }
                    if (kind == "dollars") continue;
                    var chProp = p.GetType().GetProperty("character", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                    object ch = chProp != null ? chProp.GetValue(p, null) : null;
                    if (ch == null) continue;
                    if (kind == "ammo")
                    {
                        Invoke(ch, "ResetSpecialAmmo", null, null);
                    }
                    else if (kind == "revive")
                    {
                        // The real revive is a Perk pickup (PickupableController.CreateRevivePickupable);
                        // pocketing PockettedSpecialAmmoType.Revive has no effect in UsePockettedSpecial.
                        SpawnRevivePickup((Component)ch);
                    }
                    else
                    {
                        string map = kind == "airstrike" ? "Airstrike"
                            : kind == "mech" ? "MechDrop"
                            : kind == "timeslow" ? "Timeslow"
                            : kind == "rccar" ? "RemoteControlCar"
                            : kind == "pheromones" ? "AlienPheromones"
                            : kind == "steroids" ? "Steroids" : null;
                        if (map != null) PickupPocket(ch, map);
                    }
                }
                if (kind == "dollars")
                {
                    System.Type pi = FindGameType("PlayerInventory");
                    if (pi != null) InvokeStatic(pi, "AddDollars", 50);
                }
                DevLink.Send(log + " ok");
            }
            catch (System.Exception e) { DevLink.Send("ITEM fail " + e.GetType().Name + " " + e.Message); }
        }

        static void SpawnRevivePickup(Component hero)
        {
            try
            {
                if (hero == null) return;
                System.Type pc = FindGameType("PickupableController");
                if (pc == null) return;
                var m = pc.GetMethod("CreateRevivePickupable", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (m == null) return;
                Vector3 pos = hero.transform.position + new Vector3(0f, 18f, 0f);
                m.Invoke(null, new object[] { pos.x, pos.y });
            }
            catch (System.Exception e) { DevLink.Send("ITEM revive fail " + e.GetType().Name); }
        }

        static void PickupPocket(object hero, string enumName)
        {
            System.Type pt = FindGameType("PockettedSpecialAmmoType");
            if (pt == null) return;
            object val = System.Enum.Parse(pt, enumName);
            Invoke(hero, "PickupPockettableAmmo", pt, val);
        }

        static void Invoke(object target, string method, System.Type argType, object arg)
        {
            try
            {
                var m = target.GetType().GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (m == null) return;
                if (argType == null) m.Invoke(target, null);
                else m.Invoke(target, new object[] { arg });
            }
            catch (System.Exception) { }
        }

        static void InvokeStatic(System.Type t, string method, object arg)
        {
            try
            {
                var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                if (arg == null) { var m0 = t.GetMethod(method, flags); if (m0 != null) m0.Invoke(null, null); return; }
                var m = t.GetMethod(method, flags, null, new[] { arg.GetType() }, null);
                if (m == null) m = t.GetMethod(method, flags);
                if (m == null) { DevLink.Send("ITEM missing static " + t.Name + "." + method); return; }
                m.Invoke(null, new object[] { arg });
            }
            catch (System.Exception e) { DevLink.Send("ITEM static fail " + method + " " + e.GetType().Name); }
        }

        // --- persist/restore cheat flags -------------------------------------------
        public static void SaveCheats()
        {
            try
            {
                var s = PortSettings.Instance;
                s.cheatLives = infiniteLives;
                s.cheatAmmo = infiniteAmmo;
                s.cheatHealth = infiniteHealth;
                s.cheatFuel = infiniteFuel;
                s.flexAll = flexAll;
                s.flexKeep = flexKeep;
                s.flexPower = flexPower;
                s.Save();
            }
            catch (System.Exception) { }
        }

        public static void LoadCheats()
        {
            try
            {
                var s = PortSettings.Instance;
                if (!s.autoSaveCheats) return;
                infiniteLives = s.cheatLives;
                infiniteAmmo = s.cheatAmmo;
                infiniteHealth = s.cheatHealth;
                infiniteFuel = s.cheatFuel;
                flexAll = s.flexAll;
                flexKeep = s.flexKeep;
                flexPower = s.flexPower;
            }
            catch (System.Exception) { }
        }

        public static void CheatSummonMech() { SummonAsset("mechDrop"); }
        public static void CheatSummonTank() { SummonAsset("tankBroTank"); }

        static void SummonAsset(string assetName)
        {
            try
            {
                System.Type mapType = FindGameType("Map");
                System.Type mcType = FindGameType("MapController");
                if (mapType == null || mcType == null) { DevLink.Send("SUMMON missing types"); return; }
                System.Reflection.BindingFlags stat = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                object map = null;
                var instProp = mapType.GetProperty("Instance", stat);
                if (instProp != null) map = instProp.GetValue(null, null);
                if (map == null) { DevLink.Send("SUMMON no map"); return; }
                object shared = null;
                var sharedField = mapType.GetField("sharedObjectsReference", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (sharedField != null) shared = sharedField.GetValue(map);
                if (shared == null) { DevLink.Send("SUMMON no shared"); return; }
                object assets = null;
                var assetProp = shared.GetType().GetProperty("Asset", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (assetProp != null) assets = assetProp.GetValue(shared, null);
                if (assets == null)
                {
                    var assetField = shared.GetType().GetField("Asset", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                    if (assetField != null) assets = assetField.GetValue(shared);
                }
                if (assets == null) { DevLink.Send("SUMMON no assets"); return; }
                var prefabField = assets.GetType().GetField(assetName, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (prefabField == null) { DevLink.Send("SUMMON no prefab " + assetName); return; }
                object prefab = prefabField.GetValue(assets);
                if (prefab == null) { DevLink.Send("SUMMON prefab null"); return; }

                float x = 0f, y = 200f;
                var hcType = FindGameType("HeroController");
                if (hcType != null)
                {
                    var playersInfo = hcType.GetField("players", stat);
                    var players = playersInfo != null ? playersInfo.GetValue(null) as System.Array : null;
                    if (players != null)
                    {
                        for (int i = 0; i < players.Length; i++)
                        {
                            object p = players.GetValue(i);
                            if (p == null) continue;
                            var chProp = p.GetType().GetProperty("character", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                            object ch = chProp != null ? chProp.GetValue(p, null) : null;
                            if (ch is Component)
                            {
                                Component cc = (Component)ch;
                                Vector3 pos = cc.transform.position;
                                float facing = cc.transform.localScale.x < 0f ? -1f : 1f;
                                x = pos.x + 170f * facing;
                                y = pos.y + 360f;
                                break;
                            }
                        }
                    }
                }

                System.Reflection.MethodInfo spawn = null;
                var methods = mcType.GetMethods(stat);
                for (int i = 0; i < methods.Length; i++)
                {
                    var mi = methods[i];
                    if (mi.Name != "SpawnMook_Networked") continue;
                    var ps = mi.GetParameters();
                    if (ps.Length == 10) { spawn = mi; break; }
                }
                if (spawn == null) { DevLink.Send("SUMMON no spawn method"); return; }
                spawn.Invoke(null, new object[] { prefab, x, y, 0f, 0f, false, false, false, false, false });
                DevLink.Send("SUMMON " + assetName + " at " + x.ToString("F0") + "," + y.ToString("F0"));
            }
            catch (System.Exception e) { DevLink.Send("SUMMON failed " + e.GetType().Name + " " + e.Message); }
        }

        static System.Type FindGameType(string name)
        {
            var assemblies = System.AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                var t = assemblies[i].GetType(name);
                if (t != null) return t;
            }
            return null;
        }

        public static void CheatUnlockAllBros()
        {
            try
            {
                var t = FindGameType("HeroUnlockController");
                if (t == null) return;
                var m = t.GetMethod("UnlockAllBros");
                if (m != null) m.Invoke(null, null);
            }
            catch (System.Exception e) { DevLink.Send("CHEAT unlock fail " + e.GetType().Name); }
        }

        public static void CheatSkipLevel()
        {
            try
            {
                var controller = FindGameType("GameModeController");
                var result = FindGameType("LevelResult");
                if (controller == null || result == null) return;
                // LevelResult.Success == 1
                var m = controller.GetMethod("LevelFinish");
                if (m != null) m.Invoke(null, new object[] { System.Enum.ToObject(result, 1) });
            }
            catch (System.Exception e) { DevLink.Send("CHEAT skip fail " + e.GetType().Name); }
        }

        /// <summary>Clear the Flex slot for all local players (used when leaving flex-all mode).</summary>
        public static void ClearFlex()
        {
            try
            {
                System.Array players = Players();
                if (players == null) return;
                for (int i = 0; i < players.Length; i++)
                {
                    object p = players.GetValue(i);
                    if (p == null) continue;
                    Invoke(p, "ClearFlexPower", null, null);
                }
            }
            catch (System.Exception) { }
        }

        /// <summary>
        /// Guards PostEffectsBase.CheckSupport: the Standard Assets image effects stay on
        /// in the Editor but disable themselves on Android.
        /// </summary>
        public static bool ImageEffectsAllowed()
        {
            return Application.platform != RuntimePlatform.Android
                && Application.platform != RuntimePlatform.IPhonePlayer;
        }

        /// <summary>
        /// Replaces Object.DestroyImmediate(obj) in [ExecuteInEditMode] game code (e.g.
        /// SpriteBase.Awake). The shipped DLL is the player build, so its edit-mode guards
        /// were compiled out: in the Editor, during a build, it would destroy mesh assets
        /// and the build fails ("Destroying assets is not permitted"). Same behavior in-game.
        /// </summary>
        public static void DestroyImmediateAtRuntime(Object obj)
        {
            if (Application.isPlaying)
                Object.DestroyImmediate(obj);
        }

        /// <summary>
        /// Guards the game's own OnRenderImage effects that we don't port (Amplify Color
        /// grading: its hidden shaders are still placeholders and it blacks out the screen).
        /// Returns true when it already copied source to destination and the effect must skip.
        /// </summary>
        public static bool SkipImageEffect(RenderTexture source, RenderTexture destination)
        {
            if (ImageEffectsAllowed()) return false;
            Graphics.Blit(source, destination);
            return true;
        }

        /// <summary>
        /// Replaces target.LoadRawTextureData(source.GetRawTextureData()) in
        /// SaveSlotsMenu.SaveDefaultThumbnail. That byte copy only works when both textures
        /// share a format; on Android the source is ETC2-compressed and Unity throws, which
        /// aborted starting a new campaign. Drawing through a RenderTexture works for any format.
        /// </summary>
        public static void CopyTexture(Texture2D target, Texture2D source)
        {
            RenderTexture rt = RenderTexture.GetTemporary(target.width, target.height, 0);
            RenderTexture previous = RenderTexture.active;
            Graphics.Blit(source, rt);
            RenderTexture.active = rt;
            target.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            target.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
        }

        /// <summary>
        /// Called at the start of Startup.Start (the first scene). Logs what we need when
        /// reading `adb logcat -s Unity` from a bug report.
        /// </summary>
        public static void OnStartup()
        {
            if (Application.platform == RuntimePlatform.Android
                || Application.platform == RuntimePlatform.IPhonePlayer)
            {
                // The original game relies on desktop vsync and never sets a mobile cap.
                Application.targetFrameRate = Application.platform == RuntimePlatform.IPhonePlayer ? 120 : 60;
                Screen.sleepTimeout = SleepTimeout.NeverSleep;
                try { StartOverlay(); }
                catch (System.Exception e) { Debug.Log("[BroforceAndroid] overlay: " + e.Message); }
            }

            Debug.Log("[BroforceAndroid] " + Application.platform + " | " + SystemInfo.deviceModel
                + " | " + SystemInfo.operatingSystem + " | " + SystemInfo.graphicsDeviceType
                + " " + SystemInfo.graphicsDeviceVersion + " | " + Screen.width + "x" + Screen.height
                + " | RAM " + SystemInfo.systemMemorySize + " MB");
            Debug.Log("[BroforceAndroid] persistentDataPath: " + Application.persistentDataPath);
            string[] pads = Input.GetJoystickNames();
            Debug.Log("[BroforceAndroid] joysticks (" + pads.Length + "): " + string.Join(" | ", pads));
            LogRewiredState();
        }

        /// <summary>
        /// Starts the native overlay (android/src): on-screen controls, the quick settings
        /// panel and the screen mode (edge to edge under the camera cutout by default).
        /// </summary>
        static void StartOverlay()
        {
            if (Application.platform == RuntimePlatform.IPhonePlayer)
            {
                if (Object.FindObjectsOfType<TouchControls>().Length == 0)
                {
                    var host = new GameObject("Broforce Touch Controls");
                    // PauseController.PauseGameObjects deactivates every object that is not
                    // tagged Unpausable, which used to take the whole touch layer (and the
                    // red debug line) away on the pause screen.
                    try { host.tag = "Unpausable"; } catch (System.Exception) { }
                    host.AddComponent<TouchControls>();
                    Object.DontDestroyOnLoad(host);
                }
                return;
            }
            using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var overlay = new AndroidJavaClass("io.github.belmantegu.broforceandroid.Overlay"))
                overlay.CallStatic("attach", activity);
        }

        /// <summary>
        /// Called first thing in Rewired's InputManager_Base.HandleException. The game ships
        /// with Rewired's own logger turned off, so without this an initialization failure
        /// (which disables all input) leaves no trace in the log.
        /// </summary>
        public static void LogRewiredException(string where, System.Exception exception)
        {
            Debug.LogError("[BroforceAndroid] Rewired exception during " + where + ": " + exception);
        }

        static float nextTick;
        static string lastScene;

        /// <summary>Every camera in the scene, enabled or not, with where it draws.</summary>
        static void DumpCameras(string scene)
        {
            Debug.Log("[BroforceAndroid] scene " + scene + " screen=" + Screen.width + "x" + Screen.height
                + " dpi=" + Screen.dpi + " safeArea=" + Screen.safeArea);
            Debug.Log("[BroforceAndroid]   fog=" + RenderSettings.fog + " " + RenderSettings.fogMode + " color=" + RenderSettings.fogColor
                + " density=" + RenderSettings.fogDensity + " range=" + RenderSettings.fogStartDistance + ".." + RenderSettings.fogEndDistance
                + " ambient=" + RenderSettings.ambientMode + "/" + RenderSettings.ambientLight
                + " lightmaps=" + LightmapSettings.lightmaps.Length + " lightDir=" + Shader.GetGlobalVector("lightDir"));
            foreach (Object o in Resources.FindObjectsOfTypeAll(typeof(Camera)))
            {
                Camera c = (Camera)o;
                if (!c.gameObject.scene.IsValid()) continue;   // prefabs/assets, not in a scene
                Debug.Log("[BroforceAndroid]   cam '" + c.name + "' enabled=" + c.enabled + " active=" + c.gameObject.activeInHierarchy
                    + " depth=" + c.depth + " rect=" + c.rect + " pixelRect=" + c.pixelRect
                    + " ortho=" + c.orthographic + "/" + c.orthographicSize + " pos=" + c.transform.position
                    + " RT=" + (c.targetTexture != null ? c.targetTexture.width + "x" + c.targetTexture.height : "none")
                    + " parent=" + (c.transform.parent != null ? c.transform.parent.name : "-"));
                string comps = "";
                foreach (Behaviour b in c.GetComponents<Behaviour>())
                    if (b != null && !(b is Camera)) comps += b.GetType().Name + (b.enabled ? "" : "(off)") + " ";
                Debug.Log("[BroforceAndroid]     components: " + comps);
            }

            // The biggest visible renderers: a black screen is either nothing drawing or
            // something big drawing on top.
            var list = new System.Collections.Generic.List<Renderer>();
            foreach (Renderer r in Object.FindObjectsOfType<Renderer>())
                if (r.enabled && r.gameObject.activeInHierarchy && r.isVisible) list.Add(r);
            list.Sort((a, b) => (b.bounds.size.x * b.bounds.size.y).CompareTo(a.bounds.size.x * a.bounds.size.y));
            Debug.Log("[BroforceAndroid]   visible renderers: " + list.Count);
            // The biggest renderer of each material: one atlas can cover dozens of layers.
            var seen = new System.Collections.Generic.Dictionary<Material, int>();
            int logged = 0;
            for (int i = 0; i < list.Count && logged < 60; i++)
            {
                Renderer r = list[i];
                Material m = r.sharedMaterial;
                int count = 0;
                if (m != null) { seen.TryGetValue(m, out count); seen[m] = count + 1; }
                if (count >= 3) continue;
                logged++;
                Texture mt = m != null && m.HasProperty("_MainTex") ? m.mainTexture : null;
                Texture2D mt2 = mt as Texture2D;
                Debug.Log("[BroforceAndroid]   rend '" + r.name + "' " + r.GetType().Name
                    + " mat=" + (m != null ? m.name : "none")
                    + " tex=" + (mt != null ? mt.name + (mt2 != null ? "/" + mt2.format : "") : "none")
                    + " shader=" + (m != null && m.shader != null ? m.shader.name + (m.shader.isSupported ? "" : " (UNSUPPORTED)") : "none")
                    + " queue=" + (m != null ? m.renderQueue : -1) + " center=" + r.bounds.center + " size=" + r.bounds.size
                    + " layer=" + LayerMask.LayerToName(r.gameObject.layer) + " sort=" + r.sortingOrder);
            }
        }

        /// <summary>
        /// Called every frame from Utility.Platforms.Platform.Update. Every 5 s logs the
        /// active scene, the Fader state and the enabled cameras, which is what you need
        /// to tell a black screen from a stuck scene in a logcat.
        /// </summary>
        public static void Tick()
        {
            string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            if (scene != lastScene && Time.timeSinceLevelLoad > 4f)
            {
                lastScene = scene;
                try { DumpCameras(scene); } catch (System.Exception e) { Debug.Log("[BroforceAndroid] camera dump failed: " + e.Message); }
            }
            if (Time.realtimeSinceStartup < nextTick) return;
            nextTick = Time.realtimeSinceStartup + 5f;
            try
            {
                string fader = "n/a";
                System.Type faderType = System.Type.GetType("Fader, Broforce.Game");
                if (faderType != null)
                {
                    const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static
                        | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                    System.Reflection.FieldInfo inst = faderType.GetField("instance", all);
                    object f = inst == null ? null : inst.GetValue(null);
                    Component fc = f as Component;
                    if (fc != null)
                    {
                        fader = "active=" + fc.gameObject.activeInHierarchy;
                        foreach (string n in new[] { "fadeToBlack", "fadeFromBlack", "fading", "counter", "fadeSpeed" })
                        {
                            System.Reflection.FieldInfo fi = faderType.GetField(n, all);
                            if (fi != null) fader += " " + n + "=" + fi.GetValue(fi.IsStatic ? null : f);
                        }
                    }
                    else fader = "no instance";
                }
                string cams = "";
                foreach (Camera c in Camera.allCameras)
                    cams += c.name + "(d" + c.depth + (c.targetTexture != null ? ",RT" : "") + ") ";
                Debug.Log("[BroforceAndroid] tick scene=" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name
                    + " t=" + Time.time.ToString("F0") + " timeScale=" + Time.timeScale + " fader[" + fader + "] cams: " + cams);
            }
            catch (System.Exception e)
            {
                Debug.Log("[BroforceAndroid] tick failed: " + e.Message);
            }
        }

        /// <summary>Rewired state, read by reflection (this assembly doesn't reference Rewired).</summary>
        static void LogRewiredState()
        {
            try
            {
                System.Type reInput = System.Type.GetType("Rewired.ReInput, Rewired_Core");
                if (reInput == null) { Debug.Log("[BroforceAndroid] rewired: ReInput type not found"); return; }
                object ready = reInput.GetProperty("isReady").GetValue(null, null);
                object players = reInput.GetProperty("players").GetValue(null, null);
                object count = players == null ? null : players.GetType().GetProperty("playerCount").GetValue(players, null);
                Debug.Log("[BroforceAndroid] rewired: isReady=" + ready + " players=" + (players == null ? "null" : count.ToString()));

                System.Type managerBase = System.Type.GetType("Rewired.InputManager_Base, Rewired_Core");
                if (managerBase != null)
                {
                    Object[] managers = Object.FindObjectsOfType(managerBase);
                    Debug.Log("[BroforceAndroid] rewired: InputManager instances=" + managers.Length);
                    foreach (Object m in managers)
                    {
                        Behaviour b = m as Behaviour;
                        Debug.Log("[BroforceAndroid] rewired:   " + m.GetType().FullName + " on '" + m.name
                            + "' enabled=" + (b != null && b.enabled) + " activeInHierarchy=" + (b != null && b.gameObject.activeInHierarchy));
                        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance
                            | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                        foreach (string field in new[] { "initialized", "criticalError", "_controllerDataFiles", "_userData", "_dontDestroyOnLoad", "platform", "editorPlatform", "isEditor" })
                        {
                            System.Reflection.FieldInfo fi = null;
                            for (System.Type t = m.GetType(); t != null && fi == null; t = t.BaseType)
                                fi = t.GetField(field, any);
                            object v = fi == null ? "<no field>" : fi.GetValue(m);
                            Debug.Log("[BroforceAndroid] rewired:     " + field + " = " + (v == null ? "null" : v.ToString()));
                        }
                    }
                }
            }
            catch (System.Exception e)
            {
                Debug.Log("[BroforceAndroid] rewired: inspection failed: " + e);
            }
        }

        // --- Multiplayer matchmaking redirect -------------------------------------
        // The patcher (Port/patcher/Patches.cs: mp-address / mp-server-id) replaces
        // FuckNetID.get_MatchMakingAddress / get_MatchMakingServer with these. Keep
        // the names and signatures: the patcher resolves them by name.
        public static string MatchMakingAddress()
        {
            return NetConfig.MatchmakingAddress;
        }

        // Returns the game's FuckNetID via reflection (this assembly cannot reference
        // the game assembly). The patched getter casts the result back to FuckNetID.
        public static object MatchMakingServerID()
        {
            return NetConfig.MatchmakingServerID();
        }

        // --- Direct device-to-device mode (no matchmaking server) -------------------
        // Called by the mp-direct-* patches (Port/patcher/Patches.cs). Names/signatures
        // are resolved by the patcher; NetDirect is the API the ModPanel UI calls.
        public static bool DirectMode()
        {
            return NetConfig.DirectMode;
        }

        public static int DirectClientPort()
        {
            return NetConfig.DirectPort;
        }

        // FuckNet.Init() in direct mode: advertise this device's reachable address.
        public static void DirectInit()
        {
            NetDirect.InitializeLocalId();
        }

        // FuckNet.RequestLobbyCreate() in direct mode: synthesize the local room.
        public static void DirectCreateLobby()
        {
            NetDirect.CreateHostLobby();
        }

        // FuckNet.RequestLobbyList() in direct mode: feed LAN-discovered rooms into the
        // game's own room list (ConnectionLayer.LobbyList) for the stock JOIN menu.
        public static void DirectRequestLobbyList()
        {
            NetDirect.RequestLobbyList();
        }

        // FuckNet.JoinLobby(FuckNetLobby) in direct mode: join the LAN host of that room.
        public static void DirectJoinLobby(object lobby)
        {
            NetDirect.JoinLobby(lobby);
        }

        // FuckNetLayer.RecieveFirstContact() in direct mode.
        public static void DirectOnFirstContact(object contactId)
        {
            NetDirect.OnFirstContact(contactId);
        }

        // --- direct-mode ownership / map-state fixes ---------------------------------

        /// <summary>PID.SetMyID(byte) hook (called after myID has been updated).</summary>
        public static void OnSetMyID(byte newId)
        {
            try
            {
                if (!NetDirect.SessionActive || newId == 5) return;
                System.Type hc = FindGameType("HeroController");
                System.Type pidType = FindGameType("PID");
                if (hc == null || pidType == null) return;
                System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                System.Reflection.BindingFlags inst = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                var myIdField = pidType.GetField("myID", any);
                object myPid = myIdField != null ? myIdField.GetValue(null) : null;
                var pidsField = hc.GetField("PIDS", any);
                var ctrlsField = hc.GetField("playerControllerIDs", any);
                System.Array pids = pidsField != null ? pidsField.GetValue(null) as System.Array : null;
                System.Array ctrls = ctrlsField != null ? ctrlsField.GetValue(null) as System.Array : null;
                if (pids == null) return;
                var noIdField = pidType.GetField("NoID", any);
                object noId = noIdField != null ? noIdField.GetValue(null) : null;
                var playersField = hc.GetField("players", any);
                System.Array players = playersField != null ? playersField.GetValue(null) as System.Array : null;
                int changed = 0;
                for (int i = 0; i < pids.Length; i++)
                {
                    object pid = pids.GetValue(i);
                    if (pid == null) continue;
                    byte id = (byte)pidType.GetProperty("AsByte", inst).GetValue(pid, null);
                    if (NetDirect.IsHostRole)
                    {
                        if (id == 5 && myPid != null)
                        {
                            pids.SetValue(myPid, i);   // host's offline P1 now belongs to the host PID
                            changed++;
                        }
                    }
                    else
                    {
                        // Joiner: drop any stale offline identity that now points at our new PID
                        // (or the default PID) so we do not spawn/own a local P1 before the host
                        // sends its player slots via UpdatePlayerData.
                        if (id == 5 || id == newId)
                        {
                            if (noId != null) pids.SetValue(noId, i);
                            if (ctrls != null) ctrls.SetValue(-1, i);
                            changed++;
                        }
                    }
                }
                // Re-own already-created local Player objects whose owner is still the old default PID.
                if (NetDirect.IsHostRole && myPid != null && players != null)
                {
                    for (int i = 0; i < players.Length; i++)
                    {
                        object p = players.GetValue(i);
                        if (p == null) continue;
                        ReownIfDefault(p, pidType, myPid);
                        var chProp = p.GetType().GetProperty("character", inst);
                        object ch = chProp != null ? chProp.GetValue(p, null) : null;
                        if (ch != null) ReownIfDefault(ch, pidType, myPid);
                    }
                }
                DevLink.Send("REKEY new=" + newId + " host=" + NetDirect.IsHostRole + " changed=" + changed);
            }
            catch (System.Exception e) { DevLink.Send("REKEY fail " + e.GetType().Name); }
        }

        static void ReownIfDefault(object target, System.Type pidType, object newOwner)
        {
            try
            {
                System.Reflection.BindingFlags inst = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                object owner = null;
                System.Type t = target.GetType();
                while (t != null && owner == null)
                {
                    var f = t.GetField("owner", inst | System.Reflection.BindingFlags.DeclaredOnly);
                    if (f != null) { owner = f.GetValue(target); break; }
                    t = t.BaseType;
                }
                if (owner == null) return;
                byte id = (byte)pidType.GetProperty("AsByte", inst).GetValue(owner, null);
                if (id != 5) return;
                var setOwner = target.GetType().GetMethod("SetOwner", inst);
                if (setOwner != null) setOwner.Invoke(target, new object[] { newOwner });
            }
            catch (System.Exception) { }
        }

        /// <summary>GameState.Apply hook: a networked level load must not reuse our own stale
        /// LevelSelectionController campaign (that produced empty maps / Victory fallback).</summary>
        public static void OnNetworkGameStateApplied()
        {
            try
            {
                if (!NetDirect.SessionActive) return;
                System.Type lsc = FindGameType("LevelSelectionController");
                System.Type gs = FindGameType("GameState");
                if (lsc == null) return;
                System.Reflection.BindingFlags stat = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                // IMPORTANT: read GameState.campaignName before touching currentCampaign —
                // the currentCampaign=null setter clears GameState.campaignName.
                string campaign = null;
                object gsInst = null;
                if (gs != null)
                {
                    var instField = gs.GetField("instance", stat);
                    if (instField != null) gsInst = instField.GetValue(null);
                    if (gsInst != null)
                    {
                        // GameState.campaignName is a PROPERTY (backed by _campaignName); the old
                        // GetField("campaignName") always returned null, which made this hook
                        // drop the host's campaign on every level change (wrong/tiny map).
                        campaign = ReadInstanceAny(gsInst, "campaignName") as string;
                    }
                }
                // Fallback: some loads (e.g. mission-fail retry) can reach Apply with an empty
                // GameState.campaignName; do NOT wipe the campaign we already had — otherwise
                // the next map load has no campaign and falls back to a tiny/empty map.
                string prevCampaign = null;
                object prevCurrent = ReadStaticAny(lsc, "currentCampaign");
                if (prevCurrent != null)
                {
                    object prevName = ReadInstanceAny(prevCurrent, "name");
                    if (prevName != null) prevCampaign = prevName.ToString();
                }
                if (string.IsNullOrEmpty(prevCampaign))
                {
                    object prevToLoad = ReadStaticAny(lsc, "campaignToLoad");
                    if (prevToLoad != null) prevCampaign = prevToLoad.ToString();
                }
                if (string.IsNullOrEmpty(campaign) && !string.IsNullOrEmpty(prevCampaign)) campaign = prevCampaign;
                SetStatic(lsc, "currentCampaign", null);
                SetStatic(lsc, "loadPublishedCampaign", false);
                SetStatic(lsc, "isOnlineCampaign", false);
                SetStatic(lsc, "currentWorkshopLevel", null);
                SetStatic(lsc, "_levelFileNameToLoad", null);
                if (!string.IsNullOrEmpty(campaign))
                {
                    // Restore the host's campaign name (currentCampaign=null zeroed it).
                    SetStatic(lsc, "campaignToLoad", campaign);
                    if (gsInst != null) WriteInstanceAny(gsInst, "campaignName", campaign);
                }
                DevLink.Send("GAMEAPPLY campaign='" + (campaign ?? "") + "' prev='" + (prevCampaign ?? "") + "'");
            }
            catch (System.Exception e) { DevLink.Send("GAMEAPPLY fail " + e.GetType().Name); }
        }

        static void SetStatic(System.Type t, string name, object value)
        {
            try
            {
                System.Reflection.BindingFlags stat = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                var f = t.GetField(name, stat);
                if (f != null) { f.SetValue(null, value); return; }
                var p = t.GetProperty(name, stat);
                if (p != null && p.CanWrite) p.SetValue(null, value, null);
            }
            catch (System.Exception) { }
        }

        static object ReadStaticAny(System.Type t, string name)
        {
            if (t == null) return null;
            System.Reflection.BindingFlags stat = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var f = t.GetField(name, stat);
            if (f != null) return f.GetValue(null);
            var p = t.GetProperty(name, stat);
            return p != null && p.CanRead ? p.GetValue(null, null) : null;
        }

        static object ReadInstanceAny(object target, string name)
        {
            if (target == null) return null;
            System.Reflection.BindingFlags inst = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            System.Type t = target.GetType();
            var f = t.GetField(name, inst);
            if (f != null) return f.GetValue(target);
            var p = t.GetProperty(name, inst);
            return p != null && p.CanRead ? p.GetValue(target, null) : null;
        }

        static void WriteInstanceAny(object target, string name, object value)
        {
            if (target == null) return;
            System.Reflection.BindingFlags inst = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            for (System.Type t = target.GetType(); t != null; t = t.BaseType)
            {
                var f = t.GetField(name, inst | System.Reflection.BindingFlags.DeclaredOnly);
                if (f != null) { f.SetValue(target, value); return; }
                var p = t.GetProperty(name, inst | System.Reflection.BindingFlags.DeclaredOnly);
                if (p != null && p.CanWrite) { p.SetValue(target, value, null); return; }
            }
        }

        /// <summary>Rich map/campaign/level-state diagnostics for the `map` DevLink command.</summary>
        public static string MapDiag()
        {
            StringBuilder sb = new StringBuilder();
            try
            {
                System.Type lsc = FindGameType("LevelSelectionController");
                System.Type gs = FindGameType("GameState");
                System.Type mapType = FindGameType("Map");
                System.Type gm = FindGameType("GameModeController");
                System.Type hc = FindGameType("HeroController");
                sb.Append("scene=").Append(UnityEngine.Application.loadedLevelName);
                if (lsc != null)
                {
                    sb.Append(" campToLoad='").Append(ReadStaticAny(lsc, "campaignToLoad")).Append("'");
                    object cc = ReadStaticAny(lsc, "currentCampaign");
                    string ccn = "null";
                    if (cc != null)
                    {
                        object n = ReadInstanceAny(cc, "name");
                        ccn = n != null ? n.ToString() : "?";
                    }
                    sb.Append(" curCamp=").Append(ccn);
                    sb.Append(" levelNum=").Append(ReadStaticAny(lsc, "CurrentLevelNum"));
                    sb.Append(" custom=").Append(ReadStaticAny(lsc, "loadCustomCampaign"))
                      .Append("/online=").Append(ReadStaticAny(lsc, "isOnlineCampaign"))
                      .Append("/pub=").Append(ReadStaticAny(lsc, "loadPublishedCampaign"))
                      .Append("/retWM=").Append(ReadStaticAny(lsc, "returnToWorldMap"))
                      .Append("/heliIntro=").Append(ReadStaticAny(lsc, "shownHelicopterIntro"));
                }
                if (gs != null)
                {
                    object inst = ReadStaticAny(gs, "instance");
                    if (inst != null)
                    {
                        sb.Append(" gs{camp='").Append(ReadInstanceAny(inst, "campaignName"))
                          .Append("' lvl=").Append(ReadInstanceAny(inst, "levelNumber"))
                          .Append(" loadMode=").Append(ReadInstanceAny(inst, "loadMode"))
                          .Append(" gameMode=").Append(ReadInstanceAny(inst, "gameMode"))
                          .Append(" sceneToLoad='").Append(ReadInstanceAny(inst, "sceneToLoad"))
                          .Append("' retWM=").Append(ReadInstanceAny(inst, "returnToWorldMap"))
                          .Append(" custom=").Append(ReadInstanceAny(inst, "loadCustomCampaign"))
                          .Append(" sessionID=").Append(ReadInstanceAny(inst, "sessionID"))
                          .Append(" seed=").Append(ReadInstanceAny(inst, "randomSeed"))
                          .Append("}");
                    }
                }
                if (mapType != null)
                {
                    object map = ReadStaticAny(mapType, "Instance");
                    if (map != null)
                    {
                        sb.Append(" mapSetup=").Append(ReadInstanceAny(map, "HasBeenSetup"));
                        sb.Append(" mapW=").Append(ReadStaticAny(mapType, "Width"))
                          .Append(" mapH=").Append(ReadStaticAny(mapType, "Height"));
                        // Map.MapData is a STATIC property on Map; reading it off the instance
                        // always returned null (that was a diagnostics bug, not a map bug).
                        object md = ReadStaticAny(mapType, "MapData");
                        if (md != null)
                        {
                            sb.Append(" mapData{desc='").Append(ReadInstanceAny(md, "levelDescription"))
                              .Append("' w=").Append(ReadInstanceAny(md, "Width"))
                              .Append(" h=").Append(ReadInstanceAny(md, "Height"))
                              .Append(" theme=").Append(ReadInstanceAny(md, "theme"))
                              .Append(" mode=").Append(ReadInstanceAny(md, "heroSpawnMode"))
                              .Append("}");
                        }
                        else sb.Append(" mapData=null");
                    }
                    else sb.Append(" map=null");
                }
                if (gm != null)
                {
                    object gi = ReadStaticAny(gm, "instance");
                    sb.Append(" gm{GameMode=").Append(ReadStaticAny(gm, "GameMode"))
                      .Append(" result=").Append(ReadStaticAny(gm, "levelResult"))
                      .Append(" finished=").Append(ReadStaticAny(gm, "levelFinished"))
                      .Append(" switching=").Append(ReadStaticAny(gm, "switchingLevel"))
                      .Append(" delay=").Append(ReadStaticAny(gm, "switchLevelDelay"))
                      .Append(" failCount=").Append(ReadStaticAny(gm, "campaignLevelFailCount"))
                      .Append("}");
                }
                if (hc != null)
                {
                    sb.Append(" lives=").Append(ReadStaticAny(hc, "lives"));
                }
                sb.Append(" net=").Append(NetDirect.ShortState());
            }
            catch (System.Exception e) { sb.Append(" ERR ").Append(e.GetType().Name).Append(" ").Append(e.Message); }
            return sb.ToString();
        }

        static string StackWho()
        {
            try
            {
                var trace = new System.Diagnostics.StackTrace(1, false);
                StringBuilder sb = new StringBuilder();
                int n = 0;
                for (int i = 0; i < trace.FrameCount && n < 6; i++)
                {
                    var m = trace.GetFrame(i) == null ? null : trace.GetFrame(i).GetMethod();
                    if (m == null || m.DeclaringType == null) continue;
                    if (m.DeclaringType.Name == "Hooks") continue;
                    if (sb.Length > 0) sb.Append("<");
                    sb.Append(m.DeclaringType.Name).Append(".").Append(m.Name);
                    n++;
                }
                return sb.Length == 0 ? "?" : sb.ToString();
            }
            catch (System.Exception) { return "?"; }
        }

        static string NetWho()
        {
            try
            {
                return "scene=" + UnityEngine.Application.loadedLevelName
                    + " session=" + NetDirect.SessionActive + "/host=" + NetDirect.IsHostRole
                    + " " + NetDirect.ShortState();
            }
            catch (System.Exception) { return "?"; }
        }

        // Instrumentation: who tears the session down? (logged as NETDISC)
        public static void OnConnectDisconnect()
        {
            try { DevLink.Send("NETDISC Connect.Disconnect " + NetWho() + " who=" + StackWho()); } catch (System.Exception) { }
        }

        public static void OnLayerLeaveMatch()
        {
            try { DevLink.Send("NETDISC LeaveMatch " + NetWho() + " who=" + StackWho()); } catch (System.Exception) { }
        }

        public static void OnLayerShutDown()
        {
            try { DevLink.Send("NETDISC Layer.ShutDown " + NetWho() + " who=" + StackWho()); } catch (System.Exception) { }
        }

        /// <summary>DevLink `net retry`: run the same retry path as the mission-fail screen
        /// (host: GameModeController.RestartLevel -> SwitchLevel -> LoadNextScene broadcast).</summary>
        public static string DebugRetry()
        {
            try
            {
                System.Type gm = FindGameType("GameModeController");
                if (gm == null) return "ERR no GameModeController";
                var instance = ReadStaticAny(gm, "instance");
                if (instance == null) return "ERR no GameModeController instance";
                var m = gm.GetMethod("RestartLevel", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (m == null) return "ERR RestartLevel not found";
                m.Invoke(null, null);
                return "RETRY requested " + NetWho();
            }
            catch (System.Exception e) { return "ERR Retry " + e.GetType().Name + " " + e.Message; }
        }

        /// <summary>Compact network/sync diagnostics for `net diag`.</summary>
        public static string NetDiag()
        {
            StringBuilder sb = new StringBuilder();
            try
            {
                System.Type pidType = FindGameType("PID");
                System.Type hc = FindGameType("HeroController");
                System.Type mapType = FindGameType("Map");
                System.Type lsc = FindGameType("LevelSelectionController");
                System.Type gs = FindGameType("GameState");
                System.Reflection.BindingFlags stat = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                System.Reflection.BindingFlags inst = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                if (pidType != null)
                {
                    var myProp = pidType.GetProperty("MyID", stat);
                    object my = myProp != null ? myProp.GetValue(null, null) : null;
                    sb.Append("myID=").Append(my != null ? ((byte)pidType.GetProperty("AsByte", inst).GetValue(my, null)).ToString() : "?");
                }
                if (hc != null)
                {
                    System.Array pids = hc.GetField("PIDS", stat)?.GetValue(null) as System.Array;
                    System.Array ctrls = hc.GetField("playerControllerIDs", stat)?.GetValue(null) as System.Array;
                    System.Array playing = hc.GetField("playersPlaying", stat)?.GetValue(null) as System.Array;
                    System.Array players = hc.GetField("players", stat)?.GetValue(null) as System.Array;
                    sb.Append(" PIDS=");
                    if (pids != null)
                        for (int i = 0; i < pids.Length; i++)
                        {
                            object p = pids.GetValue(i);
                            sb.Append(p != null ? ((byte)pidType.GetProperty("AsByte", inst).GetValue(p, null)).ToString() : "-");
                            if (i < pids.Length - 1) sb.Append('/');
                        }
                    sb.Append(" ctrl=");
                    if (ctrls != null)
                        for (int i = 0; i < ctrls.Length; i++) { sb.Append(ctrls.GetValue(i)); if (i < ctrls.Length - 1) sb.Append('/'); }
                    sb.Append(" play=");
                    if (playing != null)
                        for (int i = 0; i < playing.Length; i++) { sb.Append(playing.GetValue(i)); if (i < playing.Length - 1) sb.Append('/'); }
                    if (players != null)
                    {
                        for (int i = 0; i < players.Length; i++)
                        {
                            object p = players.GetValue(i);
                            if (p == null) continue;
                            sb.Append(" P").Append(i).Append("(owner=");
                            object owner = GetOwner(p);
                            sb.Append(owner != null ? ((byte)pidType.GetProperty("AsByte", inst).GetValue(owner, null)).ToString() : "?");
                            var chProp = p.GetType().GetProperty("character", inst);
                            object ch = chProp != null ? chProp.GetValue(p, null) : null;
                            sb.Append(",hero=").Append(ch == null ? "null" : "ok").Append(")");
                        }
                    }
                }
                if (mapType != null)
                {
                    var instF = mapType.GetField("Instance", stat);
                    object map = instF != null ? instF.GetValue(null) : null;
                    if (map != null)
                    {
                        var hb = mapType.GetProperty("HasBeenSetup", inst);
                        sb.Append(" mapSetup=").Append(hb != null ? (hb.GetValue(map, null) ?? "?").ToString() : "?");
                        var md = mapType.GetProperty("MapData", inst);
                        sb.Append(" mapData=").Append(md != null ? (md.GetValue(map, null) != null ? "yes" : "null") : "?");
                    }
                }
                if (lsc != null)
                {
                    object cc = ReadStaticAny(lsc, "currentCampaign");
                    string ccName = "null";
                    if (cc != null)
                    {
                        object cn = ReadInstanceAny(cc, "name");
                        ccName = cn != null ? cn.ToString() : "?";
                    }
                    object ctl = ReadStaticAny(lsc, "campaignToLoad");
                    sb.Append(" curCamp=").Append(ccName).Append(" toLoad='").Append(ctl ?? "").Append("'");
                }
                if (gs != null)
                {
                    object inst2 = ReadStaticAny(gs, "instance");
                    if (inst2 != null)
                    {
                        sb.Append(" gs=").Append(ReadInstanceAny(inst2, "campaignName")).Append("/")
                          .Append(ReadInstanceAny(inst2, "levelNumber")).Append("/")
                          .Append(ReadInstanceAny(inst2, "sceneToLoad"));
                    }
                }
                sb.Append(" session=").Append(NetDirect.SessionActive).Append("/host=").Append(NetDirect.IsHostRole);
            }
            catch (System.Exception e) { sb.Append(" ERR ").Append(e.GetType().Name); }
            return sb.ToString();
        }

        static object GetOwner(object target)
        {
            try
            {
                System.Reflection.BindingFlags inst = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                System.Type t = target.GetType();
                while (t != null)
                {
                    var f = t.GetField("owner", inst | System.Reflection.BindingFlags.DeclaredOnly);
                    if (f != null) return f.GetValue(target);
                    t = t.BaseType;
                }
            }
            catch (System.Exception) { }
            return null;
        }
    }
}
