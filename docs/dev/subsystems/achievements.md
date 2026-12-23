# 成就

> 适用范围：理解成就读取、编辑、本地留底与写入 Steam 的流程，或修改成就页、成就子进程与本地存储。
> 最近核对：2026-12-23，成就页与子进程、schema 与留底存储、内核 UserStats 处理。

## 机制与边界

成就页按 AppID 展示成就定义与勾选状态。定义只从 Steam 本地 schema 缓存解析，状态来自本地留底；勾选、全部解锁、全部锁定立即写本地留底，点「保存到 Steam」才经短命子进程调用 Steam 客户端 `ISteamUserStats013` 写入；「从 Steam 读取」同样走子进程。保存、读取及正版列表查询需要 Steam 运行；只改本地留底不要求，但本地须有该 AppID 的 schema。游玩时长不在本功能内。

对已在 Lua 配置且内核仍按入库游戏处理的 AppID，内核会接管 UserStats 流量：151/818 请求把 SteamID 换成配置的统计账号（151 带非空 `sha_schema` 时跳过）；147 回包清空 `stats`、置 OK 且不回填；819 回包清空 `stats` 与 `achievement_blocks` 并置 OK，只有 `[cloud] enabled` 且加载了用户自备的 `cloud_redirect.dll` 时才回填 CloudRedirect 成就块，否则为空。因此 Steam 侧可能显示为空或来自 CloudRedirect，并非本地留底丢失；`[cloud]` 默认关闭，本仓库不附带该 DLL。GUI 不依赖这些回包渲染，本地留底仍可见可编辑；正版拥有且未被 Lua 接管的游戏不受影响。

## 列表、缓存与定义

lua 档来自 `LibraryScanner`（AppID 以 lua 文件名数字为准）；正版档仅在 Steam 运行时加载：取 `appinfo.vdf` 中 `Game`、`Demo`、`Mod` 类型并排除 Lua 涉及的 AppID，加上未收录的已安装 appmanifest，再由 `--stats-owned` 子进程经 `ISteamApps008.IsSubscribedApp` 判定。两个来源由复选框控制并记入 `Views`，合并去重。

列表缓存为 `%LOCALAPPDATA%\OSTGUI\cache\achievement-list.json`，记录 Lua 目录与 `appinfo.vdf` 的指纹及两档条目。指纹一致时直接铺列表，不扫描也不起 `--stats-owned`；正版拥有集合不参与失效，只有刷新或指纹变化才重查。Steam 未运行时不查正版档，也不写空正版列表。

`SteamStatsSchema` 只读 `<Steam>\appcache\stats\UserGameStatsSchema_<AppId>.bin`，不联网取定义；遍历带 `bits` 的组，重名取首次，最多 4096 条；显示名与描述优先中文、英文、再退首个非空；`hidden` 为 1 记为隐藏。失败码 `E1` 为文件不存在，`E2` 为解析失败或超限，`E3` 为没有成就条目；失败时右侧提示错误码且不列成就，本地留底也不显示。本地缺文件时需先让 Steam 客户端缓存，页面没有下载或生成 schema 的功能。

## 本地留底与编辑

每个 AppID 一份 `%LOCALAPPDATA%\OSTGUI\achievements\<AppId>.json`，字段为 `SchemaVersion`、`AppId`、`SteamId`（最近写入账号，仅记录）、`UpdatedAt`、`Source`（`local`/`steam`，`import` 预留）与 `Achievements`（`Name`、`Achieved`、`UnlockTime`）。保存先写临时文件再覆盖；读取失败时原文件改名 `.json.bad` 留证并按无留底处理。

选中游戏并读到 schema 后，行由定义生成、状态用同名留底填充；单条勾选、全部解锁与全部锁定都会立即整份写回（`Source=local`）。`UnlockTime` 只读，本地编辑不修改也不提交它，只有从 Steam 读回或写入后由客户端返回的值才带时间。行过滤只影响显示，保存与批量操作作用于全部行。

## 通过 Steam 读写

`SteamStatsService` 启动同 exe 短命子进程，经 `%TEMP%` 下 JSON 文件交换输入输出，不读子进程标准输出。模式有 `--stats-dump`、`--stats-apply`、`--stats-owned` 与 `--stats-schema-dump`（离线解析 schema，不连 Steam）。父子进程用信号量保证同时只跑一个成就子进程，超时 30 秒结束进程树；子进程开工前写占位结果，原生越界退出时父进程得到「子进程未完成」并补退出码提示。

子进程通过 `main/SteamApi`（SAM.API 封装）设置 `SteamAppId`、连接当前登录用户并调用 `ISteamUserStats013`。要求独立进程的原因：`SteamAppId` 须在首次加载 `steamclient64.dll` 前设定、一个进程只能锁一个 AppID，加载客户端的进程会被 Steam 当成游戏进程。

读取（`--stats-dump`）先用 `GetAchievementAndUnlockTime` 直接读客户端已加载状态，只要已有任一解锁就直接返回，不再 `RequestUserStats`；否则请求并等待回调至多约 15 秒再回读。写入（`--stats-apply`）总是先 `RequestUserStats` 并等待回调，再逐条 `SetAchievement`/`ClearAchievement`，`StoreStats` 后回读。`SetAchievement` 只有解锁与回锁两态，因此不能自定义解锁时间；时间以客户端回读为准。

`StatsChildResult` 中，`Ok=true` 只表示子进程走完 schema 加载、连接与读写流程；`Failed` 是设置失败条数，`ReadOk` 是回读成功条数，`Warning` 汇总请求失败、回调超时与 `StoreStats` 失败。保存到 Steam 时每次提交全部行：`Ok` 且 `ReadOk>0` 才用回传覆盖界面并写回留底（`Source=steam`）；`Failed>0` 报未全部写入，否则按 `Warning` 提示或报成功；`Ok` 真但 `ReadOk==0` 时保存不覆盖界面与留底。

从 Steam 读取时，只要 `Ok` 为真，界面就先把回传状态合并到当前行、重置基线并写回留底，之后才检查 `ReadOk`。`ReadOk==0` 会弹「Steam 客户端中无该游戏的成就数据，已保留本地留底」并返回，但 `ReadAll` 对读取失败的成就也会生成未解锁、时间 0 的记录，所以合并步骤可能已把对应行改为未解锁并写入留底。即警告文案与实现不一致：合并应改到判断 `ReadOk` 之后，读取前如需保底先复制留底。

## 依据与验证

入口：[AchievementViewModel.cs](../../../main/ViewModels/AchievementViewModel.cs)、[AchievementStore.cs](../../../main/Services/AchievementStore.cs)、[AchievementListCache.cs](../../../main/Services/AchievementListCache.cs)、[SteamStatsService.cs](../../../main/Services/SteamStatsService.cs)、[SteamStatsChild.cs](../../../main/Services/SteamStatsChild.cs)、[SteamStatsSchema.cs](../../../main/Services/SteamStatsSchema.cs)；内核侧参照 [Hooks_NetPacket.cpp](../../../../ZSteamTool/src/Hook/Hooks_NetPacket.cpp)。

`--trainer-selftest` 只有 `AchievementListCache.SelfCheck` 覆盖缓存序列化与失效判定；schema 解析、留底、子进程与界面无自动化测试。本次未连 Steam 实测；`--stats-schema-dump` 可在不启动 Steam 时检查本机 schema。手工验证见[开发与验证](../testing.md)，用户说明见[06 · 成就与修改器](../../guide/06-成就与修改器.md)。

## 未确认与边界

- 147/819 清空与 CloudRedirect 回填来自源码阅读，未抓包复测；CloudRedirect 依赖用户自备 DLL 与其支持的游戏，本仓库不保证。
- 保存到 Steam 只表示提交给当前客户端并回读；服务端保留与之后是否显示未验证，入库游戏再次显示仍可能被清空。排障看 `Failed`、`Warning`、`ReadOk` 与 `StatsReady`，不能只看 `Ok`。
- 「从 Steam 读取」在 `ReadOk==0` 时可能已覆盖本地留底，提示文案与实现不一致；此结论来自源码，未在客户端无成就数据的场景实测。
- 留底按 AppID 单文件保存，不按账号分开；切号后保存会覆盖同一份留底。不保证兼容未来客户端格式。
- 本地编辑不修改 `UnlockTime`，从 Steam 读取回传的解锁时间会覆盖界面和留底。读取在客户端已有任一解锁时短路；全未解锁时会触发一次 `RequestUserStats`，响应仍受内核处理影响。
- 子进程依赖原生封装，客户端接口变化或异常可能使其崩溃，此时只得到「子进程未完成」及退出码提示，不会保存部分结果。
