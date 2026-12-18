using UnityEngine;

namespace BroforceAndroid
{
    /// <summary>
    /// Keeps the touch overlay alive. When the overlay object is torn down (scene reload,
    /// pause screen) the player loses every control and is stuck, which is what happened
    /// on the pause menu: a touch player had no way to choose RESUME GAME.
    /// </summary>
    public sealed class OverlayWatchdog : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (Application.platform != RuntimePlatform.IPhonePlayer) return;
            var host = new GameObject("Broforce Overlay Watchdog");
            // The game's pause deactivates every GameObject that is not tagged Unpausable.
            // Without the tag the watchdog, the diagnostics and the debug link all die the
            // moment the player pauses.
            try { host.tag = "Unpausable"; } catch (System.Exception) { }
            Object.DontDestroyOnLoad(host);
            host.AddComponent<OverlayWatchdog>();
            host.AddComponent<SpriteUVFixer>();
            host.AddComponent<SafeAreaHud>();
            host.AddComponent<ModPanel>();
            host.AddComponent<MaterialFallback>();
            host.AddComponent<UiCanvasFix>();
            host.AddComponent<CheatLoop>();
            host.AddComponent<TrailFix>();
            host.AddComponent<DevLink>();
            if (Diagnostics.instance == null) host.AddComponent<Diagnostics>();
            try { Application.targetFrameRate = 120; QualitySettings.vSyncCount = 0; } catch (System.Exception) { }
        }

        float nextCheck;
        float nextAspectCheck;

        void Update()
        {
            if (Time.realtimeSinceStartup >= nextAspectCheck)
            {
                nextAspectCheck = Time.realtimeSinceStartup + 0.5f;
                FixMenuAspect();
            }
            if (Time.realtimeSinceStartup < nextCheck) return;
            nextCheck = Time.realtimeSinceStartup + 0.5f;
            TouchControls found = FindObjectOfType<TouchControls>();
            if (found != null) return;
            // FindObjectOfType ignores inactive objects: the pause screen deactivates ours
            // instead of destroying it, which is why the red debug line and every button
            // disappear while paused. Wake it back up before falling back to a new instance.
            TouchControls[] all = Resources.FindObjectsOfTypeAll<TouchControls>();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null) continue;
                all[i].gameObject.SetActive(true);
                all[i].enabled = true;
                Diagnostics.Write("[watchdog] reactivated overlay at t=" + Time.realtimeSinceStartup.ToString("F1")
                    + " scene=" + Application.loadedLevelName);
                return;
            }
            var host = new GameObject("Broforce Touch Controls");
            try { host.tag = "Unpausable"; } catch (System.Exception) { }
            host.AddComponent<TouchControls>();
            Object.DontDestroyOnLoad(host);
            Debug.Log("[BroforceAndroid] touch overlay recreated");
            Diagnostics.Write("[watchdog] overlay recreated at t=" + Time.realtimeSinceStartup.ToString("F1")
                + " scene=" + Application.loadedLevelName + " timeScale=" + Time.timeScale);
        }

        /// <summary>
        /// The menus are laid out for 16:9 and their camera keeps the visible width constant
        /// (orthographicSize = 0.8 / aspect): on a 19.5:9 phone that crops the bottom of the
        /// save-slot menu. Restore the 16:9 orthographic size wherever a menu camera matches
        /// that formula; the extra width then shows more background instead of cutting content.
        /// </summary>
        static void FixMenuAspect()
        {
            const float MenuAspect = 16f / 9f;
            float aspect = (float)Screen.width / Screen.height;
            if (aspect <= MenuAspect + 0.01f) return;
            if (!LooksLikeMenuScene(Application.loadedLevelName)) return;
            float expected = 0.8f / aspect;
            Camera[] cameras = Camera.allCameras;
            for (int i = 0; i < cameras.Length; i++)
            {
                Camera camera = cameras[i];
                if (camera == null || !camera.orthographic) continue;
                // Menus derive their visible width from the aspect (size ~0.3-0.5 on a
                // phone). Anything in that range is a menu camera and needs the 16:9 size,
                // otherwise save-slot rows at the bottom get cropped.
                float size = camera.orthographicSize;
                if (size <= 0.05f || size >= 0.75f) continue;
                if (Mathf.Abs(size - expected) > 0.06f && size > 0.5f) continue;
                camera.orthographicSize = 0.8f / MenuAspect;
            }
        }

        static bool LooksLikeMenuScene(string scene)
        {
            if (string.IsNullOrEmpty(scene)) return false;
            return scene.IndexOf("Menu", System.StringComparison.OrdinalIgnoreCase) >= 0
                || scene.IndexOf("Intro", System.StringComparison.OrdinalIgnoreCase) >= 0
                || scene.IndexOf("Select", System.StringComparison.OrdinalIgnoreCase) >= 0
                || scene.IndexOf("Join", System.StringComparison.OrdinalIgnoreCase) >= 0
                || scene.IndexOf("WorldMap", System.StringComparison.OrdinalIgnoreCase) >= 0
                || scene.IndexOf("Start", System.StringComparison.OrdinalIgnoreCase) >= 0
                || scene.IndexOf("Save", System.StringComparison.OrdinalIgnoreCase) >= 0
                || scene.IndexOf("Lobby", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
