using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using UnityEngine;

namespace BroforceAndroid
{
    /// <summary>Multi-touch controls that feed the game's existing Rewired keyboard map.</summary>
    public sealed class TouchControls : MonoBehaviour
    {
        [DllImport("__Internal")]
        static extern void UnitySetKeyState(int key, int state);

        sealed class Button
        {
            public readonly KeyCode key;
            public readonly string label;
            public readonly bool small;
            public Vector2 center;
            public Vector2 defaultCenter;
            public Vector2 offset;
            public float scale = 1f;
            public float alpha = 1f;
            public float radius;
            public int holders;

            public Button(KeyCode key, string label, bool small)
            {
                this.key = key;
                this.label = label;
                this.small = small;
            }
        }

        const int DirLeft = 1;
        const int DirRight = 2;
        const int DirUp = 4;
        const int DirDown = 8;

        readonly Button fire = new Button(KeyCode.Z, "FIRE", false);
        readonly Button jump = new Button(KeyCode.UpArrow, "JUMP", false);
        readonly Button special = new Button(KeyCode.X, "SPECIAL", false);
        readonly Button melee = new Button(KeyCode.C, "MELEE", false);
        readonly Button dash = new Button(KeyCode.LeftShift, "DASH", true);
        readonly Button flex = new Button(KeyCode.V, "FLEX", true);
        readonly Button pause = new Button(KeyCode.Escape, "II", true);
        // The game's own menus (pause, options, map) are driven by keyboard confirm/cancel,
        // which a touch player otherwise cannot reach at all. Always available.
        readonly Button confirm = new Button(KeyCode.Return, "OK", true);
        readonly Button cancel = new Button(KeyCode.Escape, "BACK", true);
        Button[] buttons;
        readonly Dictionary<int, Button> pointers = new Dictionary<int, Button>();
        readonly Dictionary<KeyCode, int> pressed = new Dictionary<KeyCode, int>();

        Texture2D circle;
        GUIStyle labelStyle;
        GUIStyle smallStyle;
        int stickPointer = -1;
        int stickDirs;
        public static bool EditMode;
        Button editButton;
        int editPointer = -1;
        Vector2 editStartPoint;
        Vector2 editStartOffset;
        bool editStick;
        int editSelected = -1;          // -1 = joystick, 0..buttons-1 = button
        bool editLocked;
        Rect editBar, editSizeSlider, editAlphaSlider, editLockRect, editDoneRect, editDefaultRect;
        int editSlider = -1;
        float unit;
        float stickRadius;
        float deadZone;
        float stickZoneRight;
        Vector2 basePosition;
        Vector2 knobPosition;
        Vector2 idlePosition;
        int lastWidth;
        int lastHeight;
        float nextGamepadCheck;
        bool controlsVisible = true;
        float stickOpacity = 1f, buttonOpacity = 1f, buttonScale = 1f;
        bool stickOnRight;
        bool hideStick;
        float stickZoneLeft;

        void Awake()
        {
            buttons = new[] { fire, jump, special, melee, dash, flex, pause, confirm, cancel };
            LoadButtonOffsets();
            LoadButtonSizes();
            circle = new Texture2D(64, 64, TextureFormat.RGBA32, false);
            circle.wrapMode = TextureWrapMode.Clamp;
            Color32[] pixels = new Color32[64 * 64];
            for (int y = 0; y < 64; y++)
            {
                for (int x = 0; x < 64; x++)
                {
                    float dx = (x + 0.5f - 32f) / 31.5f;
                    float dy = (y + 0.5f - 32f) / 31.5f;
                    float distance = Mathf.Sqrt(dx * dx + dy * dy);
                    byte alpha = (byte)(255 * Mathf.Clamp01((1f - distance) * 12f));
                    pixels[y * 64 + x] = new Color32(255, 255, 255, alpha);
                }
            }
            circle.SetPixels32(pixels);
            circle.Apply();
        }

        string lastSceneName;
        float fpsSmoothed;
        float fpsTimer;
        int fpsFrames;

        void Update()
        {
            // Smoothed FPS for the optional top-left counter.
            fpsTimer += Time.unscaledDeltaTime;
            fpsFrames++;
            if (fpsTimer >= 0.35f)
            {
                fpsSmoothed = fpsFrames / Mathf.Max(0.001f, fpsTimer);
                fpsFrames = 0;
                fpsTimer = 0f;
            }
            // The layout editor must never leak into gameplay: leave it as soon as the
            // scene changes (level switch, death-restart, cutscene, menu).
            string sceneNow = Application.loadedLevelName;
            if (sceneNow != lastSceneName)
            {
                lastSceneName = sceneNow;
                EditMode = false;
            }
            if (Screen.width != lastWidth || Screen.height != lastHeight) LayoutControls();
            if (EditMode)
            {
                if (ModPanel.IsOpen) ModPanel.DebugCommand("close");
                HandleEditInput();
                ReleaseAllControls();
                return;
            }
            if (ModPanel.IsOpen)
            {
                ReleaseAllControls();
                return;
            }
            // After a tap-to-skip cutscene, briefly swallow game input so a button
            // touched during the skip can't latch on (the "keeps firing" bug).
            if (Time.realtimeSinceStartup - Hooks.skipCutsceneTime < 0.6f)
            {
                ReleaseAllControls();
                return;
            }
            if (Time.realtimeSinceStartup >= nextGamepadCheck)
            {
                nextGamepadCheck = Time.realtimeSinceStartup + 2f;
                bool connected = false;
                string[] names = Input.GetJoystickNames();
                for (int i = 0; i < names.Length; i++)
                    if (!string.IsNullOrEmpty(names[i])) connected = true;
                if (connected == controlsVisible)
                {
                    controlsVisible = !connected;
                    if (!controlsVisible) ReleaseAllControls();
                }
            }
            if (!controlsVisible) return;

            for (int i = 0; i < Input.touchCount; i++)
            {
                Touch touch = Input.GetTouch(i);
                Vector2 point = new Vector2(touch.position.x, Screen.height - touch.position.y);
                switch (touch.phase)
                {
                    case TouchPhase.Began:
                        PointerDown(touch.fingerId, point);
                        break;
                    case TouchPhase.Moved:
                    case TouchPhase.Stationary:
                        PointerMove(touch.fingerId, point);
                        break;
                    case TouchPhase.Ended:
                    case TouchPhase.Canceled:
                        PointerUp(touch.fingerId);
                        break;
                }
            }
        }

        /// <summary>Re-read PortSettings and re-layout controls immediately (e.g. after a panel toggle).</summary>
        public void ApplySettings()
        {
            LoadButtonOffsets();
            LoadButtonSizes();
            LayoutControls();
        }

        void LayoutControls()
        {
            lastWidth = Screen.width;
            lastHeight = Screen.height;
            float width = lastWidth;
            float height = lastHeight;
            unit = Mathf.Max(0.75f, Mathf.Min(width / 844f, height / 390f));
            Rect safe = Screen.safeArea;
            float left = safe.xMin;
            float right = width - safe.xMax;
            float bottom = safe.yMin;
            float top = height - safe.yMax;

            PortSettings cfg = PortSettings.Instance;
            float stickScale = Mathf.Clamp(cfg.stickScale, 0.5f, 2f);
            buttonScale = Mathf.Clamp(cfg.buttonScale, 0.5f, 2f);
            stickOpacity = Mathf.Clamp01(cfg.stickOpacity);
            buttonOpacity = Mathf.Clamp01(cfg.buttonOpacity);
            stickOnRight = cfg.stickOnRight;
            hideStick = cfg.hideStick;
            stickRadius = 62f * unit * stickScale;
            deadZone = 14f * unit;
            stickZoneRight = width * 0.42f;
            stickZoneLeft = width * 0.58f;
            float stickX = stickOnRight ? (width - right - 118f * unit) : (left + 118f * unit);
            idlePosition = new Vector2(stickX, height - bottom - 118f * unit);
            if (cfg.stickPosX >= 0f && cfg.stickPosY >= 0f)
                idlePosition = new Vector2(cfg.stickPosX * width, cfg.stickPosY * height);
            basePosition = idlePosition;
            knobPosition = idlePosition;

            float cx = width - right - 148f * unit;
            float cy = height - bottom - 142f * unit;
            float gap = 74f * unit;
            Place(fire, cx - gap, cy, 34f);
            Place(special, cx, cy - gap, 34f);
            Place(melee, cx + gap, cy, 34f);
            Place(jump, cx, cy + gap, 34f);
            Place(dash, cx - gap - 6f * unit, cy + 86f * unit, 25f);
            Place(flex, cx + gap + 6f * unit, cy - 86f * unit, 25f);
            Place(pause, width - right - 44f * unit, top + 104f * unit, 22f);
            Place(confirm, left + 42f * unit, top + 66f * unit, 24f);
            Place(cancel, left + 42f * unit, top + 132f * unit, 24f);
            ApplyOffsets(width, height);
        }

        void ApplyOffsets(float width, float height)
        {
            for (int i = 0; i < buttons.Length; i++)
            {
                Button b = buttons[i];
                b.defaultCenter = b.center;
                b.center += new Vector2(b.offset.x * width, b.offset.y * height);
            }
        }

        void LoadButtonOffsets()
        {
            for (int i = 0; i < buttons.Length; i++) buttons[i].offset = Vector2.zero;
            string raw = PortSettings.Instance.buttonOffsets;
            if (string.IsNullOrEmpty(raw)) return;
            string[] parts = raw.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                string[] kv = parts[i].Split('=');
                if (kv.Length != 2) continue;
                int idx;
                if (!int.TryParse(kv[0], out idx) || idx < 0 || idx >= buttons.Length) continue;
                string[] xy = kv[1].Split(',');
                float x, y;
                if (xy.Length != 2 || !float.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) || !float.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y)) continue;
                buttons[idx].offset = new Vector2(x, y);
            }
        }

        void LoadButtonSizes()
        {
            for (int i = 0; i < buttons.Length; i++) { buttons[i].scale = 1f; buttons[i].alpha = 1f; }
            ApplyIndexed(PortSettings.Instance.buttonSizes, true);
            ApplyIndexed(PortSettings.Instance.buttonAlphas, false);
        }

        void ApplyIndexed(string raw, bool size)
        {
            if (string.IsNullOrEmpty(raw)) return;
            string[] parts = raw.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                string[] kv = parts[i].Split('=');
                if (kv.Length != 2) continue;
                int idx; float value;
                if (!int.TryParse(kv[0], out idx) || idx < 0 || idx >= buttons.Length) continue;
                if (!float.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out value)) continue;
                if (size) buttons[idx].scale = value; else buttons[idx].alpha = value;
            }
        }

        string SaveIndexed(bool size)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < buttons.Length; i++)
            {
                float value = size ? buttons[i].scale : buttons[i].alpha;
                if (Mathf.Abs(value - 1f) < 0.01f) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(i).Append('=').Append(value.ToString("R", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        string SaveButtonOffsets()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < buttons.Length; i++)
            {
                if (buttons[i].offset == Vector2.zero) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(i).Append('=').Append(buttons[i].offset.x.ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(buttons[i].offset.y.ToString("R", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        void Place(Button button, float x, float y, float radius)
        {
            button.center = new Vector2(x, y);
            button.radius = radius * unit * buttonScale * button.scale;
        }

        float EditUnit() { return unit * 0.55f; }

        void LayoutEditBar()
        {
            float u = EditUnit();
            float w = Screen.width;
            float labelW = 120f * u;
            float btnW = 140f * u;
            float gap = 10f * u;
            float right = w - 20f * u;
            float buttonsW = btnW * 3f + gap * 2f;
            float left = 240f * u;                // keep OK/BACK usable
            float trackW = Mathf.Max(240f * u, right - buttonsW - 30f * u - (left + labelW + 8f * u));
            editSizeSlider = new Rect(left + labelW + 8f * u, 12f * u, trackW, 40f * u);
            editAlphaSlider = new Rect(left + labelW + 8f * u, 12f * u + 52f * u, trackW, 40f * u);
            editDefaultRect = new Rect(right - buttonsW, 10f * u, btnW, 92f * u);
            editLockRect = new Rect(right - buttonsW + btnW + gap, 10f * u, btnW, 92f * u);
            editDoneRect = new Rect(right - btnW, 10f * u, btnW, 92f * u);
            editBar = new Rect(0f, 0f, w, 118f * u);
        }

        float CurrentSize()
        {
            if (editSelected < 0) return PortSettings.Instance.stickScale;
            return buttons[editSelected].scale;
        }

        float CurrentAlpha()
        {
            if (editSelected < 0) return PortSettings.Instance.stickOpacity;
            return buttons[editSelected].alpha;
        }

        void SetCurrentSize(float value)
        {
            value = Mathf.Clamp(value, 0.4f, 2.5f);
            if (editSelected < 0) PortSettings.Instance.stickScale = value;
            else buttons[editSelected].scale = value;
            LayoutControls();
            PortSettings.Instance.Save();
        }

        void SetCurrentAlpha(float value)
        {
            value = Mathf.Clamp01(value);
            if (editSelected < 0) PortSettings.Instance.stickOpacity = value;
            else buttons[editSelected].alpha = value;
            PortSettings.Instance.Save();
        }

        void HandleEditInput()
        {
            try { HandleEditInputInner(); }
            catch (System.Exception) { editPointer = -1; editSlider = -1; }
        }

        void HandleEditInputInner()
        {
            float width = Screen.width, height = Screen.height;
            LayoutEditBar();
            for (int i = 0; i < Input.touchCount; i++)
            {
                Touch touch = Input.GetTouch(i);
                Vector2 point = new Vector2(touch.position.x, Screen.height - touch.position.y);
                if (touch.phase == TouchPhase.Began && editPointer == -1)
                {
                    editPointer = touch.fingerId;

                    if (editDoneRect.Contains(point))
                    {
                        PortSettings.Instance.buttonOffsets = SaveButtonOffsets();
                        PortSettings.Instance.buttonSizes = SaveIndexed(true);
                        PortSettings.Instance.buttonAlphas = SaveIndexed(false);
                        PortSettings.Instance.Save();
                        EditMode = false;
                        editPointer = -1;
                        return;
                    }
                    if (editDefaultRect.Contains(point))
                    {
                        PortSettings.Instance.ResetControls();
                        LoadButtonOffsets(); LoadButtonSizes(); LayoutControls();
                        editSelected = -1; continue;
                    }
                    if (editLockRect.Contains(point)) { editLocked = !editLocked; continue; }
                    Rect sizeHit = new Rect(0f, editSizeSlider.y - 12f * unit, editSizeSlider.xMax + 160f * unit, editSizeSlider.height + 24f * unit);
                    Rect alphaHit = new Rect(0f, editAlphaSlider.y - 12f * unit, editAlphaSlider.xMax + 160f * unit, editAlphaSlider.height + 24f * unit);
                    if (sizeHit.Contains(point)) { editSlider = 0; SetCurrentSize(Mathf.Lerp(0.4f, 2.5f, Mathf.Clamp01((point.x - editSizeSlider.x) / editSizeSlider.width))); continue; }
                    if (alphaHit.Contains(point)) { editSlider = 1; SetCurrentAlpha(Mathf.Clamp01((point.x - editAlphaSlider.x) / editAlphaSlider.width)); continue; }
                    if (editLocked) continue;
                    if (point.y < editBar.yMax) continue;

                    editStick = false;
                    editButton = null;
                    float best = stickRadius * 1.6f;
                    if (Vector2.Distance(point, idlePosition) < best) { editStick = true; editSelected = -1; editStartPoint = point; continue; }
                    for (int j = 0; j < buttons.Length; j++)
                    {
                        float d = Vector2.Distance(point, buttons[j].center);
                        if (d < buttons[j].radius * 1.6f && d < best) { best = d; editButton = buttons[j]; editSelected = j; }
                    }
                    editStartPoint = point;
                    editStartOffset = editButton != null ? editButton.offset : Vector2.zero;
                }
                else if (touch.fingerId == editPointer && (touch.phase == TouchPhase.Moved || touch.phase == TouchPhase.Stationary))
                {
                    if (editSlider == 0) { SetCurrentSize(Mathf.Lerp(0.4f, 2.5f, Mathf.Clamp01((point.x - editSizeSlider.x) / editSizeSlider.width))); continue; }
                    if (editSlider == 1) { SetCurrentAlpha(Mathf.Clamp01((point.x - editAlphaSlider.x) / editAlphaSlider.width)); continue; }
                    if (editLocked) continue;
                    Vector2 delta = point - editStartPoint;
                    if (editStick)
                    {
                        idlePosition = new Vector2(Mathf.Clamp(point.x, 0f, width), Mathf.Clamp(point.y, editBar.yMax + stickRadius, height));
                        basePosition = idlePosition;
                        knobPosition = idlePosition;
                        PortSettings.Instance.stickPosX = idlePosition.x / width;
                        PortSettings.Instance.stickPosY = idlePosition.y / height;
                        PortSettings.Instance.Save();
                    }
                    else if (editButton != null)
                    {
                        editButton.offset = editStartOffset + new Vector2(delta.x / width, delta.y / height);
                        editButton.center = editButton.defaultCenter + new Vector2(editButton.offset.x * width, editButton.offset.y * height);
                        PortSettings.Instance.buttonOffsets = SaveButtonOffsets();
                        PortSettings.Instance.Save();
                    }
                }
                else if (touch.fingerId == editPointer && (touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled))
                {
                    editPointer = -1;
                    editSlider = -1;
                    editStick = false;
                    editButton = null;
                    PortSettings.Instance.buttonOffsets = SaveButtonOffsets();
                    PortSettings.Instance.buttonSizes = SaveIndexed(true);
                    PortSettings.Instance.buttonAlphas = SaveIndexed(false);
                    PortSettings.Instance.Save();
                }
            }
        }

        void PointerDown(int id, Vector2 point)
        {
            Button button = Hit(point);
            bool inStickZone = stickOnRight ? point.x > stickZoneLeft : point.x < stickZoneRight;
            if (button == null && inStickZone && stickPointer == -1)
            {
                stickPointer = id;
                basePosition = point;
                UpdateStick(point);
                return;
            }
            pointers[id] = button;
            if (button != null) PressButton(button);
        }

        void PointerMove(int id, Vector2 point)
        {
            if (id == stickPointer)
            {
                UpdateStick(point);
                return;
            }
            Button old;
            if (!pointers.TryGetValue(id, out old)) return;
            Button current = Hit(point);
            if (old == current) return;
            if (old != null) ReleaseButton(old);
            if (current != null) PressButton(current);
            pointers[id] = current;
        }

        void PointerUp(int id)
        {
            if (id == stickPointer)
            {
                stickPointer = -1;
                SetStickDirs(0);
                return;
            }
            Button button;
            if (!pointers.TryGetValue(id, out button)) return;
            pointers.Remove(id);
            if (button != null) ReleaseButton(button);
        }

        Button Hit(Vector2 point)
        {
            Button best = null;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < buttons.Length; i++)
            {
                Button button = buttons[i];
                float distance = Vector2.Distance(point, button.center);
                if (distance < button.radius * 1.3f && distance < bestDistance)
                {
                    best = button;
                    bestDistance = distance;
                }
            }
            return best;
        }

        void PressButton(Button button)
        {
            if (button.holders++ == 0) PressKey(button.key);
        }

        void ReleaseButton(Button button)
        {
            if (button.holders > 0 && --button.holders == 0) ReleaseKey(button.key);
        }

        void PressKey(KeyCode key)
        {
            int count;
            pressed.TryGetValue(key, out count);
            pressed[key] = count + 1;
            if (count == 0) UnitySetKeyState((int)key, 1);
        }

        void ReleaseKey(KeyCode key)
        {
            int count;
            if (!pressed.TryGetValue(key, out count) || count <= 0) return;
            pressed[key] = count - 1;
            if (count == 1) UnitySetKeyState((int)key, 0);
        }

        void UpdateStick(Vector2 point)
        {
            Vector2 delta = point - basePosition;
            float length = delta.magnitude;
            if (length > stickRadius)
            {
                basePosition = point - delta / length * stickRadius;
                delta = point - basePosition;
                length = stickRadius;
            }
            knobPosition = basePosition + delta;
            int dirs = 0;
            if (length > deadZone)
            {
                Vector2 normal = delta / length;
                if (normal.x > 0.38f) dirs |= DirRight;
                if (normal.x < -0.38f) dirs |= DirLeft;
                if (-normal.y > 0.60f) dirs |= DirUp;
                if (-normal.y < -0.38f) dirs |= DirDown;
            }
            SetStickDirs(dirs);
        }

        void SetStickDirs(int dirs)
        {
            int changed = dirs ^ stickDirs;
            if (changed == 0) return;
            ToggleDirection(changed, dirs, DirLeft, KeyCode.LeftArrow);
            ToggleDirection(changed, dirs, DirRight, KeyCode.RightArrow);
            ToggleDirection(changed, dirs, DirUp, KeyCode.UpArrow);
            ToggleDirection(changed, dirs, DirDown, KeyCode.DownArrow);
            stickDirs = dirs;
        }

        void ToggleDirection(int changed, int dirs, int direction, KeyCode key)
        {
            if ((changed & direction) == 0) return;
            if ((dirs & direction) != 0) PressKey(key);
            else ReleaseKey(key);
        }

        void ReleaseAllControls()
        {
            stickPointer = -1;
            SetStickDirs(0);
            foreach (Button button in pointers.Values)
                if (button != null) ReleaseButton(button);
            pointers.Clear();
            for (int i = 0; i < buttons.Length; i++)
            {
                while (buttons[i].holders > 0) ReleaseButton(buttons[i]);
            }
        }

        void OnApplicationFocus(bool focused)
        {
            if (!focused) { ReleaseAllControls(); EditMode = false; }
        }

        void OnDestroy()
        {
            ReleaseAllControls();
            if (circle != null) Destroy(circle);
        }

        void OnGUI()
        {
            if (labelStyle == null)
            {
                labelStyle = new GUIStyle(GUI.skin.label);
                labelStyle.alignment = TextAnchor.MiddleCenter;
                labelStyle.fontStyle = FontStyle.Bold;
                smallStyle = new GUIStyle(labelStyle);
            }
            if (Diagnostics.instance != null) Diagnostics.instance.Gui(Event.current.type == EventType.Repaint);
            // The game's own pause menu leaves GUI state behind (color/matrix). Reset it so
            // our layer draws exactly where we computed instead of off screen.
            GUI.matrix = Matrix4x4.identity;
            GUI.color = Color.white;
            if (buttons == null) return;
            GUI.depth = int.MinValue;
            labelStyle.fontSize = Mathf.RoundToInt(12f * unit);
            smallStyle.fontSize = Mathf.RoundToInt(10f * unit);
            if (Event.current.type != EventType.Repaint) return;
            DrawFpsPanel();
            DrawDiagnosticLine();
            if ((controlsVisible || EditMode) && !ModPanel.IsOpen)
            {
                DrawStick();
                for (int i = 0; i < buttons.Length; i++) DrawButton(buttons[i]);
                if (EditMode) DrawLayoutPage();
                GUI.color = Color.white;
            }
        }

        static readonly int[] segTable = {
            // a b c d e f g  (bit order: 0=a top,1=b top-right,2=c bottom-right,3=d bottom,4=e bottom-left,5=f top-left,6=g middle)
            0x3F, 0x06, 0x5B, 0x4F, 0x66, 0x6D, 0x7D, 0x07, 0x7F, 0x6F
        };

        void DrawSegDigit(int digit, float x, float y, float h, float w, float t, Color c)
        {
            int mask = segTable[Mathf.Clamp(digit, 0, 9)];
            Color old = GUI.color;
            GUI.color = c;
            float half = h * 0.5f;
            if ((mask & 1) != 0) GUI.DrawTexture(new Rect(x, y, w, t), Texture2D.whiteTexture);                       // a
            if ((mask & 2) != 0) GUI.DrawTexture(new Rect(x + w - t, y, t, half + t * 0.5f), Texture2D.whiteTexture);  // b
            if ((mask & 4) != 0) GUI.DrawTexture(new Rect(x + w - t, y + half - t * 0.5f, t, half + t * 0.5f), Texture2D.whiteTexture); // c
            if ((mask & 8) != 0) GUI.DrawTexture(new Rect(x, y + h - t, w, t), Texture2D.whiteTexture);                // d
            if ((mask & 16) != 0) GUI.DrawTexture(new Rect(x, y + half - t * 0.5f, t, half + t * 0.5f), Texture2D.whiteTexture);        // e
            if ((mask & 32) != 0) GUI.DrawTexture(new Rect(x, y, t, half + t * 0.5f), Texture2D.whiteTexture);         // f
            if ((mask & 64) != 0) GUI.DrawTexture(new Rect(x, y + half - t * 0.5f, w, t), Texture2D.whiteTexture);     // g
            GUI.color = old;
        }

        void DrawFpsPanel()
        {
            if (!PortSettings.Instance.showFps) return;
            if (ModPanel.IsOpen || EditMode) return;
            Rect safe = Screen.safeArea;
            float top = Screen.height - safe.yMax;
            float h = 27f * unit, w = 14f * unit, t = 2.6f * unit, gap = 7f * unit;
            float x = safe.xMin + 10f * unit;
            float y = top + 5f * unit;
            Color green = new Color(0.20f, 1f, 0.35f, 1f);
            // small "FPS" label (no background)
            int prevSmall = smallStyle.fontSize;
            smallStyle.fontSize = Mathf.RoundToInt(9f * unit);
            smallStyle.normal.textColor = green;
            smallStyle.alignment = TextAnchor.MiddleLeft;
            GUI.Label(new Rect(x, y + h * 0.5f - 10f * unit, 44f * unit, 20f * unit), "FPS", smallStyle);
            float dx = x + 40f * unit;
            int fps = Mathf.Clamp(Mathf.RoundToInt(fpsSmoothed), 0, 999);
            string digits = fps.ToString();
            for (int i = 0; i < digits.Length; i++)
            {
                DrawSegDigit(digits[i] - '0', dx, y, h, w, t, green);
                dx += w + gap;
            }
            smallStyle.alignment = TextAnchor.MiddleCenter;
            smallStyle.fontSize = prevSmall;
        }

        void DrawDiagnosticLine()
        {
            if (Diagnostics.instance == null) return;
            if (!PortSettings.Instance.showDebug) return;
            if (ModPanel.IsOpen || EditMode) return;
            smallStyle.fontSize = Mathf.RoundToInt(14f * unit);
            smallStyle.normal.textColor = Color.red;
            GUI.color = Color.white;
            GUI.Label(new Rect(Screen.width * 0.5f - 260f * unit, 2f * unit, 520f * unit, 26f * unit),
                Diagnostics.instance.Status(), smallStyle);
        }

        void DrawLayoutPage()
        {
            LayoutEditBar();
            float u = EditUnit();
            labelStyle.fontSize = Mathf.RoundToInt(16f * u);
            labelStyle.clipping = TextClipping.Overflow;
            labelStyle.normal.textColor = Color.white;

            float size = CurrentSize();
            float alpha = CurrentAlpha();
            GUI.Label(new Rect(20f * u, editSizeSlider.y, 210f * u, editSizeSlider.height), "大小", labelStyle);
            GUI.Label(new Rect(20f * u, editAlphaSlider.y, 210f * u, editAlphaSlider.height), "透明度", labelStyle);

            GUI.color = new Color(0.12f, 0.15f, 0.22f, 0.9f);
            GUI.DrawTexture(editSizeSlider, Texture2D.whiteTexture);
            GUI.DrawTexture(editAlphaSlider, Texture2D.whiteTexture);
            GUI.color = new Color(0.93f, 0.68f, 0.26f, 1f);
            GUI.DrawTexture(new Rect(editSizeSlider.x, editSizeSlider.y, editSizeSlider.width * Mathf.InverseLerp(0.4f, 2.5f, size), editSizeSlider.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(editAlphaSlider.x, editAlphaSlider.y, editAlphaSlider.width * alpha, editAlphaSlider.height), Texture2D.whiteTexture);
            GUI.color = Color.white;

            labelStyle.normal.textColor = new Color(1f, 0.85f, 0.3f, 1f);
            GUI.Label(new Rect(editSizeSlider.xMax + 6f * u, editSizeSlider.y, 160f * u, editSizeSlider.height), size.ToString("F2"), labelStyle);
            GUI.Label(new Rect(editAlphaSlider.xMax + 6f * u, editAlphaSlider.y, 160f * u, editAlphaSlider.height), alpha.ToString("F2"), labelStyle);

            GUI.color = new Color(0.16f, 0.2f, 0.28f, 0.95f);
            GUI.DrawTexture(editDefaultRect, Texture2D.whiteTexture);
            GUI.color = editLocked ? new Color(0.93f, 0.68f, 0.26f, 0.95f) : new Color(0.16f, 0.2f, 0.28f, 0.95f);
            GUI.DrawTexture(editLockRect, Texture2D.whiteTexture);
            GUI.color = new Color(0.2f, 0.45f, 0.3f, 0.95f);
            GUI.DrawTexture(editDoneRect, Texture2D.whiteTexture);
            GUI.color = Color.white;
            labelStyle.normal.textColor = Color.white;
            GUI.Label(editDefaultRect, "默认", labelStyle);
            GUI.Label(editLockRect, editLocked ? "已锁" : "锁定", labelStyle);
            GUI.Label(editDoneRect, "完成", labelStyle);
        }

        void DrawCircle(Vector2 center, float radius, Color color)
        {
            GUI.color = color;
            GUI.DrawTexture(new Rect(center.x - radius, center.y - radius, radius * 2f, radius * 2f),
                circle, ScaleMode.StretchToFill, true);
        }

        void DrawButton(Button button)
        {
            bool down = button.holders > 0;
            if (EditMode)
            {
                bool sel = editSelected >= 0 && editSelected < buttons.Length && buttons[editSelected] == button;
                DrawCircle(button.center, button.radius + (sel ? 6f : 3f) * unit, new Color(1f, 0.75f, 0.2f, sel ? 1f : 0.7f));
            }
            float alpha = buttonOpacity * button.alpha;
            DrawCircle(button.center, button.radius, new Color(1f, 1f, 1f, 0.48f * alpha));
            DrawCircle(button.center, button.radius - 2f * unit,
                down ? new Color(1f, 1f, 1f, 0.72f * alpha) : new Color(0f, 0f, 0f, 0.30f * alpha));
            GUIStyle style = button.small ? smallStyle : labelStyle;
            style.fontSize = Mathf.RoundToInt((button.small ? 10f : 12f) * unit);
            style.normal.textColor = down ? new Color(0f, 0f, 0f, buttonOpacity) : new Color(1f, 1f, 1f, 0.82f * buttonOpacity);
            GUI.Label(new Rect(button.center.x - button.radius, button.center.y - button.radius,
                button.radius * 2f, button.radius * 2f), button.label, style);
        }

        void DrawStick()
        {
            if (hideStick) return;
            if (EditMode)
            {
                DrawCircle(idlePosition, stickRadius + 3f * unit, new Color(1f, 0.75f, 0.2f, 0.85f));
            }
            bool active = stickPointer != -1;
            Vector2 center = active ? basePosition : idlePosition;
            DrawCircle(center, stickRadius, new Color(1f, 1f, 1f, (active ? 0.46f : 0.24f) * stickOpacity));
            DrawCircle(center, stickRadius - 2f * unit, new Color(0f, 0f, 0f, (active ? 0.30f : 0.12f) * stickOpacity));
            DrawDirection(center, new Vector2(0f, -0.68f), "↑", (stickDirs & DirUp) != 0);
            DrawDirection(center, new Vector2(0f, 0.68f), "↓", (stickDirs & DirDown) != 0);
            DrawDirection(center, new Vector2(-0.68f, 0f), "←", (stickDirs & DirLeft) != 0);
            DrawDirection(center, new Vector2(0.68f, 0f), "→", (stickDirs & DirRight) != 0);
            if (active)
                DrawCircle(knobPosition, 26f * unit, new Color(1f, 1f, 1f, 0.58f));
        }

        void DrawDirection(Vector2 center, Vector2 offset, string text, bool lit)
        {
            float size = 28f * unit;
            Vector2 position = center + offset * stickRadius;
            labelStyle.normal.textColor = lit ? new Color(1f, 0.18f, 0.12f, 1f) : new Color(1f, 1f, 1f, 0.55f);
            GUI.Label(new Rect(position.x - size / 2f, position.y - size / 2f, size, size), text, labelStyle);
        }
    }
}
