# Broforce iOS Port — by Yi Fei / 圆形武装 iOS 移植版（Yi Fei）

**iOS PORT BY YI FEI**

A personal, non-commercial iOS port of the Windows game **Broforce** (Unity 2017.4.7f1 build), built on the MIT-licensed iOS port foundation by Gustavo Belmante Ribeiro.
Windows 版 **Broforce**（Unity 2017.4.7f1 构建）到 iOS 的个人非商业移植工程，基于 Gustavo Belmante Ribeiro 的 MIT 许可 iOS 移植基础工程。

> **English** — Broforce is © Free Lives / Devolver Digital. This is a fan port for personal use only. This repository contains **only our own source code**; it does **not** contain game assets, DLLs, fonts or binaries. See `NOTICE`.
>
> **中文** — Broforce 版权归 Free Lives / Devolver Digital 所有。本工程仅用于个人设备上的移植研究/娱乐，不用于分发。本仓库**只包含我们自己写的源代码**，不包含游戏资源、DLL、字体或成品包，详见 `NOTICE`。

---

## 1. Repository contents / 仓库内容

| Path / 路径 | English | 中文 |
|---|---|---|
| `Port/runtime/` | Injected runtime: touch controls, 6-tab mod panel, cheats, LAN direct multiplayer, safe-area HUD, diagnostics, TrailFix, FPS panel | 注入运行时：触屏操作、6 页签魔改面板、作弊、局域网直连联机、安全区 HUD、诊断、尾迹修复、FPS 面板 |
| `Port/patcher/` | Mono.Cecil patcher — applies runtime hooks and IL patches to the game's assembly | Mono.Cecil 补丁器：给游戏程序集打运行时钩子与 IL 补丁 |
| `Port/unity/Editor/` | Unity editor build scripts (iOS configure, textures, Xcode export) | Unity 编辑器构建脚本（iOS 配置、贴图处理、Xcode 导出） |
| `Port/shaders/`, `Port/shaders_new/` | GLES3/Metal-compatible shader rewrites + trail vertex-colour shader | GLES3/Metal 兼容 shader 重写 + 尾迹顶点色 shader |
| `Scripts/` | Export / prepare / build / device-test scripts | 导出 / 准备 / 构建 / 真机测试脚本 |
| `Tools/mp-server/` | Optional Mac test server + LAN protocol tests (source only; copy game DLLs from your own copy) | 可选 Mac 测试服务器 + 局域网协议测试（仅源码；游戏 DLL 需自备） |
| `OPS_LOG.md` | Engineering log (Chinese, with dates/rounds) | 工程日志（中文，按轮次记录） |
| `FINAL_HANDOFF.md` | Handover guide: install, features, known issues, build commands | 交接文档：安装、功能、已知问题、构建命令 |
| `DEV_NOTES.md` | **Porting & modding notes**: every pitfall, root cause, fix, method and lesson (bilingual) | **开发笔记**：踩过的坑、根因、解法、方法与经验（中英双语） |
| `LICENSE`, `NOTICE`, `AUTHORS` | MIT license, legal notice, authors | MIT 许可、法律声明、作者 |

**Not included / 不包含**（git-ignored）：game assets and DLLs / 游戏资源与 DLL、Unity license files / Unity 许可文件、bundled CJK font / 内置中文字体、`Port/bosses` game screenshots / BOSS 缩略图、build outputs and `.app` bundles / 构建产物与成品包。You must use your own legitimate Broforce copy and your own licensed Unity 2017.4 / 需自备正版 Broforce 与正版 Unity 2017.4。

---

## 1.1 Development notes / 开发笔记

- **EN**: [`DEV_NOTES.md`](DEV_NOTES.md) tells the whole engineering story — rendering (PVRTC, sprite UV, trails, 120 Hz), UI/fonts (three different CJK bugs), cheats & items (why crates failed, `_playerNum`, Flex cleanup), LAN multiplayer (matchmaking bypass, PID re-key, map state, the `0.0.4.26` = port-bytes discovery bug), build/license/signing pitfalls, the DevLink diagnostic toolbox, methodology lessons, backlog and compliance boundaries.
- **中**：[`DEV_NOTES.md`](DEV_NOTES.md) 记录了完整开发经历——渲染（PVRTC、精灵 UV、尾迹、120Hz）、界面/字体（三次不同的中文问题）、作弊与道具（箱子为何无效、`_playerNum`、Flex 清理）、局域网联机（绕过匹配、PID 重键、地图状态、`0.0.4.26`=端口字节的发现 bug）、构建/许可/签名坑、DevLink 诊断工具箱、方法经验、未做清单与合规边界。

## 2. Features / 功能

### Rendering & UI / 渲染与界面
- **EN**: PVRTC non-square texture padding fix; non-square **and ≤96px** textures kept RGBA32 (HUD icons sharp); SpriteBase UV re-sync (`SpriteUVFixer`); safe-area HUD; menu Canvas scaling fix; transparent/white material fallback; bullet-trail vertex-colour fix (`Broforce/TrailVertexColor`).
- **中**：修复 PVRTC 非正方形贴图填充；非正方形且 ≤96px 的贴图强制 RGBA32（HUD 图标清晰）；SpriteBase UV 重同步（`SpriteUVFixer`）；HUD 安全区；菜单 Canvas 缩放修复；透明/白色材质兜底；炮弹尾迹顶点色修复（`Broforce/TrailVertexColor`）。
- **EN**: Optional 7-segment green FPS panel (top-left, no background, toggle in 控制/Controls); debug red text toggle; full-coverage bundled CJK font for the panel (font is local-only, see §6).
- **中**：可选 7 段纯绿数码管 FPS 面板（左上角、无底色，「控制」页可关）；顶部调试红字可关；面板使用本地完整中文字库（字体不进仓库，见第 6 节）。

### Mod panel / 魔改面板（6 tabs / 6 页签，右上角「菜单」）
| Tab / 页签 | English | 中文 |
|---|---|---|
| **角色** | Campaign heroes with avatars, one-tap switch, unlocks | 战役可用英雄（头像、一键换人、解锁） |
| **作弊** | Unlock all, infinite lives, **invincible (keeps hit reactions)**, infinite special ammo, infinite fuel, skip level, next level | 解锁全部人物、无限生命、**无敌（保留受击动作）**、无限特殊弹药、无限汽油、跳过本关、下一关 |
| **道具** | Direct pickup effects: ammo refill, airstrike, mech drop, time-slow, RC car, alien pheromones, steroids, +1 life, money +50, revive; summon tank; Flex (秀肌肉) powers: invulnerability / air / teleport / golden light + keep + all-effects | 直接生效：弹药补满、空袭信号弹/机甲空投/时间减速/遥控车/外星信息素/固醇各 +1、加命 +1、金钱 +50、复活；召唤坦克；Flex 秀肌肉：无敌/空中/瞬移/光束 + 永久保持 + 全部效果 |
| **关卡** | Real campaign order, VIETNAM last → Mega Satan → ending (Polaroid); boss rows with thumbnails; jump to any level; fat draggable scrollbar | 真实战役顺序，VIETNAM 最后 → Mega Satan → 结局（Polaroid）；BOSS 行带缩略图；任意跳关；加宽可拖滚动条 |
| **联机** | LAN direct multiplayer: host / refresh rooms / manual IP / stop; status shows local IP and room members | 局域网直连：创建房间 / 刷新房间 / 手动 IP / 停止；状态栏显示本机 IP 与房间成员 |
| **控制** | FPS toggle, debug text toggle, auto-save cheats, time scale 0.2x–3.0x, stick side/hide, layout editor, reset layout | 帧率开关、调试红字开关、自动保存作弊、时间缩放 0.2x–3.0x、摇杆置右/隐藏、编辑布局、恢复默认布局 |

### Multiplayer (experimental) / 联机（实验性）
- **EN**: Peer-to-peer UDP on the local network — same Wi-Fi or iPhone hotspot, no Mac, no Tailscale, no cloud. Host: 菜单 → 联机 → 创建房间 (status shows `local=<host IP>`; the host's own room is filtered from its list). Joiner: 菜单 → 联机 → 刷新房间 → tap the room, or 手动加入 → type `hostIP[:port]` (default port 1050). Allow “Local Network” on first use. **Status**: R44 tested on two iPhones: both devices load the same level, see P1+P2 and stay position-synced; host PID re-keying works (`PIDS=6/7`, owners 6/7). R47 fixes the "room found but tapping it cannot join" bug — the iOS UDP scanner reported a corrupted host address (port bytes `0.0.4.26`); the scanner now uses an explicit IPv4 socket, the host IP travels in the discovery reply, addresses are validated, own rooms are filtered and joins show a clear Chinese error. R48–R49 bring the **stock HOST / JOIN ONLINE menus** onto the LAN backend: official HOST creates and advertises a real room (room name, password, player limit, live mode/level/slots via BRFR2 metadata), and the official JOIN list is filled from LAN discovery, with join failure/timeout feedback. R50–R51 fix the level/campaign state rollover: host level-jumps go through the game's `SwitchLevel` broadcast (clients follow; clients cannot jump alone), and the `GameState.Apply` hook now reads/writes the `campaignName` property correctly — previously every level change fell back to the tiny Victory map / left host and client on different campaigns (root cause of "small map after jumping / mission fail / host disconnect"). LAN protocol test `Tools/mp-server/lan_test.sh` passes. Still **experimental** (R47–R51 pending two-device re-verification after the R51 fix): reconnect/leave, joining mid-level, hosts with multiple interfaces and custom campaigns — see `FINAL_HANDOFF.md`.
- **中**：局域网 P2P UDP 直连：同一 Wi-Fi 或 iPhone 热点，不需要 Mac、Tailscale 或云服务器。房主：菜单 → 联机 → 创建房间（状态栏 `local=房主IP`；房主列表会自动过滤自己的房间）。加入方：菜单 → 联机 → 刷新房间 → 点房间，或「手动加入」输入 `房主IP[:端口]`（默认 1050）。首次使用需允许「本地网络」。**现状**：R44 两台 iPhone 实测：两台进入同一关卡、都能看到 P1+P2 且位置同步；房主 PID 重键生效（`PIDS=6/7`、owner 6/7）。R47 修复了「搜到房间但点击无法加入」——iOS UDP 扫描返回了损坏的房主地址（端口字节 `0.0.4.26`）；现在扫描用显式 IPv4 socket、房主 IP 随应答下发、地址校验、过滤本机房间，加入失败会显示中文原因。R48–R49 把**官方 HOST / JOIN ONLINE 菜单**接到局域网后端：官方 HOST 可创建并广播真实房间（房名/密码/人数/模式/关卡/槽位，BRFR2 元数据），官方 JOIN 列表由 LAN 扫描填充，加入失败/超时有提示。LAN 协议离线测试 `Tools/mp-server/lan_test.sh` 通过。仍为**实验性**（R47–R49 待双机验证）：重连/离开、中途加入、多网卡房主、自定义关卡——详见 `FINAL_HANDOFF.md`。

### Attribution / 署名
- **EN**: In-game panel title `BROFORCE PORT by Yi Fei` and footer `iOS PORT BY YI FEI`; `AUTHORS`, `NOTICE`, `LICENSE`; git commit author is Yi Fei.
- **中**：游戏面板标题 `BROFORCE PORT by Yi Fei`、底部 `iOS PORT BY YI FEI`；`AUTHORS`、`NOTICE`、`LICENSE`；git 提交作者为 Yi Fei。
- **EN**: Broforce iOS port foundation (patch runtime, export/build pipeline): Gustavo Belmante Ribeiro (MIT). This edition (mod panel, cheats, LAN multiplayer, UI/rendering fixes): Yi Fei.
- **中**：Broforce iOS 移植基础工程（补丁运行时、导出/构建管线）：Gustavo Belmante Ribeiro（MIT）。本版（魔改面板、作弊、局域网联机、界面与渲染修复）：Yi Fei。

---

## 3. Prerequisites / 前置条件（自备，不在仓库内 / supply your own, not in this repo）

**English**
- macOS with **Xcode** (for iOS build, signing and device install); an Apple ID / free or paid developer team for device signing.
- **Unity 2017.4.7f1** with **iOS Build Support** installed and licensed (not included; pass `--unity /path/to/Unity.app` or place it at `Tools/UnityPortable/Unity.app`, or set `BROFORCE_UNITY`).
- **.NET 8 SDK**: place at `Tools/dotnet/dotnet`, or pass `--dotnet`, or set `BROFORCE_DOTNET` (the scripts fall back to `dotnet` on `PATH`).
- **Python 3.9+**; optional `pymobiledevice3` (`pip install pymobiledevice3`) for the device helpers (`Scripts/vet.py`, install/launch commands).
- **AssetRipper** (free/open-source, download separately from https://github.com/AssetRipper/AssetRipper): place `AssetRipper.GUI.Free` under `Tools/AssetRipper/`, or pass `--ripper`, or set `BROFORCE_ASSETRIPPER`. If you already have an exported project at `export/unity-dll/ExportedProject`, you can skip `export_original.py` (use `--name` consistently).
- Your own **Broforce** Windows install folder under `OriginalGame/Broforce/` (contains `Broforce_beta_Data/Managed/Assembly-CSharp.dll` and the streaming bundles).
- Local assets: `Port/fonts/UIUnicode.ttf` (any CJK TTF), `Port/bosses/*.png` (boss thumbnails; optional).
- Optional only for the Mac test server: `Tools/mp-server/lib/*.dll` copied from your own game copy.

**中文**
- macOS + **Xcode**（iOS 构建、签名与真机安装）；真机签名需要 Apple ID / 开发者团队（免费或付费均可）。
- **Unity 2017.4.7f1** 且安装 **iOS Build Support**（需自备并已激活，不在本仓库；可用 `--unity /path/to/Unity.app` 指定，或放到 `Tools/UnityPortable/Unity.app`，或设 `BROFORCE_UNITY`）。
- **.NET 8 SDK**：放到 `Tools/dotnet/dotnet`，或用 `--dotnet` / `BROFORCE_DOTNET` 指定（脚本也会回退到 `PATH` 里的 `dotnet`）。
- **Python 3.9+**；可选 `pymobiledevice3`（`pip install pymobiledevice3`），用于真机辅助脚本 `Scripts/vet.py` 与安装/启动命令。
- **AssetRipper**（免费开源，需自行从 https://github.com/AssetRipper/AssetRipper 下载）：把 `AssetRipper.GUI.Free` 放到 `Tools/AssetRipper/`，或用 `--ripper` / `BROFORCE_ASSETRIPPER` 指定。若已有导出工程 `export/unity-dll/ExportedProject`，可跳过 `export_original.py`（注意 `--name` 保持一致）。
- 自备 **Broforce** Windows 安装目录，放到 `OriginalGame/Broforce/`（含 `Broforce_beta_Data/Managed/Assembly-CSharp.dll` 与 streaming bundles）。
- 本地资源：`Port/fonts/UIUnicode.ttf`（任意 CJK TTF）、`Port/bosses/*.png`（BOSS 缩略图，可选）。
- 仅可选 Mac 测试服务器需要：从你自己的游戏拷贝 `Tools/mp-server/lib/*.dll`。

## 4. Build / 构建（需自备正版游戏与 Unity 许可）

Personal identifiers are **not** stored in this repo — pass them via environment variables.
个人身份信息**不在**仓库里，请通过环境变量传入。

```bash
export BROFORCE_TEAM_ID=<your Apple Team ID>       # Xcode signing team / Xcode 签名团队
export BROFORCE_BUNDLE_ID=com.example.broforce     # bundle id (optional / 可选)
export BROFORCE_UDID=<your iPhone UDID>            # device install/run helpers / 真机安装助手
export BROFORCE_MAC_HOST=<your Mac LAN IP>         # DevLink debug socket / DevLink 调试地址

python3 Scripts/export_original.py     # export from your Broforce install / 从你的 Broforce 导出
python3 Scripts/prepare_original.py    # build runtime + patch game assembly / 编译运行时并打补丁
python3 Scripts/build_ios.py           # Unity export + xcodebuild / Unity 导出并打包
```

Useful flags / 常用参数:
- `export_original.py --game <folder> --ripper <AssetRipper.GUI.Free> --force`
- `prepare_original.py --game <Broforce folder> --dotnet <dotnet> --name unity-dll`
- `build_ios.py --unity <Unity.app> --device <UDID> --xcode-only --skip-configure` (see `--help` / 详见 `--help`)
- `Scripts/vet.py --device <UDID> --send <cmd>` — DevLink device helper / DevLink 真机调试助手

- **EN**: `Scripts/build_ios.py` also adds the `NSLocalNetworkUsageDescription` and `CADisableMinimumFrameDurationOnPhone` Info.plist keys and patches the generated `UnityAppController+Rendering.mm` to request the display's maximum refresh rate (120 Hz ProMotion). `DevLink` dials `BROFORCE_MAC_HOST` (default `192.168.1.100:9997`).
- **中**：`Scripts/build_ios.py` 还会写入 `NSLocalNetworkUsageDescription` 与 `CADisableMinimumFrameDurationOnPhone` 两个 Info.plist 键，并给生成的 `UnityAppController+Rendering.mm` 打补丁以请求屏幕最高刷新率（120Hz ProMotion）。`DevLink` 会连接 `BROFORCE_MAC_HOST`（默认 `192.168.1.100:9997`）。
- **EN**: 120 Hz note: verified at 120 fps on iPhone 18 Pro Max (R43/R44). Unity 2017.4 may still cap at 60 fps on other/older devices; disable Low Power Mode and 设置→辅助功能→动态效果→限制帧速率 on the phone. The diagnostic line shows `tf=` (Application.targetFrameRate).
- **中**：120Hz 说明：iPhone 18 Pro Max 已实测 120fps（R43/R44）。Unity 2017.4 在其他/旧设备上可能仍被限制在 60；请关闭低电量模式与「设置→辅助功能→动态效果→限制帧速率」。调试红字里 `tf=` 是 `Application.targetFrameRate`。
- **EN**: The patched game assembly is IL2CPP-compiled at build time, so **rebuilding requires Unity** — you cannot hot-swap DLLs into an existing `.app`.
- **中**：游戏程序集在构建时由 IL2CPP 编译进原生二进制，**改代码后必须重新用 Unity 构建**，不能只替换 `.app` 里的 DLL。

---

## 5. GitHub / 开源说明

- **EN**: This repository is source-only and MIT-licensed. Do not upload game assets, extracted DLLs, Unity license files or compiled `.app` bundles. Device UDIDs / LAN IPs / Apple Team ID in `OPS_LOG.md` and `FINAL_HANDOFF.md` were redacted; personal build identifiers are read from environment variables.
- **中**：本仓库仅含源码，MIT 许可。请勿上传游戏资源、导出的 DLL、Unity 许可文件或成品 `.app`。`OPS_LOG.md`、`FINAL_HANDOFF.md` 中的设备 UDID、局域网 IP、Apple Team ID 已做脱敏；个人构建标识改为环境变量读取。
- **EN**: No warranty; use at your own risk. Game content remains the property of Free Lives / Devolver Digital.
- **中**：无任何担保，使用风险自负。游戏内容版权归 Free Lives / Devolver Digital 所有。

---

## 6. Known limitations / 已知限制

- **EN**: Multiplayer co-op is experimental (R44 verified: same level, P1/P2 visible and position-synced, host PID re-keying; reconnect and custom campaigns are not verified). Custom/workshop campaigns are not transferred between devices. Host leaving ends the session.
- **中**：联机合作为实验性（R44 已验证：同一关卡、P1/P2 可见且位置同步、房主 PID 重键；重连与自定义关卡未验证）。自定义/工坊关卡不会在设备间传输；房主退出即结束。
- **EN**: Bridge ropes were fixed in R43/R44 (world/effect atlases ≤256px are kept uncompressed RGBA32; 120Hz ProMotion verified at 120 fps on iPhone 18 Pro Max). Advanced cheat ideas (one-hit kill, damage/explosion/fire-rate multipliers, bullet penetration, speed multiplier, hazard immunity, terrain destruction, freeze/clear enemies, summon boss, rescue all, collision boxes, save editor, iron-man, custom difficulty, chaos mode, level editor) are **not implemented yet**.
- **中**：桥的绳索已在 R43/R44 修复（world/effects ≤256px 图集保持 RGBA32 不压缩；iPhone 18 Pro Max 实测 120Hz / 120fps）。进阶魔改（一击必杀、伤害/爆炸/射速倍率、子弹穿透、移速、免疫火焰酸液、地形不可破坏/炸平、冻结敌人/清屏/召唤 Boss、一键解救俘虏、碰撞盒、存档编辑、铁人模式、自定义难度、混乱模式、关卡编辑器）**尚未实现**。

---

## 7. Local-only assets / 本地自备资源

- **Font / 字体**: put a CJK TTF at `Port/fonts/UIUnicode.ttf` before `Scripts/prepare_original.py`. Without it the panel falls back to iOS system fonts (some glyphs may be missing). The bundled Arial Unicode MS font is **not** redistributable and is not in this repo.
  面板中文字体：把任意 CJK TTF 放到 `Port/fonts/UIUnicode.ttf`（执行 `prepare_original.py` 前）。没有它时面板会回退 iOS 系统字体（可能缺字）。Arial Unicode MS 不可再分发，不在仓库内。
- **Boss thumbnails / BOSS 缩略图**: `Port/bosses/*.png`（从你自己的游戏里截取）— git-ignored.
- **Game DLLs / 游戏 DLL**: `Tools/mp-server/lib/*.dll` — copy from your own copy of the game— git-ignored.

---

## 8. License / 许可

MIT — see `LICENSE`. Original port foundation © 2026 Gustavo Belmante Ribeiro; this edition © 2026 Yi Fei. Broforce is © Free Lives / Devolver Digital. This is a fan project, not affiliated with or endorsed by them.
MIT 许可，详见 `LICENSE`。原移植基础 © 2026 Gustavo Belmante Ribeiro；本版 © 2026 Yi Fei。Broforce 版权归 Free Lives / Devolver Digital 所有；本项目为爱好者移植，与官方无关。
