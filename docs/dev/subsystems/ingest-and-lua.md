# 搜索入库与 Lua

> 适用范围：搜索入库、入库选项、Lua 生成与固定版本预写、取消和失败边界。
> 最近核对：2026-12-23，`SearchViewModel`、`ManifestDownloadService`、`LuaBuilder`、`LuaConfigService` 与内核 Lua 解析入口。

## 入口与搜索

搜索入库从 `SearchPage` 和 `SearchViewModel` 进入，游戏数据由 `GameSearchService`、`SteamSearchProvider` 与 `SteamGameInfoService` 提供，清单相关实现见[清单、密钥与请求码源](manifests-and-sources.md)。用户操作见[02-入库](../../guide/02-入库.md)，库页操作见[游戏库与创意工坊](library-and-workshop.md)。

`SearchViewModel.SearchAsync` 先解析 Steam 商店链接或数字 AppID，其余按名称搜索。名称搜索依次尝试官方 storesearch、商店搜索页和关键词接口，均带 `cc=us`，无结果且查询为数字时再按 AppID 查询；按 AppID 查询只走名称缓存和官方 `appdetails`，没有备用源。搜索命中不代表能入库。

搜索页三个勾选对应 `InstallConfig` 的 `AddAllDlc`、`FixedVersion`、`DownloadManifest`，默认值以该模型为准。`DownloadManifest` 决定是否尝试预下载清单；`AddAllDlc` 让 `LuaBuilder` 查询 SteamCMD 的 DLC 列表并写入新 DLC；`FixedVersion` 只让生成的 Lua 预写注释形式的固定版本块，不直接改变版本模式。DLC 列表只来自 SteamCMD，查询失败时按空列表继续，不影响入库返回成功。

## Lua 语义

GUI 最终写 `<Steam>\config\lua\<AppID>.lua`，目录由 `SteamService.GetEffectiveLuaDir` 与内核共用。内核 `LuaConfig::ParseFile` 逐行加载 `.lua`，`LuaFileWatcher` 监听 `.lua` 变化并在防抖后重载或卸载文件；全局函数名不区分大小写。语句规则如下。

- `addappid(id)` 把 id 加入解锁集合；带第三参数时记录该 id 的 depot 密钥。内核忽略第二参数，只接受长度恰好 64 个字符的密钥，不校验十六进制。空密钥不会覆盖已有非空密钥。
- `addtoken(appId, "token")` 记录访问令牌，第二参数必须能解析为十进制 uint64，否则本次调用报错。内核只在 PICS appinfo 请求中向同时位于 `addappid` 集合与令牌表的 appid 注入；缺失时日志写 `skip appid=... in depot, no token configured`。受限 app 可能因此取不到 appinfo 并在安装或启动时失败，这是历史观察，本轮未复现；令牌缓存缺少某个 app 属正常情况。
- `setmanifestid(depotId, "gid"[, size])` 设置清单版本覆盖，gid 必须能解析成全数字十进制串；内核忽略第三参数，大小按 0 处理。只有未注释的调用才生效。
- 密钥按 depot 存储，长度 64 是唯一门槛；没有清单的壳型 depot 不需要密钥。创意工坊所需的 AppID 自身密钥见[游戏库与创意工坊](library-and-workshop.md)。

入库只负责预写固定版本注释：`LuaBuilder` 对每个有 gid 的 depot 写 `--setManifestid(depotId, "gid")`，大小大于 0 时附带第三参数，文件默认仍是自动更新。内核在 `BuildDepotDependency` 中把未注释的覆盖值替换进 depot 条目。切换规则、补齐版本配置和历史版本选择的边界见库文档。

## 入库链路

`SearchViewModel.AddGameAsync` 一次只运行一个任务，并创建独立的取消令牌。`DownloadManifest` 开启时，若存在可用点播清单源，先调用 `ManifestDownloadService.DownloadFromManifestHubAsync`；没有可用源或该路径失败且不是用户取消，再调用 `DownloadFromSudamaAsync` 兜底。`DownloadManifest` 关闭时直接走 Sudama 路径。两条路径最终都调用 `LuaBuilder.BuildLuaAsync`，区别只在清单是否预下载。

清单路径先经 `SteamGameInfoService` 取游戏详情的 depot 与 gid，再由 `ManifestDownloadService.DownloadOneManifestAsync` 逐 depot 尝试可用清单源；任一 depot 没下到或一份都没下到时，尝试整包源兜底，当前没有预置整包源。没有下到任何清单就失败；否则 `ManifestFileService.CopyToDepotCache` 把清单同时复制到 `<Steam>\depotcache` 和 `<Steam>\config\depotcache`，再进入 Lua 生成。`AddGameResult.MissingManifests` 记录未下载成功的 depot，复制失败只写日志，不计入该列表。

Sudama 路径不下载清单，只把游戏详情里的当前 gid 带入选出的 Lua 生成，`ManifestCount` 为 0，所有带非空 gid 的 depot 都记入 `MissingManifests`；是否向用户提示缺失清单还取决于调用时 `DownloadManifest` 是否开启。

`LuaBuilder.BuildLuaAsync` 合并游戏详情里的全部 depot，传入列表没有的按当前 gid 补入；`sharedinstall` 为真或 `config.oslist` 不含 `windows` 的 depot 不参与缺密钥检查。查询 DLC、读取 Sudama 密钥与令牌后，它输出完整 Lua：有 64 字符密钥的条目写成 `addappid(id, 1, "key")`，否则写 `addappid(id)`；需要密钥但无有效密钥的合并 depot 进入 `missingKeyDepots`；DLC 段只写不在主游戏和 depot 列表中的新 DLC，新 DLC 缺密钥不单独告警，除非该 ID 也作为 depot 出现在详情中；固定版本只写注释块。`WriteLuaAsync` 原子写入无 BOM UTF-8，失败只记日志并返回 `false`。

缺失密钥是按上述规则筛出的提示，不是实际解密失败的等价判断，公开共享内容可能被误报；缺失清单也只是本次未预下载，运行时仍可尝试通过请求码源或内置源补取。`.ost` 是 Denuvo 授权文件，与 depot 密钥无关。

## 取消与失败边界

入库期间 `IsAdding` 阻止第二个任务，`CancelAdd` 只取消当前令牌；网络、写入、复制和缓存等待点都会收到取消令牌。捕获用户取消统一使用 `catch (OperationCanceledException) when (ct.IsCancellationRequested)`；HttpClient 超时同样是该异常但令牌未取消，必须按普通失败处理，清单下载会继续下一个源。

取消后临时目录和 `.part` 半成品会被清理，已完整复制进 depotcache 的清单保留；Lua 要么保持原样，要么完整写入。`WriteLuaAsync` 不接收取消令牌，清单复制和原子写入等同步操作本身也不可中断。用户取消不会回退到另一个源，界面只显示“已取消入库”，不弹成功或失败通知。

失败容易被 `Success` 掩盖：`WriteLuaAsync` 返回 `false` 时入库结果仍是 `Success = true`，只在 `Message` 中写“Lua 生成失败”；清单复制、depot 补全、DLC 查询、密钥或令牌未命中都不使入库失败。两条路径都失败时最终显示 Sudama 路径的失败消息，因为兜底结果覆盖了前一次结果。GUI 不校验令牌是否为十进制数字，格式错误的令牌会让内核跳过对应 `addtoken`。

## 依据与验证

核对入口在 `main/ViewModels/SearchViewModel.cs`、`main/Services/` 下的入库、清单、Lua 与缓存服务，以及 `ZSteamTool/src/` 中 Lua 配置、watcher 与 NetPacket、Manifest、Decryption 钩子。

`OSTGUI.exe --trainer-selftest` 覆盖源可用性、整包条目解析与 magic 过滤、脚本渲染和配置迁移；`LuaBuilder`、`SearchViewModel` 编排与整条入库链路没有自检。手工验收应覆盖下载 Manifest 开/关、切源或断网兜底、下载中与复制阶段取消、DLC 与缺密钥提示，以及勾选固定版本后仍为自动更新。本轮未重新构建，未实测真实入库。

## 未确认与边界

- 缺 `addtoken` 导致受限游戏安装或启动失败，以及请求码签发、有效期和 CDN 归属校验，属于历史记录或平台侧行为，本轮未复测。
- 取消是协作式的，响应时间受当前同步操作耗时影响。
- 整包源目前没有预置实现；`SearchViewModel` 只在有可用点播源时进入清单路径。结果对象无法完整表达上述局部失败，修改提示或结果语义时要同时检查调用方判断。
