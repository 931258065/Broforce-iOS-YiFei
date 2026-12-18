# Broforce iOS Port — by Yi Fei / 圆形武装 iOS 移植版（Yi Fei）

**iOS PORT BY YI FEI** — port / 移植：Yi Fei

---

**English** — A personal, non-commercial iOS port of the Windows game **Broforce** (Unity 2017.4.7f1 build).

- Asset export: AssetRipper (from your own copy)
- Assembly patches: Mono.Cecil (`Port/patcher`)
- Injected runtime: `Port/runtime` (touch controls, mod panel, LAN multiplayer, cheats, diagnostics)
- Build: `python3 Scripts/prepare_original.py && python3 Scripts/build_ios.py` (personal IDs via env vars — see `README.md`)
- Install: `python3 -m pymobiledevice3 apps install <app> --udid $BROFORCE_UDID`
- Multiplayer: `Port/runtime/NetDirect.cs` / `LanDiscovery.cs` (LAN peer-to-peer, no server; experimental — see `FINAL_HANDOFF.md`)
- Log: `OPS_LOG.md`, handover: `FINAL_HANDOFF.md`, full feature list: `README.md`
- Broforce is © Free Lives / Devolver Digital. This project is for personal use only and does not distribute game content. Source code is MIT-licensed; see `LICENSE` / `NOTICE`.

---

**中文** — Windows 版 **Broforce**（Unity 2017.4.7f1 构建）到 iOS 的个人非商业移植工程。

- 资产导出：AssetRipper（从你自己的游戏导出）
- 程序集补丁：Mono.Cecil（`Port/patcher`）
- 注入运行时：`Port/runtime`（触屏操作、魔改面板、局域网联机、作弊、诊断）
- 构建：`python3 Scripts/prepare_original.py && python3 Scripts/build_ios.py`（个人标识通过环境变量传入，见 `README.md`）
- 安装：`python3 -m pymobiledevice3 apps install <app> --udid $BROFORCE_UDID`
- 联机：`Port/runtime/NetDirect.cs` / `LanDiscovery.cs`（局域网直连，无需服务器；实验性，见 `FINAL_HANDOFF.md`）
- 日志：`OPS_LOG.md`，交接：`FINAL_HANDOFF.md`，完整功能：`README.md`
- Broforce 版权归 Free Lives / Devolver Digital 所有；本工程仅用于个人使用，不分发游戏内容。源码为 MIT 许可，见 `LICENSE` / `NOTICE`。
