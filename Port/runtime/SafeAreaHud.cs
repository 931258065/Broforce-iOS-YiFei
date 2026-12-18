using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace BroforceAndroid
{
    /// <summary>
    /// Keeps the in-game player HUD inside Screen.safeArea.
    ///
    /// PlayerHUD.SetPosition anchors the lives/avatar HUD at Screen.height/16 pixels from the
    /// screen corner (designed for square-cornered monitors). On an iPhone that point sits
    /// inside the rounded corner / notch, so "LIVES" and the avatar are clipped. This component
    /// recomputes the same anchor the game would, but measured from the safe area edges, and
    /// moves the HUD root there every frame (the game itself only repositions on resolution or
    /// camera changes, so our write wins).
    /// </summary>
    public sealed class SafeAreaHud : MonoBehaviour
    {
        static readonly BindingFlags Flags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        static System.Type hudType;
        static FieldInfo playerNumField;
        static System.Type followType;
        static MethodInfo followInstance;
        static FieldInfo uiCameraField;
        static System.Type levelTitleType;
        static MethodInfo levelTitleOffset;
        static bool resolved;

        readonly List<MonoBehaviour> huds = new List<MonoBehaviour>(8);
        float nextRefresh;
        float nextReport;
        float lastWidth, lastHeight;
        int moved;

        void LateUpdate()
        {
            if (Application.platform != RuntimePlatform.IPhonePlayer) return;
            Rect safe = Screen.safeArea;
            if (safe.width <= 0f || safe.height <= 0f) return;
            if (!resolved) Resolve();
            if (hudType == null) return;

            if (Time.realtimeSinceStartup >= nextRefresh)
            {
                nextRefresh = Time.realtimeSinceStartup + 1f;
                huds.Clear();
                Object[] all = FindObjectsOfType(hudType);
                for (int i = 0; i < all.Length; i++)
                {
                    MonoBehaviour mb = all[i] as MonoBehaviour;
                    if (mb != null) huds.Add(mb);
                }
            }

            Camera ui = UiCamera();
            if (ui == null) return;

            float width = Screen.width, height = Screen.height;
            for (int i = 0; i < huds.Count; i++)
            {
                MonoBehaviour hud = huds[i];
                if (hud == null || !hud.gameObject.activeInHierarchy) continue;
                object rawNum = playerNumField != null ? playerNumField.GetValue(hud) : null;
                int playerNum = rawNum is int ? (int)rawNum : -1;
                if (playerNum < 0 || playerNum > 3) continue;

                // Same anchor the game computes, but inside the safe area.
                float margin = height / 16f;
                float x, y;
                switch (playerNum)
                {
                    case 0:
                        x = safe.xMin + margin;
                        y = safe.yMin + margin;
                        break;
                    case 1:
                        x = safe.xMax - margin;
                        y = safe.yMin + margin;
                        break;
                    case 2:
                        x = safe.xMin + margin;
                        y = safe.yMax - margin;
                        break;
                    default:
                        x = safe.xMax - margin;
                        y = safe.yMax - margin;
                        break;
                }
                Vector3 world = ui.ScreenToWorldPoint(new Vector3(x, y, 5f));
                if (levelTitleOffset != null)
                {
                    try { world += Vector3.up * (float)levelTitleOffset.Invoke(null, null); }
                    catch { }
                }
                if (hud.transform.position != world) moved++;
                hud.transform.position = world;
                ClampInto(hud.transform, ui, safe);
            }

            if (Time.realtimeSinceStartup - nextReport > 5f)
            {
                nextReport = Time.realtimeSinceStartup + 5f;
                if (width != lastWidth || height != lastHeight)
                {
                    lastWidth = width;
                    lastHeight = height;
                    DevLink.Send("SAFEAREA screen=" + width + "x" + height
                        + " safe=(" + safe.xMin.ToString("F0") + "," + safe.yMin.ToString("F0") + ")"
                        + " " + safe.width.ToString("F0") + "x" + safe.height.ToString("F0")
                        + " huds=" + huds.Count + " moved=" + moved);
                    moved = 0;
                }
            }
        }

        /// <summary>
        /// Shifts the HUD root so its rendered bounds stay inside the safe area. The game
        /// anchors by a single point, but the lives panel/avatar extend below and left of it,
        /// so the anchor alone (height/16 px from the corner) still leaves the panel clipped.
        /// </summary>
        static void ClampInto(Transform root, Camera cam, Rect safe)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>();
            bool any = false;
            Bounds bounds = new Bounds();
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (!any) { bounds = r.bounds; any = true; }
                else bounds.Encapsulate(r.bounds);
            }
            if (!any) return;

            Vector3 sMin = cam.WorldToScreenPoint(new Vector3(bounds.min.x, bounds.min.y, 0f));
            Vector3 sMax = cam.WorldToScreenPoint(new Vector3(bounds.max.x, bounds.max.y, 0f));
            if (sMax.x < sMin.x) { float t = sMin.x; sMin.x = sMax.x; sMax.x = t; }
            if (sMax.y < sMin.y) { float t = sMin.y; sMin.y = sMax.y; sMax.y = t; }

            const float margin = 8f;
            Rect area = new Rect(safe.xMin + margin, safe.yMin + margin,
                safe.width - margin * 2f, safe.height - margin * 2f);
            float dx = 0f, dy = 0f;
            if (sMin.x < area.xMin) dx = area.xMin - sMin.x;
            else if (sMax.x > area.xMax) dx = area.xMax - sMax.x;
            if (sMin.y < area.yMin) dy = area.yMin - sMin.y;
            else if (sMax.y > area.yMax) dy = area.yMax - sMax.y;
            if (Mathf.Abs(dx) < 0.5f && Mathf.Abs(dy) < 0.5f) return;

            float worldPerPixelY = cam.orthographicSize * 2f / Screen.height;
            float worldPerPixelX = cam.orthographicSize * 2f * cam.aspect / Screen.width;
            root.position += new Vector3(dx * worldPerPixelX, dy * worldPerPixelY, 0f);
        }

        static Camera UiCamera()
        {
            if (followType == null) return null;
            object inst = followInstance != null ? followInstance.Invoke(null, null) : null;
            if (inst == null) return null;
            return uiCameraField != null ? uiCameraField.GetValue(inst) as Camera : null;
        }

        static void Resolve()
        {
            resolved = true;
            foreach (Assembly asm in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                if (hudType == null)
                {
                    System.Type t = null;
                    try { t = asm.GetType("PlayerHUD", false); } catch { t = null; }
                    if (t != null)
                    {
                        hudType = t;
                        playerNumField = t.GetField("playerNum", Flags);
                    }
                }
                if (followType == null)
                {
                    System.Type t = null;
                    try { t = asm.GetType("SortOfFollow", false); } catch { t = null; }
                    if (t != null)
                    {
                        followType = t;
                        followInstance = t.GetMethod("GetInstance", Flags);
                        uiCameraField = t.GetField("UICamera", Flags);
                    }
                }
                if (levelTitleType == null)
                {
                    System.Type t = null;
                    try { t = asm.GetType("LevelTitle", false); } catch { t = null; }
                    if (t != null)
                    {
                        levelTitleType = t;
                        levelTitleOffset = t.GetMethod("GetOffset", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    }
                }
            }
        }
    }
}
