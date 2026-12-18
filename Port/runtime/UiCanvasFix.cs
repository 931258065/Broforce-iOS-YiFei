using System;
using System.Reflection;
using UnityEngine;

namespace BroforceAndroid
{
    /// <summary>
    /// Menu screens are authored for 16:9. On a 19.5:9 phone their CanvasScaler usually
    /// matches width only, which pushes bottom-anchored content (save-slot progress,
    /// score rows) off the screen. Flip menu canvases to "match height" so the vertical
    /// layout stays inside the display.
    /// </summary>
    public sealed class UiCanvasFix : MonoBehaviour
    {
        static Type scalerType;
        static PropertyInfo matchProp;
        static bool probed;
        float next;

        void Update()
        {
            if (Time.realtimeSinceStartup < next) return;
            next = Time.realtimeSinceStartup + 2f;
            try { Fix(); } catch (Exception) { }
        }

        void Fix()
        {
            string scene = Application.loadedLevelName;
            if (!LooksLikeMenu(scene)) return;
            if (!probed)
            {
                probed = true;
                foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t = null;
                    try { t = asm.GetType("UnityEngine.UI.CanvasScaler", false); } catch (Exception) { t = null; }
                    if (t == null) continue;
                    scalerType = t;
                    matchProp = t.GetProperty("matchWidthOrHeight");
                    break;
                }
            }
            if (scalerType == null || matchProp == null) return;

            UnityEngine.Object[] all = FindObjectsOfType(scalerType);
            int changed = 0;
            for (int i = 0; i < all.Length; i++)
            {
                MonoBehaviour mb = all[i] as MonoBehaviour;
                if (mb == null) continue;
                object raw = matchProp.GetValue(mb, null);
                if (!(raw is float)) continue;
                if ((float)raw > 0.5f) continue;
                matchProp.SetValue(mb, 1f, null);
                changed++;
            }
            if (changed > 0)
                DevLink.Send("CANVASFIX matchHeight=" + changed + " scene=" + scene);
        }

        static bool LooksLikeMenu(string scene)
        {
            if (string.IsNullOrEmpty(scene)) return false;
            return scene.IndexOf("Menu", StringComparison.OrdinalIgnoreCase) >= 0
                || scene.IndexOf("Start", StringComparison.OrdinalIgnoreCase) >= 0
                || scene.IndexOf("Select", StringComparison.OrdinalIgnoreCase) >= 0
                || scene.IndexOf("Save", StringComparison.OrdinalIgnoreCase) >= 0
                || scene.IndexOf("Lobby", StringComparison.OrdinalIgnoreCase) >= 0
                || scene.IndexOf("Join", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
