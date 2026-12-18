# 开发笔记 · Porting & Modding Notes — Broforce iOS Port by Yi Fei

> 这份笔记记录这个 iOS 移植 / 魔改工程从 0 到 R47 的**真实开发经历**：踩过的坑、定位过程、根因、解法、思路与经验，以及还没做的想法。
> 不含任何游戏资源、游戏源码或反编译代码片段；只描述我们自己的代码与对游戏行为的观察。游戏内幕仅以类型/方法名做互操作说明。
>
> **English**: This file is the engineering story of the Broforce iOS port & mod project (R0 → R47): real pitfalls, diagnosis, root causes, fixes, methods, lessons and open ideas. It contains **no game assets and no game source code excerpts** — only our own implementation and observations. Game internals are referenced by type/method name only, for interoperability.

---

## 1. 工程结构 / Architecture

```
Broforce (Windows, Unity 2017.4.7f1)
   │  AssetRipper 导出（自备正版游戏）
   ▼
export/unity-dll/ExportedProject  (Unity 工程 + 游戏 DLL)
   │  Port/patcher  (Mono.Cecil IL 补丁：钩子/替换/注入)
   │  Port/runtime  (C# 运行时 DLL：触屏/面板/作弊/联机/诊断)
   │  Port/unity/Editor (Unity 构建脚本：贴图策略、iOS 配置、Xcode 导出)
   │  Port/shaders, Port/shaders_new (GLES3/Metal shader 重写)
   ▼
Unity batchmode → build/Broforce-iOS/Unity-iPhone.xcodeproj (IL2CPP ARM64)
   │  xcodebuild + 个人证书签名（+ 120Hz 原生显示链补丁、Info.plist key）
   ▼
yuanxing.app → pymobiledevice3 / Xcode 安装到 iPhone
   │
   └─ 运行期：DevLink (TCP 9997) 远程命令/日志/截图，ModPanel 6 页签，NetDirect 局域网直连
```

**设计原则**
- 运行时 DLL **不直接引用游戏程序集**：所有游戏调用都用反射（`Hooks`/`NetDirect`），构建简单、版本容错。
- 能用原版机制就不重写：优先调用游戏自己的方法（拾取、AddFlexPower、LevelFinish、SpawnMook、FuckNet 握手等），降低行为偏差。
- 改完必须能解释因果：每个修复都尽量留下「症状 → 证据 → 根因 → 改动」四步记录（见 `OPS_LOG.md` 与本文）。

---

## 2. 版本历程 / Timeline (R0 → R47)

| 轮次 | 里程碑 / Milestone |
|---|---|
| R0–R3 | 打通 AssetRipper → 补丁 → Unity iOS → 真机；解决 PVRTC 非正方形贴图填充/角色与敌人显示错误 |
| R4–R8 | 安全区 HUD、菜单 Canvas 缩放、存档 27% 裁剪、材质兜底（紫块/白泡）、启动崩溃修复 |
| R9–R12 | 触屏布局编辑器；ModPanel 初版（角色/作弊/控制）；关卡清单生成与跳关 |
| R13–R19 | 角色头像/换人、BOSS 缩略图、关卡排序、CJK 字体、作弊扩充、作弊配置持久化 |
| R20–R25 | 面板重做与触屏手感（tap-vs-drag）、截断中文修复、布局页滑块/按钮整理 |
| R26–R31 | 局域网直连联机（绕过匹配服务器）、联机页、无限血量/汽油/召唤、关卡顺序+结局、手动 IP、署名 |
| R32–R36 | 6 页签面板重做、FPS 面板、无敌保留受击、Flex 全效果、道具箱、时间缩放、自动保存、开源许可 |
| R37–R40 | 尾迹顶点色修复、内置中文字库、道具直接生效、7 段 FPS、粗滚动条、120Hz 原生补丁 |
| R41–R44 | 代码审查修复（`_playerNum`、误触顺序、金钱/复活、flex 残留、滚动条遮挡、字体克隆回归）、联机同步第一阶段、真机验证 120fps/绳索/同关同步 |
| R45–R47 | 联机「搜到但点不进」根因（iOS IPv6 UDP 源地址 = 端口字节）修复：IPv4 扫描 + 应答带房主 IP + 校验 + 同网段选择 + 自房间过滤 + 反馈/日志 |

---

## 3. 踩坑与修复 / Pitfalls & Fixes

### 3.1 渲染 / Rendering

**坑 1：非正方形贴图 PVRTC 填充错位**
- 症状：部分角色/敌人/旗帜出现脏边、错位、花屏。
- 根因：Unity iOS 默认把贴图压成 PVRTC；非 2 的幂/非正方形贴图会按块填充，UV 与压缩块不对齐。
- 解法：构建脚本 `KeepNonSquareTexturesUncompressed()` 扫描 PNG IHDR，把非正方形贴图强制 `RGBA32`。
- 教训：**压缩格式的块对齐**是移植画面问题的第一嫌疑；先用「哪些图非正方形/小尺寸」做静态扫描，比盲猜 shader 快。

**坑 2：`SpriteBase` 的 UV 不更新（IL2CPP 委托限制）**
- 症状：精灵只采样到 1 个像素（看起来“透明/怪色”），或动画帧不换。
- 根因：游戏通过泛型委托链调用 `UpdateUVs`，IL2CPP 不支持指向泛型方法的委托，异常被吞；`uvRect` 更新了但 mesh UV 没写。
- 解法：`SpriteUVFixer` 每帧同步所有 `SpriteBase`：读 `uvRect` → 直接写 `mesh.uv`，并调用 `UpdateUVs()` 兜底；累积 `pixelsPerUV` 与材质贴图不一致时先 `RecalcTexture` + `CalcUVs`。
- 教训：**IL2CPP 与 Mono 行为不同的地方**（泛型委托、反射、AOT）要优先怀疑；对反射/委托失败加日志。

**坑 3：小图标糊、细线消失（PVRTC 压细节）**
- 症状：HUD 图标/道具图标模糊；桥的绳索、挂绳、链条完全看不见。
- 根因：≤96px 的小图与 128×16 的绳索虽然强制了 RGBA32，但 `bridge.png` 等 256×256 场景图集仍被 PVRTC 压缩，1~2px 的细绳细节被平均掉。
- 解法：构建脚本对 `Assets/world/**`、`Assets/effects/**` 中 **≤256px 的图集全部 RGBA32**（R43/R44 验证桥绳索恢复）。
- 教训：像素风游戏里 **1px 线条**对抗压缩非常脆弱；「小图不压」的阈值要按目录覆盖，不只看尺寸。

**坑 4：紫块 / 白色泡泡（缺失 shader/贴图）**
- 症状：某些元素紫红色；敌人身上/场景里出现白色圆泡。
- 根因：游戏运行时 `Shader.Find` 的名称未移植 → `InternalError` shader；或材质本身无贴图 → 回退 shader 画成白色。
- 解法：`MaterialFallback` 周期性扫描 `Renderer`，把 null/InternalError shader 换成移植好的 `Unlit/Depth Cutout With Image` 并保留 `_Color/_TintColor`；无贴图时换透明 2×2 纹理（宁可不可见也不画白块）。
- 教训：兜底材质要考虑「无贴图」分支；**白块往往比缺图更糟**。

**坑 5：炮弹尾迹变成纯白（顶点色丢失）**
- 症状：狙击弹/激光尾迹是白色，而原版是橙金色渐变。
- 根因：`TrailRenderer`/部分 `LineRenderer` 用 Unity 内置粒子 shader；该 shader 在 iOS 上丢顶点色渐变。查看原版 prefab 的 `colorGradient`（如 0.65,0.48,0.11,0.78 → 透明）确认预期颜色。
- 解法：新增 `Broforce/TrailVertexColor`（贴图 × 顶点色），`TrailFix` 每 0.5s 把内置粒子/Legacy/Sprite 材质的 TrailRenderer（以及满足条件的 LineRenderer）换成它；**保护自定义 LineRenderer**（血柱/鞭子/直升机路径），复制 `_TintColor/_Color/_ST/queue`，并按旧材质缓存新材质避免泄漏。
- 教训：**统一替换渲染组件材质风险很高**——先分类（内置粒子 vs 游戏自定义），只动需要的。

**坑 6：120Hz ProMotion 只有 60 帧**
- 症状：iPhone 18 Pro Max 左上角 FPS 一直 60；`targetFrameRate=120` + Info.plist `CADisableMinimumFrameDurationOnPhone` 都没用。
- 根因：Unity 2017.4 生成的 `UnityAppController+Rendering.mm` 里，`CADisplayLink` 的 `preferredFramesPerSecond` 由 Unity 内部 targetFPS 决定（2017.4 实际锁 60）；仅设 C# 属性不会传给显示链。
- 解法：`build_ios.py` 在 Unity 导出后、`xcodebuild` 前给生成的 `Rendering.mm` 打补丁：在 `callbackFramerateChange` 与 `createDisplayLink` 中，若 `UIScreen.maximumFramesPerSecond > 60` 则强制 `preferredFramesPerSecond = maximumFramesPerSecond`；补两个 plist key；调试行加 `tf=`（`Application.targetFrameRate`）。
- 结果：R43 实测 **FPS 120**。设备端还要关闭「低电量模式」和「辅助功能→动态效果→限制帧速率」。
- 教训：**引擎版本是硬约束**，C# 层看不出问题时下钻到生成的 ObjC/Xcode 源码；能改生成源码就不要死磕上层 API。

### 3.2 界面 / UI & 字体

**坑 7：中文被裁 / 字形缺失 / 全屏乱码（三次不同根因）**
1. *被裁*：IMGUI 默认把文字裁剪到控件宽度 → 设 `GuiStyle.clipping = TextClipping.Overflow`。
2. *部分字缺失*（锁/敌/击/动/弹/药/过/联/蓝/获/选…）：`CreateDynamicFontFromOSFont("PingFang SC")` 得到的系统动态字体在 iOS 上覆盖不全/多字号共享字形图集耗尽 → 改用**内置完整字库 TTF**（`Assets/Resources/Fonts/UIUnicode.ttf`，本地文件、不进仓库）并让每个字号独立。
3. *全屏乱码（R43 回归）*：为“每字号独立图集”用了 `Object.Instantiate(Font)` 克隆内置字体 → iOS 上克隆字体字形图集损坏，所有面板文字变乱码。R44 改回**单一内置动态字体**（动态 TTF 会自行扩展图集）→ 正常。
- 教训：**不要用 `Object.Instantiate` 克隆动态字体**；字库/图集问题分「缺字」「乱码」「裁剪」三类排查，别混为一谈。回归要在真机验证（R43 只测了 120Hz 与绳索，字体回归是用户发现的）。

**坑 8：列表滚动误触 / 滚动条太细 / 点房间没反应**
- 症状：拖列表滚动时误触「下一关」；关卡滚动条太细老点错；联机房间点不动。
- 根因 1（误触）：`Update` 里「拖动分支」排在「tap 取消判断」之前，同一根手指的 28u 取消逻辑永远不执行，抬手就触发点击。
- 根因 2（滚动条）：滚动条与行区域重叠，点滚动条也会命中行；滑块 8px 太细。
- 根因 3（房间点不动）见 §3.4。
- 解法：把 `tapFinger` 距离判断放到触摸分支最前；列表右侧留 76u 槽位+粗滚动条；关卡用 92u 宽轨道 + 可整条拖动 + 行宽缩短；滚动条按真实 rect 总量计算；点房间时记住 `pendingRoomIp/Port` 不依赖 2 秒刷新后的数组下标，并立即显示「正在加入…」；失败把原因同时显示在底部状态行。
- 教训：**手势优先级要显式排序**；列表点击不要用「刷新后的下标」当身份，存值不存下标；任何点击都要有可见反馈。

**坑 9：面板越来越挤 / 高级感**
- 6 页签（角色/作弊/道具/关卡/联机/控制）；行改为圆角卡片 + 右侧胶囊开关/箭头；分组标题橙色竖条；BOSS 行加高（82u）+ 大缩略图 + 「BOSS 名字」；标题栏「BROFORCE PORT by Yi Fei」+ 选中角色；去掉了会压住页签的标题头像预览。
- 教训：功能增加后要**重新信息架构**，不是继续往下加行；控件尺寸与字号按 `unit`（屏宽/高缩放）统一，保证不同机型不溢出。

### 3.3 玩法 / 作弊 / 道具

**坑 10：无敌「保留受击动作」实际没生效**
- 期望：被打有受击动画/击退，但不会死（而不是 `SetInvulnerable` 直接屏蔽受击）。
- 做法：补丁 `TestVanDammeAnim.Damage` 在 `health -= damage` 后调用 `Hooks.ClampHealth`，玩家 `health` 钳制 ≥1；再补 `invincible-no-gib` 让玩家跳过 `Gib`（防坠落/压死）。
- 大坑：`playerNum` 是**属性**（底层字段 `_playerNum`），最初用 `FindField("playerNum")` 返回 null → Hook 直接 return → 无敌完全无效。改为 `PlayerNumOf()`（先 `_playerNum`，再属性回退）。
- 教训：**反射找字段/属性要双路径**；跨 MonoBehaviour 继承链找字段要逐级向上；写 Hook 时先加日志确认它确实进了逻辑。

**坑 11：道具「点了没反应」**
- 症状：道具页点了没效果（只有召唤坦克有用）。
- 根因：最初 `Object.Instantiate(crate prefab)` 生成道具箱，但箱子要靠地图网格注册才可拾取；且 prefab 字段其实在 `sharedObjectsReference`（`SharedLevelObjectsHolder`）而非 `Asset` 上——两处都错。
- 解法：放弃生成箱子，**直接调用原版效果**：`ResetSpecialAmmo`（弹药箱）、`PickupPockettableAmmo(Airstrike/MechDrop/Timeslow/RemoteControlCar/AlienPheromones/Steroids)` 各 +1、`Player.AddLife`、`PlayerInventory.AddDollars(50)`、复活用 `PickupableController.CreateRevivePickupable`、召唤走原版 `MapController.SpawnMook_Networked`。
- 另两个小坑：金钱 API 在 `PlayerInventory`（不是 `PlayerProgress`）；`PockettedSpecialAmmoType.Revive` 在 `UsePockettedSpecial` 里没有分支（塞了也没用）→ 用真实 Revive 拾取物。
- 教训：**先确认原版效果入口**（拾取物的 `Collect` 就是最好的说明书）；直接调原版逻辑比自造实体稳。

**坑 12：Flex（秀肌肉）全效果与残留无敌**
- 能力：无敌（金）/空中（蓝）/瞬移（紫）/光束（白）；`AddFlexPower(PickupType, forced:true)` 写入 `PlayerInventory.flexPowers[playerNum]`。
- 「全部效果」：补丁 `Player.HasFlexPower(PickupType)`（`ParamCount=1`）与无参重载，`flexAll` 时对四种能力返回 true（IL：`ldarg.1; box PickupType; call FlexAllows; brfalse orig; ldc.i4.1; ret`）。
- 残留 bug：`flexAll` 期间循环 `GiveFlex(0)` 写入了 FlexInvulnerability 槽；关闭 flexAll 后原逻辑按槽判定 → 永久无敌。修复：flexAll 时不再写槽；关闭时 `ClearFlexPower()`（只看 `HeroHasDied` 会把槽设 None，安全）。
- 教训：**补丁放行的状态要有对称清理**；「临时开关」不要污染持久字段。

**坑 13：时间缩放干扰游戏慢动作**
- 自定义 `Time.timeScale` 在关卡内每 0.4s 应用；如果滑回 1x 仍每帧强制 1，会覆盖原版慢动作（空袭/时停/HighFive）。修复：`customTimeApplied` 标记，回 1x 时只恢复一次然后放手；离开关卡也恢复。
- 教训：**不要无条件覆盖全局引擎状态**，给「我们改过的」加标记。

**坑 14：复活/金钱等小项的边界**
- 见坑 11；另外 `TargetServer`/`AddPlayer` 等原版方法缺 try/catch 会从 `Update` 抛出 → 所有 cheat 入口加 try/catch 并用 `DevLink.Send` 报错。

### 3.4 局域网联机 / LAN Direct Multiplayer（最大的一块）

**背景**：原版联机依赖匹配服务器（`matchmaking.broforcegame.com`）。目标改成「元气骑士式」同一 Wi-Fi/热点直连，不依赖服务器、Mac、Tailscale 或云。
做法：`Port/patcher` 的 `mp-*` 补丁绕过匹配/中继，`NetDirect`/`LanDiscovery` 用反射驱动游戏自己的 `FuckNetLayer`；房主创建本地 lobby，加入方用 UDP 单播扫描发现房间（iOS 广播/组播要 entitlement，单播不需要）。

**踩坑时间线**
1. **绕过匹配服务器**：`FuckNet.Init` 直连通告、`netClient` 固定端口、`RequestPunch/SetLobbyData/RequestLobbyList/LeaveLobby` 空操作、`DataPipe.Init` 直接模式、`DataPipe.Send` 不走 relay、`RecieveFirstContact` 本地注册 + 发 first contact。`mp-*` 补丁全部受 `DirectMode` 开关保护。
2. **iOS 取不到本机 IP**：`NetworkInterface` 在 iOS 返回空 → `LocalAddressViaSocket()`（UDP connect 8.8.8.8:53/1.1.1.1:53 看 `LocalEndPoint`）+ 常见私网段兜底扫描。
3. **`GameState` 不同步 → 副机空图/滑步/无 HUD**：`GameState` 不含 `LevelSelectionController.currentCampaign` 等；副机若残留旧战役 → 拿到空图；`Map.HasBeenSetup==false` 让英雄 `Update` 早退 → 只被位置同步拖动（滑步）。补丁 `mp-direct-gameapply` 在 `GameState.Apply` 之后清空残留战役并按 `campaignName` 恢复；**注意 `currentCampaign=null` 的 setter 会清空 `GameState.campaignName`**，必须先读后清再恢复（这是审查时抓到的顺序 bug）。
4. **主机一控二**：离线 P1 的 `PIDS[0]` 还是旧默认 PID(5)，主机拿到真实 PID(6) 后 `IsControllerIDUsed(0)` 为 false → 按 FIRE 又本地 drop-in 一个 P2。补丁 `mp-direct-rekey` + `Hooks.OnSetMyID`：主机把 `PIDS` 里旧 PID 槽改成新 PID、并把 `owner` 仍是旧 PID 的 Player/英雄 `SetOwner(new)`；**必须在 `OnCreatedLobby` 之前置 `SessionActive/IsHostRole`**（否则钩子被跳过）；加入方清掉指向自己新 PID 的旧槽，避免本地多出一个 P1。实测 `net diag`：`myID=6 PIDS=6/7/3/3 ctrl=0/0 P0(owner=6) P1(owner=7)` ✓。
5. **RPC 被门控丢弃 → 外观灰/HUD 缺/状态不同步**：`RPCBatcher.QueueSend` 对 `HaveSentSyncStateToPlayer==false` 的对端丢非 Admin RPC；直连没有服务器握手 → `SetUpHero`/`RecieveStatesRPC` 永远被丢。补丁 `mp-direct-rpc-gate`（直连时 `HaveSentSyncStateToPlayer` 恒 true）与 `mp-direct-handshake-flag`（`InitialHandshakesRequested` 恒 true），并在 `DirectOnFirstContact` 触发 `InitiateHandshakeForConnection(TargetOthers)` + `RequestAllPlayerData`。
6. **远端滑步（无走路动画）**：原版远端动作靠 `InputBits` + `XY` + `DirectionSynced` 由 `SyncController`（12Hz）同步，远端 `RunSync` 重演；本地英雄默认 `SetSyncingInternal(false)` 要“先动一下”才开始发。补丁 `mp-direct-hero-sync` 把 `BroBase.Start` 的 `ldc.i4.0` 改成 `ldc.i4.1`（本地英雄始终参与同步）。
7. **⭐ 搜到房间但点击无法加入（R47 根因）**：
   - 证据：客户端 `net state` 显示 `room=1/members=2[0.0.4.26:1050:..., .50:...]` —— 房主 IP 竟然是 `0.0.4.26`。
   - 洞察：`0.0.4.26` 的 4 字节是 `00 00 04 1A` = **1050（端口）的字节**！iOS 上 `new UdpClient(0)` 走了 IPv6/双栈 socket，`Receive(ref remote)` 返回的源地址是坏的（把端口字节当 IP）；客户端拿它去 Join 当然连不上 → 点房间“没反应”。
   - 解法（R45–R47）：
     - 扫描/探测 socket 显式 IPv4：`new UdpClient(new IPEndPoint(IPAddress.Any, 0))`；
     - 协议兼容扩展：`BRFR1OK <房间名> <端口> [房主IP]`，房主把自己的通告 IP 放进应答；客户端**优先选与自身同 `/24` 的候选**（源地址 vs 应答 IP），否则源地址，再否则应答 IP；`IsUsableIp` 拒绝 0.x/127.x/169.254.x/组播/广播；
     - 自房间过滤按最终 IP 的 `IsLocalAddress`（房主列表不再出现自己）；测试用 `IncludeLocalRooms` 开关保证同进程 LAN 测试可跑；
     - `NetDirect.Join` 校验 IP，无效/本机给中文错误；点房间/手动加入都立即显示「正在加入…」，结果同时写底部状态栏；
     - `Host()` 遇到残留客户端房间先 `Stop()` 再新建（不再 `ALREADY`）；`BestLocalAddress` 优先真实私网 IP（192.168/10/172.16-31），Tailscale 100.x 仅回退；扫描上限 512→1024；
     - 日志：`NETHOST/NETJOIN/NETFC`；`net diag`；`sprites <名字>`。
   - 离线验证：`Tools/mp-server/lan_test.sh` PASS（房间 IP 是正确私网 IP）。
8. **官方 HOST/JOIN 菜单接入（R48–R49）——"官方的 HOST 能开房间吗？"**
   - 结论：**能，官方 HOST ONLINE 本来就走我们补丁**：`DoHostGame → Connect.Layer.CreateMatch → FuckNet.RequestLobbyCreate → Hooks.DirectCreateLobby → NetDirect.CreateHostLobby`。iOS 的 `CheckMultiplayerStatusAsync` 是 `DesktopControllerUserBase` 基类恒 true，没有登录/会员门槛；`StartArcade` 已把 `sceneToLoad` 设成 `newJoin`，所以创建完房间会正常进入 JoinScreen。
   - 但官方 **JOIN ONLINE 列表** 之前是空的：`RequestLobbyList` 被我们打成了空操作，`FuckNet.JoinLobby` 也没打补丁（原版要 RPC 到匹配服务器）。
   - R48 接法：
     - `FuckNet.RequestLobbyList` → `NetDirect.RequestLobbyList`：启动 LAN 扫描，`CheatLoop` 每 0.4s `Tick`，等 1.8–3.8s 拿房间 → 反射构造 `List<FuckNetLobby>` → 调 `FuckNet.recieveLobbyList_CallBack` → `ConnectionLayer.LobbyList` → 游戏自带的 `Lobby` 菜单（`ReceiveLobbyListing` → `UpdateEntries`）自动显示房间。
     - `FuckNet.JoinLobby(FuckNetLobby)` → `NetDirect.JoinLobby`：从 `hostID.LocalEndpoint` 取 IP:端口 → 复用 `NetDirect.Join`。原版 `base.JoinLobby` 会先 `Connect.Disconnect` 把 layer 置空，所以 Join 里会新建 FuckNetLayer；后续靠 host 的 `RegisterPlayerID/SetServerID` → 客户端 `IDsAreSetup` → `RequestSyncedServerData` → `GameState.LoadNextScene` 把客户端带进 `newJoin`。
     - `CreateHostLobby` 用 `Connect.GameName/Password/PlayerLimit/PlayerName` 建房，并用自己 `FuckNetID` 的 IP 做发现（避免 `BestLocalAddress` 与 ownID 不一致）。
   - R49 加固：
     - 发现协议 **BRFR2** 带元数据（人数/容量/关卡/世界地图标志/难度/战役/模式/房主名/密码），`LanRoom` 解析；旧 BRFR1 回退默认值。这样官方列表不再显示假的 "ARCADE / MISSION 1"，而是真实模式、进度、x/4 人数、锁图标与密码校验。
     - `RefreshHostMeta()` 每 0.4s 从 `Connect`/`GameState`/`Room.members` 刷新；`_playerCount` 用基类链反射写入（`RoomInfo` 的 protected 字段）——否则 `HasSpace=false`，列表里的房间点不进去。
     - JOIN 失败：返回 ERR 立刻 `OnFailedToJoinGame()` 让列表退出「Joining GAME」；另有 7s 看门狗（host 一直没分 PID、myID 仍 5）自动失败并 Stop。
     - `CreateHostLobby` 清残留房间 + 刷新本机 ID（Wi-Fi 刚连上时 FuckNetID 可能是旧值/回环）。
   - 经验：**官方菜单的"空列表"往往不是 UI 问题，而是后端回调没接上**——找到 `RecieveLobbyList_Callback`/`LobbyList` 这条既有管线，比自己在面板里重写一份列表更省事，而且能直接复用 JoinScreen/倒计时/角色选择/开局同步的完整原版流程。
   - 待双机验证（R49 未装设备）：官方 JOIN 列表点加入后，客户端是否如预期收到 `LoadNextScene(newJoin)` 进入 JoinScreen；若停在列表，看 `net state` / `net lobbies` / `LOBBYJOIN` / `NETFC` / `REKEY` 日志。房间容量固定 4（`FuckNetLobby.Capacity` 硬编码）；密码只做客户端校验（直连模式 host 不校验）；自定义/工坊关卡不传输。
9. **已知/待验证**：R44 实测两台进同一关、P1+P2 位置同步；R47 的发现/加入修复待双机验证；R48/R49 官方菜单接入待双机验证；重连/离开、中途加入、多网卡/热点、自定义关卡尚未验证。自定义/工坊关卡不走网络传输（`GameState` 只带 campaign 名/关卡号）。
- 教训：**设备/OS 的底层库行为不能想当然**（iOS 的 IPv4/IPv6 socket、NetworkInterface）；把「观察到的异常值」当线索（`0.0.4.26`=端口字节这种巧合往往是真因）；加入流程每一步都要有反馈与诊断输出。

### 3.5 关卡 / 面板数据

- `LevelManifest` 由官方关卡 JSON 自动生成（`campaign|index|desc|theme|w|h|boss|bossKey`）；排序：支线在前、**VIETNAM 最后 → Mega Satan → 结局 Polaroid**；BOSS 行金色 + 缩略图（`Assets/Resources/portboss/`，图片本地自备不进仓库）。
- 跳关：反射设 `GameState` 字段（campaignName/loadMode/gameMode/CurrentLevelNum…）+ `LevelSelectionController.currentCampaign=null` + `campaignToLoad`，最后 `FadeToNextScene(CampaignScene)` 兜底（`SceneLoader` 运行时不可解析）。
- 教训：原版菜单状态分散在 `GameState` 与静态 `LevelSelectionController`；跳关要同时重置两处，注意属性 setter 的副作用。

### 3.6 构建 / 许可 / 签名

- **IL2CPP 不能热替换 DLL**：改 C# 必须 Unity 重新构建；不能只替换 `.app` 里的 DLL。
- **Unity 许可证到期**：`iOSSupport is disabled` → 查 `/Library/Application Support/Unity/Unity_lic.ulf` 的 `StopDate`；本次 15:42 到期。又发现 ulf 带 **`uchg`** 标志导致 Hub 刷新下载成功但保存失败（日志 `UnauthorizedAccessException`）→ `chflags nouchg` 后在 Hub 重新激活 Personal → `StopDate` 变为 12-18，构建恢复。
- **签名/设备**：新设备需注册进 provisioning profile（Xcode 自动签名或手工添加）；R40 能直接装到新设备说明 profile 含通配/已注册；安装挂起常见于 App 正在运行或锁屏 → 先 `pkill` 再装。
- **构建脚本可移植**：个人 Team ID/Bundle ID/UDID/Mac IP 不写死，全部走环境变量（`BROFORCE_TEAM_ID/BUNDLE_ID/UDID/MAC_HOST`）；`prepare_original.py` 的 dotnet 自动找 `Tools/dotnet`→`$BROFORCE_DOTNET`→PATH；`export_original.py` 的 AssetRipper 可 `--ripper`/`$BROFORCE_ASSETRIPPER`；`build_ios.py --unity`/`$BROFORCE_UNITY`。
- 教训：**许可证/签名/设备这三类外因**要第一时间查日志确认，不要在代码里瞎改。

### 3.7 远程真机调试 / DevLink

真机没有 IDE 调试器时，`DevLink` 就是眼睛：设备启动时主动连 Mac:9997，Mac 上 `Scripts/vet.py` 发命令、收日志。
常用命令：`state`、`panel open/close/tab N`、`layout`、`cheat flex/flexall/crate/summon/health/ts/fps`、`net state/ip/rooms/diag/join/host/stop/probe`、`sprites <name>`、`find <name>`、`badshader`、`nulltex`、`whites`、`key <code> <ms>`、`jump <campaign> <index>`、`hero <name>`、`heroes`、`resolve`、`cams`、`dump`、`shot`。
- 教训：**先加诊断，再改代码**；日志/诊断命令（`UVFIX`、`TRAILFIX`、`REKEY`、`GAMEAPPLY`、`NETJOIN`、`NETFC`、`net diag`、`sprites`）是定位根因的关键；出问题先收集证据，不要盲改。

---

## 4. 方法经验 / Methodology & Lessons

1. **证据驱动**：症状 → 抓现场（截图/状态/日志/内存数据）→ 找根因 → 最小改动 → 验证。不要一次改十个地方。
2. **能复用原版就别重写**：原版 `Pickupable.Collect`、`AddFlexPower`、`LevelFinish`、`SpawnMook_Networked`、`FuckNet` 握手、`SyncController` 都是现成的正确实现。
3. **设备 API 不可信**：iOS 的 `NetworkInterface`、`UdpClient` 双栈 socket、动态字体、`Object.Instantiate` 行为都和桌面不同；用「实际观测值」做判断。
4. **反射要兜底**：字段 vs 属性、继承链、重载（`ParamCount`）都要考虑；Hook 里先 `Send` 一条日志证明命中。
5. **手势/状态机要显式优先级**：tap 与 drag 的先后、刷新数组 vs 记住值、临时开关的对称清理。
6. **回归意识**：修复 A 可能引入 B（字体克隆、全局材质替换、无条件覆盖 `Time.timeScale`）——改完要在真机验证最相关的屏幕。
7. **诊断命令先行**：给每个子系统留诊断入口（`net diag`、`sprites`、`UVFIX` 日志），下次定位快 10 倍。
8. **外部阻塞要记录**：许可证/签名/网络这些非代码原因写进日志（`chflags nouchg`、`StopDate`）。
9. **合规先行**：仓库只放自己的源码；游戏资源/DLL/字体/许可/成品包一律不进；文档里不贴反编译代码；对外只做个人研究用途声明。
10. **文档跟着实现走**：每个版本更新 `OPS_LOG.md`、`FINAL_HANDOFF.md`、`README.md`、`DEV_NOTES.md`，避免「只有机器知道」。

---

## 5. 未做的想法 / Backlog & Ideas（非作弊向的体验提升）

**已做**：6 页签面板、角色切换、无敌/无限生命/弹药/汽油、Flex 全效果、道具直接生效、召唤坦克/机甲、时间缩放、关卡顺序+BOSS+结局、局域网直连联机、FPS 120、尾迹/绳索/字体/清晰度修复。

**未做（按性价比）**
1. 设置页完善：帧率上限（30/60/120）、音量/震动、画质（纹理过滤/粒子）、语言。
2. 手柄（MFi/蓝牙）与摇杆灵敏度/死区曲线。
3. 存档管理：多档备份/导出、显示进度；成就/统计（击杀、通关时间、Bro 使用率）。
4. 联机：重连/断线提示、房间名/密码、原版 `JOIN ONLINE` 大厅打通、中途加入同步、自定义关卡传输（大工程）、观战。
5. 挑战模式：Boss Rush 一键列表、无尽/波次、铁人模式、混乱模式（每 N 秒换 Bro/随机效果）、自定义难度（敌人数量/血量倍率）。
6. 角色图鉴/皮肤配色；道具/武器图鉴。
7. 关卡编辑器（原版内置，iOS 触摸复刻，大工程）；Roguelike 随机关卡（原版有生成配置）。
8. 录像/回放/截图分享；配置导出/分享码。
9. 进阶作弊（照片清单里未做）：一击必杀、伤害/爆炸/射速倍率、子弹穿透、移速、免疫火焰酸液尖刺、地形不可破坏/炸平、冻结敌人/敌人不开火、一键清屏、召唤指定 Boss、解救全部俘虏、跳过直升机撤离、碰撞盒、存档编辑。*（其中不少涉及多处核心逻辑，需要单独迭代并真机验证。）*
10. 开源社区：GitHub Releases（仅源码）、Issue 模板、Contributing 指南、Mod 加载（仅加载用户自备资源）。

---

## 6. 合规与边界 / Compliance & Boundaries

- 本仓库**只包含我们自己的源代码**（运行时注入、补丁、shader 重写、构建脚本、文档）；**不包含** Broforce 资源/DLL、导出工程、字体、BOSS 缩略图、Unity 许可文件、成品 `.app`。
- 文档/笔记中的游戏内幕仅以类型/方法名指代，用于互操作说明；**不粘贴反编译代码**，不提供绕过授权/分发的工具。
- 个人非商业移植研究用途；Broforce 版权归 Free Lives / Devolver Digital；Unity 为 Unity Technologies 商标；需自备正版游戏与正版 Unity 2017.4。
- 个人标识（设备 UDID、Team ID、Bundle ID、私网 IP、Mac 用户名）均已从公开仓库脱敏，改为环境变量/占位符。
- 未公开的本地文件：`OriginalGame/`、`export/`、`build/`、`Port/fonts/`、`Port/bosses/`、`Tools/` 下二进制（均已 `.gitignore`）。

---

*最后更新：R49（2026-12-16）。作者：Yi Fei。*

### 3.8 R50–R51 复盘：反射读错属性（一个 GetField 引发的连环坑）
- 现象：官方 HOST+JOIN 开局正常；跳关/下一关/mission fail 重试后，出现「平地小地图」「两台不同关」「主机任务消失/断链」。
- 排查：给 DevLink 加 `map` 全量诊断后，发现房主 `jump` 到 VIETNAM 后房主战役=VIETNAM、客机仍是旧战役 WM_…；而 `net diag` 里 `gs=/1/`（campaignName 空）是**诊断用 GetField 读属性导致的假象**（`GameState.campaignName` 是属性 `_campaignName`；`Map.MapData` 还是 static 属性）。
- 根因：`OnNetworkGameStateApplied`（R43 起）用 `gs.GetField("campaignName")` 读战役名，永远 null：
  - 旧版：每次 `Apply` 清空 `currentCampaign` 且不回填 → campaignName 空 → `GetMapDataForCampaign` 退化到 `FileIO.LoadLevelFromResources("Victory")` = **那张平地小地图**；mission fail 重试同路径 → 主机加载失败/回菜单，客机看主机断线。
  - R50 只回填了旧战役 → 不再清空，但客机永不采用房主的新战役 → 两台不同关。
- 修复：读写统一用 field/property 双路径（`ReadInstanceAny`/`WriteInstanceAny`）；新战役非空就采用，空才回退；诊断读 `static Map.MapData`/`Map.Width/Height`。
- 教训：**反射读成员必须同时兼容字段与属性（含静态）**；诊断代码读错成员会制造“假根因”，先确认诊断本身正确再下结论；`Map.MapData` 是 static 而不是实例成员；`GameState.campaignName` 的属性 setter 带副作用（`currentCampaign=null` 会清空它）。
- 另：录制复盘显示约 34–38.5s 画面静止但 FPS 仍 115–120（渲染没死），随后镜头跳到 P2 坦克并恢复；`Tank` 的 `driverSprite` 用的是驾驶员英雄贴图 `(647,31)` 的「driver icon」区域；`Mech.crushGroundUnderArms=true` + `ConstrainToBlock(damage:true)` 说明**机甲压碎地形往下掉是原版行为**（不是移植 bug）。
