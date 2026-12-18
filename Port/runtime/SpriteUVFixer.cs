using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace BroforceAndroid
{
    /// <summary>
    /// Re-syncs every SpriteBase-derived sprite's uvRect onto mesh.uv each frame.
    ///
    /// Root cause (iOS IL2CPP): the delegate chain that normally calls
    /// SpriteBase.UpdateUVs() throws "IL2CPP does not support marshaling
    /// delegates that point to generic methods" and is silently swallowed.
    /// uvRect keeps updating with the animation frame but mesh.uv never gets
    /// re-synced, so sprites sample one texel. This affects ALL SpriteBase
    /// subclasses (SpriteSM, PackedSprite, SpriteBaseMirror, ...), not just
    /// SpriteSM — which is why e.g. a bro's body (a different subclass) stayed
    /// invisible while its arm (SpriteSM) looked fine.
    ///
    /// Strategy:
    ///   - Collect every instance whose type IsSubclassOf(SpriteBase) (or is
    ///     SpriteBase itself), refreshed ~once/sec.
    ///   - Each frame, read uvRect; only when it changed since last frame do we
    ///     (a) assign mesh.uv directly from uvRect and (b) invoke native
    ///     UpdateUVs() as a backstop. uvRect at runtime is already bleed-inset
    ///     by the game's own SetBleedCompensation, so we MUST NOT call
    ///     SetBleedCompensation ourselves (it mutates uvRect additively).
    ///   - Logs per-type counts so coverage gaps are visible.
    /// </summary>
    public sealed class SpriteUVFixer : MonoBehaviour
    {
        static readonly BindingFlags Flags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        static System.Type spriteBaseType;
        static MethodInfo updateUVs;
        static MethodInfo recalcTexture;
        static MethodInfo calcUVs;
        static FieldInfo uvRectField;
        static FieldInfo windingField;
        static FieldInfo pixelsPerUVField;
        static bool resolved;

        /// <summary>
        /// Sprites whose pixelsPerUV did not match their material texture (RecalcTexture never
        /// ran for them, so uvRect was computed against a stale/default texture size). The
        /// flagpole is the visible case: pixelDimensions=(8,64) but uvRect.width=0.125 because
        /// pixelsPerUV was 64x64, so it sampled a 1px sliver of an 8x64 texture and looked
        /// "missing". Corrected once per instance by re-running the game's own recalculation.
        /// </summary>
        readonly HashSet<MonoBehaviour> scaled = new HashSet<MonoBehaviour>();
        // A sprite can swap its material's mainTexture at runtime (e.g. the tank driver icon:
        // TankBroTankTurret.ShowDriverSprite copies the pilot's hero sheet onto the icon).
        // pixelsPerUV is then stale, so the icon samples the wrong 20x20 region of the new hero
        // sheet. Track the texture object per sprite and re-run FixPixelScale when it changes.
        readonly Dictionary<MonoBehaviour, Texture> lastTexture = new Dictionary<MonoBehaviour, Texture>();
        int scaledFixed;
        int scaledSkipped;

        readonly List<MonoBehaviour> sprites = new List<MonoBehaviour>(2048);
        readonly Dictionary<MonoBehaviour, Rect> lastRect = new Dictionary<MonoBehaviour, Rect>(2048);
        readonly Dictionary<string, int> typeCounts = new Dictionary<string, int>(32);
        float nextRefresh;
        float lastReport;
        int writes;
        int invokeOK;
        int invokeErr;
        int unchanged;
        int nullMesh;
        int verifyOK;
        int verifyFail;
        readonly List<string> failSamples = new List<string>(24);
        readonly List<string> nullSamples = new List<string>(24);
        readonly List<string> tinySamples = new List<string>(24);

        static string NameOf(MonoBehaviour mb)
        {
            string s = mb.name;
            for (Transform p = mb.transform.parent; p != null; p = p.parent) s = p.name + "/" + s;
            return s + "[" + mb.GetType().Name + "]";
        }

        static void Sample(List<string> bucket, string name)
        {
            if (bucket.Count < 20 && !bucket.Contains(name)) bucket.Add(name);
        }

        void LateUpdate()
        {
            if (!resolved) Resolve();
            if (spriteBaseType == null)
            {
                if (Time.realtimeSinceStartup - lastReport > 5f)
                {
                    lastReport = Time.realtimeSinceStartup;
                    DevLink.Send("UVFIX spriteBaseType=MISSING");
                }
                return;
            }
            if (Time.realtimeSinceStartup >= nextRefresh)
            {
                nextRefresh = Time.realtimeSinceStartup + 1f;
                RefreshList();
            }
            typeCounts.Clear();
            for (int i = 0; i < sprites.Count; i++)
            {
                MonoBehaviour mb = sprites[i];
                if (mb == null) continue;
                if (!mb.gameObject.activeInHierarchy) continue;
                FixOne(mb);
            }
            if (Time.realtimeSinceStartup - lastReport > 5f)
            {
                lastReport = Time.realtimeSinceStartup;
                string types = "";
                foreach (var kv in typeCounts) types += kv.Key + ":" + kv.Value + " ";
                DevLink.Send("UVFIX total=" + sprites.Count
                    + " writes=" + writes + " unchanged=" + unchanged
                    + " verifyOK=" + verifyOK + " verifyFail=" + verifyFail
                    + " invokeOK=" + invokeOK + " invokeErr=" + invokeErr
                    + " nullMesh=" + nullMesh
                    + " scaled=" + scaled.Count + " scaledFixed=" + scaledFixed
                    + " [" + types.TrimEnd() + "]");
                scaledFixed = 0;
                if (failSamples.Count > 0) DevLink.Send("UVFIX fail: " + string.Join(" | ", failSamples.ToArray()));
                if (nullSamples.Count > 0) DevLink.Send("UVFIX nullMesh: " + string.Join(" | ", nullSamples.ToArray()));
                if (tinySamples.Count > 0) DevLink.Send("UVFIX tinyVerts: " + string.Join(" | ", tinySamples.ToArray()));
                writes = 0; unchanged = 0; verifyOK = 0; verifyFail = 0;
                invokeOK = 0; invokeErr = 0; nullMesh = 0;
                failSamples.Clear(); nullSamples.Clear(); tinySamples.Clear();
            }
        }

        void FixPixelScale(MonoBehaviour mb)
        {
            if (pixelsPerUVField == null || recalcTexture == null) return;
            Renderer rend = mb.GetComponent<Renderer>();
            Texture2D tex = rend != null && rend.sharedMaterial != null
                ? rend.sharedMaterial.mainTexture as Texture2D : null;
            if (tex == null) return;

            Vector2 puv = Vector2.zero;
            object raw = pixelsPerUVField.GetValue(mb);
            if (raw is Vector2) puv = (Vector2)raw;
            if (Mathf.Approximately(puv.x, tex.width) && Mathf.Approximately(puv.y, tex.height))
            {
                scaledSkipped++;
                return;
            }

            System.Type t = mb.GetType();
            FieldInfo llpField = t.GetField("lowerLeftPixel", Flags);
            FieldInfo pdField = t.GetField("pixelDimensions", Flags);
            MethodInfo setLLP = t.GetMethod("SetLowerLeftPixel", Flags, null, new[] { typeof(Vector2) }, null);
            MethodInfo setPD = t.GetMethod("SetPixelDimensions", Flags, null, new[] { typeof(Vector2) }, null);
            try
            {
                recalcTexture.Invoke(mb, null);
                if (setLLP != null && llpField != null && llpField.GetValue(mb) is Vector2)
                    setLLP.Invoke(mb, new object[] { (Vector2)llpField.GetValue(mb) });
                if (setPD != null && pdField != null && pdField.GetValue(mb) is Vector2)
                    setPD.Invoke(mb, new object[] { (Vector2)pdField.GetValue(mb) });
                if (calcUVs != null) calcUVs.Invoke(mb, null);
                if (updateUVs != null) updateUVs.Invoke(mb, null);
                scaledFixed++;
                if (scaledFixed <= 8)
                    DevLink.Send("UVFIX scale-fix " + NameOf(mb) + " tex=" + tex.width + "x" + tex.height
                        + " oldPuv=(" + puv.x + "," + puv.y + ")");
            }
            catch (System.Exception e)
            {
                DevLink.Send("UVFIX scale-fail " + NameOf(mb) + " : " + e.GetType().Name + " " + e.Message);
            }
        }

        void FixOne(MonoBehaviour mb)
        {
            string tn = mb.GetType().Name;
            int c; typeCounts.TryGetValue(tn, out c); typeCounts[tn] = c + 1;

            // Correct stale pixelsPerUV BEFORE reading uvRect: the game computed uvRect with
            // the wrong texture size, so the write below would copy a wrong rect verbatim.
            // Also re-check whenever the material's mainTexture object changed (driver icons).
            bool first = scaled.Add(mb);
            Texture currentTexture = null;
            Renderer renderer = mb.GetComponent<Renderer>();
            if (renderer != null && renderer.sharedMaterial != null)
                currentTexture = renderer.sharedMaterial.mainTexture;
            Texture seenTexture;
            bool textureChanged = !lastTexture.TryGetValue(mb, out seenTexture) || seenTexture != currentTexture;
            if (textureChanged) lastTexture[mb] = currentTexture;
            if (first || textureChanged) FixPixelScale(mb);

            object rawRect = uvRectField.GetValue(mb);
            if (!(rawRect is Rect)) return;
            Rect r = (Rect)rawRect;

            Rect prev;
            if (lastRect.TryGetValue(mb, out prev) && prev == r)
            {
                unchanged++;
                return;
            }
            lastRect[mb] = r;

            MeshFilter filter = mb.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null) { nullMesh++; Sample(nullSamples, NameOf(mb)); return; }
            if (mesh.vertexCount < 4) { Sample(tinySamples, NameOf(mb) + " v=" + mesh.vertexCount); return; }

            bool cw = true;
            if (windingField != null)
            {
                object w = windingField.GetValue(mb);
                cw = (w == null) || w.ToString() == "CW";
            }
            Vector2 p0 = new Vector2(r.x, r.yMax);
            Vector2 p1 = new Vector2(r.x, r.y);
            Vector2 p2 = new Vector2(r.xMax, r.y);
            Vector2 p3 = new Vector2(r.xMax, r.yMax);
            Vector2[] target = cw ? new[] { p0, p1, p2, p3 } : new[] { p3, p2, p1, p0 };
            mesh.uv = target;
            writes++;

            if (updateUVs != null)
            {
                try { updateUVs.Invoke(mb, null); invokeOK++; }
                catch { invokeErr++; }
            }

            // Read-back verify on the mesh used for rendering. If this fails while
            // meshdiag shows sm/im/field IDs differ, the fixer wrote the wrong mesh.
            Vector2[] after = mesh.uv;
            if (after != null && after.Length >= 4 &&
                after[0] == target[0] && after[1] == target[1] &&
                after[2] == target[2] && after[3] == target[3])
                verifyOK++;
            else
            {
                verifyFail++;
                Sample(failSamples, NameOf(mb));
            }
        }

        void RefreshList()
        {
            sprites.Clear();
            lastRect.Clear();
            lastTexture.Clear();
            Object[] all = FindObjectsOfType(spriteBaseType);
            for (int i = 0; i < all.Length; i++)
            {
                MonoBehaviour mb = all[i] as MonoBehaviour;
                if (mb != null) sprites.Add(mb);
            }
        }

        static void Resolve()
        {
            foreach (Assembly asm in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                System.Type t = null;
                try { t = asm.GetType("SpriteBase", false); }
                catch { t = null; }
                if (t == null) continue;
                spriteBaseType = t;
                uvRectField = t.GetField("uvRect", Flags);
                windingField = t.GetField("winding", Flags);
                pixelsPerUVField = t.GetField("pixelsPerUV", Flags);
                updateUVs = t.GetMethod("UpdateUVs", Flags);
                recalcTexture = t.GetMethod("RecalcTexture", Flags);
                calcUVs = t.GetMethod("CalcUVs", Flags);
                break;
            }
            resolved = true;
        }
    }
}
