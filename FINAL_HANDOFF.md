# Broforce iOS Port — 最终版交接说明

**iOS PORT BY YI FEI** — 移植：Yi Fei

> **English quick summary / 英文摘要** — Broforce iOS Port by Yi Fei (source-only repo; MIT).
> **Status**: single-player R40 build is testable on device (items, 7-segment FPS, fat level scrollbar, CJK font, trail fix, 120 Hz patch). The latest source (R43) adds the code-review fixes (invincible-with-hit-reactions `_playerNum` fix, list tap-vs-drag ordering, item fixes, settings apply, flex cleanup, scrollbar gutters, per-size fonts, time-scale restore) and direct-mode multiplayer sync fixes (PID re-key, `GameState.Apply` map reset, RPC gate / handshake, hero `InputBits` sync, `net diag`). **Rebuilding R43 is currently blocked because the Unity subscription/license expired on 2026-12-15 15:42** (`iOSSupport is disabled`); renew via Unity Hub / Tuanjie Hub or manual activation, then run `python3 Scripts/prepare_original.py && python3 Scripts/build_ios.py`. Multiplayer remains experimental. Known iOS issue under investigation: bridge rope sprites are transparent. See `README.md` for the bilingual feature list and build instructions.
>
> **中文摘要** — 见下文。R40 可测；R43 源码含全部代码审查修复与联机同步第一阶段补丁，但构建被 Unity 许可证到期阻塞（2026-12-15 15:42，`iOSSupport is disabled`）；恢复许可证后执行 `prepare_original.py && build_ios.py` 即可出包。联机仍为实验性；桥绳索透明问题在排查中。


最终产物（R31，2026-12-13）：

- `build/final/Broforce-iOS-YiFei-R31.app`（已签名、可直接安装）
- `build/final/Broforce-iOS-YiFei-R31.zip`（320MB，便于拷贝）
- Xcode 工程：`build/Broforce-iOS/Unity-iPhone.xcodeproj`
- 源码与补丁：`Port/`、`Scripts/`
- 操作日志：`OPS_LOG.md`（R0–R31 全过程，含根因/证据/命令）

## 安装方法

### 方法 A：Xcode（推荐，两台设备都用这个）

1. 打开 `build/Broforce-iOS/Unity-iPhone.xcodeproj`
2. Scheme 选 `Unity-iPhone`，Team 选 `<TEAM_ID>`，勾 Automatically manage signing
3. 选中目标设备 → Run（⌘R）

两台设备（18 Pro Max = `<UDID>`，16 Pro = `<UDID>`）都已注册进证书，可直接 Run。
**注意：两台必须装同一个版本，否则联机握手版本校验不过。**

### 方法 B：命令行

```bash
python3 -m pymobiledevice3 apps install build/final/Broforce-iOS-YiFei-R31.app --udid <设备UDID>
```

## 最终版包含的修复

### 视觉/渲染
- 角色、敌人、旗帜、背景贴图错误（根因：iOS PVRTC 把非正方形贴图补成正方形，UV 落进透明区）→ 非正方形贴图强制 RGBA32
- HUD 左下 LIVES 面板按 iPhone 安全区自动内缩
- 菜单 Canvas 按高度适配（存档槽 27% 不再被裁）
- 材质兜底：缺失/编译失败的 shader 自动替换（无贴图时透明，不再出现紫色块/白色泡泡）
- 角色头像：单人展示（从 4 帧表裁单帧）
- 关卡 BOSS 行显示 Boss 缩略图（Kopter/Satan/沙虫/骨虫/蚊子）

### 面板（右上角「菜单」）
- **角色**：只列战役可用角色，点头像立即换人（含下一条命默认）
- **作弊**：解锁全部人物、无限生命、无限弹药、跳过本关、下一关、无限血量、无限汽油（含机甲飞行）、召唤坦克、召唤机甲、关闭面板
- **控制**：一级菜单「编辑布局」/「恢复默认布局」；进入布局页后：
  - 顶部两行进度条（大小 / 透明度）
  - 默认 / 锁定 / 完成
  - 控件直接拖动摆位，自动保存
  - 切场景/切后台自动退出编辑
- **关卡**：按真实战役顺序排列，VIETNAM 主战役在最后 → **Mega Satan（最终 BOSS）→ 最终结局（Polaroid）在最底部**；BOSS 关金色高亮 + 缩略图；点行跳关
- **联机**：创建房间 / 刷新房间 / 手动加入（输入 IP）/ 停止离开 + 状态栏（本机 IP、端口、扫描结果）

### 联机（元气骑士式，无需服务器）
- 两台设备同一 Wi-Fi，或 iPhone 开热点、另一台连热点
- 一台「创建房间」→ 另一台「刷新房间」点加入；搜不到时用「手动加入」填房主 IP:1050
- 首次进联机页会弹「本地网络」权限，必须允许（两台都要）
- 房主 IP 显示在联机页状态栏 `local=192.168.x.x`

## 已知问题 / 未完成验证

1. **双设备联机端到端未最终验证**：协议、建房、发现、手动加入逻辑都已实现并单端验证，但两台设备"进同一关并同步"还没实机跑通（缺第二台设备时间）。下次烧录后按上面步骤测；失败时把两台联机页状态栏截图 + `net state` 发我。
2. **召唤坦克/机甲过场裁切**（19.5:9 竖切）尚未处理。
3. **结算界面右上角杀敌数**：Canvas 修复后大概率已解决，未实机确认。
4. 18 Pro Max 当前装的是 R29，需重新装 R31。

## 构建流程（改动后出包）

```bash
python3 Scripts/prepare_original.py   # 重编译 runtime + 打补丁
python3 Scripts/build_ios.py          # Unity 导出 + xcodebuild
```

日志：`build/rounds/R<N>/build_console.log`

## 回滚

- git：`git log --oneline`，最终版提交/标签见仓库
- 备份：`~/Desktop/beforce-backup-20261213/`

## 版权

原游戏版权归 Free Lives / Devolver Digital 所有。本工程仅用于个人设备上的移植研究，禁止分发/商用。

---

# 更新（R33，2026-12-14）— 面板重做 + FPS + 无敌保留受击 + Flex + 道具箱 + 开源

最终产物：`build/final/Broforce-iOS-YiFei-R33.app` / `.zip`（旧 R31 保留在 `build/final/`）。

## R32/R33 新增

### 帧率面板（可关闭）
- 游戏左上角显示 `FPS xx`（绿≥50 / 黄≥30 / 红<30）；「控制」页开关「显示帧率面板」，配置持久化。

### 面板重做（6 页签：角色 / 作弊 / 道具 / 关卡 / 联机 / 控制）
- **作弊**（分组）：
  - 角色：解锁全部人物、无限生命、**无敌（保留受击动作）**、无限特殊弹药、无限汽油
  - 关卡：跳过本关、下一关
- **道具**：弹药箱、空袭信号弹、机甲空投、坦克召唤、时间减速（秒表）、遥控车、外星信息素、固醇、Perk、加命/复活、金钱（每点一次生成 1 个，避免堆叠 bug）
- **道具 → Flex（秀肌肉）**：无敌（金）/ 空中（蓝）/ 瞬移（紫）/ 光束（白）可选 + 立即获得 + 永久保持 + **全部效果**
- **控制**：显示帧率、自动保存作弊配置、时间缩放滑块（0.2x–3.0x）、摇杆置右、隐藏摇杆、编辑布局、恢复默认布局
- 列表行改为「抬起且位移 < 阈值才触发」，拖滚动条不会误触

### 关键实现
- 无敌保留受击：`TestVanDammeAnim.Damage` 中把玩家 `health` 钳制 ≥1（补丁 `hit-react-invincible`），受击动画/击退照常，不会死；不再用 `SetInvulnerable` 屏蔽受击。
- Flex 全部效果：补丁 `Player.HasFlexPower(PickupType)` / `HasFlexPower()`，`flexAll` 开启时四种能力同时生效；`永久保持` 由 `CheatLoop` 每秒续上。
- 道具箱：运行时实例化 `Asset.crateAmmo / crateAirstrike / crateMechDrop / crateTimeCop / crateRCCar / crateAlienPheromonesDrop / crateSteroids / cratePerk / crateRevive / crateDollars`。
- 时间缩放：`CheatLoop` 在关卡内（Test Evan2）且未暂停时应用；滑回 1.0x 自动恢复。
- 作弊配置自动保存/恢复（`PortSettings` 持久化，启动时 `CheatLoop.Start` 读取）。

### GitHub 合法开源
- `LICENSE`（MIT，保留原作者 Gustavo Belmante Ribeiro + 本版 Yi Fei）、`NOTICE`（明确不含游戏资产/DLL/Unity 许可/成品包）、`AUTHORS`、`README.md`。
- 已从 git 移除并 ignore：游戏 DLL（`Tools/mp-server/lib`）、Unity 许可文件、`Port/bosses` 游戏截图、构建产物。
- 清理后的纯源码仓库：`~/Desktop/broforce-ios-opensource`（1.5MB，无 dll/alf/游戏资产，可直接 `git remote add` 后推送 GitHub）。

## 照片建议里这次未做的（如实说明）
一击必杀、伤害/爆炸范围/射速倍率、子弹穿透、移速倍率、免疫火焰/酸液/尖刺、地形不可破坏/一键炸平、冻结敌人/敌人不开火/一键清屏/召唤指定 Boss、一键解救全部俘虏、跳过直升机撤离、碰撞盒显示、存档编辑、铁人模式、自定义难度（敌人数量/血量）、混乱模式、关卡编辑器（iOS 触摸复刻）。
这些涉及多处游戏逻辑改造（尤其关卡编辑器/召唤/清屏）需要单独迭代；本次优先交付了风险可控、可直接验证的一批。

---

# 更新（R34–R36，2026-12-14 深夜）— 细节修复

- **中文缺字修复**：面板按字号各建动态字体实例（之前多字号共用一张字形图集，图集满导致「锁/敌/击/动/弹/药/过/联」等字变空白）。
- **FPS 120Hz**：Info.plist 加 `CADisableMinimumFrameDurationOnPhone`，运行时 `Application.targetFrameRate=120; vSyncCount=0`。若仍显示 60 是 Unity 2017.4 引擎上限（ProMotion 正式支持在 2019.3+）。
- **道具箱 / 机甲空投全部修复**：crate prefab 在 `sharedObjectsReference`（SharedLevelObjectsHolder）字段上，R32–R34 误查 `Asset`；R35 修正查找顺序。
- **小贴图清晰度**：≤96px 的贴图（HUD 图标/头像/道具图标）强制 RGBA32 不压缩（以前 PVRTC 导致模糊）。
- **面板观感**：去掉标题栏头像；行改圆角卡片 + 右侧胶囊开关/箭头；分组标题橙色竖条；BOSS 行加高到 82 单位 + 更大缩略图 + 「BOSS 名字」；点击阈值 16→28 单位防误触。
- **调试红字可关**：控制页新增「显示调试信息（顶部红字）」开关。
- **署名突出**：标题栏改成「BROFORCE PORT  by Yi Fei」，状态栏默认显示 `iOS PORT BY YI FEI`；LICENSE/NOTICE/AUTHORS/README/OPS_LOG 均有署名。
- 新增诊断：`whites`（列出近处白色/无贴图/alien/bubble 渲染器，用于排查外星异形身上的小白点）。

---

# 更新（R37–R43，2026-12-15 凌晨）— 尾迹/显示/道具/滚动条/联机第一阶段同步 + 代码审查修复

产物：`build/final/Broforce-iOS-YiFei-R43.app` / `.zip`（R37–R40 中间包在 `build/rounds/`，最终以 R43 为准）。

## 视觉 / UI
- **炮弹尾迹颜色**：新增 `Broforce/TrailVertexColor` shader（`Port/shaders_new/`，prepare 复制到 `Assets/Resources/Shaders`），运行时 `TrailFix` 把 TrailRenderer/LineRenderer 的 Unity 内置粒子材质换成它，恢复原版橙金色狙击弹尾迹等顶点色渐变（白色尾迹/白点来源之一）。只替换内置粒子/Legacy/Sprite 材质，血鞭/血柱等自定义 LineRenderer 材质不动。
- **FPS 面板**：纯绿、无底色、细长相连的 7 段数码管数字（逐段绘制），字号加大；OK/BACK 下移到 FPS 下方；面板/编辑布局时隐藏。
- **调试红字**：控制页「显示调试信息（顶部红字）」可关，默认开；面板打开时自动隐藏。
- **中文字库**：内置完整字库 TTF（`Port/fonts/UIUnicode.ttf` → `Assets/Resources/Fonts`，本地文件，**不进开源仓库**）；每个字号独立 Font 实例，避免字形图集耗尽缺字。发布构建若没有该 TTF 会自动回退 iOS 系统字体。
- **面板观感**：标题栏「BROFORCE PORT by Yi Fei」+ 选中角色；行=圆角卡片+右侧胶囊开关/箭头；分组标题橙色竖条；BOSS 行加高、缩略图加大、「BOSS 名字」；去掉了标题栏头像预览。

## 道具（直接生效，不再生成箱子）
- 弹药箱→补满特殊弹药；空袭/机甲空投/时间减速/遥控车/外星信息素/固醇→原版 `PickupPockettableAmmo` 各 +1；加命→`Player.AddLife`；金钱→`PlayerInventory.AddDollars(50)`；复活→生成原版 `CreateRevivePickupable` 拾取物；召唤坦克/机甲→原版生成。
- 原因：`Object.Instantiate(crate)` 的箱子不在地图网格里，不会被拾取；已弃用（DevLink `cheat crate` 仅保留诊断）。

## 关卡列表
- 右侧宽滚动条（轨道 92 单位、粗滑块、▲▼标记），整条可按住拖动；列表行宽缩短让出滚动条区，点滚动条不会跳关；行点击阈值 28 单位；滚动时行不会盖住「只看 BOSS 关」。

## 联机（第一阶段同步修复，**仍需实机验证**）
实测已确认：发现/加入可用（`room=1/members=2`）；但主机一控二、副机空图/滑步/外观缺失。按反编译源码分析后修复：
- `PID.SetMyID` 重键（`mp-direct-rekey` + `Hooks.OnSetMyID`）：主机拿到真实 PID 后把离线 P1 的 `PIDS[0]` 与 owner 改为新 PID（不再被当成"无主"而触发主机本地 drop-in 生成 P2）；客户端清掉旧默认 PID 槽位。
- `GameState.Apply` 挂钩（`mp-direct-gameapply`）：联机加载关卡时清空本机残留的 `LevelSelectionController.currentCampaign/...`，按房主的 `campaignName/levelNumber` 重建地图 → 修副机空图/滑步/无 HUD（滑步直接原因是 `Map.HasBeenSetup==false` 让英雄 Update 早退）。
- `RPCBatcher` 门控（`mp-direct-rpc-gate`）与握手标志（`mp-direct-handshake-flag`）：直连模式下不再丢弃 `SetUpHero`/`RecieveStatesRPC` 等非 Admin RPC；`DirectOnFirstContact` 里触发原版握手 + `RequestAllPlayerData`。
- `BroBase.Start`（`mp-direct-hero-sync`）：本地英雄从生成起就参与 InputBits 同步，远端不必等"先动一下"才有动作帧。
- 新增 `net diag` DevLink 命令：输出 MyID/PIDS/controller/owner/hero/mapSetup/mapData/currentCampaign/GameState。
- 已知限制：自定义/工坊关卡无地图传输；房主退出即结束；NID 确定性对齐风险；**以上均未实机双机验证**，下轮双机用 `net diag` 确认。

## 代码审查修复（reviewer 报告）
- **无敌失效根因**：`playerNum` 是属性（底层字段 `_playerNum`），原 `FindField("playerNum")` 返回 null → `ClampHealth`/`SkipGibPlayer` 直接 return。改为 `PlayerNumOf()`（`_playerNum` + 属性回退）；新增 `invincible-no-gib` 补丁（无敌时跳过玩家 Gib，防坠落/压死）。
- **列表误触根因**：`Update` 里拖动分支排在 tap 取消判断之前，导致同手指的 28u 取消永远不执行、滚动会触发点击。把 tapFinger 判断移到最前。
- 道具：金钱改用 `PlayerInventory.AddDollars`；复活改用真实 Revive 拾取物。
- 控制页：摇杆置右/隐藏/恢复默认立即生效（`TouchControls.ApplySettings()`）；控制页 8 行改紧凑布局避免第 8 行被裁；时间缩放滑块不与箭头/数值重叠。
- `flexAll` 关闭后残留无敌：flexAll 时不再写入 Flex 槽，关闭时 `ClearFlexPower`。
- 列表滚动条重画：作弊/道具列表右侧留 76 单位槽、按实际 rect 计算总量，不再盖住开关。
- 关卡「只看 BOSS 关」改为胶囊开关并最后绘制；滚动行不盖住它；行点击区与绘制裁剪一致。
- 面板打开时点标题区不再被 entryRect 误关；`panel tab N` 支持 0–5。
- 恢复默认布局只重置布局项（不再清掉 FPS/调试/作弊/时间缩放/Flex 偏好）。
- 浮点读写统一 InvariantCulture（`PortSettings`、`TouchControls`）。
- `TrailFix` 保护自定义 LineRenderer 材质、复制 `_TintColor/_Color/scale/offset/renderQueue` 并按旧材质缓存。
- 启动时 `targetFrameRate=120`（原先 `OnStartup` 又改回 60）。
- 时间缩放：离开关卡或滑回 1x 时恢复 `Time.timeScale`，且 1x 时不再干扰游戏自身慢动作。

## 120Hz
- Info.plist：`CADisableMinimumFrameDurationOnPhone`（+ `CADisableMinimumFrameDuration`）；`build_ios.py` 在 Unity 导出后给生成的 `UnityAppController+Rendering.mm` 打补丁：`maxFramesPerSecond>60` 时强制 `CADisplayLink.preferredFramesPerSecond = maximumFramesPerSecond`。
- ⚠️ 需真机确认；若仍 60，检查 iPhone 设置→电池→低电量模式 / 辅助功能→动态效果→限制帧速率；再不行则是 Unity 2017.4 引擎限制，需升级 Unity 才能根治。

## 仍未做（照片建议清单，此前说明过）
一击必杀、伤害/爆炸/射速倍率、子弹穿透、移速倍率、免疫火焰酸液尖刺、地形不可破坏/一键炸平、冻结敌人/敌人不开火/一键清屏/召唤指定 Boss、一键解救全部俘虏、跳过直升机撤离、碰撞盒显示、存档编辑、铁人模式、自定义难度、混乱模式、关卡编辑器。

---

# ⚠️ 构建受阻：Unity 许可证到期（2026-12-15 15:42）

- 现象：`configure-ios.log` 报 `Switching to iPhone, iPod touch and iPad: iOSSupport is disabled` / `iOS build support is unavailable`。
- 根因：`/Library/Application Support/Unity/Unity_lic.ulf` 的 `StopDate = 2026-12-15T07:42:59Z`（= 本地 15:42）；`Unity.Licensing.Client --showEntitlements` 显示 `Subscription End Date: 2026-12-15 15:42:59`（`Expiration Date` 宽限到 2026-12-22）。
- 处理：打开 **Unity Hub → 登录/续期（Personal 或订阅）→ Licenses**，让 `Unity_lic.ulf` 刷新（StopDate 变大），然后执行：
  `python3 Scripts/prepare_original.py && python3 Scripts/build_ios.py`
  即可产出 R43 包（源码/补丁/文档都已提交在 git，无需改代码）。
- 当前可测包：**`build/final/Broforce-iOS-YiFei-R40.app` / `.zip`（2026-12-14 23:51 构建，已装入 18PM）**。
  - R40 已含：R37 尾迹修复、R38/R39 内置字体+道具直接生效+7 段纯绿 FPS+关卡粗滚动条/拖动+OK/BACK 下移、R40 的 120Hz 原生补丁 + `tf=` 诊断。
  - R40 **不含** R41–R43 的修复：代码审查修复（无敌 `_playerNum` 修复、tab/滚动误触顺序、金钱/复活道具、设置即时生效、flex 残留、列表滚动条遮挡、字体分字号克隆、时间缩放复位等）与联机同步第一阶段补丁（PID rekey、GameState 地图复位、RPC 门控/握手、英雄 InputBits 同步、`net diag`）。这些都在 R43 源码里，等许可证恢复后构建。

---

# ✅ R43–R44 实测记录（2026-12-15 晚）— 许可证恢复、120Hz、绳索、字体、联机进同一关

最终产物：**`build/final/Broforce-iOS-YiFei-R44.app` / `.zip`**（18PM 21:53 安装、16PM 22:06 安装，两台均 R44）。

## 已实测确认
- **Unity 许可证**：今天 15:42 到期导致构建被拒（`iOSSupport is disabled`）。根因之一是 `/Library/Application Support/Unity/Unity_lic.ulf` 带 `uchg` 标志导致 Hub 刷新写入失败；`chflags nouchg` + 在 Unity Hub 重新激活 Personal 后恢复（`StopDate` 变为 2026-12-18T14:32:15Z），构建恢复正常。
- **FPS 120 生效**：R43 实测左上角显示 `FPS 120`（`tf=120`），纯绿 7 段数码管、无底色；原生 `UnityAppController+Rendering.mm` 补丁 + plist key 起作用。
- **桥绳索已修复**：R43/R44 实测桥的绳索（`Railing` / `HangingBit`）可见。根因：`bridge.png` 等 256×256 场景图集被 PVRTC 压缩，细绳/挂绳细节被压没；构建脚本改为 `Assets/world/**` 与 `Assets/effects/**` 中 ≤256px 图集全部 RGBA32。
- **面板中文正常**：R43 的 `Object.Instantiate(Font)` 按字号克隆导致全屏乱码（回归），R44 改回单一内置动态字体（`Fonts/UIUnicode.ttf`），实测标题/6 页签/按钮/提示/页脚全部正常。
- **联机（R44，部分通过）**：发现/加入/手动加入可用；房主列表不再列自己的房间（过滤本机 IP）；点房间立即显示「正在加入…」并记住房间 IP；不能加入自己。实测两台进入**同一关卡**、双方都能看到 P1+P2 且位置同步；房主 `net diag` 显示 `myID=6 PIDS=6/7/3/3 ctrl=0/0 P0(owner=6) P1(owner=7)`（PID 重键/归属生效）；用户反馈"操作同步了，起码换作弊是可以的"。
- 新增 DevLink 诊断：`net diag`（MyID/PIDS/owner/mapSetup/currentCampaign/GameState）、`sprites <名字>`（精灵材质/贴图/UV/pixelsPerUV）。

## 仍待完善（已知）
- 联机页顶部状态行文字过长会横向溢出面板（不影响功能，待缩短/换行）。
- P1/P2 默认玩家名都是 `BRONONYMOUS`（两台设备默认名相同，可在设置改）。
- 联机完整流程（重连、断线、游戏中途加入、自定义关卡）仍需继续验证；自定义/工坊关卡不传输。
- 进阶魔改清单（一击必杀/倍率/清屏/冻结/关卡编辑器等）仍未实现（见上文）。

---

# R47 — 联机"搜到但点击无法加入"根因修复（2026-12-15 深夜，未真机验证）

**现象**：另一台能搜到房间，但点击加入无反应。

**真机诊断证据**（16PM 客户端 `net state`）：
```
room=1/members=2[0.0.4.26:1050:0.0.4.26:1050, <LAN-IP>:1050:<LAN-IP>:1050]
```
加入的房主 IP 是 `0.0.4.26` —— **0.0.4.26 正好是端口 1050（0x041A）的字节**。iOS 上 `new UdpClient(0)` 走 IPv6/双栈 socket 时，`Receive(ref remote)` 返回了损坏的源地址；客户端用这个假 IP 去 Join → DataPipe 连不上 → 点击看起来没反应。

**R47 修复**
1. 发现/探测 socket 显式绑定 IPv4（`new UdpClient(new IPEndPoint(IPAddress.Any, 0))`）。
2. 应答携带房主 IP：`BRFR1OK <房间名> <游戏端口> [房主IP]`；优先用应答 IP，源地址仅作旧版回退；`IsUsableIp` 拒绝 0.x/127.x/169.254.x/组播/广播 → 绝不再拿端口字节当 IP。
3. 按最终 IP 过滤本机房间（房主看不到自己的房间）；`IncludeLocalRooms` 仅供测试。
4. `NetDirect.Join` 校验 IP：无效/本机时返回明确中文错误；点房间/手动加入都先显示「正在加入…」，失败原因显示在状态栏。
5. `BestLocalAddress` 优先真实私网 IP（192.168/10/172.16-31），Tailscale 100.x 仅回退。
6. 扫描候选上限 512→1024（保证 192.168.10.* 扫全）。
7. 新日志：`NETHOST`、`NETJOIN`、`NETFC`（DevLink 可看）。
8. 离线验证：`Tools/mp-server/lan_test.sh` → **PASS**（房间 IP 显示为正确私网 IP）。

**状态**：R47 已构建/打包（`build/final/Broforce-iOS-YiFei-R47.*`），未做真机测试；下次两台同装 R47 后：房主创建房间 → 另一台刷新房间点一下（或手动加入房主 IP）即可；若仍失败，状态栏会直接显示中文错误原因 + DevLink `NETJOIN/NETFC` 日志。

**R47 追加**：房主地址选择改为「优先与客户端同 /24 的候选」→ 源地址/应答 IP 二选一，兼容多网卡与 iPhone 热点；联机页状态行改用 `ShortState()` 不再溢出；`Host()` 对残留客户端房间先 Stop 再新建；加入结果同时显示在底部状态栏。R47 于 22:33 构建、22:35 装入 18PM + 16PM（未启动测试）。离线 LAN 测试 `Tools/mp-server/lan_test.sh` → PASS。

---

# R48–R49 — 官方 HOST / JOIN ONLINE 菜单接入局域网直连（2026-12-16，未真机验证）

**问题**：用户问「官方的 host 我可以用来开房间吗？」
**追踪结论**：
- **官方 HOST ONLINE 本来就走我们的补丁**：`DoHostGame → Connect.Layer.CreateMatch → FuckNet.RequestLobbyCreate → (mp-direct-request-create) → NetDirect.CreateHostLobby`；iOS 的 `CheckMultiplayerStatusAsync` 是 Desktop 基类恒 `true`，没有登录门槛；`StartArcade` 已设 `sceneToLoad=newJoin`。R48 起还会把 `Connect.GameName/Password/PlayerLimit/PlayerName` 写进房间、用自己 `FuckNetID` 的 IP 广播。
- 官方 **JOIN ONLINE 列表** 之前不可用：`FuckNet.RequestLobbyList` 是空操作、`FuckNet.JoinLobby` 未打补丁 → 列表永远空。

**R48 接入**
- `mp-direct-request-list`：`FuckNet.RequestLobbyList` → `NetDirect.RequestLobbyList`（LAN 扫描；`CheatLoop` 每 0.4s `Tick`，1.8–3.8s 后把 `List<FuckNetLobby>` 经 `FuckNet.recieveLobbyList_CallBack` 灌进 `ConnectionLayer.LobbyList` → 官方 `Lobby` 菜单自动显示）。
- `mp-direct-join-lobby`：`FuckNet.JoinLobby(FuckNetLobby)` → `NetDirect.JoinLobby`（从 `hostID.LocalEndpoint` 取房主 IP:端口 → 复用 `NetDirect.Join`）。
- 客户端加入后由 host 的 `RegisterPlayerID/SetServerID` → `IDsAreSetup` → `RequestSyncedServerData` → `LoadNextScene(GameState)` 自动进入 `newJoin` JoinScreen，然后走原版：按 FIRE 选角色 → 倒计时 → 同一关。

**R49 加固**
- 发现协议 **BRFR2** 携带元数据：`BRFR2OK <房名> <端口> <IP> <players> <capacity> <level> <retWM> <hard> <hardcore> <campaign> <gameMode> <hostName> <password(URL)>`；`LanRoom` 解析，旧 BRFR1 回退默认（Online/LAN/1/4）。官方列表显示真实模式（ARCADE/世界地图/自定义）、进度、人数 x/4、房主名、锁图标与密码校验。
- `NetDirect.RefreshHostMeta()` 每 0.4s 从 `Connect`/`GameState`/`Room.members` 刷新；`_playerCount` 沿继承链反射写 `RoomInfo` 的 protected 字段（否则 `HasSpace=false` 点不进）。
- `CreateHostLobby`：清残留客户端房间、刷新本机 ID（防 Wi-Fi 未就绪时旧 ID/回环）、发现与 ownID 同 IP、重复点击不重建。
- JOIN 失败立即 `ConnectionLayer.OnFailedToJoinGame()`（退出「Joining GAME」）；7s 看门狗（host 未分 PID、myID 仍 5）自动失败并 Stop。
- `SetFieldAny` 基类链查找；两个补丁加 `ParamCount`。
- DevLink：`net hostapi [roomName]`、`net list`、`net lobbies`、`net joinlobby <hostIp> [port]`。

**离线验证**：`Tools/mp-server/lan_test.sh` → PASS（含 BRFR2 元数据 round-trip：players=2/3、level=7、campaign=vietnam、host=Host_1、password `pass word`）。

**未做/待验证**：两台 iPhone 当前离线，R48/R49 未安装未真机测试。下次两台连上后：
1. 安装 `build/final/Broforce-iOS-YiFei-R49.app` 到两台；
2. 主机：PLAY → ONLINE → HOST → 填房名/密码/人数 → HOST → 应进入 JoinScreen；查看 `net state` / `net lobbies`；
3. 副机：PLAY → ONLINE → JOIN → 列表应出现房主房间（真实模式/人数/锁）→ 点加入 → 应进入 JoinScreen；各按 FIRE → 倒计时开局；
4. 若列表为空/卡住：看 `net lobbies`、`LOBBYLIST`、`LOBBYJOIN`、`NETFC`、`REKEY`、`net diag` 日志；也可用我们的联机页「刷新房间/手动加入」兜底。

**已知限制**：房间容量固定 4（`FuckNetLobby.Capacity` 硬编码）；密码只做客户端列表/输入校验（直连 host 不校验）；自定义/工坊关卡不传输；`Connect.PlayerLimit` 只影响显示/服务端逻辑。

---

# R50 — 关卡页跳关同步 + mission fail 丢战役修复（2026-12-16 晚）

**用户反馈**：官方 HOST+JOIN 开局正常；之后用面板「关卡」页跳关 → 关卡不对/两台都在很小的平地地图；mission fail 后主机掉线/任务消失，只能从菜单重新加入。

**诊断证据**：
- 两台 `net diag` 都显示 `gs=/1/` → `GameState.campaignName` 为空、levelNumber=1、scene=Test Evan2；PIDS=6/7、conns=1 正常。
- 旧 `JumpToLevel` 只在本机 `SceneLoader.LoadScene`，**不广播 LoadNextScene** → 跳关不同步（房主与客机各自/不换关）；并且旧路径清 `currentCampaign`。
- `OnNetworkGameStateApplied` 在 `campaignName` 为空时仍清空 `currentCampaign`（setter 又把 campaignName 清空）→ 战役状态被清没；mission fail 重试 `SwitchLevel` 拿到空 `campaignToLoad` → `GetMapDataForCampaign` 无战役 → 小地图/加载异常/主机退回菜单（客机侧表现为主机断链），重新建房才恢复。

**R50 修复**：
1. `ModPanel.JumpToLevel`：联机中仅房主可跳；房主走 `GameModeController.SwitchLevel()`（设 `nextScene`/`campaignToLoad`/`levelNumber`/`sceneToLoad`）→ `AdminRPC(LoadNextScene, GameState)` 全房广播 + 本机加载；客机点关卡页只提示「请房主选关」。
2. `OnNetworkGameStateApplied`：记录旧 `currentCampaign.name`/`campaignToLoad`，`campaignName` 为空时回填，不再清空战役。
3. 断链定位：`dbg-connect-disconnect`、`dbg-layer-leavematch`、`dbg-layer-shutdown` → `NETDISC ... who=<stack>`。
4. DevLink：`map`（完整战役/关卡/MapData/GameMode/Hero 诊断）、`net retry`（房主触发 mission-fail 重试同路径）。

**验证状态**：R50 20:37 构建打包；16PM 已装 R50；18PM 未连上（锁屏/不在 usbmux）暂为 R49。待两台都 R50 后验证：
- 房主 `jump VIETNAM 4`（或面板关卡页选大关）→ 两台 `map` 应显示相同 `campaign/levelNum/mapData{desc,w,h}` 且 `net state` conns=1；
- 房主 `net retry`（或实际 mission fail 重试）→ 两台重载同一关，`gs.campaignName` 不再为空，连接保持，无 `NETDISC`（或能看到真正断链调用栈）。


---

# R51 — 真正根因：`GameState.campaignName` 是属性，钩子用 `GetField` 恒为 null（2026-12-16 21:00–21:20）

**现场证据（R50）**：两台在 `TESTROOM`（world map → NEW GUINEA / LevelTanks），房主 `jump VIETNAM 4` 后：
- 房主 `MAPDIAG campToLoad='VIETNAM' curCamp=VIETNAM levelNum=4 mapSetup=True` ✓
- 客机 `campToLoad='WM_Bombardment2(mouse)' curCamp=WM_Bombardment2(mouse) levelNum=4` ✗（没采用房主新战役）
- `net diag` 的 `gs=/1/`、`curCamp=null` 与 `mapData=null` 全是**诊断读取 bug**（`campaignName`/`currentCampaign` 是属性、`Map.MapData` 是 static），并非真实状态。

**真因**：`OnNetworkGameStateApplied` 一直用 `gs.GetField("campaignName")` 读战役名——`GameState.campaignName` 是属性（`_campaignName`），永远读到 null：
- R43–R49：每次 `Apply` 都把 `currentCampaign` 清空且不回填 → campaignName 变空 → `GetMapDataForCampaign` 退化到 `FileIO.LoadLevelFromResources("Victory")`（**那张平地小图就是 Victory 图**）；跳关/mission fail 重试后地图不对、主机任务消失/断链。
- R50 加了“旧战役名回填”，不再变空，但**永远不会采用房主的新战役** → 客机停在旧战役（房主 VIETNAM、客机 WM_）。

**R51 修复**：钩子改用 property/field 双路径读写 `campaignName`（`ReadInstanceAny`/`WriteInstanceAny`）；新战役非空时正确清 `currentCampaign`、设 `campaignToLoad`/`campaignName`，仅空时才回退旧战役；`MapDiag` 读 `static Map.MapData`/`Map.Width/Height`/真实 `MapData`；`NetDiag` 修 `curCamp`/`gs`/`toLoad`；`ShortState` 无房间显示 `no-room`。

**验证状态**：R51 21:10 构建、已装 18PM + 16PM；装完手机锁屏，未能跑完双机复测。解锁后测：
1. 官方 HOST+JOIN → 房主 `jump VIETNAM 4`（或关卡页选大关）→ 两台 `map` 应均为 `campToLoad/curCamp=VIETNAM, levelNum=4, mapData{desc='Level3b-',w=256,h=64}`，`net state` conns=1；
2. 房主 `net retry` 或真实 mission fail 重试 → 两台同战役同关、连接不断、无异常 `NETDISC`。


---

# R52 — 坦克驾驶员图标（换贴图后 UV 重校准）

- `TankBroTank` 的 `driverSprite`（"TankBro Driver Icon"，20×20，prefab `lowerLeftPixel=(647,31)`）在 `ShowDriverSprite` 时只换 `material.mainTexture` 为驾驶员英雄贴图。
- `SpriteUVFixer` 原先每个 sprite 只校准一次 `pixelsPerUV`；换贴图后不会重算 → 可能显示成别的 bro 的司机图。R52：按 `mainTexture` 对象变化重新校准。
- R52 21:31 构建/打包；18PM 2026-12-17 22:52 已装 R52；16PM 当时离线（ping/usbmux 不可见）未装，仍 R51。
- 待两台 R52 后：`cheat summon tank` → 上坦克，确认司机图标与驾驶员一致；`cheat summon mech` 看机甲（压碎地形/下掉为原版 `Mech.crushGroundUnderArms` 行为）。


---

# 本地目录清理（2026-12-18）— 仅保留一条可重构建的工具链

清理前项目 42G（Tools 26G / build 12G），清理后约 12G；磁盘可用 23G → 40G。

**已删除（冗余/可重新下载）**：
- Tools 里另外两套 Unity 2017.4.7f1 副本与旧解包/安装包：`Unity2017.app`(7.8G)、`UnityRoot`、`UnityiOSRoot`、`Unity2017.4.40Package`、`UnityEditorPackage`、`UnityiOSPackage`、`Unity-2017.4.40f1.pkg`、`Unity-2017.4.7f1.pkg`、`UnitySetup-iOS-2017.4.7f1.pkg`、`UnityHubSetup.dmg`、`UnityMain-copy`、`AssetRipper_*.tar.xz`、`unity-smoke.log`（合计约 19G）
- `build/final` 里 R31–R51 的旧 `.app/.zip`（约 7.8G），只保留 **R52.app + R52.zip**
- `build/DerivedData`（1.8G，Xcode 中间产物，可重新生成）
- 项目根目录 `Broforce copy.zip`（441M，与 `~/Desktop/Broforce.zip` MD5 完全相同的重复副本）
- 空 `Assets/`、`.DS_Store`、/tmp 下的调试临时文件

**保留（重新构建/真机安装所需）**：
| 路径 | 大小 | 用途 |
|---|---|---|
| `Tools/UnityPortable/Unity.app` | 4.9G | **唯一需要的 Unity**：2017.4.7f1 + iOS Support，`build_ios.py` 默认使用；`Tools/UnityPortable` 里的 Mono 也供 `Tools/mp-server` 测试用 |
| `Tools/dotnet` | 603M | 编译 `Port/runtime` + `Port/patcher` |
| `Tools/AssetRipper` | 970M | 从正版游戏重新导出工程时才需要 |
| `OriginalGame/Broforce` | 524M | 原始游戏副本（重新导出/取 DLL 用） |
| `export/unity-dll/ExportedProject` | 3.2G | 导出好的 Unity 工程（`prepare_original.py` 的输入；免去每次重导） |
| `Port/`、`Scripts/`、文档 | 25M | 源码/补丁/脚本 |
| `build/final/Broforce-iOS-YiFei-R52.app/.zip` | 805M | 最新成品（安装/分享） |
| `build/Broforce-iOS` | 1.3G | 已生成的 Xcode 工程（`build_ios.py --xcode-only` 可跳过 Unity 快速重打包；没有 Unity 许可时有用） |
| `build/showcase`、`build/rounds` | 125M | 实机演示/截图/各轮证据 |
| `~/Desktop/broforce-ios-opensource` | 1.8M | GitHub 开源仓库（源码） |

**GUI 安装处理**：
- `/Applications/Unity`（原 4.8G）已尝试删除；其中 root 只读文件删不掉，**残留 2.9G**，需要你在终端执行 `sudo rm -rf /Applications/Unity` 收尾。
- `/Applications/Unity Hub.app`（506M）仍保留（可选的许可证/编辑器管理；不用可 `rm -rf "/Applications/Unity Hub.app"`）。
- 命令行构建只依赖 `Tools/UnityPortable`，不依赖上面两者。
- `~/Desktop/Broforce资源`（2.4G，反编译源码/官方关卡参考）、`~/Desktop/Broforce.zip`（441M，正版游戏压缩包）、`~/Downloads` 录屏属于个人资料，未删除。

**另清理的系统缓存（可再生）**：`~/Library/Developer/Xcode/iOS DeviceSupport` 21G（4 台设备符号，连接设备时 Xcode 会自动重建）、`~/Library/Developer/Xcode/DerivedData` 里本项目的 `Unity-iPhone-*`(2.0G) 与 `Broforce-*`(161M)。磁盘可用空间 23G → **64G**。

**清理后验证**：`Tools/mp-server/lan_test.sh` → PASS；`Scripts/prepare_original.py` → 运行时/补丁器编译成功、补丁全部应用（说明 dotnet + 导出工程 + 工具链完好；Unity 构建链路未改动）。


## 最终清理（2026-12-18，用户确认「不再改代码/重新导出」后）

按用户确认，再删除约 6G 构建输入：
- `Tools/AssetRipper`（970M，重新导出用）
- `OriginalGame`（524M，原始游戏副本；`~/Desktop/Broforce.zip` 仍在，可解压恢复）
- `export`（3.2G，已导出的 Unity 工程）
- `build/Broforce-iOS`（1.3G，Xcode 工程；重建时会重新生成）

**当前项目只剩 6.4G**：`Tools/UnityPortable` 4.9G + `Tools/dotnet` 603M + `build` 932M（R52 成品 805M、showcase 93M、rounds 32M）+ `Port/` 25M + `.git` 31M；磁盘可用 68G。`Tools/mp-server/lan_test.sh` 仍 PASS。

- 现在可直接用：`build/final/Broforce-iOS-YiFei-R52.app`（安装）/`R52.zip`（分享）、`build/showcase/`（录屏/截图）、源码 + 文档 + GitHub 仓库。
- **如需重新构建**：恢复 `~/Desktop/Broforce.zip` → `OriginalGame/Broforce`，重新准备 AssetRipper、`export` 工程、Unity 2017.4.7f1 + iOS Support（`Tools/UnityPortable` 仍在可复用；`Tools/dotnet` 也在）。`Tools/UnityPortable`(4.9G)+`Tools/dotnet`(603M) 若确定永不重建也可再删（删后项目约 1G）。


## 以后还要继续优化 / 重新构建（2026-12-18 再整理后）

**本机现状**：项目 6.0G（`Tools/UnityPortable` 4.9G + `Tools/dotnet` 603M + `build` 447M + `Port` 25M + `.git` 31M），磁盘可用 69G。`build/final` 只留 **`Broforce-iOS-YiFei-R52.zip`**（320M；`R52.app` 已删，安装前 `unzip -q build/final/Broforce-iOS-YiFei-R52.zip -d /tmp/r52` 再 `pymobiledevice3 apps install /tmp/r52/Broforce-iOS-YiFei-R52.app --udid ...`）。

**为以后优化保留的东西**：
- 源码 + 补丁 + 脚本 + 文档：`Port/`、`Scripts/`、`README/DEV_NOTES/FINAL_HANDOFF/OPS_LOG`、`.git`；GitHub 同步仓库 `~/Desktop/broforce-ios-opensource`
- 构建工具：`Tools/UnityPortable`（Unity 2017.4.7f1 + iOS Support + Mono）、`Tools/dotnet`、`Tools/mp-server`、`/Applications/Unity Hub.app`（许可证/装编辑器用）、`/Library/Application Support/Unity/Unity_lic.ulf`
- 游戏与参考资料：`~/Desktop/Broforce.zip`（正版游戏压缩包，重建时解压成 `OriginalGame/Broforce`）、`~/Desktop/Broforce资源`（反编译源码 + 官方关卡 JSON，改功能时查方法/关卡用）
- 实机素材：`build/showcase`、`build/rounds`
- 已删但可重新获得：`Tools/AssetRipper`（GitHub 下载 AssetRipper mac arm64 解压到 `Tools/AssetRipper/`，或 `export_original.py --ripper <path>`）、`export/`、`build/Broforce-iOS`（重新导出/构建会生成）、`build/final/R52.app`（从 R52.zip 解压）

**重新构建步骤**（预计 20–40 分钟）：
```bash
cd ~/Desktop/yuanxing
# 1) 恢复游戏副本（保持 OriginalGame/Broforce 结构）
mkdir -p OriginalGame && ditto -x -k ~/Desktop/Broforce.zip OriginalGame
# 2) 重新放入 AssetRipper（下载 mac arm64 版，放到 Tools/AssetRipper/，保证有 AssetRipper.GUI.Free）
# 3) 重新导出 Unity 工程（生成 export/unity-dll/ExportedProject）
python3 Scripts/export_original.py --game OriginalGame/Broforce --ripper Tools/AssetRipper/AssetRipper.GUI.Free
# 4) 应用补丁 + 编译运行时/补丁器（用 Tools/dotnet）
python3 Scripts/prepare_original.py
# 5) Unity iOS 构建（用 Tools/UnityPortable；约 8–15 分钟）
python3 Scripts/build_ios.py
# 6) 打包/安装
#    build/DerivedData/.../yuanxing.app → build/final/Broforce-iOS-YiFei-R53.app/.zip
```
注意：
- Unity 许可证在 `/Library/Application Support/Unity/Unity_lic.ulf`（当前有效；若过期需在 Unity Hub 重新激活 Personal，必要时先 `chflags nouchg` 该文件）。
- `/Applications/Unity` 原 GUI 编辑器已删（root 只读残留 2.9G，执行 `sudo rm -rf /Applications/Unity` 清理）；仅命令行构建时不需要它。
- 若以后要重新真机验证：`python3 -m pymobiledevice3 apps install <app> --udid <UDID>`；18PM `<UDID>`、16PM `00008140-00182D961ADB001C`。
