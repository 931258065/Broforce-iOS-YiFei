using System.Reflection;
using UnityEngine;

namespace BroforceAndroid
{
    /// <summary>
    /// Repairs materials whose shader is missing or failed to compile in the iOS player.
    /// Those render with Unity's magenta error shader; the game creates a few materials at
    /// runtime via Shader.Find, and any name we could not port shows up as a magenta block
    /// (e.g. some characters' HUD elements). We swap the material for a known-good ported
    /// shader and keep the texture, so the element renders with correct artwork instead.
    /// </summary>
    public sealed class MaterialFallback : MonoBehaviour
    {
        static Shader fallback;
        static Texture2D transparent;
        float nextScan;
        int fixedTotal;

        void Update()
        {
            if (Time.realtimeSinceStartup < nextScan) return;
            nextScan = Time.realtimeSinceStartup + 6f;
            try { Scan(); } catch (System.Exception) { }
        }

        void Scan()
        {
            if (fallback == null)
            {
                fallback = Shader.Find("Unlit/Depth Cutout With Image");
                if (fallback == null) return;
            }
            if (transparent == null)
            {
                transparent = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                Color32[] px = new Color32[4];
                for (int i = 0; i < 4; i++) px[i] = new Color32(255, 255, 255, 0);
                transparent.SetPixels32(px);
                transparent.Apply();
            }

            Renderer[] all = FindObjectsOfType<Renderer>();
            int fixedNow = 0;
            for (int i = 0; i < all.Length; i++)
            {
                Renderer r = all[i];
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                Material m = r.sharedMaterial;
                if (m == null) continue;
                Shader s = m.shader;
                if (s != null && s.name.IndexOf("InternalError", System.StringComparison.OrdinalIgnoreCase) < 0) continue;

                Material replacement = new Material(fallback);
                replacement.name = m.name + " (patched)";
                // A missing texture would otherwise render the fallback as a solid white
                // blob (the stray white bubbles seen in game); draw nothing instead.
                replacement.mainTexture = m.mainTexture != null ? m.mainTexture : transparent;
                try
                {
                    if (m.HasProperty("_Color")) replacement.SetColor("_Color", m.GetColor("_Color"));
                    if (m.HasProperty("_TintColor")) replacement.SetColor("_TintColor", m.GetColor("_TintColor"));
                    if (m.HasProperty("_MainTex")) replacement.SetTexture("_MainTex", m.mainTexture);
                }
                catch (System.Exception) { }
                r.sharedMaterial = replacement;
                fixedNow++;
                if (fixedTotal + fixedNow <= 12)
                    DevLink.Send("SHADERFIX '" + r.gameObject.name + "' was='" + (m.shader != null ? m.shader.name : "null") + "' tex='" + (m.mainTexture != null ? m.mainTexture.name : "none") + "'");
            }
            fixedTotal += fixedNow;
            if (fixedNow > 0) DevLink.Send("SHADERFIX total=" + fixedTotal);
        }
    }
}
