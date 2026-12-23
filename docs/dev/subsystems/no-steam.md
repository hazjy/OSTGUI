# 免 Steam 部署

> 适用范围：使用、修改或排查免 Steam 部署、免育碧部署与一键还原。
> 最近核对：2026-12-23，`NoSteamLauncher`、免 Steam 页面、还原与免育碧部署。

## 机制与边界

免 Steam 部署把游戏目录改造成不依赖 Steam 客户端启动的形态：可选移除 EXE 的 SteamStub 壳，用 Goldberg 模拟器替换 `steam_api*.dll`，写入 `steam_settings` 配置，并可选部署 SteamAPICheckBypass；原 EXE、DLL 备份为 `.bak`，这是一键还原的唯一依据。部署只改部署根内文件，不改 Steam 与内核；与联机互斥，联机前先还原。第三方组件与许可见 [THIRD-PARTY-NOTICES.md](../../../THIRD-PARTY-NOTICES.md)。

界面在「模拟器」页「免Steam」分段：选择游戏 exe 与 AppID，在「部署选项」「更多配置」中设置参数后开始部署。选项保存在 `config.json` 的 `NoSteam` 分组，先写内存，退出落盘。

## 部署流程

部署根由 `GameRootResolver` 解析：从 exe 目录向上最多三层，命中含 `Engine\Binaries\ThirdParty\Steamworks` 的目录即作为根（UE 布局的 EXE 与 `steam_api64.dll` 不同枝），遇盘根或 `steamapps\common` 停止，否则用 exe 所在目录。部署与还原共用同一套解析。

1. 先备份原 EXE 为 `.bak`；已有 `.bak` 则保留不覆盖，因此二次部署不会用已脱壳的 EXE 覆盖唯一原件，重新捕获需先删除旧 `.bak`。
2. Steamless 脱壳可跳过。Steamless 从 exe 目录的 `Plugins` 读取插件：目标目录若已有 `Steamless.API.dll` 与 `Steamless.Unpacker.Variant*.dll`，视为上次脱壳产物可清理；否则视为游戏自带目录，先改名为 `Plugins.ostgui-bak`（重名加时间戳）暂存，结束时改回；暂存失败立即中止且不动该目录。退出码为 0 且识别到壳与解包产物时替换原 EXE；明确报告无壳或无法解包时视为非致命并继续；其他失败或超时按致命错误中止。整个部署不是事务，后续步骤失败不会自动回滚。
3. Goldberg 模拟器部署可跳过。模板 x86/x64 DLL 缺失时直接失败；在部署根递归找到 `steam_api.dll`、`steam_api64.dll` 所在目录，找不到时以部署根为目标。某 DLL 首次替换时改名为 `.bak` 并复制模板；`.bak` 已存在且目标也在则跳过，目标缺失则从模板补回。每个目标目录旁写入或更新 `steam_settings`（AppID、账号、语言、DLC、离线与网络配置）；首次备份替换时还会尝试从原 DLL 提取接口名写入 `steam_interfaces.txt`，提取不到不阻断。未指定账号或语言时用 Goldberg 与 `english`。
4. SteamAPICheckBypass 默认关闭，仅在未跳过 GBE 时部署，失败只记日志、不改变部署成功结果。部署根顶层已有 `winmm.dll`、`version.dll` 或 `winhttp.dll` 时跳过；否则按 exe 位数把 Bypass DLL 复制为 `winmm.dll`，并生成 `SteamAPICheckBypass.json`（对存在 `.bak` 的文件写重定向，隐藏 `steam_settings`）。

当前白名单模式不生效：`GBEDeploymentService.DeployAsync` 固定以 `unlock_all=1` 生成 `configs.app.ini`，界面的「仅解锁白名单」只影响是否传入 DLC 列表，不能阻止全解锁。

部署所需资源嵌在 `NoSteamLauncher` 程序集内，`NoSteamLauncherService` 解压到 `%TEMP%\OSTGUI_NoSteamLauncher\<版本>\Resources` 及同级 `Plugins`。关键文件缺失会重新解压，仍缺则报错并提示杀毒软件拦截；还原不经过资源解压。

## 一键还原

`NoSteamLauncherService.Restore` 调用 `GBEDeploymentService.Restore`，按同一部署根在游戏目录内执行：

1. 若存在 `SteamAPICheckBypass.json`，递归删除所有 `version.dll`、`winmm.dll`、`winhttp.dll`，不校验文件来源。
2. 递归删除 `steam_interfaces.txt`、`local_save.txt`、`SteamAPICheckBypass.json`。
3. 递归把所有 `*.bak` 去后缀覆盖改名回目标文件，游戏自带的 `.bak` 也会被改回。
4. 递归删除所有 `steam_settings` 目录。

每个文件操作最多重试 4 次、间隔 250 毫秒，单项失败不阻断其余项；结束后复查 `*.bak`、JSON 与 `steam_settings` 残留，有则追加失败。`Success` 仅在无失败时为真；无残留时返回「未发现模拟器残留（可能已还原）」。删除 `steam_settings` 前会读取其中的 `steam_appid.txt`，若 `%APPDATA%\GSE Saves\<AppID>` 存在只提示路径、不删除存档；游戏根目录的 `steam_appid.txt` 不在还原范围，属于文件会话台账。游戏或占用文件的程序在运行时会还原失败并提示关闭后重试。

## 免育碧（实验性）

同一页的「免育碧（实验性）」分段只替换检测到的单个 R2 loader，候选名为 `upc_r2_loader64.dll`、`uplay_r2_loader64.dll`、`uplaypc_r2_loader64.dll`，探测游戏目录及 `*_Data\Plugins\x86_64`。内嵌的 `upc_r2_loader64.dll` 首次使用时解压到 `%TEMP%\OSTGUI_Ubisoft\<版本>\`；部署时备份原 loader 为 `.bak`，用内嵌 R2 DLL 覆盖原路径并保留原文件名，再写默认 `uplay_r2.ini`（Goldberg 账号、`SaveType=0`、空 `[DLC]`、`en-US` 等，无界面配置）。

还原时重新探测 loader：有 `.bak` 就换回原 loader，并删除 `uplay_r2.ini`；`.bak` 不存在时当前 loader 未恢复，但仍会删 ini 并提示成功。该功能只覆盖单 loader，多组件 UC 栈、R1、`dbdata`、`token.ini`、DLC 解锁等未实现；页面称 D 加密游戏需先在正版环境激活一次，当前实现未覆盖相关配置，该功能为实验性且挂起。

## 依据与验证

本次核对入口：[NoSteamLaunchOrchestrator.cs](../../../NoSteamLauncher/Services/NoSteamLaunchOrchestrator.cs)、[SteamlessService.cs](../../../NoSteamLauncher/Services/SteamlessService.cs)、[GBEDeploymentService.cs](../../../NoSteamLauncher/Services/GBEDeploymentService.cs)、[GameRootResolver.cs](../../../NoSteamLauncher/Services/GameRootResolver.cs)、[NoSteamLauncherService.cs](../../../main/Services/NoSteamLauncherService.cs)、[NoSteamViewModel.cs](../../../main/ViewModels/NoSteamViewModel.cs)与 [UbisoftDeploymentService.cs](../../../main/Services/UbisoftDeploymentService.cs)。

部署、还原与免育碧没有自动化测试；本次只做源码核对，未执行真实部署或还原，也未修改任何游戏目录。验证需在隔离测试目录走完整部署与还原并核对产物与 `.bak`。手工验证范围见[开发与验证](../testing.md)，用户步骤见[04 · 免Steam部署](../../guide/04-免Steam部署.md)。

## 未确认与边界

- 白名单模式与界面选项不一致：`UnlockAllDlc` 在 `GenerateAppConfig` 调用处被固定为真，实际始终全解锁；这是源码与界面语义的偏差，未做游戏内效果验证。
- `steam_interfaces.txt` 是在每个首次备份替换的 DLL 旁都尝试生成，不只针对老 SDK；能否产出取决于原 DLL 中能否匹配到接口名。
- 还原第三步作用于全部 `*.bak`，第一步在存在 Bypass JSON 时删除全部同名劫持 DLL，不判断是否本项目部署；还原可能改动游戏自带或用户放置的文件。
- Bypass 仅在目标目录没有同名 DLL 时部署；若部署失败或游戏自带 `winmm`、反作弊、完整性校验，部署仍可能报成功但功能不生效或冲突。
- 部署不是事务：中途失败不会自动回滚；脱壳暂存目录若因中断未还原，还原流程不会处理 `Plugins.ostgui-bak*`，需手工改回。
- 已有 `.bak` 不会随当前文件更新；替换过 EXE/DLL 后再部署，还原得到的仍是更早的备份。
- 免育碧 `.bak` 不存在时还原并不真正恢复 loader 却报成功；D 加密育碧游戏、UC 多组件栈与令牌相关路径未验证。
- 页面说明中「步骤都完成」不等于游戏可运行；杀软隔离、游戏保护、反作弊或 SteamStub 识别差异仍可能导致部署成功但启动失败。
