using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace BroforceAndroid
{
    /// <summary>
    /// Pixel-styled mod panel (bro picker, cheats, control tuning, level shortcuts).
    /// Replaces the old plain IMGUI cheat panel. Everything is drawn with generated
    /// 9-slice textures so it matches the game's chunky look; fonts are monospace OS fonts.
    /// </summary>
    public sealed class ModPanel : MonoBehaviour
    {
        public static bool IsOpen { get { return instance != null && instance.open; } }
        static ModPanel instance;
        static bool ready;
        static string lastError = "";
        static bool errorSent;

        sealed class BroEntry
        {
            public object hero;
            public string name;
            public Material avatar;
            public Texture2D tex;
            public Texture2D bodyTex;
            public Rect frameUv;
            public bool hasFrame;
            public Rect avatarUv = new Rect(0f, 0f, 1f, 1f);
        }

        sealed class LevelRow
        {
            public string campaign;
            public int index;
            public string desc;
            public string theme;
            public int width;
            public int height;
            public bool boss;
            public string bossKey;
        }

        // ---------------------------------------------------------------- state
        bool open;
        int tab;
        float openAmount;
        float nextReport;
        float broScroll;
        int selectedIndex = -1;
        string status = "";

        readonly List<BroEntry> bros = new List<BroEntry>();
        readonly List<LevelRow> levels = new List<LevelRow>();
        readonly List<Rect> levelRects = new List<Rect>();
        readonly List<Rect> levelHeaderRects = new List<Rect>();
        bool bossOnly;
        readonly Dictionary<string, Texture2D> bossTex = new Dictionary<string, Texture2D>();
        float levelScroll;
        bool levelDragging;
        int levelDragPointer = -1;
        float levelDragStartY;
        float levelDragStartScroll;
        Rect bossToggleRect;
        readonly List<BroEntry> brosUnused = new List<BroEntry>();
        readonly List<Rect> broRects = new List<Rect>();
        readonly List<Rect> cheatRects = new List<Rect>();
        readonly List<int> cheatKinds = new List<int>();
        readonly List<Rect> itemRects = new List<Rect>();
        readonly List<int> itemKinds = new List<int>();
        readonly List<Rect> ctrlRects = new List<Rect>();
        readonly List<int> ctrlKinds = new List<int>();
        float itemScroll;
        string pendingRoomIp = "";
        int pendingRoomPort;
        Rect levelTrackRect;
        float levelMaxScroll;
        float levelScrollAreaHeight;
        int levelScrollPointer = -1;
        bool itemDragging;
        int itemDragPointer = -1;
        float itemDragStartY;
        float itemDragStartScroll;
        int ctrlSliderPointer = -1;
        Rect timeSliderRect;
        Rect btnEditLayout;
        float cheatScroll;
        bool cheatDragging;
        int cheatDragPointer = -1;
        float cheatDragStartY;
        float cheatDragStartScroll;
        readonly List<Rect> sliderRects = new List<Rect>();
        readonly List<Rect> tabRects = new List<Rect>();

        Rect entryRect, panelRect, closeRect, contentRect;
        Rect broTrackRect, broViewRect;
        Rect btnNext, btnSkip, btnUnlock, btnResetControls;
        Rect btnHost, btnRefreshNet, btnStopNet, btnManualJoin;
        TouchScreenKeyboard keyboard;
        string keyboardResult = "";
        readonly List<Rect> roomRects = new List<Rect>();
        LanRoom[] rooms = new LanRoom[0];
        float netNext;
        string netStatus = "";
        int tapFinger = -1;
        int tapRow = -1;
        int tapTab = -1;
        Vector2 tapStart;
        float unit;
        float dragStartY;
        float dragStartScroll;
        bool dragging;
        int dragPointer = -1;

        // ---------------------------------------------------------------- reflection
        static bool resolved;
        static Type heroTypeEnum;
        static Type heroControllerType;
        static Type heroSelectType;
        static Type playerType;
        static MethodInfo getHeroName;
        static MethodInfo getAvatar;
        static FieldInfo playersField;
        static FieldInfo alwaysChooseField;
        static MethodInfo spawnHero;
        static PropertyInfo isMineProp;
        static Type lscType;
        static Type gsType;
        static Type sceneLoaderType;
        static Type mapLoadModeType;
        static Type gameModeType;
        static Type gameModeCtrlType;
        static PropertyInfo gsInstance;
        static MethodInfo sceneLoadScene;
        static MethodInfo fadeScene;
        static MethodInfo heroPrefabMethod;
        static Type spriteType;
        static string gameAssemblyName = "?";
        static Type unlockType;
        static MethodInfo unlockAvail;

        // ---------------------------------------------------------------- style
        Font font;
        readonly Dictionary<int, Font> fontsBySize = new Dictionary<int, Font>();
        Texture2D texPanel, texItem, texAccent, texAccentDim;
        GUIStyle label, labelSmall, labelTitle;

        void Awake()
        {
            instance = this;
            ready = true;
            try
            {
                Resolve();
                BuildBros();
                MakeTextures();
                ParseLevels();
                PortSettings.Load();
                if (!string.IsNullOrEmpty(PortSettings.Instance.selectedBro))
                    SelectIndexByBroName(PortSettings.Instance.selectedBro);
                DevLink.Send("PANEL ready bros=" + bros.Count + " avatarTex=" + CountTextures());
            }
            catch (Exception e)
            {
                lastError = "awake " + e.GetType().Name + " " + e.Message;
                DevLink.Send("PANEL " + lastError);
                try { DevLink.Send(e.StackTrace); } catch (Exception) { }
            }
        }

        int CountBodyTextures()
        {
            int n = 0;
            for (int i = 0; i < bros.Count; i++) if (bros[i].bodyTex != null) n++;
            return n;
        }

        int CountTextures()
        {
            int n = 0;
            for (int i = 0; i < bros.Count; i++) if (bros[i].tex != null) n++;
            return n;
        }

        public static string DebugHeroNames()
        {
            if (instance == null) return "";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < instance.bros.Count; i++)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(instance.bros[i].name.Replace(' ', '_'));
            }
            return sb.ToString();
        }

        public static void DebugJump(string campaign, string indexText)
        {
            if (instance == null) { DevLink.Send("JUMP missing"); return; }
            int index;
            if (!int.TryParse(indexText, out index)) { DevLink.Send("JUMP badindex"); return; }
            for (int i = 0; i < instance.levels.Count; i++)
            {
                LevelRow row = instance.levels[i];
                if (row.campaign.Equals(campaign, StringComparison.OrdinalIgnoreCase) && row.index == index)
                {
                    instance.JumpToLevel(row);
                    DevLink.Send("JUMP " + row.campaign + " " + row.index + " " + instance.status);
                    return;
                }
            }
            DevLink.Send("JUMP notfound " + campaign + " " + index);
        }

        public static void DebugSwitchHero(string name)
        {
            if (instance == null) { DevLink.Send("HERO missing"); return; }
            for (int i = 0; i < instance.bros.Count; i++)
            {
                if (string.Equals(instance.bros[i].name, name, StringComparison.OrdinalIgnoreCase)
                    || instance.bros[i].name.Replace(' ', '_').Equals(name, StringComparison.OrdinalIgnoreCase)
                    || instance.bros[i].name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    instance.SelectBro(i);
                    DevLink.Send("HERO " + instance.bros[i].name + " " + instance.status);
                    return;
                }
            }
            DevLink.Send("HERO notfound '" + name + "'");
        }

        public static void Refresh()
        {
            if (instance == null) return;
            resolved = false;
            Resolve();
            instance.BuildBros();
            if (!string.IsNullOrEmpty(PortSettings.Instance.selectedBro))
                instance.SelectIndexByBroName(PortSettings.Instance.selectedBro);
        }

        public static string DebugResolve()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append("RESOLVE game=").Append(gameAssemblyName);
            sb.Append(" heroType=").Append(heroTypeEnum != null);
            sb.Append(" heroController=").Append(heroControllerType != null);
            sb.Append(" lsc=").Append(lscType != null);
            sb.Append(" gs=").Append(gsType != null);
            sb.Append(" sceneLoader=").Append(sceneLoaderType != null);
            sb.Append(" loadScene=").Append(sceneLoadScene != null);
            sb.Append(" getAvatar=").Append(getAvatar != null);
            sb.Append(" heroPrefab=").Append(heroPrefabMethod != null);
            sb.Append(" sprite=").Append(spriteType != null);
            sb.Append(" bros=").Append(instance != null ? instance.bros.Count : 0);
            sb.Append(" avatarTex=").Append(instance != null ? instance.CountTextures() : 0);
            sb.Append(" bodyTex=").Append(instance != null ? instance.CountBodyTextures() : 0);
            return sb.ToString();
        }

        public static void DebugCommand(string arg)
        {
            if (instance == null)
            {
                DevLink.Send("PANEL missing ready=" + ready + " err=" + lastError);
                return;
            }
            if (arg == "open")
            {
                instance.open = true;
                instance.tab = 0;
                if (instance.CountTextures() == 0 || gsType == null) Refresh();
            }
            else if (arg == "close") instance.open = false;
            else if (arg == "toggle") instance.open = !instance.open;
            else if (arg.StartsWith("tab "))
            {
                int t;
                if (int.TryParse(arg.Substring(4), out t))
                {
                    instance.tab = Mathf.Clamp(t, 0, 5);
                    instance.broScroll = 0f; instance.cheatScroll = 0f; instance.levelScroll = 0f;
                    instance.Layout();
                }
            }
            DevLink.Send("PANEL open=" + instance.open + " tab=" + instance.tab
                + " bros=" + instance.bros.Count + " avatarTex=" + instance.CountTextures()
                + " bodyTex=" + instance.CountBodyTextures()
                + " scroll=" + instance.broScroll.ToString("F0")
                + " content=" + instance.contentRect.y.ToString("F0") + "+" + instance.contentRect.height.ToString("F0")
                + " err=" + lastError);
        }

        void OnDestroy() { if (instance == this) instance = null; }

        // ---------------------------------------------------------------- layout
        Vector2 Unit()
        {
            float w = Screen.width, h = Screen.height;
            float u = Mathf.Max(0.8f, Mathf.Min(w / 844f, h / 390f));
            return new Vector2(u, u);
        }

        Rect SafeArea()
        {
            Rect s = Screen.safeArea;
            if (s.width <= 0f || s.height <= 0f) s = new Rect(0, 0, Screen.width, Screen.height);
            return s;
        }

        void Layout()
        {
            unit = Unit().x;
            float w = Screen.width, h = Screen.height;
            Rect safe = SafeArea();
            float top = h - safe.yMax;
            float right = w - safe.xMax;

            entryRect = new Rect(w - right - 340f * unit, top + 16f * unit, 190f * unit, 62f * unit);

            // The panel is capped by the screen, so the internal scale must be the fitted
            // scale, not the raw screen scale; otherwise rows sized in "units" overflow the
            // panel and push the lower rows (edit-layout button) off screen.
            float pw = Mathf.Min(980f * unit, safe.width * 0.90f);
            float ph = Mathf.Min(560f * unit, safe.height * 0.84f);
            unit = Mathf.Min(unit, Mathf.Min(pw / 980f, ph / 560f));
            pw = 980f * unit;
            ph = 560f * unit;
            entryRect = new Rect(w - right - 340f * unit, top + 16f * unit, 190f * unit, 62f * unit);
            float px = Mathf.Clamp(safe.xMin + (safe.width - pw) * 0.5f, safe.xMin, safe.xMax - pw);
            float py = Mathf.Clamp(safe.yMin + (safe.height - ph) * 0.5f, safe.yMin, safe.yMax - ph);
            panelRect = new Rect(px, py, pw, ph);

            float pad = 26f * unit;
            float titleH = 62f * unit;
            float tabH = 50f * unit;
            float tabW = Mathf.Min(170f * unit, (pw - pad * 2f - 5f * 8f * unit) / 6f);
            closeRect = new Rect(px + pw - pad - 44f * unit, py + 12f * unit, 44f * unit, 44f * unit);
            tabRects.Clear();
            for (int i = 0; i < 6; i++)
                tabRects.Add(new Rect(px + pad + i * (tabW + 8f * unit), py + titleH, tabW, tabH));

            contentRect = new Rect(px + pad, py + titleH + tabH + 10f * unit,
                pw - pad * 2f, ph - titleH - tabH - 10f * unit - pad);

            LayoutBros();
            LayoutCheats();
            LayoutItems();
            LayoutLevels();
            LayoutNet();
            LayoutControls();
        }

        void LayoutBros()
        {
            broRects.Clear();
            if (tab != 0) return;
            float cw = contentRect.width - 64f * unit, ch = contentRect.height;
            int cols = 6;
            float gap = 10f * unit;
            float cellW = (cw - gap * (cols - 1)) / cols;
            float cellH = cellW * 0.92f + 28f * unit;
            broViewRect = contentRect;
            broTrackRect = new Rect(contentRect.x + cw - 18f * unit, contentRect.y, 18f * unit, ch);
            int rows = (bros.Count + cols - 1) / cols;
            float totalH = rows * (cellH + gap);
            if (broScroll > Mathf.Max(0f, totalH - ch)) broScroll = Mathf.Max(0f, totalH - ch);
            for (int i = 0; i < bros.Count; i++)
            {
                int c = i % cols, r = i / cols;
                float x = contentRect.x + c * (cellW + gap);
                float y = contentRect.y + r * (cellH + gap) - broScroll;
                broRects.Add(new Rect(x, y, cellW, cellH));
            }
        }

        void LayoutCheats()
        {
            cheatRects.Clear();
            cheatKinds.Clear();
            if (tab != 1) return;
            float cw = contentRect.width - 76f * unit;
            float rowH = 50f * unit, gap = 8f * unit, headerH = 34f * unit;
            float y = contentRect.y - cheatScroll;
            System.Action<int, float> add = (kind, h) =>
            {
                cheatRects.Add(new Rect(contentRect.x, y, cw, h));
                cheatKinds.Add(kind);
                y += h + gap;
            };
            add(0, headerH);   // 角色
            add(1, rowH);      // 解锁全部人物
            add(2, rowH);      // 无限生命
            add(3, rowH);      // 无敌·保留受击
            add(4, rowH);      // 无限特殊弹药
            add(5, rowH);      // 无限汽油
            add(0, headerH);   // 关卡
            add(6, rowH);      // 跳过本关
            add(7, rowH);      // 下一关
            add(8, rowH);      // 关闭面板
            float total = y - (contentRect.y - cheatScroll);
            float maxScroll = Mathf.Max(0f, total - contentRect.height);
            if (cheatScroll > maxScroll) cheatScroll = maxScroll;
            if (cheatScroll < 0f) cheatScroll = 0f;
        }

        void LayoutItems()
        {
            itemRects.Clear();
            itemKinds.Clear();
            if (tab != 2) return;
            float cw = contentRect.width - 76f * unit;
            float rowH = 50f * unit, gap = 8f * unit, headerH = 34f * unit;
            float y = contentRect.y - itemScroll;
            System.Action<int, float> add = (kind, h) =>
            {
                itemRects.Add(new Rect(contentRect.x, y, cw, h));
                itemKinds.Add(kind);
                y += h + gap;
            };
            add(0, headerH);   // 道具箱
            add(100, rowH);    // 弹药箱
            add(101, rowH);    // 空袭信号弹
            add(102, rowH);    // 机甲空投
            add(103, rowH);    // 坦克召唤
            add(104, rowH);    // 时间减速
            add(105, rowH);    // 遥控车
            add(106, rowH);    // 外星信息素
            add(107, rowH);    // 固醇
            add(108, rowH);    // 技能
            add(109, rowH);    // 加命/复活
            add(110, rowH);    // 金钱
            add(0, headerH);   // Flex
            add(200, rowH);    // 无敌
            add(201, rowH);    // 空中
            add(202, rowH);    // 瞬移
            add(203, rowH);    // 光束
            add(210, rowH);    // 立即获得
            add(211, rowH);    // 永久保持
            add(212, rowH);    // 全部效果
            float total = y - (contentRect.y - itemScroll);
            float maxScroll = Mathf.Max(0f, total - contentRect.height);
            if (itemScroll > maxScroll) itemScroll = maxScroll;
            if (itemScroll < 0f) itemScroll = 0f;
        }

        void LayoutControls()
        {
            ctrlRects.Clear();
            ctrlKinds.Clear();
            sliderRects.Clear();
            if (tab != 5) return;
            float cw = contentRect.width;
            float rowH = 42f * unit, gap = 6f * unit;
            float y = contentRect.y;
            int[] kinds = { 30, 37, 31, 32, 33, 34, 35, 36 };
            for (int i = 0; i < kinds.Length; i++)
            {
                ctrlRects.Add(new Rect(contentRect.x, y, cw, rowH));
                ctrlKinds.Add(kinds[i]);
                if (kinds[i] == 32) timeSliderRect = new Rect(contentRect.x + cw * 0.36f, y + rowH * 0.22f, cw * 0.48f, rowH * 0.56f);
                y += rowH + gap;
            }
        }

        void LayoutNet()
        {
            roomRects.Clear();
            if (tab != 4) return;
            float cw = contentRect.width;
            float bw = (cw - 36f * unit) / 4f;
            btnHost = new Rect(contentRect.x, contentRect.y, bw, 62f * unit);
            btnRefreshNet = new Rect(contentRect.x + bw + 12f * unit, contentRect.y, bw, 62f * unit);
            btnStopNet = new Rect(contentRect.x + (bw + 12f * unit) * 2f, contentRect.y, bw, 62f * unit);
            btnManualJoin = new Rect(contentRect.x + (bw + 12f * unit) * 3f, contentRect.y, bw, 62f * unit);
            float y = contentRect.y + 124f * unit + 34f * unit;
            for (int i = 0; i < rooms.Length; i++)
            {
                roomRects.Add(new Rect(contentRect.x, y, cw, 56f * unit));
                y += 64f * unit;
            }
        }

        void LayoutLevels()
        {
            levelRects.Clear();
            levelHeaderRects.Clear();
            if (tab != 3) return;
            float cw = contentRect.width;
            float rowH = 56f * unit, bossH = 82f * unit, gap = 8f * unit;
            bossToggleRect = new Rect(contentRect.x, contentRect.y, cw * 0.42f, 46f * unit);
            float rowW = cw - 108f * unit;
            levelTrackRect = new Rect(contentRect.x + cw - 96f * unit, contentRect.y + 56f * unit, 92f * unit, contentRect.height - 56f * unit - 4f * unit);
            levelScrollAreaHeight = levelTrackRect.height;
            float y = contentRect.y + 46f * unit + 10f * unit;
            string lastCampaign = null;
            float totalH = 0f;
            for (int i = 0; i < levels.Count; i++)
            {
                LevelRow row = levels[i];
                if (bossOnly && !row.boss) continue;
                if (row.campaign != lastCampaign) { totalH += 40f * unit; lastCampaign = row.campaign; }
                totalH += (row.boss ? bossH : rowH) + gap;
            }
            float maxScroll = Mathf.Max(0f, totalH - (contentRect.height - 56f * unit - 10f * unit));
            levelMaxScroll = maxScroll;
            if (levelScroll > maxScroll) levelScroll = maxScroll;
            if (levelScroll < 0f) levelScroll = 0f;
            lastCampaign = null;
            float yy = y - levelScroll;
            for (int i = 0; i < levels.Count; i++)
            {
                LevelRow row = levels[i];
                if (bossOnly && !row.boss) continue;
                if (row.campaign != lastCampaign)
                {
                    levelHeaderRects.Add(new Rect(contentRect.x, yy, rowW, 36f * unit));
                    yy += 40f * unit;
                    lastCampaign = row.campaign;
                }
                float hh = row.boss ? bossH : rowH;
                levelRects.Add(new Rect(contentRect.x, yy, rowW, hh));
                yy += hh + gap;
            }
        }

        // ---------------------------------------------------------------- update/input
        float nextAvatarRetry;

        void Update()
        {
            if (keyboard != null)
            {
                if (keyboard.done || !keyboard.active)
                {
                    if (keyboard.done && !string.IsNullOrEmpty(keyboard.text))
                        keyboardResult = keyboard.text.Trim();
                    keyboard = null;
                }
            }
            if (open && tab == 4 && Time.realtimeSinceStartup >= netNext)
            {
                netNext = Time.realtimeSinceStartup + 2f;
                rooms = NetDirect.DiscoverRooms();
                if (!string.IsNullOrEmpty(keyboardResult))
                {
                    string targetAddr = keyboardResult;
                    keyboardResult = "";
                    int port = 1050;
                    int colon = targetAddr.IndexOf(':');
                    if (colon > 0)
                    {
                        int parsed;
                        if (int.TryParse(targetAddr.Substring(colon + 1), out parsed)) port = parsed;
                        targetAddr = targetAddr.Substring(0, colon);
                    }
                    netStatus = "手动加入 " + targetAddr + ":" + port + "…";
                    netStatus = NetDirect.Join(targetAddr, port);
                }
            }
            if (Time.realtimeSinceStartup >= nextAvatarRetry)
            {
                nextAvatarRetry = Time.realtimeSinceStartup + 2f;
                if (bros.Count > 0 && CountTextures() == 0)
                    BuildBros();
            }
            Layout();
            float target = open ? 1f : 0f;
            if (Mathf.Abs(openAmount - target) > 0.001f)
                openAmount = Mathf.MoveTowards(openAmount, target, Time.unscaledDeltaTime * 8f);

            for (int i = 0; i < Input.touchCount; i++)
            {
                Touch t = Input.GetTouch(i);
                Vector2 p = new Vector2(t.position.x, Screen.height - t.position.y);
                if (t.phase == TouchPhase.Began) OnTap(p, t.fingerId);
                else if (t.phase == TouchPhase.Moved && t.fingerId == tapFinger)
                {
                    // A row tap is cancelled as soon as the finger moves; scrolling must win.
                    if (Vector2.Distance(p, tapStart) > 28f * unit) { tapFinger = -1; tapRow = -1; tapTab = -1; pendingRoomIp = ""; }
                }
                else if (t.phase == TouchPhase.Moved && t.fingerId == dragPointer && open && tab == 0) DragScroll(p);
                else if (t.phase == TouchPhase.Moved && t.fingerId == levelDragPointer && open && tab == 3)
                {
                    levelScroll = Mathf.Max(0f, levelDragStartScroll + (p.y - levelDragStartY) * 1.4f);
                }
                else if (t.phase == TouchPhase.Moved && t.fingerId == cheatDragPointer && open && tab == 1)
                {
                    cheatScroll = Mathf.Max(0f, cheatDragStartScroll + (p.y - cheatDragStartY) * 1.4f);
                    Layout();
                }
                else if (t.phase == TouchPhase.Moved && t.fingerId == levelScrollPointer && open && tab == 3)
                {
                    ApplyLevelScrollbar(p.y);
                }
                else if (t.phase == TouchPhase.Moved && t.fingerId == itemDragPointer && open && tab == 2)
                {
                    itemScroll = Mathf.Max(0f, itemDragStartScroll + (p.y - itemDragStartY) * 1.4f);
                    Layout();
                }
                else if (t.phase == TouchPhase.Moved && t.fingerId == ctrlSliderPointer && open && tab == 5)
                {
                    float tt = Mathf.Clamp01((p.x - timeSliderRect.x) / timeSliderRect.width);
                    PortSettings.Instance.timeScale = Mathf.Lerp(0.2f, 3f, tt);
                    PortSettings.Instance.Save();
                }
                else if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled)
                {
                    if (t.fingerId == tapFinger)
                    {
                        if (tapRow >= 0) ActivateRow(tapTab, tapRow);
                        tapFinger = -1; tapRow = -1; tapTab = -1;
                    }
                    if (t.fingerId == dragPointer) { dragPointer = -1; dragging = false; }
                    if (t.fingerId == levelDragPointer) { levelDragPointer = -1; levelDragging = false; }
                    if (t.fingerId == cheatDragPointer) { cheatDragPointer = -1; cheatDragging = false; }
                    if (t.fingerId == itemDragPointer) { itemDragPointer = -1; itemDragging = false; }
                    if (t.fingerId == ctrlSliderPointer) ctrlSliderPointer = -1;
                    if (t.fingerId == levelScrollPointer) levelScrollPointer = -1;
                }
            }
        }

        void OnTap(Vector2 p, int fingerId)
        {
            if (!open)
            {
                if (entryRect.Contains(p)) { open = true; tab = 0; status = ""; }
                return;
            }
            if (closeRect.Contains(p)) { open = false; return; }

            for (int i = 0; i < tabRects.Count; i++)
                if (tabRects[i].Contains(p)) { tab = i; broScroll = 0f; cheatScroll = 0f; levelScroll = 0f; itemScroll = 0f; return; }

            if (tab == 0)
            {
                if (broViewRect.Contains(p)) { dragPointer = fingerId; dragging = true; dragStartY = p.y; dragStartScroll = broScroll; }
                for (int i = 0; i < broRects.Count; i++)
                {
                    Rect r = broRects[i];
                    if (r.y + r.height < contentRect.y || r.y > contentRect.y + contentRect.height) continue;
                    if (r.Contains(p)) { tapFinger = fingerId; tapRow = i; tapTab = 0; tapStart = p; return; }
                }
                return;
            }
            if (tab == 1)
            {
                if (contentRect.Contains(p))
                {
                    cheatDragPointer = fingerId; cheatDragging = true;
                    cheatDragStartY = p.y; cheatDragStartScroll = cheatScroll;
                }
                for (int i = 0; i < cheatRects.Count; i++)
                {
                    if (!cheatRects[i].Contains(p)) continue;
                    if (cheatRects[i].y < contentRect.y || cheatRects[i].yMax > contentRect.yMax) continue;
                    tapFinger = fingerId; tapRow = i; tapTab = 1; tapStart = p;
                    return;
                }
                return;
            }
            if (tab == 2)
            {
                if (contentRect.Contains(p))
                {
                    itemDragPointer = fingerId; itemDragging = true;
                    itemDragStartY = p.y; itemDragStartScroll = itemScroll;
                }
                for (int i = 0; i < itemRects.Count; i++)
                {
                    if (!itemRects[i].Contains(p)) continue;
                    if (itemRects[i].y < contentRect.y || itemRects[i].yMax > contentRect.yMax) continue;
                    tapFinger = fingerId; tapRow = i; tapTab = 2; tapStart = p;
                    return;
                }
                return;
            }
            if (tab == 5)
            {
                if (timeSliderRect.width > 0f && timeSliderRect.Contains(p))
                {
                    ctrlSliderPointer = fingerId;
                    float tt = Mathf.Clamp01((p.x - timeSliderRect.x) / timeSliderRect.width);
                    PortSettings.Instance.timeScale = Mathf.Lerp(0.2f, 3f, tt);
                    PortSettings.Instance.Save();
                    return;
                }
                for (int i = 0; i < ctrlRects.Count; i++)
                {
                    if (ctrlRects[i].Contains(p)) { tapFinger = fingerId; tapRow = i; tapTab = 5; tapStart = p; return; }
                }
                return;
            }
            if (tab == 4)
            {
                if (btnHost.Contains(p)) { netStatus = NetDirect.Host(); rooms = NetDirect.DiscoverRooms(); return; }
                if (btnRefreshNet.Contains(p)) { rooms = NetDirect.DiscoverRooms(); netStatus = NetDirect.State(); return; }
                if (btnStopNet.Contains(p)) { netStatus = NetDirect.Stop(); rooms = new LanRoom[0]; return; }
                if (btnManualJoin.Contains(p))
                {
                    keyboard = TouchScreenKeyboard.Open("", TouchScreenKeyboardType.NumbersAndPunctuation, false, false, false, false, "输入房主 IP 或 IP:端口");
                    return;
                }
                for (int i = 0; i < rooms.Length && i < roomRects.Count; i++)
                {
                    if (!roomRects[i].Contains(p)) continue;
                    pendingRoomIp = rooms[i].IP;
                    pendingRoomPort = rooms[i].Port;
                    netStatus = "正在加入 " + rooms[i].Name + " (" + rooms[i].IP + ":" + rooms[i].Port + ")…";
                    status = "正在加入 " + rooms[i].IP + "…";
                    tapFinger = fingerId; tapRow = i; tapTab = 4; tapStart = p;
                    return;
                }
                return;
            }
            if (tab == 3)
            {
                if (bossToggleRect.Contains(p)) { bossOnly = !bossOnly; levelScroll = 0f; return; }
                if (levelTrackRect.Contains(p))
                {
                    levelScrollPointer = fingerId;
                    ApplyLevelScrollbar(p.y);
                    return;
                }
                if (contentRect.Contains(p))
                {
                    levelDragPointer = fingerId; levelDragging = true;
                    levelDragStartY = p.y; levelDragStartScroll = levelScroll;
                }
                int ri = 0;
                for (int i = 0; i < levels.Count && ri < levelRects.Count; i++)
                {
                    if (bossOnly && !levels[i].boss) continue;
                    Rect r = levelRects[ri++];
                    if (r.y < contentRect.y + 54f * unit || r.yMax > contentRect.yMax) continue;
                    if (r.Contains(p)) { tapFinger = fingerId; tapRow = i; tapTab = 3; tapStart = p; return; }
                }
                return;
            }
        }

        static void ApplyTouchSettings()
        {
            try
            {
                TouchControls tc = UnityEngine.Object.FindObjectOfType<TouchControls>();
                if (tc != null) tc.ApplySettings();
            }
            catch (Exception) { }
        }

        void ActivateRow(int whichTab, int index)
        {
            if (whichTab == 1 && index >= 0 && index < cheatKinds.Count)
            {
                switch (cheatKinds[index])
                {
                    case 1: Hooks.CheatUnlockAllBros(); status = "已解锁全部人物"; break;
                    case 2: Hooks.infiniteLives = !Hooks.infiniteLives; Hooks.SaveCheats(); break;
                    case 3: Hooks.infiniteHealth = !Hooks.infiniteHealth; Hooks.SaveCheats(); break;
                    case 4: Hooks.infiniteAmmo = !Hooks.infiniteAmmo; Hooks.SaveCheats(); break;
                    case 5: Hooks.infiniteFuel = !Hooks.infiniteFuel; Hooks.SaveCheats(); break;
                    case 6: Hooks.CheatSkipLevel(); break;
                    case 7: Hooks.CheatSkipLevel(); break;
                    case 8: open = false; break;
                    case 0: break;      // header
                }
            }
            else if (whichTab == 2 && index >= 0 && index < itemKinds.Count)
            {
                int k = itemKinds[index];
                switch (k)
                {
                    case 100: Hooks.GivePickup("ammo"); break;
                    case 101: Hooks.GivePickup("airstrike"); break;
                    case 102: Hooks.GivePickup("mech"); break;
                    case 103: Hooks.CheatSummonTank(); break;
                    case 104: Hooks.GivePickup("timeslow"); break;
                    case 105: Hooks.GivePickup("rccar"); break;
                    case 106: Hooks.GivePickup("pheromones"); break;
                    case 107: Hooks.GivePickup("steroids"); break;
                    case 108: Hooks.GivePickup("life"); break;
                    case 109: Hooks.GivePickup("dollars"); break;
                    case 110: Hooks.GivePickup("revive"); break;
                    case 200: case 201: case 202: case 203:
                        Hooks.flexPower = k - 200; PortSettings.Instance.flexPower = Hooks.flexPower; PortSettings.Instance.Save(); break;
                    case 210: Hooks.GiveFlex(Hooks.flexPower); Hooks.flexKeep = true; PortSettings.Instance.flexKeep = true; PortSettings.Instance.Save(); status = "已获得 Flex"; break;
                    case 211: Hooks.flexKeep = !Hooks.flexKeep; PortSettings.Instance.flexKeep = Hooks.flexKeep; PortSettings.Instance.Save(); break;
                    case 212:
                        Hooks.flexAll = !Hooks.flexAll;
                        PortSettings.Instance.flexAll = Hooks.flexAll;
                        PortSettings.Instance.Save();
                        if (!Hooks.flexAll) Hooks.ClearFlex();
                        break;
                }
            }
            else if (whichTab == 5 && index >= 0 && index < ctrlKinds.Count)
            {
                switch (ctrlKinds[index])
                {
                    case 30: PortSettings.Instance.showFps = !PortSettings.Instance.showFps; PortSettings.Instance.Save(); break;
                    case 37: PortSettings.Instance.showDebug = !PortSettings.Instance.showDebug; PortSettings.Instance.Save(); break;
                    case 31: PortSettings.Instance.autoSaveCheats = !PortSettings.Instance.autoSaveCheats; PortSettings.Instance.Save(); break;
                    case 33: PortSettings.Instance.stickOnRight = !PortSettings.Instance.stickOnRight; PortSettings.Instance.Save(); ApplyTouchSettings(); break;
                    case 34: PortSettings.Instance.hideStick = !PortSettings.Instance.hideStick; PortSettings.Instance.Save(); ApplyTouchSettings(); break;
                    case 35: TouchControls.EditMode = true; open = false; break;
                    case 36: PortSettings.Instance.ResetControls(); ApplyTouchSettings(); status = "已恢复默认布局"; break;
                }
            }
            else if (whichTab == 3 && index < levels.Count) JumpToLevel(levels[index]);
            else if (whichTab == 0 && index < bros.Count) SelectBro(index);
            else if (whichTab == 4)
            {
                string ip = pendingRoomIp;
                int port = pendingRoomPort;
                pendingRoomIp = "";
                if (string.IsNullOrEmpty(ip) && index >= 0 && index < rooms.Length)
                {
                    ip = rooms[index].IP;
                    port = rooms[index].Port;
                }
                if (string.IsNullOrEmpty(ip)) { netStatus = "ERR 房间列表已刷新，请再点一次"; return; }
                netStatus = "正在加入 " + ip + ":" + port + "…";
                netStatus = NetDirect.Join(ip, port);
                // Mirror the result on the bottom status line too (larger/easier to notice).
                status = netStatus.Length > 80 ? netStatus.Substring(0, 80) : netStatus;
            }
        }

        void ApplyLevelScrollbar(float py)
        {
            if (levelMaxScroll <= 0f || levelTrackRect.height <= 0f) return;
            float area = levelTrackRect.height;
            float thumb = Mathf.Clamp(area * area / (area + levelMaxScroll), 90f * unit, area);
            float t = Mathf.Clamp01((py - levelTrackRect.y - thumb * 0.5f) / Mathf.Max(1f, area - thumb));
            levelScroll = t * levelMaxScroll;
            Layout();
        }

        void DragScroll(Vector2 p)
        {
            if (!dragging) return;
            float delta = p.y - dragStartY;
            broScroll = Mathf.Max(0f, dragStartScroll + delta * 1.4f);
        }

        void HandleControlTap(Vector2 p)
        {
            for (int i = 0; i < sliderRects.Count; i++)
            {
                if (!sliderRects[i].Contains(p)) continue;
                Rect r = sliderRects[i];
                float t = Mathf.Clamp01((p.x - r.x) / r.width);
                if (i == 0) PortSettings.Instance.stickScale = Mathf.Lerp(0.7f, 1.5f, t);
                else if (i == 1) PortSettings.Instance.stickOpacity = Mathf.Lerp(0.25f, 1f, t);
                else if (i == 2) PortSettings.Instance.buttonScale = Mathf.Lerp(0.7f, 1.5f, t);
                else if (i == 3) PortSettings.Instance.buttonOpacity = Mathf.Lerp(0.25f, 1f, t);
                else if (i == 4) PortSettings.Instance.stickOnRight = !PortSettings.Instance.stickOnRight;
                else if (i == 5) PortSettings.Instance.hideStick = !PortSettings.Instance.hideStick;
                PortSettings.Instance.Save();
                return;
            }
            if (btnResetControls.Contains(p)) { PortSettings.Instance.ResetControls(); status = "已恢复默认"; return; }
            if (btnEditLayout.Contains(p))
            {
                TouchControls.EditMode = !TouchControls.EditMode;
                status = TouchControls.EditMode ? "拖动元素调整位置" : "布局已保存";
                if (TouchControls.EditMode) open = false;
                return;
            }
        }

        // ---------------------------------------------------------------- bro switching
        void SelectBro(int index)
        {
            if (index < 0 || index >= bros.Count) return;
            BroEntry b = bros[index];
            selectedIndex = index;
            PortSettings.Instance.selectedBro = b.name;
            PortSettings.Instance.Save();
            status = "已选择 " + b.name;
            bool spawned = false;
            try
            {
                if (playersField != null && spawnHero != null)
                {
                    Array players = playersField.GetValue(null) as Array;
                    if (players != null)
                    {
                        for (int i = 0; i < players.Length; i++)
                        {
                            object p = players.GetValue(i);
                            if (p == null) continue;
                            bool mine = true;
                            if (isMineProp != null)
                            {
                                object v = isMineProp.GetValue(p, null);
                                if (v is bool) mine = (bool)v;
                            }
                            if (!mine) continue;
                            spawnHero.Invoke(p, new object[] { b.hero });
                            spawned = true;
                            status = "已切换到 " + b.name;
                            break;
                        }
                    }
                }
                if (!spawned && alwaysChooseField != null)
                    alwaysChooseField.SetValue(null, b.hero);
            }
            catch (Exception e) { status = "切换失败: " + e.GetType().Name; }
        }

        void SelectIndexByBroName(string name)
        {
            for (int i = 0; i < bros.Count; i++)
            {
                if (bros[i].name == name) { selectedIndex = i; return; }
            }
        }

        // ---------------------------------------------------------------- drawing
        void OnGUI()
        {
            if (TouchControls.EditMode) return;
            if (instance == null) instance = this;
            if (texItem == null) MakeTextures();
            if (unit <= 0f) Layout();
            try { OnGuiInner(); }
            catch (Exception e)
            {
                lastError = "gui " + e.GetType().Name + " " + e.Message;
                if (!errorSent) { errorSent = true; DevLink.Send("PANEL " + lastError); }
            }
        }

        void OnGuiInner()
        {
            GUI.depth = int.MinValue;
            GUI.matrix = Matrix4x4.identity;
            GUI.color = Color.white;
            if (label == null) MakeStyles();

            // Entry button (always visible, replaces the old "修改" button).
            if (!open)
            {
                GUI.color = new Color(1f, 1f, 1f, 0.92f);
                DrawNine(entryRect, texItem, 18f);
                GUI.color = Color.white;
                SetFontSize(label, Mathf.RoundToInt(20f * unit));
                label.normal.textColor = new Color(0.95f, 0.97f, 1f, 1f);
                GUI.Label(entryRect, "菜单", label);
                return;
            }

            float a = Mathf.SmoothStep(0f, 1f, openAmount);
            GUI.color = new Color(0f, 0f, 0f, 0.45f * a);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = new Color(1f, 1f, 1f, a);
            float scale = Mathf.Lerp(0.96f, 1f, a);
            Rect pr = new Rect(panelRect.center.x - panelRect.width * scale * 0.5f,
                panelRect.center.y - panelRect.height * scale * 0.5f,
                panelRect.width * scale, panelRect.height * scale);
            DrawNine(pr, texPanel, 22f);
            // Title
            SetFontSize(labelTitle, Mathf.RoundToInt(26f * unit));
            labelTitle.normal.textColor = new Color(0.95f, 0.77f, 0.33f, 1f);
            string selName = (selectedIndex >= 0 && selectedIndex < bros.Count) ? "   ·   " + bros[selectedIndex].name : "";
            // close
            DrawNine(closeRect, texItem, 14f);
            SetFontSize(label, Mathf.RoundToInt(22f * unit));
            label.normal.textColor = new Color(0.9f, 0.45f, 0.35f, 1f);
            GUI.Label(closeRect, "✕", label);

            // Tabs
            string[] names = { "角色", "作弊", "道具", "关卡", "联机", "控制" };
            for (int i = 0; i < tabRects.Count; i++)
            {
                bool active = tab == i;
                DrawNine(tabRects[i], active ? texAccent : texItem, 14f);
                SetFontSize(label, Mathf.RoundToInt(17f * unit));
                label.normal.textColor = active ? new Color(0.12f, 0.09f, 0.05f, 1f) : new Color(0.85f, 0.88f, 0.94f, 1f);
                GUI.Label(tabRects[i], names[i], label);
            }

            if (tab == 0) DrawBros();
            else if (tab == 1) DrawCheats();
            else if (tab == 2) DrawItems();
            else if (tab == 3) DrawLevels();
            else if (tab == 4) DrawNet();
            else DrawControls();

            // Mask any list overflow above/below the content area with the panel colour,
            // then repaint the title bar and tabs on top.
            Color fill = new Color(0.045f, 0.06f, 0.10f, 0.97f);
            GUI.color = fill;
            GUI.DrawTexture(new Rect(panelRect.x + 20f * unit, panelRect.y + 4f * unit,
                panelRect.width - 40f * unit, contentRect.y - panelRect.y - 6f * unit), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(panelRect.x + 20f * unit, contentRect.yMax + 2f * unit,
                panelRect.width - 40f * unit, panelRect.yMax - contentRect.yMax - 6f * unit), Texture2D.whiteTexture);
            GUI.color = new Color(1f, 1f, 1f, a);
            DrawTitleAndTabs(selName);

            SetFontSize(labelSmall, Mathf.RoundToInt(13f * unit));
            labelSmall.normal.textColor = new Color(0.55f, 0.62f, 0.72f, 1f);
            GUI.Label(new Rect(panelRect.x + 28f * unit, panelRect.yMax - 36f * unit, panelRect.width - 56f * unit, 28f * unit),
                string.IsNullOrEmpty(status) ? "iOS PORT BY YI FEI" : status, labelSmall);
            GUI.color = Color.white;
        }

        void DrawBros()
        {
            if (broRects.Count < bros.Count) return;
            int cols = 6;
            for (int i = 0; i < bros.Count; i++)
            {
                Rect r = broRects[i];
                if (r.y < contentRect.y || r.yMax > contentRect.yMax) continue;
                bool sel = i == selectedIndex;
                DrawNine(r, sel ? texAccentDim : texItem, 14f);
                Rect pic = new Rect(r.x + 6f * unit, r.y + 6f * unit, r.width - 12f * unit, r.height - 34f * unit);
                if (bros[i].tex != null)
                    DrawTextureFitUv(pic, bros[i].tex, bros[i].avatarUv);
                else
                {
                    GUI.color = new Color(0.25f, 0.3f, 0.4f, 1f);
                    GUI.DrawTexture(pic, Texture2D.whiteTexture);
                    GUI.color = Color.white;
                }
                SetFontSize(labelSmall, Mathf.RoundToInt(13f * unit));
                labelSmall.normal.textColor = sel ? new Color(0.12f, 0.09f, 0.05f, 1f) : new Color(0.9f, 0.92f, 0.96f, 1f);
                GUI.Label(new Rect(r.x, r.yMax - 32f * unit, r.width, 28f * unit), Shorten(bros[i].name, 14), labelSmall);
            }
            float rows = Mathf.Ceil(bros.Count / (float)cols);
            float cellH = broRects.Count > 0 ? broRects[0].height : contentRect.height;
            DrawListScrollbar((int)rows, cellH, 10f * unit, broScroll, contentRect);
        }

        void DrawCheats()
        {
            if (cheatRects.Count < 10) return;
            string[] labels = { "", "解锁全部人物", "无限生命", "无敌（保留受击动作）", "无限特殊弹药", "无限汽油", "", "跳过本关", "下一关", "关闭面板" };
            bool[] states = { false, false, Hooks.infiniteLives, Hooks.infiniteHealth, Hooks.infiniteAmmo, Hooks.infiniteFuel, false, false, false, false };
            int[] kinds = { 0, 1, 2, 3, 4, 5, 0, 6, 7, 8 };
            for (int i = 0; i < cheatRects.Count && i < labels.Length; i++)
            {
                Rect r = cheatRects[i];
                if (r.yMax < contentRect.y || r.y > contentRect.yMax) continue;
                if (kinds[i] == 0) DrawSectionHeader(r, labels[i] == "" ? (i == 0 ? "角色" : "关卡") : labels[i], cheatKinds[i]);
                else DrawRow(r, labels[i], states[i], kinds[i] >= 2 && kinds[i] <= 5 && states[i]);
            }
            DrawRowsScrollbar(cheatRects, cheatScroll, contentRect);
        }

        void DrawSectionHeader(Rect r, string text, int kind)
        {
            GUI.color = new Color(0.95f, 0.72f, 0.30f, 1f);
            GUI.DrawTexture(new Rect(r.x + 4f * unit, r.y + 10f * unit, 5f * unit, r.height - 20f * unit), Texture2D.whiteTexture);
            GUI.color = Color.white;
            SetFontSize(labelSmall, Mathf.RoundToInt(14f * unit));
            labelSmall.normal.textColor = new Color(0.95f, 0.77f, 0.33f, 1f);
            GUI.Label(new Rect(r.x + 18f * unit, r.y, r.width, r.height), text, labelSmall);
        }

        void DrawItems()
        {
            if (itemRects.Count < 20) return;
            string[] labels = {
                "", "弹药箱（补满特殊弹药）", "空袭信号弹（+1）", "机甲空投（+1）", "召唤坦克", "时间减速（+1）",
                "遥控车（+1）", "外星信息素（+1）", "固醇（+1）", "加命（+1）", "金钱（+50）", "复活（+1）",
                "", "Flex·无敌（金）", "Flex·空中（蓝）", "Flex·瞬移（紫）", "Flex·光束（白）",
                "立即获得所选 Flex", "永久保持 Flex", "秀肌肉：全部效果"
            };
            bool[] states = { false, false, false, false, false, false, false, false, false, false, false, false,
                              false, Hooks.flexPower == 0, Hooks.flexPower == 1, Hooks.flexPower == 2, Hooks.flexPower == 3,
                              false, Hooks.flexKeep, Hooks.flexAll };
            for (int i = 0; i < itemRects.Count && i < labels.Length; i++)
            {
                Rect r = itemRects[i];
                if (r.yMax < contentRect.y || r.y > contentRect.yMax) continue;
                int k = itemKinds[i];
                if (k == 0) DrawSectionHeader(r, i == 0 ? "道具箱（点一次给一个）" : "Flex 秀肌肉", k);
                else if (k >= 200 && k <= 203) DrawRow(r, labels[i], states[i], states[i]);
                else if (k == 211 || k == 212) DrawRow(r, labels[i], states[i], states[i]);
                else DrawRow(r, labels[i], false, false);
            }
            DrawRowsScrollbar(itemRects, itemScroll, contentRect);
        }

        void DrawRowUnclipped(Rect r, string text, bool active, bool highlight) { DrawRow(r, text, active, highlight); }

        void ShiftRect(ref Rect[] rs)
        {
            for (int i = 0; i < rs.Length; i++)
                rs[i] = new Rect(rs[i].x - contentRect.x, rs[i].y - contentRect.y, rs[i].width, rs[i].height);
        }

        void DrawRowsScrollbar(List<Rect> rects, float scroll, Rect area)
        {
            if (rects.Count < 2) return;
            float total = rects[rects.Count - 1].yMax - rects[0].y;
            float viewH = area.height;
            if (total <= viewH) return;
            float maxScroll = Mathf.Max(1f, total - viewH);
            float barH = Mathf.Max(48f * unit, viewH * viewH / total);
            float barY = area.y + (viewH - barH) * Mathf.Clamp01(scroll / maxScroll);
            GUI.color = new Color(0f, 0f, 0f, 0.5f);
            GUI.DrawTexture(new Rect(area.xMax - 58f * unit, area.y, 44f * unit, viewH), Texture2D.whiteTexture);
            GUI.color = new Color(0.93f, 0.68f, 0.26f, 0.92f);
            GUI.DrawTexture(new Rect(area.xMax - 53f * unit, barY, 34f * unit, barH), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        void DrawListScrollbar(int count, float rowH, float gap, float scroll, Rect area)
        {
            float total = count * (rowH + gap);
            float viewH = area.height;
            if (total <= viewH) return;
            float barH = Mathf.Max(40f * unit, viewH * viewH / total);
            float maxScroll = Mathf.Max(1f, total - viewH);
            float barY = area.y + (viewH - barH) * Mathf.Clamp01(scroll / maxScroll);
            GUI.color = new Color(0f, 0f, 0f, 0.5f);
            GUI.DrawTexture(new Rect(area.xMax - 60f * unit, area.y, 46f * unit, viewH), Texture2D.whiteTexture);
            GUI.color = new Color(0.93f, 0.68f, 0.26f, 0.92f);
            GUI.DrawTexture(new Rect(area.xMax - 54f * unit, barY, 34f * unit, Mathf.Max(barH, 84f * unit)), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        static bool IsToggleLabel(string text)
        {
            return text.StartsWith("无限") || text.StartsWith("无敌") || text.StartsWith("永久") || text.StartsWith("秀肌肉")
                || text.StartsWith("显示") || text.StartsWith("自动") || text.StartsWith("摇杆") || text.StartsWith("隐藏")
                || text.StartsWith("Flex·") || text.StartsWith("只看");
        }

        void DrawRow(Rect r, string text, bool active, bool highlight)
        {
            bool toggle = IsToggleLabel(text);
            DrawNine(r, highlight ? texAccent : texItem, 16f);
            Color txtColor = highlight ? new Color(0.10f, 0.08f, 0.04f, 1f) : new Color(0.90f, 0.93f, 0.97f, 1f);
            label.alignment = TextAnchor.MiddleLeft;
            SetFontSize(label, 15f * unit);
            label.normal.textColor = txtColor;
            float rightPad = toggle ? 126f * unit : 48f * unit;
            GUI.Label(new Rect(r.x + 24f * unit, r.y, r.width - 24f * unit - rightPad, r.height), text, label);

            if (toggle)
            {
                float pw = 84f * unit, ph = 34f * unit;
                Rect pill = new Rect(r.xMax - pw - 22f * unit, r.y + (r.height - ph) * 0.5f, pw, ph);
                GUI.color = active ? new Color(0.20f, 0.62f, 0.34f, 1f) : new Color(0.10f, 0.12f, 0.17f, 1f);
                GUI.DrawTexture(pill, Texture2D.whiteTexture);
                float knob = ph - 8f * unit;
                Rect k = new Rect(active ? pill.xMax - knob - 4f * unit : pill.x + 4f * unit,
                    pill.y + 4f * unit, knob, knob);
                GUI.color = active ? new Color(0.96f, 1f, 0.96f, 1f) : new Color(0.55f, 0.60f, 0.68f, 1f);
                GUI.DrawTexture(k, Texture2D.whiteTexture);
                GUI.color = Color.white;
            }
            else if (!text.StartsWith("时间缩放"))
            {
                label.alignment = TextAnchor.MiddleRight;
                label.normal.textColor = highlight ? new Color(0.10f, 0.08f, 0.04f, 1f) : new Color(0.62f, 0.68f, 0.78f, 1f);
                GUI.Label(new Rect(r.x, r.y, r.width - 20f * unit, r.height), "›", label);
            }
            label.alignment = TextAnchor.MiddleCenter;
        }

        void DrawControls()
        {
            if (ctrlRects.Count < 8) return;
            string[] labels = {
                "显示帧率面板（左上角）", "显示调试信息（顶部红字）", "自动保存作弊配置", "时间缩放（0.2x–3.0x）",
                "摇杆放右侧", "隐藏摇杆", "编辑布局", "恢复默认布局"
            };
            for (int i = 0; i < ctrlRects.Count && i < labels.Length; i++)
            {
                Rect r = ctrlRects[i];
                int k = ctrlKinds[i];
                bool on = false;
                if (k == 30) on = PortSettings.Instance.showFps;
                else if (k == 37) on = PortSettings.Instance.showDebug;
                else if (k == 31) on = PortSettings.Instance.autoSaveCheats;
                else if (k == 33) on = PortSettings.Instance.stickOnRight;
                else if (k == 34) on = PortSettings.Instance.hideStick;
                DrawRow(r, labels[i], on, on);
                if (k == 32)
                {
                    float value = PortSettings.Instance.timeScale;
                    GUI.color = new Color(0.10f, 0.12f, 0.17f, 0.95f);
                    GUI.DrawTexture(timeSliderRect, Texture2D.whiteTexture);
                    float t = Mathf.InverseLerp(0.2f, 3f, value);
                    GUI.color = new Color(0.93f, 0.68f, 0.26f, 1f);
                    GUI.DrawTexture(new Rect(timeSliderRect.x, timeSliderRect.y, timeSliderRect.width * t, timeSliderRect.height), Texture2D.whiteTexture);
                    GUI.color = Color.white;
                    SetFontSize(labelSmall, Mathf.RoundToInt(13f * unit));
                    labelSmall.alignment = TextAnchor.MiddleLeft;
                    labelSmall.normal.textColor = Color.white;
                    GUI.Label(new Rect(timeSliderRect.xMax + 8f * unit, r.y, Mathf.Max(60f * unit, r.xMax - timeSliderRect.xMax - 14f * unit), r.height), value.ToString("F2") + "x", labelSmall);
                    labelSmall.alignment = TextAnchor.MiddleCenter;
                }
            }
        }

        void DrawToggle(Rect r, string text, bool on)
        {
            DrawRow(r, text, on, on);
        }

        void DrawNet()
        {
            DrawNine(btnHost, texAccent, 14f);
            DrawNine(btnRefreshNet, texItem, 14f);
            DrawNine(btnStopNet, texItem, 14f);
            DrawNine(btnManualJoin, texItem, 14f);
            SetFontSize(label, Mathf.RoundToInt(18f * unit));
            label.normal.textColor = new Color(0.12f, 0.09f, 0.05f, 1f);
            GUI.Label(btnHost, "创建房间", label);
            label.normal.textColor = new Color(0.88f, 0.91f, 0.96f, 1f);
            GUI.Label(btnRefreshNet, "刷新房间", label);
            GUI.Label(btnStopNet, "停止/离开", label);
            GUI.Label(btnManualJoin, "手动加入", label);

            SetFontSize(labelSmall, Mathf.RoundToInt(14f * unit));
            labelSmall.normal.textColor = new Color(0.75f, 0.82f, 0.92f, 1f);
            GUI.Label(new Rect(contentRect.x, contentRect.y + 68f * unit, contentRect.width, 34f * unit),
                string.IsNullOrEmpty(netStatus) ? NetDirect.ShortState() : netStatus, labelSmall);
            labelSmall.normal.textColor = new Color(0.55f, 0.62f, 0.72f, 1f);
            GUI.Label(new Rect(contentRect.x, contentRect.y + 100f * unit, contentRect.width, 28f * unit),
                LanDiscovery.Status(), labelSmall);

            if (rooms.Length == 0)
            {
                labelSmall.normal.textColor = new Color(0.6f, 0.66f, 0.76f, 1f);
                string hint = NetDirect.IsHostRole && NetDirect.SessionActive
                    ? "你是房主：让对方设备点「刷新房间」或「手动加入」输入本机 IP；本机不会列出自己的房间"
                    : "没有发现房间：同一 Wi-Fi/热点下，一台点「创建房间」后这里会出现；也可点「手动加入」输入房主 IP";
                GUI.Label(new Rect(contentRect.x, contentRect.y + 130f * unit, contentRect.width, 30f * unit), hint, labelSmall);
                return;
            }
            labelSmall.normal.textColor = new Color(0.95f, 0.77f, 0.33f, 1f);
            GUI.Label(new Rect(contentRect.x, contentRect.y + 130f * unit, contentRect.width, 28f * unit),
                "点下面房间加入；点不动请用「手动加入」输入房主 IP（房主不要点自己）", labelSmall);
            for (int i = 0; i < rooms.Length && i < roomRects.Count; i++)
            {
                Rect r = roomRects[i];
                DrawNine(r, texItem, 12f);
                SetFontSize(label, Mathf.RoundToInt(16f * unit));
                label.normal.textColor = new Color(0.9f, 0.93f, 0.98f, 1f);
                GUI.Label(r, rooms[i].Name + "   " + rooms[i].IP + ":" + rooms[i].Port, label);
            }
        }

        void DrawLevelScrollbar()
        {
            if (levelMaxScroll <= 0f || levelTrackRect.height <= 0f) return;
            Rect area = levelTrackRect;
            float thumb = Mathf.Clamp(area.height * area.height / (area.height + levelMaxScroll), 90f * unit, area.height);
            float t = Mathf.Clamp01(levelScroll / Mathf.Max(1f, levelMaxScroll));
            float barY = area.y + (area.height - thumb) * t;
            GUI.color = new Color(0.03f, 0.04f, 0.07f, 0.72f);
            GUI.DrawTexture(area, Texture2D.whiteTexture);
            GUI.color = new Color(0.95f, 0.73f, 0.30f, 0.96f);
            GUI.DrawTexture(new Rect(area.x + 5f * unit, barY, area.width - 10f * unit, thumb), Texture2D.whiteTexture);
            GUI.color = new Color(0.12f, 0.09f, 0.05f, 0.9f);
            SetFontSize(labelSmall, Mathf.RoundToInt(15f * unit));
            labelSmall.normal.textColor = new Color(0.12f, 0.09f, 0.05f, 0.95f);
            GUI.Label(new Rect(area.x, barY, area.width, 30f * unit), "▲", labelSmall);
            GUI.Label(new Rect(area.x, barY + thumb - 30f * unit, area.width, 30f * unit), "▼", labelSmall);
            GUI.color = Color.white;
        }

        void DrawLevels()
        {
            float topLimit = contentRect.y + 54f * unit;
            int ri = 0, hi = 0;
            string lastCampaign = null;
            for (int i = 0; i < levels.Count && ri < levelRects.Count; i++)
            {
                LevelRow row = levels[i];
                if (bossOnly && !row.boss) continue;
                if (row.campaign != lastCampaign)
                {
                    if (hi < levelHeaderRects.Count)
                    {
                        Rect hr = levelHeaderRects[hi++];
                        if (hr.yMax > topLimit + 6f * unit && hr.y < contentRect.yMax)
                        {
                            SetFontSize(label, Mathf.RoundToInt(15f * unit));
                            label.alignment = TextAnchor.MiddleLeft;
                            label.normal.textColor = new Color(0.95f, 0.77f, 0.33f, 1f);
                            GUI.Label(hr, row.campaign, label);
                            label.alignment = TextAnchor.MiddleCenter;
                        }
                    }
                    lastCampaign = row.campaign;
                    continue;
                }
                Rect r = levelRects[ri++];
                if (r.yMax < topLimit || r.y > contentRect.yMax) continue;
                DrawNine(r, row.boss ? texAccentDim : texItem, 12f);
                float textX = r.x + 14f * unit;
                if (row.boss)
                {
                    Texture2D bt = BossTexture(row.bossKey);
                    float th = r.height - 8f * unit;
                    Rect pic = new Rect(r.x + 8f * unit, r.y + 4f * unit, th, th);
                    if (bt != null) DrawTextureFit(pic, bt);
                    else
                    {
                        GUI.color = new Color(0.25f, 0.22f, 0.16f, 1f);
                        GUI.DrawTexture(pic, Texture2D.whiteTexture);
                        GUI.color = Color.white;
                    }
                    textX = pic.xMax + 12f * unit;
                }
                SetFontSize(label, row.boss ? 17f * unit : 15f * unit);
                label.alignment = TextAnchor.MiddleLeft;
                label.normal.textColor = row.boss ? new Color(0.10f, 0.08f, 0.04f, 1f) : new Color(0.88f, 0.91f, 0.96f, 1f);
                string t = (row.boss ? "BOSS  " : "") + Shorten(row.desc, row.boss ? 26 : 22) + "    " + row.width + "x" + row.height;
                GUI.Label(new Rect(textX, r.y, r.xMax - textX - 10f * unit, r.height), t, label);
                label.alignment = TextAnchor.MiddleCenter;
            }
            DrawLevelScrollbar();
            // The "只看 BOSS 关" toggle is drawn last so scrolled rows never paint over it.
            DrawToggle(bossToggleRect, "只看 BOSS 关", bossOnly);
            if (levels.Count == 0)
            {
                SetFontSize(labelSmall, Mathf.RoundToInt(14f * unit));
                labelSmall.normal.textColor = new Color(0.62f, 0.69f, 0.8f, 1f);
                GUI.Label(new Rect(contentRect.x, contentRect.y + 90f * unit, contentRect.width, 30f * unit),
                    "关卡清单为空（manifest 未生成）", labelSmall);
            }
        }

        void ResolveBodyPreview(BroEntry e)
        {
            try
            {
                if (heroPrefabMethod == null || spriteType == null) return;
                object prefab = heroPrefabMethod.Invoke(null, new[] { e.hero });
                Component comp = prefab as Component;
                if (comp == null) return;
                Component[] sprites = comp.GetComponentsInChildren(spriteType, true);
                for (int i = 0; i < sprites.Length; i++)
                {
                    Component sp = sprites[i];
                    if (sp == null) continue;
                    MeshRenderer mr = sp.GetComponent<MeshRenderer>();
                    Material mat = mr != null ? mr.sharedMaterial : null;
                    Texture2D tex = mat != null ? mat.mainTexture as Texture2D : null;
                    if (tex == null) continue;
                    FieldInfo uvField = spriteType.GetField("uvRect", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    Rect uv = new Rect(0f, 1f - 32f / tex.height, 32f / tex.width, 32f / tex.height);
                    bool has = false;
                    if (uvField != null)
                    {
                        object raw = uvField.GetValue(sp);
                        if (raw is Rect && ((Rect)raw).width > 0.001f && ((Rect)raw).height > 0.001f)
                        {
                            uv = (Rect)raw;
                            has = true;
                        }
                    }
                    e.bodyTex = tex;
                    e.frameUv = uv;
                    e.hasFrame = has;
                    break;
                }
            }
            catch (Exception) { }
        }

        Texture2D BossTexture(string key)
        {
            if (string.IsNullOrEmpty(key)) key = "boss";
            Texture2D tex;
            if (bossTex.TryGetValue(key, out tex)) return tex;
            try { tex = Resources.Load<Texture2D>("portboss/" + key); }
            catch (Exception) { tex = null; }
            bossTex[key] = tex;
            return tex;
        }

        void ParseLevels()
        {
            levels.Clear();
            string[] lines = LevelManifest.Data.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                string[] parts = line.Split('|');
                if (parts.Length < 7) continue;
                LevelRow row = new LevelRow();
                row.campaign = parts[0];
                int idx;
                if (!int.TryParse(parts[1], out idx)) continue;
                row.index = idx;
                row.desc = parts[2];
                row.theme = parts[3];
                int w, h;
                int.TryParse(parts[4], out w);
                int.TryParse(parts[5], out h);
                row.width = w; row.height = h;
                row.boss = parts[6] == "1";
                row.bossKey = parts.Length > 7 ? parts[7] : "";
                levels.Add(row);
            }
            LevelRow ending = new LevelRow();
            ending.campaign = "ENDING";
            ending.index = 0;
            ending.desc = "最终结局（Polaroid）";
            ending.theme = "";
            ending.boss = false;
            ending.bossKey = "";
            levels.Add(ending);
            levels.Sort(CompareLevels);
        }

        static int CampaignRank(string campaign)
        {
            string c = campaign.ToLowerInvariant();
            // Follow the real progression: story campaign (VIETNAM) last and in level order,
            // so the very bottom of the list is "Mega Satan", the final boss.
            if (c.Contains("networked")) return 0;
            if (c.Contains("expendabros")) return 1;
            if (c.Contains("bossrush")) return 2;
            if (c.Contains("twitchcon")) return 3;
            if (c.Contains("muscletemple")) return 4;
            if (c.Contains("alien")) return 5;
            if (c.StartsWith("wwb")) return 6;
            if (c.StartsWith("challenge")) return 7;
            if (c.Contains("default")) return 8;
            if (c == "vietnam") return 9;
            if (c == "ending") return 10;
            return 5;
        }

        static int CompareLevels(LevelRow a, LevelRow b)
        {
            int ra = CampaignRank(a.campaign), rb = CampaignRank(b.campaign);
            if (ra != rb) return ra.CompareTo(rb);
            int c = string.Compare(a.campaign, b.campaign, StringComparison.OrdinalIgnoreCase);
            if (c != 0) return c;
            return a.index.CompareTo(b.index);
        }

        void JumpToLevel(LevelRow row)
        {
            try
            {
                if (gsType == null || lscType == null || (sceneLoadScene == null && fadeScene == null))
                {
                    status = "跳关接口缺失 gs=" + (gsType != null) + " lsc=" + (lscType != null)
                        + " load=" + (sceneLoadScene != null) + " fade=" + (fadeScene != null);
                    return;
                }
                bool inSession = NetDirect.SessionActive;
                if (inSession && !NetDirect.IsHostRole)
                {
                    status = "客机不能跳关：请房主在「关卡」页选关，客机会自动跟随";
                    DevLink.Send("JUMP denied client");
                    return;
                }
                object gs = gsInstance != null ? gsInstance.GetValue(null, null) : null;
                if (gs != null)
                {
                    SetMember(gs, "campaignName", row.campaign);
                    SetMember(gs, "loadMode", Enum.Parse(mapLoadModeType, "Campaign"));
                    SetMember(gs, "gameMode", Enum.Parse(gameModeType, "Campaign"));
                    SetMember(gs, "returnToWorldMap", false);
                }
                string scene;
                if (row.campaign == "ENDING")
                {
                    scene = (string)GetStatic(lscType, "VictoryScene");
                    if (string.IsNullOrEmpty(scene)) scene = "Polaroid";
                }
                else
                {
                    scene = (string)GetStatic(lscType, "CampaignScene");
                    if (string.IsNullOrEmpty(scene)) scene = "Test Evan2";
                }
                SetStatic(lscType, "currentCampaign", null);   // side effect clears campaignName
                SetStatic(lscType, "campaignToLoad", row.campaign);
                SetStatic(lscType, "CurrentLevelNum", row.index);
                if (gameModeCtrlType != null)
                {
                    object gmEnum = Enum.Parse(gameModeType, "Campaign");
                    SetStatic(gameModeCtrlType, "GameMode", gmEnum);
                }

                if (inSession && NetDirect.IsHostRole && gameModeCtrlType != null)
                {
                    // Host jump must go through the game's own SwitchLevel(): it sends
                    // LoadNextScene(GameState) to the other device and reloads locally, so
                    // both players land in the same level (this was the "small map /
                    // desynced level" bug: the old path only loaded the scene locally).
                    object gmInst = GetStatic(gameModeCtrlType, "instance");
                    MethodInfo switchLevel = gameModeCtrlType.GetMethod("SwitchLevel",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (gmInst != null && switchLevel != null)
                    {
                        if (gs != null)
                        {
                            SetMember(gs, "sceneToLoad", scene);
                            if (row.campaign == "ENDING") SetMember(gs, "gameMode", Enum.Parse(gameModeType, "Cutscene"));
                        }
                        SetStatic(lscType, "campaignToLoad", row.campaign);   // SwitchLevel reads this
                        SetMember(gmInst, "nextScene", scene);
                        switchLevel.Invoke(gmInst, null);
                        status = "进入 " + row.desc + "（全房间同步）";
                        open = false;
                        DevLink.Send("JUMP HOST " + row.campaign + " " + row.index + " scene=" + scene);
                        return;
                    }
                    status = "跳关失败: GameModeController.SwitchLevel 不可用";
                    DevLink.Send("JUMP fail no SwitchLevel");
                    return;
                }

                // Solo (not in a session): load the scene directly.
                if (sceneLoadScene != null) sceneLoadScene.Invoke(null, new object[] { scene });
                else fadeScene.Invoke(null, new object[] { scene });
                status = "进入 " + row.desc;
                open = false;
                DevLink.Send("JUMP SOLO " + row.campaign + " " + row.index + " scene=" + scene);
            }
            catch (Exception e)
            {
                status = "跳关失败: " + e.GetType().Name + " " + e.Message;
                DevLink.Send("JUMP fail " + e.GetType().Name + " " + e.Message);
            }
        }

        static object GetStatic(Type t, string name)
        {
            PropertyInfo p = t.GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (p != null) return p.GetValue(null, null);
            FieldInfo f = t.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            return f != null ? f.GetValue(null) : null;
        }

        static void SetStatic(Type t, string name, object value)
        {
            PropertyInfo p = t.GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (p != null && p.CanWrite) { p.SetValue(null, value, null); return; }
            FieldInfo f = t.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (f != null) f.SetValue(null, value);
        }

        static void SetMember(object target, string name, object value)
        {
            if (target == null) return;
            Type t = target.GetType();
            PropertyInfo p = t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (p != null && p.CanWrite) { p.SetValue(target, value, null); return; }
            FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (f != null) f.SetValue(target, value);
        }

        void DrawSelectedPreview()
        {
            if (selectedIndex < 0 || selectedIndex >= bros.Count) return;
            BroEntry e = bros[selectedIndex];
            if (e.tex == null) return;
            float size = 104f * unit;
            Rect box = new Rect(panelRect.xMax - 28f * unit - 44f * unit - 14f * unit - size,
                panelRect.y + 6f * unit, size, size);
            GUI.color = new Color(1f, 1f, 1f, 0.95f);
            DrawTextureFitUv(box, e.tex, e.avatarUv);
            GUI.color = Color.white;
        }

        void DrawTitleAndTabs(string selName)
        {
            GUI.color = Color.white;
            SetFontSize(labelTitle, 24f * unit);
            labelTitle.normal.textColor = new Color(0.95f, 0.77f, 0.33f, 1f);
            float titleW = 340f * unit;
            GUI.Label(new Rect(panelRect.x + 28f * unit, panelRect.y + 8f * unit, titleW, 48f * unit), "BROFORCE PORT", labelTitle);
            SetFontSize(labelTitle, 16f * unit);
            labelTitle.normal.textColor = new Color(0.75f, 0.82f, 0.92f, 1f);
            GUI.Label(new Rect(panelRect.x + 30f * unit + titleW, panelRect.y + 10f * unit, 230f * unit, 48f * unit), "by Yi Fei", labelTitle);
            if (!string.IsNullOrEmpty(selName))
            {
                SetFontSize(labelSmall, Mathf.RoundToInt(13f * unit));
                labelSmall.normal.textColor = new Color(0.95f, 0.77f, 0.33f, 1f);
                GUI.Label(new Rect(panelRect.x + 30f * unit + titleW + 150f * unit, panelRect.y + 10f * unit, 320f * unit, 48f * unit), selName.Trim(), labelSmall);
            }
            string[] names = { "角色", "作弊", "道具", "关卡", "联机", "控制" };
            for (int i = 0; i < tabRects.Count; i++)
            {
                bool active = tab == i;
                DrawNine(tabRects[i], active ? texAccent : texItem, 14f);
                SetFontSize(label, Mathf.RoundToInt(17f * unit));
                label.normal.textColor = active ? new Color(0.12f, 0.09f, 0.05f, 1f) : new Color(0.85f, 0.88f, 0.94f, 1f);
                GUI.Label(tabRects[i], names[i], label);
            }
            DrawNine(closeRect, texItem, 14f);
            SetFontSize(label, Mathf.RoundToInt(22f * unit));
            label.normal.textColor = new Color(0.9f, 0.45f, 0.35f, 1f);
            GUI.Label(closeRect, "X", label);
        }

        // ---------------------------------------------------------------- helpers
        static string Shorten(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "?";
            return s.Length <= max ? s : s.Substring(0, max - 1) + "…";
        }

        void DrawTextureFit(Rect r, Texture2D tex)
        {
            float ar = tex.width / (float)tex.height;
            float w = r.width, h = w / ar;
            if (h > r.height) { h = r.height; w = h * ar; }
            GUI.DrawTexture(new Rect(r.center.x - w / 2f, r.center.y - h / 2f, w, h), tex, ScaleMode.StretchToFill, true);
            GUI.color = Color.white;
        }

        void DrawTextureFitUv(Rect r, Texture2D tex, Rect uv)
        {
            float ar = (uv.width * tex.width) / Mathf.Max(1f, uv.height * tex.height);
            float w = r.width, h = w / ar;
            if (h > r.height) { h = r.height; w = h * ar; }
            GUI.DrawTextureWithTexCoords(new Rect(r.center.x - w / 2f, r.center.y - h / 2f, w, h), tex, uv);
            GUI.color = Color.white;
        }

        void DrawNine(Rect r, Texture2D t, float border)
        {
            float b = border, tw = t.width, th = t.height;
            GUI.DrawTextureWithTexCoords(new Rect(r.x, r.y, b, b), t, new Rect(0, 1 - b / th, b / tw, b / th));
            GUI.DrawTextureWithTexCoords(new Rect(r.xMax - b, r.y, b, b), t, new Rect(1 - b / tw, 1 - b / th, b / tw, b / th));
            GUI.DrawTextureWithTexCoords(new Rect(r.x, r.yMax - b, b, b), t, new Rect(0, 0, b / tw, b / th));
            GUI.DrawTextureWithTexCoords(new Rect(r.xMax - b, r.yMax - b, b, b), t, new Rect(1 - b / tw, 0, b / tw, b / th));
            GUI.DrawTextureWithTexCoords(new Rect(r.x + b, r.y, r.width - b * 2f, b), t, new Rect(b / tw, 1 - b / th, 1 - 2 * b / tw, b / th));
            GUI.DrawTextureWithTexCoords(new Rect(r.x + b, r.yMax - b, r.width - b * 2f, b), t, new Rect(b / tw, 0, 1 - 2 * b / tw, b / th));
            GUI.DrawTextureWithTexCoords(new Rect(r.x, r.y + b, b, r.height - b * 2f), t, new Rect(0, b / th, b / tw, 1 - 2 * b / th));
            GUI.DrawTextureWithTexCoords(new Rect(r.xMax - b, r.y + b, b, r.height - b * 2f), t, new Rect(1 - b / tw, b / th, b / tw, 1 - 2 * b / th));
            GUI.DrawTextureWithTexCoords(new Rect(r.x + b, r.y + b, r.width - b * 2f, r.height - b * 2f), t, new Rect(b / tw, b / th, 1 - 2 * b / tw, 1 - 2 * b / th));
        }

        void MakeTextures()
        {
            texPanel = RoundedTex(64, 14, new Color(0.045f, 0.06f, 0.10f, 0.97f), new Color(0.32f, 0.40f, 0.58f, 1f), 2);
            texItem = RoundedTex(64, 12, new Color(0.10f, 0.13f, 0.20f, 0.98f), new Color(0.26f, 0.32f, 0.46f, 1f), 2);
            texAccent = RoundedTex(64, 12, new Color(0.93f, 0.68f, 0.26f, 1f), new Color(0.99f, 0.84f, 0.5f, 1f), 2);
            texAccentDim = RoundedTex(64, 12, new Color(0.45f, 0.36f, 0.18f, 1f), new Color(0.93f, 0.68f, 0.26f, 1f), 2);
        }

        static Texture2D RoundedTex(int size, int radius, Color fill, Color border, int borderPx)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Point;
            Color32[] px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Max(0, Mathf.Max(radius - (x + 0.5f), (x + 0.5f) - (size - radius)));
                    float dy = Mathf.Max(0, Mathf.Max(radius - (y + 0.5f), (y + 0.5f) - (size - radius)));
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    bool inside = d <= radius - 0.5f;
                    bool borderBand = d > radius - borderPx - 0.5f && d <= radius + 0.5f;
                    Color c = inside ? (borderBand ? border : fill) : new Color(0, 0, 0, 0);
                    px[y * size + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        static Font uiFont;
        static bool uiFontProbed;
        static bool debugFontLogged;

        static Font BundledFont()
        {
            if (uiFontProbed) return uiFont;
            uiFontProbed = true;
            try { uiFont = Resources.Load<Font>("Fonts/UIUnicode"); } catch (Exception) { uiFont = null; }
            return uiFont;
        }

        Font FontFor(int px)
        {
            Font f;
            if (fontsBySize.TryGetValue(px, out f) && f != null) return f;
            Font bundled = BundledFont();
            if (bundled != null)
            {
                // IMPORTANT: use the single bundled Font asset for every size. Cloning it
                // (Object.Instantiate) produces a broken glyph atlas on iOS — all panel text
                // rendered as garbage. A TTF dynamic font grows its atlas on demand, so one
                // instance at multiple style.fontSize values is both correct and sufficient.
                fontsBySize[px] = bundled;
                if (debugFontLogged == false) { debugFontLogged = true; DevLink.Send("FONT bundled=" + bundled.name + " size=" + bundled.fontSize); }
                return bundled;
            }
            if (debugFontLogged == false) { debugFontLogged = true; DevLink.Send("FONT bundled=null os fallback"); }
            string[] candidates = { "PingFang SC", "Heiti SC", "Hiragino Sans GB", "Arial" };
            for (int i = 0; i < candidates.Length && f == null; i++)
            {
                try { f = Font.CreateDynamicFontFromOSFont(candidates[i], px); } catch (Exception) { f = null; }
            }
            if (f != null) fontsBySize[px] = f;
            return f;
        }

        void SetFontSize(GUIStyle style, float units)
        {
            int px = Mathf.Max(8, Mathf.RoundToInt(units));
            style.fontSize = px;
            Font f = FontFor(px);
            if (f != null) style.font = f;
        }

        void MakeStyles()
        {
            if (font == null)
            {
                // On iOS the multi-name overload can throw; fall back to a single system font,
                // then to the built-in GUI font (never leave font null so styles stay usable).
                string[] candidates = { "PingFang SC", "Heiti SC", "Hiragino Sans GB", "Menlo", "Arial" };
                for (int i = 0; i < candidates.Length && font == null; i++)
                {
                    try { font = Font.CreateDynamicFontFromOSFont(candidates[i], 24); } catch (Exception) { font = null; }
                }
                if (font == null) { try { font = Resources.GetBuiltinResource<Font>("Arial.ttf"); } catch (Exception) { font = null; } }
            }
            if (label == null)
            {
                label = new GUIStyle(GUI.skin.label);
                label.alignment = TextAnchor.MiddleCenter;
                if (font != null) label.font = font;
                label.wordWrap = false;
                label.clipping = TextClipping.Overflow;
            }
            if (labelSmall == null)
            {
                labelSmall = new GUIStyle(label);
                labelSmall.alignment = TextAnchor.MiddleCenter;
                labelSmall.clipping = TextClipping.Overflow;
            }
            if (labelTitle == null)
            {
                labelTitle = new GUIStyle(label);
                labelTitle.alignment = TextAnchor.MiddleLeft;
                labelTitle.fontStyle = FontStyle.Bold;
                labelTitle.clipping = TextClipping.Overflow;
            }
        }

        // ---------------------------------------------------------------- resolve/build
        static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Assembly game = null;
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type hc = null;
                try { hc = asm.GetType("HeroController", false); } catch (Exception) { }
                if (hc != null) { heroControllerType = hc; game = asm; break; }
            }
            if (game == null) return;
            gameAssemblyName = game.GetName().Name;
            try { heroTypeEnum = game.GetType("HeroType", false); } catch (Exception) { }
            try { lscType = game.GetType("LevelSelectionController", false); } catch (Exception) { }
            try { gsType = game.GetType("GameState", false); } catch (Exception) { }
            try { sceneLoaderType = game.GetType("SceneLoader", false); } catch (Exception) { }
            try { mapLoadModeType = game.GetType("MapLoadMode", false); } catch (Exception) { }
            try { gameModeType = game.GetType("GameMode", false); } catch (Exception) { }
            try { gameModeCtrlType = game.GetType("GameModeController", false); } catch (Exception) { }
            try { heroSelectType = game.GetType("NewHeroSelectController1", false); } catch (Exception) { }
            try { playerType = game.GetType("Player", false); } catch (Exception) { }
            BindingFlags stat = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            try { unlockType = game.GetType("HeroUnlockController", false); } catch (Exception) { }
            if (unlockType != null) unlockAvail = unlockType.GetMethod("IsAvailableInCampaign", stat);
            if (heroControllerType != null)
            {
                getHeroName = heroControllerType.GetMethod("GetHeroName", stat);
                playersField = heroControllerType.GetField("players", stat);
                alwaysChooseField = heroControllerType.GetField("alwaysChooseHero", stat);
            }
            if (heroControllerType != null)
                getAvatar = heroControllerType.GetMethod("GetAvatarMaterial", stat);
            if (playerType != null)
            {
                spawnHero = playerType.GetMethod("SpawnHero", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                isMineProp = playerType.GetProperty("IsMine", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            }
            try { heroPrefabMethod = heroControllerType != null ? heroControllerType.GetMethod("GetHeroPrefab", stat) : null; } catch (Exception) { }
            try { spriteType = game.GetType("SpriteBase", false); } catch (Exception) { }
            if (gsType != null) gsInstance = gsType.GetProperty("Instance", stat);
            if (gsType != null)
            {
                try
                {
                    MethodInfo[] gsMethods = gsType.GetMethods(stat);
                    for (int i = 0; i < gsMethods.Length; i++)
                    {
                        MethodInfo m = gsMethods[i];
                        ParameterInfo[] ps = m.GetParameters();
                        if (m.Name == "FadeToNextScene" && ps.Length == 1 && ps[0].ParameterType == typeof(string))
                        {
                            fadeScene = m;
                            break;
                        }
                    }
                }
                catch (Exception) { }
            }
            if (sceneLoaderType != null)
            {
                MethodInfo[] methods = sceneLoaderType.GetMethods(stat);
                for (int i = 0; i < methods.Length; i++)
                {
                    MethodInfo m = methods[i];
                    ParameterInfo[] ps = m.GetParameters();
                    if (m.Name == "LoadScene" && ps.Length >= 1 && ps[0].ParameterType == typeof(string))
                    {
                        sceneLoadScene = m;
                        break;
                    }
                }
            }
        }

        void BuildBros()
        {
            bros.Clear();
            if (heroTypeEnum == null || !heroTypeEnum.IsEnum) return;
            Array values = Enum.GetValues(heroTypeEnum);
            for (int i = 0; i < values.Length; i++)
            {
                object hero = values.GetValue(i);
                string n = hero.ToString();
                if (n == "None" || n == "Random" || string.IsNullOrEmpty(n)) continue;
                BroEntry e = new BroEntry();
                e.hero = hero;
                try { if (getHeroName != null) e.name = (string)getHeroName.Invoke(null, new[] { hero }); } catch (Exception) { }
                if (string.IsNullOrEmpty(e.name)) e.name = n;
                try
                {
                    if (getAvatar != null) e.avatar = getAvatar.Invoke(null, new[] { hero }) as Material;
                }
                catch (Exception) { }
                if (e.avatar != null) e.tex = e.avatar.mainTexture as Texture2D;
                if (e.tex != null && e.tex.width > e.tex.height + 8)
                {
                    // Avatar sheets pack several 32x64 faces side by side; keep one face.
                    float frame = Mathf.Clamp(32f / e.tex.width, 0.04f, 1f);
                    e.avatarUv = new Rect(0f, 0f, frame, 1f);
                }
                try
                {
                    if (unlockAvail != null)
                    {
                        object ok = unlockAvail.Invoke(null, new[] { hero });
                        if (ok is bool && !(bool)ok) continue;
                    }
                }
                catch (Exception) { }
                ResolveBodyPreview(e);
                bool duplicate = false;
                for (int j = 0; j < bros.Count; j++)
                    if (bros[j].name == e.name) { duplicate = true; break; }
                if (!duplicate) bros.Add(e);
            }
            bros.Sort(delegate (BroEntry a, BroEntry b) { return string.Compare(a.name, b.name, StringComparison.Ordinal); });
        }
    }
}
