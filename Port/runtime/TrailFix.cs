using System;
using System.Collections.Generic;
using UnityEngine;

namespace BroforceAndroid
{
    /// <summary>
    /// Bullet / laser trails are TrailRenderer / LineRenderer components. Their original
    /// materials use Unity built-in particle shaders; on iOS those render as flat white
    /// (the per-vertex colour gradient — orange sniper tracer, red laser — is lost).
    /// Re-material trails with our vertex-colour shader so the intended gradient shows.
    /// Custom LineRenderer materials (blood streams, whip, helicopter path) are left alone.
    /// </summary>
    public sealed class TrailFix : MonoBehaviour
    {
        static Shader trailShader;
        static bool shaderProbed;
        static readonly Dictionary<Material, Material> cache = new Dictionary<Material, Material>();
        float next;
        int reported;

        void Update()
        {
            if (Time.realtimeSinceStartup < next) return;
            next = Time.realtimeSinceStartup + 0.5f;
            try { Scan(); } catch (Exception) { }
        }

        static Shader TrailShader()
        {
            if (shaderProbed) return trailShader;
            shaderProbed = true;
            try { trailShader = Resources.Load<Shader>("Shaders/Unlit_VertexColorTrail"); } catch (Exception) { trailShader = null; }
            if (trailShader == null)
            {
                try { trailShader = Shader.Find("Broforce/TrailVertexColor"); } catch (Exception) { trailShader = null; }
            }
            return trailShader;
        }

        static bool IsStockTrailShader(Material old)
        {
            if (old == null) return false;
            if (old.shader == null) return true;
            string n = old.shader.name ?? "";
            // Built-in particle / sprite / legacy trail materials are the ones that lost
            // vertex colours; custom game shaders (blood, whip, paths) must stay untouched.
            return n.IndexOf("Particles", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Legacy", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Sprites", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("InternalError", StringComparison.OrdinalIgnoreCase) >= 0
                || n.StartsWith("Broforce/TrailVertexColor");
        }

        static Material Convert(Material old, Shader sh)
        {
            Material cached;
            if (cache.TryGetValue(old, out cached) && cached != null) return cached;
            Material m = new Material(sh);
            m.name = old.name + " (trail-fixed)";
            if (old.mainTexture != null) m.mainTexture = old.mainTexture;
            try
            {
                if (old.HasProperty("_TintColor")) m.SetColor("_TintColor", old.GetColor("_TintColor"));
                if (old.HasProperty("_Color")) m.SetColor("_Color", old.GetColor("_Color"));
                m.mainTextureScale = old.mainTextureScale;
                m.mainTextureOffset = old.mainTextureOffset;
                m.renderQueue = old.renderQueue;
            }
            catch (Exception) { }
            cache[old] = m;
            return m;
        }

        void Scan()
        {
            Shader sh = TrailShader();
            if (sh == null) return;
            int fixedNow = 0;

            TrailRenderer[] trails = FindObjectsOfType<TrailRenderer>();
            for (int i = 0; i < trails.Length; i++)
            {
                TrailRenderer tr = trails[i];
                if (tr == null || !tr.enabled || tr.sharedMaterial == null) continue;
                Material old = tr.sharedMaterial;
                if (old.shader == sh) continue;
                if (!IsStockTrailShader(old)) continue;
                tr.sharedMaterial = Convert(old, sh);
                fixedNow++;
                if (reported < 8)
                {
                    reported++;
                    DevLink.Send("TRAILFIX trail '" + tr.gameObject.name + "' was='" + (old.shader != null ? old.shader.name : "null") + "' tex='" + (old.mainTexture != null ? old.mainTexture.name : "none") + "'");
                }
            }

            LineRenderer[] lines = FindObjectsOfType<LineRenderer>();
            for (int i = 0; i < lines.Length; i++)
            {
                LineRenderer lr = lines[i];
                if (lr == null || !lr.enabled || lr.sharedMaterial == null) continue;
                Material old = lr.sharedMaterial;
                if (old.shader == sh || !IsStockTrailShader(old)) continue;
                lr.sharedMaterial = Convert(old, sh);
                fixedNow++;
            }
            if (fixedNow > 0) DevLink.Send("TRAILFIX total=" + fixedNow);
        }
    }
}
