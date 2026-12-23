# Denuvo 与授权

> 适用范围：使用或修改 `.ost` 授权导入导出、D 加密身份模式读写，或排查票据提取与授权导入问题。
> 最近核对：2026-12-23，授权文件、票据提取、注册表写入、身份模式读写与内核授权相关实现。

## 职责划分

GUI 负责经 Steam 客户端提取当前账号的 AppTicket 与 ETicket 并写成 `.ost`，解析、校验、预览并导入 `.ost`，把票据写入注册表凭据库，以及读写内核配置的 `[denuvo] mode`。GUI 不校验票据真伪、不参与运行时的许可判定，也不会生成或刷新真实票据。

Steam 与 Valve 服务端签发、校验票据并判定所有权；内核决定是否接管某个 App 的许可判定、返回哪个 SteamID 及窗口内外的票源，还会在授权窗口结束等时机自动回写验证过的票据与身份。GUI 不读取这些内部状态，也没有内核 DLL 的安装、注入、更新或卸载入口，只读内核状态和配置文件。

## `.ost` 授权文件

`.ost` 是明文、无签名的 JSON，字段为：`Format` 固定 `OST-AUTH`，`Version` 固定 `1`，`AppId`，`Source`（导出时的账号显示名，取 PersonaName、其次 AccountName，否则「本地账号」），`CreatedAt`、`ExpiresAt`（本地时间，导出时按 ETicket 约 30 分钟有效期计算），`AppTicket` 与 `ETicket`（小写十六进制，可只填一张），`UseCount`（仅记录导入次数），`ExporterVersion`（GUI 版本）。

解析只校验 JSON 可解析、格式标识与版本匹配、AppID 非空、至少一张票非空；不校验十六进制是否合法、票据与 AppID 或账号是否对应。`ExpiresAt` 只是导出时写入的本地时间，`IsExpired` 在读取时计算，手改文件或系统时间即可改变；过期导入只弹确认框，不强制阻止。

## 导出授权

在「Denuvo」页「导入/导出授权」分段填 AppID，点「导出授权」后先确认「使用正版账号导出」，再经短命子进程 `OSTGUI.exe --extract-ticket` 提取：子进程加载 Steam 的 `steamclient64.dll`，以当前登录账号连接客户端，先请求加密票、再读取所有权票，超时约 15 秒，失败原因随结果返回；提取成功后才弹保存对话框并写 `.ost`，写文件先用临时文件再覆盖，失败会清掉空的占位文件。提取放在子进程，避免主进程加载 `steamclient64.dll` 被 Steam 当作游戏进程。提取使用注册表 `HKCU\Software\Valve\Steam` 的 `SteamPath`，不是 GUI 设置中的自定义路径；需要 Steam 在线并登录真正拥有该游戏的账号。

导出前必须先在游戏库对目标条目「更多 → 禁用解锁」，把 `<AppId>.lua` 改名为 `.lua.disabled`。不改名时，内核仍可能接管该 App 的票据请求，提取可能照常成功，但导出的 AppTicket 可能是被替换或伪造的票，而不是 Valve 给当前账号的原生票；GUI 不自动禁用、恢复或检测 Lua 状态，完成后需手动启用。

## 导入授权

点「选择文件」后先解析并预览 AppID、来源、时间、状态、使用次数与版本，失败会清空选择；合法文件才启用「Go」。点「Go」后按顺序处理：

1. 已过期时只弹确认框，可仍要导入或取消。
2. 读对应 Lua（含 `.lua.disabled`）检查是否有主 AppID 的 `addappid`。未入库时弹「游戏尚未入库」：可选补全入库、仅导入授权或取消。补全只写主 AppID 与全部 DLC 的 `addappid`，不含清单、密钥、令牌；若该 App 只有禁用态 Lua，内容写回禁用文件，不会自动启用。
3. 写 `HKCU\Software\Valve\Steam\Apps\<AppId>` 的 `AppTicket`、`ETicket` 二进制值，不写 `SteamID`；写入失败则中止。
4. 把 `UseCount` 加一并尝试回写 `.ost`，回写失败不影响导入；成功后提示，未入库且未补全时提示授权可能不生效。

导入只是把票放进内核读取的凭据库，实际生效取决于该 App 是否在 Lua 管辖范围内及内核实现。对未入库 App，内核不会按 Lua 配置接管其授权流程，所以界面才提供补全；补全只解决入库标记，不保证通过验证。部分 DLC 同样受 D 加密保护，一份 `.ost` 只带一个 AppID 的票，缺 DLC 授权时 DLC 可能无法解锁或启动失败。

## 身份模式

身份模式只来自 `<Steam>\opensteamtool.toml` 的 `[denuvo] mode`，不写进 GUI 配置。入口在设置页「游戏与入库」分组的「D 加密身份模式」，普通模式对应 `normal`，兼容模式对应 `compat`；进入设置页时从文件回读。`SteamDllService.GetDenuvoMode` 在缺文件、缺键或值非法时返回默认 `normal`；`SetDenuvoMode` 只接受这两个值，写入时保留其余内容、注释和换行风格，只改 `[denuvo]` 段的第一条 `mode` 行，缺段或键时追加，非法值拒绝且不改文件。保存后由内核的 `ConfigFileWatcher` 热重载，无需重启 Steam。

| 模式 | `GetSteamID` 伪装范围 | 授权窗口外票源 | 用户数据影响 |
|---|---|---|---|
| `normal`（默认） | 仅授权握手窗口内 | 用当前登录账号的供体票换目标 AppID | 存档、云存档、设置等按 SteamID 派生的数据留在当前账号 |
| `compat` | 整场会话 | 优先凭据库里的票，缺才伪造 | 整场以出票账号身份运行，相关用户数据归出票账号 |

`compat` 主要供授权窗口外仍复验 SteamID 的严格游戏使用，代价是用户数据绑定出票账号；一般游戏保留 `normal`。ETicket 内的 SteamID 由 Valve 加密签名，内核只能整体替换票据，不能修改其中身份。

## 依据与验证

本次核对入口：[OstFileService.cs](../../../main/Services/OstFileService.cs)、[TicketService.cs](../../../main/Services/TicketService.cs)、[SteamTicketExtractor.cs](../../../main/Services/SteamTicketExtractor.cs)、[DenuvoViewModel.cs](../../../main/ViewModels/DenuvoViewModel.cs)、[SteamDllService.cs](../../../main/Services/SteamDllService.cs)、[App.xaml.cs](../../../main/App.xaml.cs)；内核侧参照 [Hooks_IPC_ISteamUser.cpp](../../../../ZSteamTool/src/Hook/Hooks_IPC_ISteamUser.cpp)、[AppTicket.cpp](../../../../ZSteamTool/src/Utils/Tickets/AppTicket.cpp)、[DenuvoAuth.cpp](../../../../ZSteamTool/src/Pipe/Features/DenuvoAuth/DenuvoAuth.cpp)。

`--trainer-selftest` 会运行 `OstFileService.SelfCheck`（导出与失败清理）与 `SteamDllService.SelfCheck`（配置读写保留其他段与注释、拒绝非法值），但后者不含 `SetDenuvoMode` 的往返用例。真实提取、导入、补全与模式效果没有自动化测试，需要真实账号与游戏；本次未实机验证。手工验证见[开发与验证](../testing.md)，用户说明见[07 · 设置](../../guide/07-设置.md)。

## 未确认与边界

- ETicket 约 30 分钟时效、设备 token 存在时不重复验票、`88500012` 与过期票据相关、`88500005` 属反篡改或滥用处罚等说法来自既有分析与经验；本次仅核对代码，未抓包或复现。导入成功不表示游戏能通过验证。
- 非正版或无有效许可的账号提取时可能拿到本地缓存票；GUI 只做提示，不校验账号是否真的拥有游戏。
- `SteamID` 不由 GUI 导入写入，由内核在有效许可或授权流程中回写；票据能否被取用还取决于 AppID 是否在 Lua 管辖内。
- `TicketService` 对非法十六进制只跳过对应值、不报错，可能出现「导入成功」但实际未写入该值。
- 未入库补全只写 `addappid`，不带清单、密钥、令牌；原文件仅禁用态时补全后仍不启用。导入新票后运行中的游戏通常要重启或重新验票才会读取，本次未实测。
- `compat` 的存档归属变化未在真实 D 加密游戏上复测；页面提示的「每 24 小时最多激活 5 台设备」「更新游戏后需重新授权」为既有说明，当前是否仍适用未复测。
