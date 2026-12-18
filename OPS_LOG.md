# Broforce iOS Port — 操作日志

**iOS PORT BY YI FEI**（移植：Yi Fei）

# Broforce iOS 移植 · 操作日志

目的：记录每一轮「为什么改、改了什么、怎么验证、结果如何」，让 DSH / Trae / 用户都能对照。
约定：
- 每轮一个 R 编号；改动前提交 git 检查点；构建/安装/抓包日志放 `build/rounds/R<n>/`。
- 「事实」与「推断」分开写；验证只写观察到的东西。
- 只改 `Port/`、`Scripts/` 下的源文件；`export/.../ExportedProject` 里的 shader 会被 `prepare_original.py` 覆盖，不要直接改。

## 当前基线（2026-12-13 14:59）

- 设备：iPhone 18 Pro Max，iOS 27.3，`<UDID>`（USB + Wi-Fi <LAN-IP>）
- Mac：<LAN-IP>（DevLink 目标地址，与 DevLink.cs 一致）
- 构建链：`Tools/UnityPortable`（Unity 2017.4.7f1 + iOS 模块）→ `build/Broforce-iOS` → xcodebuild
- 安装链：`pymobiledevice3 apps install`（devicectl 在这台 iOS 27.3 上挂载不了 DDI）
- 工具：`Scripts/build_ios.py`（构建）、`Scripts/vet.py`（DevLink 抓数据）、`Scripts/prepare_original.py`（编译 runtime + 打 DLL 补丁）
- 最近一次成功构建：14:53（含 Trae 14:48 的 DevLink 修复 + `find` 命令）
- git：R0 检查点 `bc2eaff`（提交了 Port/Scripts/License）
- 备份：`~/Desktop/beforce-backup-20261213/port-scripts-1459.tar.gz`

## 已知关键事实（截至 15:05）

1. **IL2CPP 异常确认存在**：真机日志 `NotSupportedException: IL2CPP does not support marshaling delegates that point to generic methods.`（Intro 场景抓到）。
2. **UVFIX 写入校验通过但视觉未变**：12:47 构建上 `verifyOK=4674 verifyFail=0 invokeErr=0`，`sm == field`（SpriteBase.mesh 与 MeshFilter.sharedMesh 同一对象）。
3. **`meshdiag` 的 `filter.mesh` 读取会冻精灵**：该 getter 会实例化网格副本并让渲染器改用副本，之后写 `sharedMesh.uv` 全部失效。Trae 已在 14:48 移除该访问（当前源码已无此问题），14:53 构建包含修复。
4. **游戏内截图功能坏的**：`SHOTFAIL no file`（`Application.CaptureScreenshot` 反射调用失败），反馈循环依赖手动截图。
5. **设备当前装的旧包（12:47）**：14:53 构建正确准备安装，R1 开始安装。

## R0 · 2026-12-13 14:59 · DSH

- 目标：接管前做检查点与备份。
- 改动：无（仅 git 提交 + 打包备份）。
- 结果：git `bc2eaff`；备份 tar 499KB。
- 结论：可回滚。

## R1 · 2026-12-13 15:00 · DSH

- 目标：装上 14:53 构建（含 `find` 与已修好的 `meshdiag`），在 Test Evan2 抓角色身体/枪/旗杆/尸体的精确数据，给「身体单独不对」定因。
- 前提：Trae 已停；无构建进程；设备已连接。
- 改动：无（先诊断；Trae 14:48 的 DevLink 改动已在基线内）。
- 命令：
  - 安装：`python3 -m pymobiledevice3 apps install build/DerivedData/Build/Products/Release-iphoneos/yuanxing.app --udid <UDID>`
  - 启动：`python3 -m pymobiledevice3 developer dvt launch <bundle-id> --udid ... --userspace`
  - 抓数据：`python3 Scripts/vet.py --no-launch --send find "Bro Hard" ...`
- 验证：日志在 `build/rounds/R1/`（devlink 输出、find 结果）；对照对象：身体 vs 枪（同 prefab、同 shader 已确认），旗杆 vs 旗面，HUD/摇杆。
- 结论：待填。

## R2 · 2026-12-13 15:05 · DSH

- 目标：修「旗杆消失 / 身体错、只有枪（胳膊）对」的渲染问题；补齐诊断字段。
- 依据（R1 真机数据，`build/rounds/R1/devlink_find.txt`）：
  - 身体 `BroLee(Clone) [local]`：uvRect=(0,0.969,0.031,0.031)，mesh.uv 与 uvRect 一致（UV 同步是好的）。
  - 枪 `.../Gun`：uvRect=(0,0.5,0.031,0.5)，贴图 `BroLee_gun_anim.png` 1024x64 → 32/1024=0.031、32/64=0.5，**匹配**。
  - 旗杆 `FlagPole(Clone)`：pixelDimensions=(8,64)，但 uvRect.width=0.125 → 反推运行时 `pixelsPerUV=(64,64)`，而贴图 `flagpole.png` 是 8x64 → **只采样到 1px 宽的旗杆**。
  - 身体：uvRect.height=0.031，但 `BroLee_anim.png` 是 1024x512 → 反推 `pixelsPerUV.y≈1024`（应为 512）→ **纵向采样区域只有一半**，身体错、枪对，与用户观察完全一致。
- 结论（推断）：部分 SpriteBase 的 `pixelsPerUV` 与实际材质贴图尺寸不一致（`RecalcTexture()` 没在材质确定后跑过），`uvRect` 是用错的尺寸算出来的；UV fixer 只是忠实地把错的 uvRect 抄进 mesh。
- 改动（只改 Port/）：
  1. `Port/runtime/SpriteUVFixer.cs`
     - 新增 `FixPixelScale()`：每个实例首次遇到时，用 `Renderer.sharedMaterial.mainTexture` 的真实尺寸校正 `pixelsPerUV`；再用游戏自己的 `RecalcTexture → SetLowerLeftPixel → SetPixelDimensions → CalcUVs → UpdateUVs` 重算 uvRect（不自己发明公式）。
     - 只在 `pixelsPerUV != 贴图尺寸` 时动作；日志加 `scaled/scaledFixed` 与 `UVFIX scale-fix <名字> tex=WxH oldPuv=(x,y)` 前 8 条样本。
  2. `Port/runtime/DevLink.cs`（只诊断，不改逻辑）
     - `find` 输出新增：贴图名/尺寸/格式、材质 `_Color`/`_TintColor`、顶点色 `col0`、`uv2Len`、`pixelsPerUV`、`lowerLeftPixel`、`pixelDimensions`；已确认不再读 `MeshFilter.mesh`（Trae 14:48 已修）。
- 构建：`python3 Scripts/build_ios.py`（日志 `build/rounds/R2/build_console.log`，Unity 侧 `export/unity-dll/build-ios.log`，xcodebuild `build/xcodebuild.log`）。
- 验证（待做）：确认 UVFIX 出现 `scaledFixed>0`、`scale-fix ... FlagPole`、`... BroLee`；`find` 里旗杆 uvRect.width≈1.0、身体 uvRect.height≈0.0625；真机截图对比旗杆/身体。
- 结论：待填。

### R2 结论（2026-12-13 15:20，DSH）

- 事实（R2 真机 `find` 数据，`build/rounds/R2/devlink_verify.txt`）：
  - 旗杆：运行时贴图 **flagpole 64x64/PVRTC_RGBA4**（源 PNG 只有 8x64），`puv=(64,64)` 与运行时尺寸一致 → 我的 pixelsPerUV 校正判定"无需修正"（scaledFixed=0）。
  - 主角身体（Bronan）：运行时贴图 **BRONAN_anim 1024x1024/PVRTC_RGBA4**（源 PNG 1024x512），`puv=(1024,1024)`。
  - 枪：**BRONAN_gun_anim 2016x64/RGBA32**（未压缩、尺寸未变），`uvRect=(0,0.5,0.016,0.5)` 与贴图完全匹配 → **枪/胳膊正确**。
- 结论（已确认）：根因是 **iOS PVRTC 把非正方形贴图补成正方形**（8x64→64x64、1024x512→1024x1024）。游戏按原始像素尺寸算的 UV 被挤到补出来的透明区域，所以身体/旗杆错；而已经是 RGBA32 的枪图不被补方，所以正确。像素级 UV 同步和 pixelsPerUV 本身都没问题。
- R2 的 pixelsPerUV 校正未生效（因为运行时 puv 与补方后的贴图一致），保留为兜底逻辑；R2 的净收益是诊断字段 + 定位到 PVRTC 补方。
- 修复方案（R3）：构建前把所有**非正方形**贴图在 iOS/Android 目标上强制 `RGBA32`（不压缩→不补方）；正方形贴图保持压缩。

## R3 · 2026-12-13 15:21 · DSH

- 目标：① 修非正方形贴图被 PVRTC 补方导致的角色/旗杆错误；② 修 HUD 被 iPhone 圆角/安全区裁切（左下 LIVES）。
- 改动：
  1. `Port/unity/Editor/BroforceAndroidBuild.cs`：新增 `KeepNonSquareTexturesUncompressed()`（读 PNG IHDR 判尺寸，非正方形设平台格式 RGBA32）+ `PngSize()`；在 `BuildXcode()` 里 `ApplyBranding()` 之后、`BuildBundles()` 之前调用。
  2. `Port/runtime/SafeAreaHud.cs`（新增）：每帧用 `Screen.safeArea` 重算 PlayerHUD 锚点（复刻游戏 `Screen.height/16` 公式但按安全区内缩），修正左下 LIVES/头像被圆角裁切；在 `OverlayWatchdog.Install()` 注册。
  3. 保留 R2 的 `SpriteUVFixer` pixelsPerUV 校正作为兜底。
- 构建：`python3 Scripts/build_ios.py`（日志 `build/rounds/R3/build_console.log`）。注意本轮会触发大量贴图重导入，构建时间更长。
- 验证（待做）：`find` 里旗杆 puv 应变为 (8,64)、uvRect.width≈1.0，身体 puv 变为 (1024,512)、uvRect.height≈0.0625；真机截图对比 `build/rounds/R2/shots/level_before.png`；UVFIX 日志应出现 `SAFEAREA ...`。
- 结论：待填。

### R3 结论（2026-12-13 15:38，DSH）

- 构建成功（`build/rounds/R3/build_console.log`）：`[BroforceIOS] non-square textures kept RGBA32: 1453 / 1596`。
- 真机验证（`build/rounds/R3/devlink_verify.txt`，`find Bro/Flag`）：
  - 旗杆：`tex='flagpole' 8x64/RGBA32`，`puv=(8,64)`，`uvRect=(0,0,1,1)` —— 修复前是 64x64/PVRTC + uvRect.width=0.125。
  - 身体：`tex='brominator_anim' 1024x512/RGBA32`，`uv0.y-uv1.y=0.062`（32/512）—— 修复前 1024x1024/PVRTC 且 height=0.031。
  - 枪：`1024x64/RGBA32`，uv 匹配（一直是正确的）。
- 截图对比：`build/rounds/R2/shots/level_before.png` vs `build/rounds/R3/shots/level_after.png`。
  修复后角色（Brominator）、敌人 mook、卡车、地形、背景均正常；用户确认"大部分问题修复好了"。
- 结论：PVRTC 补方就是角色/敌人/旗帜/背景贴图错误的总根因，非正方形贴图 RGBA32 后全部恢复。

## R4 · 2026-12-13 15:41 · DSH

- 目标：左下 LIVES 面板被屏幕底边裁切（HUD 锚点在圆角/安全区外）。
- 改动：`Port/runtime/SafeAreaHud.cs` 增加 `ClampInto()`：取 PlayerHUD 子渲染器的世界包围盒 → 转屏幕坐标，若超出 `Screen.safeArea`（留 8px 余量）就把 HUD 根节点整体平移回安全区；每帧 LateUpdate 执行（只在需要时移动）。
- 构建：`build/rounds/R4/build_console.log`（xcodebuild 成功，15:44）。
- 验证：待装机后截图确认左下 LIVES 完整、四角 HUD 不被裁。
- 结论：待填。

## 爆炸颜色说明（2026-12-13 15:44，DSH，非 bug）

原版就是"白闪 + 橙红火球"混合：
- `PunchPuffWhitePop`（WhiteEnergyPop 平均色 252,252,252）、`ExplosionPuffWhitePop*`（平均 218/224）是**纯白设计**。
- 火球层贴图是橙棕：`ExplosionSmallBall.png` 平均 (162,126,84)、`ExplosionBallLarge.png` (170,121,67)。
- `CreateExplosion(..., whitePop=true)` 默认额外生成白色闪光 + 枪口光晕，另有 `ExplosionLargeNoWhite` 变体，说明白闪是设计元素。
- 结论：子弹/拳击/能量命中为白色、炮弹/手雷大爆炸为白闪+橙红火球，均正常。

## R5 · 2026-12-13 15:56 · DSH（A+B+D 首版：像素风面板 / 换角 / 摇杆自定义）

- 目标（用户已确认）：A 面板美化 + B 角色选择（立即换角）+ D 摇杆/按键自定义；C 先做"下一关"入口（Boss 列表下一轮）。
- 新增文件：
  - `Port/runtime/PortSettings.cs`：设置持久化（`Documents/port-settings.json`，key=value；net35 无 JsonUtility 所以手写）。
  - `Port/runtime/ModPanel.cs`：像素风 IMGUI 面板（9-slice 生成纹理、动态字体、Tab：角色/作弊/控制/关卡）。
    - 角色页：反射 `HeroType` 枚举 + `HeroController.GetHeroName` + `NewHeroSelectController1.GetAvatar` 生成头像网格；
      点选后 `Player.SpawnHero(hero)` 立即换角，并设置 `HeroController.alwaysChooseHero` 作为下次刷新兜底。
    - 作弊页：无限生命/弹药/解锁全部人物/跳过本关，迁移自旧面板。
    - 控制页：摇杆大小/透明度、按钮大小/透明度、摇杆置右、隐藏摇杆、恢复默认（即时保存）。
    - 关卡页：下一关（复用 `GameState/LevelFinish` 的作弊跳过逻辑）、跳过本关；Boss 列表占位（R6）。
- 修改：
  - `Port/runtime/TouchControls.cs`：删除旧 IMGUI 作弊面板；接入 PortSettings（大小/透明度/左右/隐藏）；面板打开时屏蔽触控；OnGUI 隐藏操作控件。
  - `Port/runtime/OverlayWatchdog.cs`：注册 ModPanel。
- 构建：`build/rounds/R5/build_console.log`。
- 验证（待做）：真机截图看面板样式；确认角色列表有头像、点选能换角、摇杆设置生效。
- 已知待办：C 的 Boss 关卡清单/自由跳关需要摸清关卡加载接口（`MapDataToLoad`/`FileIO.LoadLevelFromResources`/`GameState.LoadLevel`），R6 做。

## R6 · 2026-12-13 16:05 · DSH（面板诊断）

- 目的：R5 装机后右上角「菜单」入口未出现，需要确认 ModPanel 是否被加入/是否 OnGUI 抛异常。
- 改动：DevLink 增加 `panel` 命令（`state/open/close/toggle`）；ModPanel 增加 `Awake` 异常捕获并上报、OnGUI 整体 try/catch 上报首个异常、纹理为 null 时重建、字体创建改为逐级兜底（Menlo→Courier New→Arial，失败则用默认字体）。
- 构建：`build/rounds/R6/build_console.log`（16:10 成功）。装机 SequenceNumber 2948（16:13）。
- 验证：装机后 `launch` 失败（设备锁屏/未解锁），待用户解锁后验证。

## R7–R11 · 2026-12-13 16:16–16:36 · DSH（模组面板迭代）

- R7：`LevelManifest.cs`（由 `官方关卡/*.json` 生成：17 个战役、144 关；boss 标记 = 关卡名含 "boss" 或 musicType==Bossfight）；ModPanel 关卡页：战役分组、只看 BOSS、点行跳关（反射设置 `GameState`/`LevelSelectionController` + `SceneLoader.LoadScene(CampaignScene)`）；字体兜底（Menlo→Courier New→Arial）。
- R8（未单独装机，被 R9 取代）：角色头像改用静态 `HeroController.GetAvatarMaterial(heroType)`；网格 6 列、去重、标题显示已选角色。
- R9：面板加全屏遮罩+缩放淡入；列表 `GUI.BeginClip` 裁剪（后证明有坐标错位，R11 重写）；作弊页 7 行可滑动；控制页「编辑布局」：可拖动摇杆/按钮（`TouchControls.EditMode` + `PortSettings.stickPosX/Y`/`buttonOffsets` 持久化）；只显示战役可用角色（`HeroUnlockController.IsAvailableInCampaign`）。
- R10/R11：诊断命令 `heroes` / `hero <名>` / `badshader` / `nulltex` / `jump <campaign> <index>`；R11 用"绘制后遮罩标题/底栏"取代 BeginClip 修列表错位，index 越界保护，去掉 Awake 里调用 GUI 的问题。
- 紫色块（用户反馈）：截图采样为纯洋红 (255,1,255) = Unity 错误着色器色，位于 HUD 生命/道具图标区；R11 装机后用 `badshader` 全英雄扫描定位。
- 待做：动画角色预览、Boss 关 Boss 头像、跳关体验优化。

## R26–R31 · 2026-12-13 18:52–19:54 · DSH（联机 + 作弊 + UI 收尾）

- R26：元气骑士式局域网直连联机（`NetDirect` + `LanDiscovery`，无服务器）——房主创建房间、客户端子网扫描/手动 IP 加入；面板新增「联机」页；作弊新增无限血量、无限汽油、召唤坦克、召唤机甲；`mp-direct-*` 共 11 个补丁绕过 matchmaking。
- R27：修复中文被裁（TextClipping Overflow）+ 五页签字号。
- R28：关卡按真实战役顺序、VIETNAM 最后（Mega Satan 在最底）；手动 IP 加入（TouchScreenKeyboard）；`net ip/status/probe` 诊断；Yi Fei 署名。
- R29：关卡列表末尾追加「最终结局（Polaroid）」。
- R30：修联机发现失败真因——iOS 上 `NetworkInterface` 取不到本机 IP（诊断 `local=none`）→ 加 UDP socket 反查本机 IP + 常见网段兜底扫描；召唤物改到角色前方/上方生成（不再砸死自己）。
- R31：列表行改为「抬起且位移<阈值才触发」，修拖滚动条误触「下一关」等问题；机甲飞行燃油无限（`MookArmouredGuy.GetFuel/GetFuelWarning` 补丁 + `jetPackFuel` 每 0.4s 回满）。
- 最终产物：`build/final/Broforce-iOS-YiFei-R31.app` + `.zip`；交接说明 `FINAL_HANDOFF.md`。
- 未完成：双设备联机端到端实机验证、召唤过场裁切、结算界面确认。

## R32–R33 · 2026-12-14 22:35–22:50 · DSH（面板重做/FPS/Flex/道具/开源）

- R32：6 页签面板重做（角色/作弊/道具/关卡/联机/控制）；FPS 左上角面板（可关）；无敌改为保留受击（health 钳制补丁）；Flex 四种能力 + 立即获得/永久保持/全部效果；道具箱 10+ 种 crate + 坦克/机甲；时间缩放滑块；作弊配置自动保存；根 LICENSE/NOTICE/AUTHORS/README，移除游戏 DLL/Unity 许可/游戏资产/构建产物出 git。
- R33：六页签宽度适配、时间缩放回 1x 恢复、无敌钳制仅限玩家（避免敌人无敌）；打包 `build/final/Broforce-iOS-YiFei-R33.app/.zip`；清理源码仓库导出到 `~/Desktop/broforce-ios-opensource`。
- 照片里其余进阶作弊（一击必杀/倍率/清屏/冻结/关卡编辑器等）记为未做，见 FINAL_HANDOFF 末尾清单。

## R34–R36 · 2026-12-14 23:00–23:15 · DSH
- R34：按字号独立动态字体修中文字缺失；DevLink `cheat` 测试命令（flex/crate/health/ts/fps）。
- R35：修复道具箱查找路径（sharedObjectsReference）；120Hz plist+targetFrameRate；≤96px 小贴图 RGBA32；面板圆角卡片/胶囊开关/去标题头像/BOSS 行加高/点击阈值 28；构建产物 `build/rounds/R35`。
- R36：调试红字开关（控制页）；署名突出（标题 by Yi Fei + 状态栏）；DevLink `whites` 诊断。

## R37–R43 · 2026-12-15 00:00–00:45 · DSH
- R37：TrailVertexColor shader + TrailFix（修复白色炮弹尾迹）。
- R38/R39：内置完整字库（本地）；道具改直接调用原版拾取效果；7 段纯绿 FPS；关卡粗滚动条+拖动；OK/BACK 下移；面板圆角/胶囊开关。
- R40：build_ios 给 Unity 生成的 ObjC 显示链打 120Hz 强制补丁；plist 双 key；`tf=` 诊断。
- R43：代码审查修复（_playerNum、tap/drag 顺序、金钱/复活、设置即时生效、flex 残留、列表滚动条、关卡裁剪、字体克隆、target 120、时间缩放复位、locale）；联机同步第一阶段补丁（PID rekey、GameState 地图复位、RPC 门控/握手、英雄 InputBits 同步、net diag）。
- 关键：`Port/fonts/` 已移出版本库（Arial Unicode 不可再分发），开源仓库不含字体/游戏资产。

## R43 构建受阻 & R40 可测包 · 2026-12-15 20:10–20:30
- Unity 许可证到期（StopDate 2026-12-15T07:42:59Z / Subscription End 15:42:59 本地），ConfigureIOS 报 iOSSupport is disabled；R43 无法构建（源码已提交 a012850 + docs 提交）。
- 把 2026-12-14 23:51 的 R40 构建保留为 `build/final/Broforce-iOS-YiFei-R40.app/.zip` 并安装到 18PM，供当前真机测试（含 R37–R40 全部功能，缺 R41–R43 修复）。
- 待 Unity Hub 登录/续期刷新 ulf 后：`prepare_original.py && build_ios.py` 产出 R43。

## R43–R44 · 2026-12-15 21:20–22:20 · DSH（许可证恢复 + 实机验证）
- 许可证：`Unity_lic.ulf` 带 `uchg` 导致 Hub 刷新写入失败 → `chflags nouchg` + Hub 重新激活 Personal → StopDate 2026-12-18T14:32:15Z，构建恢复。
- R43（21:41 构建）：world/effects ≤256 图集 RGBA32（桥绳索修复）、联机房间点击修复（过滤本机房间/记住房间 IP/立即反馈/禁止自加入）、`net diag`、`sprites` 诊断、联机/点击/无敌等审查修复。
- 实测 R43：FPS 120 ✅、桥绳索可见 ✅、面板中文乱码 ❌（`Object.Instantiate(Font)` 字体克隆回归）。
- R44（21:52 构建）：字体改为单一内置动态字体；18PM 21:53、16PM 22:06 安装；实测面板中文正常 ✅、联机两台进同一关卡、P1/P2 可见且同步、房主 PIDS=6/7、owner=6/7 ✅。
- 已知小问题：联机状态行文字横向溢出；默认玩家名相同；进阶魔改清单未做。

## R47 · 2026-12-15 22:30–22:45 · DSH（联机发现/加入根因修复，无真机测试）
- 真机复现（16PM 客户端）：房间成员出现 `0.0.4.26:1050` —— **0.0.4.26 = 端口 1050 的字节**；说明 iOS 上 `UdpClient(0)` 的 IPv6/双栈 socket 在 `Receive(ref remote)` 时返回了损坏的源地址，客户端拿这个 IP 去 Join 当然连不上（点房间"没反应"）。
- 修复：
  1. 扫描/探测 socket 改为显式 IPv4：`new UdpClient(new IPEndPoint(IPAddress.Any, 0))`。
  2. 发现应答**携带房主 IP**：`BRFR1OK <name> <gamePort> [hostIp]`；客户端优先用应答里的 IP，源地址仅作旧版回退；`IsUsableIp` 拒绝 0.x/127.x/169.254.x/组播/广播。
  3. 房主自己的房间按最终 IP 过滤（`IsLocalAddress`），房主列表不会出现自己的房间；`IncludeLocalRooms` 仅测试用。
  4. `NetDirect.Join` 校验 IP 并在无效/本机时返回明确中文错误；手动加入/点房间都先显示「正在加入…」，失败原因显示在状态栏。
  5. `BestLocalAddress` 在 LAN 直连模式优先真实私网 IP（192.168/10/172.16-31），Tailscale 100.x 仅作回退（避免房主广播 100.x 导致同 Wi-Fi 连不上）。
  6. 扫描候选上限 512→1024（保证 192.168.10.* 也能扫全）。
  7. 诊断日志：`NETHOST`、`NETJOIN`、`NETFC`（DevLink 输出）。
- 离线验证：`Tools/mp-server/lan_test.sh` → PASS（room 显示为正确私网 IP，不再是端口字节）。
- 未做真机测试（用户要求今天不测），R47 待下次装两台验证。
- R47 追加：`PickHostAddress` 优先选与客户端同 /24 的候选（多网卡/热点场景）；`NetDirect.ShortState()` 联机页状态行缩短避免溢出；`Host()` 遇到残留客户端房间先 Stop 再新建（不再返回 ALREADY）；加入结果同时显示在底部状态行；R47 22:33 构建、22:35 装入 18PM+16PM（未启动/未真机验证）。

## R48–R49 · 2026-12-16 19:45–20:20 · DSH（官方 HOST/JOIN 菜单接入局域网直连）
- 用户问：「官方的 host 我可以用来开房间吗？」
- 代码追踪结论：**官方 HOST ONLINE 本来就走我们补丁**（`DoHostGame → CreateMatch → FuckNet.RequestLobbyCreate → DirectCreateLobby → CreateHostLobby`；`CheckMultiplayerStatusAsync` 在 iOS 是 Desktop 基类恒 true，无登录门槛；`StartArcade` 已把 `sceneToLoad` 设为 `newJoin`）。但官方 **JOIN ONLINE 列表** 之前 `RequestLobbyList` 是空操作、`FuckNet.JoinLobby` 未打补丁 → 列表永远空、官方入口无法加入。
- R48：
  - `mp-direct-request-list`：`FuckNet.RequestLobbyList` → `NetDirect.RequestLobbyList`（启动 LAN 扫描，`CheatLoop` 每 0.4s `Tick`，等待 ~1.8–3.8s 后通过 `FuckNet.recieveLobbyList_CallBack` 把 `List<FuckNetLobby>` 灌进 `ConnectionLayer.LobbyList` → 官方 JOIN 列表显示 LAN 房间）。
  - `mp-direct-join-lobby`：`FuckNet.JoinLobby(FuckNetLobby)` → `NetDirect.JoinLobby`（从 `hostID.LocalEndpoint` 取房主 IP:端口 → `NetDirect.Join`）。
  - `CreateHostLobby` 用 `Connect.GameName/Password/PlayerLimit/PlayerName` 建房 + 用自己 `FuckNetID` 的 IP 做发现广播。
  - DevLink：`net hostapi [room]`、`net list`、`net lobbies`、`net joinlobby <ip> [port]`。
- R49（加固 + 列表真实信息）：
  - 发现协议升级 **BRFR2**：`BRFR2OK <房名> <端口> <房主IP> <players> <capacity> <level> <retWM> <hard> <hardcore> <campaign> <gameMode> <hostName> <password(URL编码)>`；旧 BRFR1 仍兼容（默认 Online/LAN/1/4）。`LanRoom` 增加对应字段。
  - `NetDirect.RefreshHostMeta()` 每 0.4s 从 `Connect` + `GameState` + `Room.members` 刷新；官方列表显示真实模式（ARCADE/世界地图/自定义）、关卡进度、人数 x/4、房主名、锁图标 + 密码输入校验。
  - `CreateHostLobby` 加固：先清残留客户端房间；刷新本机 ID（避免 Wi-Fi 未就绪时 FuckNetID 过期/回环）；发现用同一 IP；重复点击不重建。
  - JOIN 失败处理：`JoinLobby` 返回 ERR 时触发 `ConnectionLayer.OnFailedToJoinGame()`（列表退出「Joining GAME」）；7s 看门狗：若 host 一直没分配 PID（myID 仍 5）自动失败并 `Stop()`。
  - `SetFieldAny` 沿继承链找 `_playerCount`（RoomInfo）；两个补丁加 `ParamCount` 约束。
- 离线验证：`Tools/mp-server/lan_test.sh` PASS（含 BRFR2 元数据：players=2/3、level=7、campaign=vietnam、host=Host_1、password 含空格 URL 编解码往返）。
- 设备状态：两台 iPhone 当前离线（usbmux 找不到），R48/R49 **未装未测**；R49 20:05 构建并打包（`build/final/Broforce-iOS-YiFei-R49.app/.zip`）。下次两台连接后安装 R49 做官方 HOST+JOIN 实测。

## R50 · 2026-12-16 20:20–20:45 · DSH（关卡页跳关同步 + mission fail 丢战役修复 + 断链定位）
- 用户反馈：官方 HOST+JOIN 开局正常；用面板「关卡」页跳关后关卡不对/两台都是很小的平地地图；mission fail 后主机掉线/任务消失，只能走菜单重新加入。
- 现场证据（DevLink）：
  - 两台 `net diag`：`gs=/1/` → **GameState.campaignName 为空**、levelNumber=1、scene=Test Evan2；两台的 PIDS=6/7 正常、conns=1。
  - 结论 1：`ModPanel.JumpToLevel` 旧实现只在本机 `SceneLoader.LoadScene`，**没有广播 LoadNextScene** → 房主跳关客机不跟/两边各自跳 → 关卡不同步；且旧路径直接清 `currentCampaign`，容易把战役状态弄乱。
  - 结论 2：`GameState.Apply` 钩子在 `GameState.campaignName` 为空时仍清空 `LevelSelectionController.currentCampaign`（setter 还会清 campaignName）→ campaignName/currentCampaign 双双为空；mission fail 重试 `SwitchLevel` 读到空 campaignToLoad → `GetMapDataForCampaign` 无战役可载 → 小地图/加载异常/主机掉回菜单（客机看到主机掉线）；只有重新建房（重新进来）才恢复。
- R50 修复：
  1. `JumpToLevel`：联机中**只有房主能跳**；房主走游戏自己的 `GameModeController.SwitchLevel()`（设好 `nextScene`/`campaignToLoad`/`levelNumber`/`sceneToLoad`）→ 自动 `AdminRPC(LoadNextScene, GameState)` 广播 + 本机加载 → 客机跟随同一关；客机在关卡页点跳只提示「请房主选关」，不再各自乱跳。
  2. `OnNetworkGameStateApplied`：清 `currentCampaign` 前先记录旧的 `currentCampaign.name`/`campaignToLoad`；若本次 `GameState.campaignName` 为空则用旧值回填（不再把战役清没）。
  3. 断链定位：新增补丁 `dbg-connect-disconnect`/`dbg-layer-leavematch`/`dbg-layer-shutdown` → DevLink 输出 `NETDISC ... who=<调用栈>`，下次主机掉线可直接看到谁触发。
  4. DevLink：`map`（战役/关卡/MapData/GameMode/Hero 状态全量）、`net retry`（房主触发与 mission fail 重试相同的 `RestartLevel → SwitchLevel` 路径）。
- 构建：R50 20:37 完成并打包（`build/final/Broforce-iOS-YiFei-R50.app/.zip`）；16PM 已装 R50；18PM 当时锁屏/不在 usbmux，未装上（仍 R49）。

## R51 · 2026-12-16 21:00–21:20 · DSH（真正根因：GameState.campaignName 是属性，钩子用 GetField 永远读到 null）
- 真机现场（R50，两台在 `TESTROOM`，world map → NEW GUINEA / LevelTanks）：
  - 房主 `jump VIETNAM 4`（走 SwitchLevel 广播）后：房主 `MAPDIAG campToLoad='VIETNAM' curCamp=VIETNAM levelNum=4 mapSetup=True` ✓；客机 `campToLoad='WM_Bombardment2(mouse)' curCamp=WM_Bombardment2(mouse) levelNum=4` → **客机没采用房主的新战役**。
  - 之前 `net diag` 显示 `gs=/1/`（campaignName 空）是**诊断 bug**：NetDiag 用 `GetField("campaignName")`，而 `GameState.campaignName` 是属性（`_campaignName`），恒为 null；`mapData=null` 同样是 `Map.MapData` 是 static 属性、诊断按实例读。
- 真因：R43 起 `OnNetworkGameStateApplied` 钩子里用 `gs.GetField("campaignName")` 读战役名 → 永远 null →
  - 旧版（R43–R49）：每次 `GameState.Apply` 都把 `currentCampaign` 清空且不回填 → campaignName 变空 → `GetMapDataForCampaign` 退化到 `FileIO.LoadLevelFromResources("Victory")`（**就是那张平地小图！**）/ 重试/跳关后地图不对；主机 mission fail 重试时也中招 → 任务消失/回菜单，客机侧主机断链。
  - R50 的回填用了“旧战役名”，所以不再变空，但**永远不会采用房主的新战役**（客机停在旧战役）。
- R51 修复：
  1. `OnNetworkGameStateApplied` 改用 property/field 双路径读取 `GameState.campaignName`（`ReadInstanceAny`），并用 `WriteInstanceAny` 回写；新战役名非空时正确清 `currentCampaign` 并设 `campaignToLoad`/`campaignName`；仅当新战役为空时才回退旧战役名。
  2. `NetDiag` 的 `curCamp`/`gs=` 改为属性读取，并加 `toLoad=`；`MapDiag` 读 `static Map.MapData`/`Map.Width/Height` 与真实 `MapData`。
  3. `ShortState` 无房间时显示 `no-room` 而不是 `host=True`。
- 验证计划（R51 装两台后）：房主 `jump VIETNAM 4` → 两台 `MAPDIAG` 应相同（campToLoad/curCamp=VIETNAM, levelNum=4, mapData desc='Level3b-' w=256 h=64）；`net retry`（mission fail 重试同路径）→ 两台仍同战役同关、连接不断、无异常 `NETDISC`。


## R52 · 2026-12-16 21:30 · DSH（坦克驾驶员图标换贴图后 UV 重校准）
- 用户反馈：开坦克时「人钻出来的部分」显示不对；卡死/跳关问题另见 R51。
- 原因分析：`TankBroTank` 的 `driverSprite` 是 20×20 的 "driver icon"（prefab `lowerLeftPixel=(647,31)`），`ShowDriverSprite` 只把 `material.mainTexture` 换成驾驶员英雄贴图；`SpriteUVFixer` 原先只对每个 sprite 校准一次 `pixelsPerUV`，换贴图后不再重算，可能取到错误区域。
- 修复：`SpriteUVFixer` 记录每个 sprite 当前 `mainTexture` 对象，贴图变化时重新执行 `FixPixelScale`（并清缓存避免泄漏）。
- 打包：R52 21:31 构建/打包；18PM 已装 R52（2026-12-17 22:52）；16PM 当时离线未装上（仍 R51）。
- 验证：待两台 R52 后用 `cheat summon tank` / 进入坦克确认驾驶员图标；机甲压地形往下掉为原版 `Mech` 行为。


## 2026-12-18 清理本地环境
- 项目 42G → 约 12G（磁盘可用 23G → 40G）：删掉 Tools 里重复的 Unity 2017.4.7f1（Unity2017.app 7.8G）+ 旧解包/安装包约 11G，R31–R51 旧成品 7.8G，build/DerivedData 1.8G，根目录与 `~/Desktop/Broforce.zip` 完全相同的 `Broforce copy.zip` 441M，以及 /tmp 临时文件。
- 保留唯一必要工具链：`Tools/UnityPortable`（4.9G，含 iOSSupport，build_ios.py 使用）、`Tools/dotnet`、`Tools/AssetRipper`、`OriginalGame`、`export`、R52 成品、`build/Broforce-iOS`（xcode-only 备用）。
- 更新 `Tools/mp-server/common.sh` 移除已删的 Unity2017.app Mono 回退；验证 `lan_test.sh` PASS、`prepare_original.py` 成功。
- `/Applications/Unity`（4.8G）尝试删除，root 只读文件残留 2.9G（需用户 `sudo rm -rf /Applications/Unity`）；Unity Hub（506M）保留可选。
- 另清 Xcode 缓存：`iOS DeviceSupport` 21G + 本项目 `DerivedData`（Unity-iPhone 2.0G / Broforce 161M）；磁盘可用 23G → 64G。

- 2026-12-18 二次清理（用户确认不再改代码/重导出）：删 `Tools/AssetRipper`(970M)、`OriginalGame`(524M)、`export`(3.2G)、`build/Broforce-iOS`(1.3G)；项目 6.4G，磁盘可用 68G；`lan_test.sh` 仍 PASS。`~/Desktop/Broforce.zip` 保留可恢复游戏副本。
- 2026-12-18 三整理（用户「以后可能还会优化」）：保留 `Tools/UnityPortable`、`Tools/dotnet`、源码、文档、`~/Desktop/Broforce.zip`、`~/Desktop/Broforce资源`、Unity Hub（许可证用）；删除重复的 `R52.app`（保留 `R52.zip`）与 Xcode `ModuleCache.noindex`/`SDKStatCaches`；项目 6.0G，磁盘可用 69G；FINAL_HANDOFF 写明重建步骤。
