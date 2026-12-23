# 联机

> 适用范围：选择联机路线、排查联机启动失败，或修改联机启动、会话检测与文件会话还原逻辑。
> 最近核对：2026-12-23，联机服务、宿主、联机页面与内核环境变量会话实现。

## 机制与边界

联机用会话 AppID 启动已入库游戏，让游戏进程和 Steam 客户端内部按该身份使用对应的大厅、邀请与 P2P 通道。默认身份为 Spacewar（480），也可自定义协议 AppID；对端必须一致，否则互相看不到房间。三条路线只改本机身份与客户端判断，不改服务端校验和账号所有权，能否建房或加入仍受游戏自身校验、反作弊与 Steam 服务端影响，启动成功不等于联机可用。

前置条件是 Steam 在线登录、内核 DLL 已部署、目标 AppID 已入库（Lua 有 `addappid`）。宿主与文件会话还要求能按 AppID 启发式定位到已安装游戏主程序，不能手动指定 exe。GUI 不检查内核与入库状态，缺失时仍可能报启动成功但效果不成立。

联机与免 Steam 部署互斥：模拟器替换 `steam_api*.dll` 后游戏不再连接真实 Steam，三条路线都失效，需要先一键还原；GUI 不检测这层冲突。

## 三条路线

| 路线 | 做法 | 限制 |
|---|---|---|
| 命令行会话 | `steam.exe -applaunch <游戏 AppID> -onlinefix=<协议 AppID>`，内核解析 `-onlinefix` | 界面说明要求先安装 Spacewar；「查询」只查游戏名 |
| 宿主会话 | 写会话请求，经 `steam://rungameid/<快捷方式 CGameID>` 让 Steam 拉起 `OnlineHost.exe`，再由宿主拉起游戏 | 需把 `OnlineHost.exe` 登记为 Steam 非 Steam 游戏才有叠加层；未登记回退 CreateProcess，无叠加层并提示 |
| 文件会话 | 启动链同宿主会话，另写游戏 exe 同目录的 `steam_appid.txt`，退出按台账还原 | 同宿主会话；文件写入失败即不启动 |

## 会话身份与内核分工

协议 AppID 为十进制非 0 uint32，非法输入直接拒绝启动。路线、是否自定义及自定义值记在应用配置 `Views` 分组。运行状态取「存在命令行含 `-onlinefix` 的进程」或「存在 `OnlineHost` 进程」，联机页每 2 秒刷新；运行中禁用启动、启用停止。

GUI 只负责启动链、进程环境与文件台账，身份一致化由内核完成。命令行路由由内核在 `SpawnProcess` 捕获 `-onlinefix` 建立，会话绑定游戏进程并在其退出时清空；参数无法解析为有效 uint32 时回落 480，同一时间只有一份状态。宿主与文件会话由宿主设置 `SteamAppId`、`SteamGameId`、`SteamOverlayGameId` 为协议 AppID；内核在管道握手时读取进程环境，配置 `[onlinefix] env_session` 默认开启（GUI 不写该键），开启时仅对 Lua 已配置且身份不同的会话管道，把客户端内部 AppID 换为协议 AppID。改为 `false` 仅供排查，使环境变量路径失效，命令行路线不受影响。

## 启动与还原

命令行会话由 `OnlineFixService.StartAsync` 检查 Steam 路径与进程后启动，等待游戏进程出现约 15 秒；超时仍返回成功并注明未检测到联机进程，成功提示不能证明游戏已启动。进程识别靠读取其他进程 PEB 中的命令行；停止时结束所有命令行含 `-onlinefix` 的进程。

宿主与文件会话由 `StartViaHost` 先在 `userdata\<账号>\config\shortcuts.vdf` 中查找 `Exe` 指向 `<程序目录>\OnlineHost.exe` 的非 Steam 快捷方式。程序不自动创建或修正快捷方式，换机器或路径不一致时会回退。找到快捷方式时，GUI 先写一次性请求 `%LOCALAPPDATA%\OSTGUI\session-request.txt`（游戏 exe、协议 AppID、是否文件会话），再打开 `steam://rungameid/<CGameID>`（`(快捷方式 AppId << 32) | (2 << 24)`）。写请求失败或 AppID 无效则返回失败；请求发出后 GUI 立即报成功，不等待宿主或游戏。宿主读取请求后即删除，故请求只能消费一次且优先于命令行参数；无请求也无参数时记日志并退出。

回退路径由 GUI 直接启动 `OnlineHost.exe`：等待约 0.5 秒确认未立即退出，再按退出码提示参数、路径或启动失败，未映射的退出码提示宿主异常并怀疑发布缺少 `OnlineHost.dll`；文件会话还会轮询 `steam_appid.txt` 最多约 1.5 秒确认写入成功。

宿主设置身份环境变量与 `SteamClientLaunch=1`，尽力用游戏目录自带的 `steam_api*.dll` 以会话身份初始化 Steam（失败只写日志并继续），再启动游戏并等待退出。按源码注释与界面说明，叠加层只对 Steam 自己拉起的进程树生效，本次未复测。宿主只等待直接启动的进程：若 exe 是启动器、另起游戏后很快退出，宿主会提前退出并提前还原文件会话。

文件会话先读 `<游戏 exe 目录>\steam_appid.txt` 的原状态，把还原台账写入 `%LOCALAPPDATA%\OSTGUI\appid-changer.txt`（游戏目录、原本有无文件、原内容），再写入协议 AppID；读写失败时回滚、记日志且不启动游戏。退出或启动失败时在 `finally` 中还原（原本无文件则删除，否则写回），只有文件操作成功才删台账。启动 GUI 时 `RestoreAppIdFileLeftover` 在创建服务容器后、加载配置前补还原，且只在没有 `OnlineHost` 进程运行时执行；宿主卡死时不会补还原，需先结束宿主。

## 检测与停止

命令行视图只结束命令行含 `-onlinefix` 的进程。宿主会话由「其他」视图的 `StopViaHost` 处理：没有 `OnlineHost` 时直接失败；游戏进程取宿主的子孙进程、命令行含 `-onlinefix` 的进程、宿主命令行最后一个带引号 `.exe` 的同名进程三路并集，去掉宿主后先结束游戏，再等待每个宿主约 3 秒自行收尾，超时强杀。

## 失败表现与排查

Steam 未运行、路径未设置或 `steam.exe` 不存在时在启动前返回失败。宿主异常、文件写入/还原失败、自注册失败只写在 `%LOCALAPPDATA%\OSTGUI\logs\onlinehost.log`，含会话头、路径、结果码与错误串。由 Steam 拉起时界面成功只代表请求已写出；「联机点了没反应」先查该日志是否有对应会话，以及结果是否为无 Steam 客户端或未登录。

## 依据与验证

本次核对入口：[OnlineFixService.cs](../../../main/Services/OnlineFixService.cs)、[OnlineHost/Program.cs](../../../OnlineHost/Program.cs)、[OnlineViewModel.cs](../../../main/ViewModels/OnlineViewModel.cs)；内核侧参照 [Hooks_Misc.cpp](../../../../ZSteamTool/src/Hook/Hooks_Misc.cpp) 与 [Config.h](../../../../ZSteamTool/src/Utils/Config/Config.h)。

联机没有自动化测试；本次未实机验证。`build-aot.bat` 会无参数运行 `OnlineHost.exe` 并要求退出码为 2 或 6，只验证宿主产物可用，不验证联机效果。手工验证范围见[开发与验证](../testing.md)，用户步骤见[05 · 联机](../../guide/05-联机.md)。

## 未确认与边界

- 叠加层依赖 Steam 拉起进程树的结论来自源码注释与界面说明，未复测。
- 由 Steam 拉起宿主是异步路径，宿主找不到 exe、写文件失败或初始化失败时 GUI 仍可能提示成功，需查 `onlinehost.log`。
- 部分游戏启动时会校验客户端报告的 AppID 是否等于自身，套用会话身份可能直接退出且无提示，应从 Steam 正常启动；此为既有现象，未复测。
- 「只允许一个会话」由内核单份状态、界面检测与启动禁用共同保证；外部另起的会话不会被界面拦截。
- 文件会话在有 `OnlineHost` 进程时不会补还原；宿主卡死残留的 `steam_appid.txt` 需先结束宿主再重启 GUI 或手工恢复。
- 宿主设置的 `SteamClientLaunch=1` 作用未确认；`OnlineFixService` 中按环境变量寻找停止目标的注释与实现不一致，实际取命令行含 `-onlinefix` 的进程。
