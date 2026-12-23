# 清单、密钥与请求码源

> 适用范围：清单与 depotcache、清单源与级联、按需投喂、Sudama 缓存，以及请求码源与 `manifest.lua`。
> 最近核对：2026-12-23，清单源、按需投喂、Sudama 缓存、`manifest.lua` 与内核钩子。

## 对象与基本概念

清单源 `ManifestSource` 是入库时按 depot 和 gid 下载 `.manifest` 的源，通常需 API Key，状态存 `ManifestsConfig.Sources`。请求码源 `RequestCodeSource` 由内核运行时应答 `GetManifestRequestCode`，不需密钥，渲染为 `<Steam>\config\lua\manifest.lua`，配置只记关闭的 ID。Sudama 只是密钥与令牌源，不参与清单级联，不写入 `config.json`。配置见[07-设置](../../guide/07-设置.md)，入库消费见[搜索入库与 Lua](ingest-and-lua.md)。

Steam 按 depot 分区，depot ID 不随版本变；manifest 是 depot 某版本的清单，gid 是其快照 ID。密钥按 depot 区分，同一 depot 对所有用户相同；无清单的壳型 depot 无需密钥。客户端换取 `(depot, gid)` 对应的请求码后才能下载清单，清单源与请求码源实际依赖拥有对应 depot 的账号代取。

## 清单文件与 depotcache

内层清单开头四字节为 `D0 17 F6 71`（小端 `0x71F617D0`）。按 depot 点播时 `ManifestDownloadService` 拒绝 magic 不符的错误页、zip 外壳等并换下一个源；整包源由 `ExtractManifests` 解出 `.manifest` 条目后逐份校验，zip 内 gid 可能与 API 当前值不同，后续以 zip 内为准。

`ManifestFileService.CopyToDepotCache` 把清单同时复制到 `<Steam>\depotcache`（Steam 读取的工作层）和 `<Steam>\config\depotcache`（持久层），每份经临时文件加移动原子落地，单份或单目录失败只记警告。根目录被卸载或回滚清空后不会自动从持久层恢复，需重新入库或按需投喂补写；从持久层向根复制时不校验 magic。

## 清单源与级联

`ManifestSource` 预置表保存源事实，配置只存 ID、开关、API Key 与设置时间。预置清单源为 MHub 和 Hubcap，均按 depot+gid 点播且需 API Key。`IsUsable` 是唯一可用判据：对象非空、已启用、已接入、`PerDepotFetch` 为真、地址非空且需要密钥时已填；级联、`HasUsableManifestSource` 与投喂启动都读它。只有可配置源（等同 `PerDepotFetch`）状态落盘，启动时 `MergeDefaults` 清理失效条目，旧源对象由 `LegacyConfigMigration` 转换。`WholeAppFetch` 保留但无预置源，整包仅作点播全失败的兜底，同进程内整包源被 401/403/429 拒绝后不再尝试。

`DownloadOneManifestAsync` 对可用点播源按优先级逐个请求，日志不打印含 API Key 的完整 URL。非 2xx、异常或 magic 不符记为当前源失败并换下一个，全失败返回 `null`；用户取消原样抛出，HttpClient 超时虽也是取消异常但令牌未取消，按当前源失败处理。设置页清单源「测活」由 `ProbeSourceAsync` 用固定 depot/gid 请求，只验 HTTP 与 magic，消耗配额且不保证其它 gid 可取。

## 清单按需投喂

`ManifestLogWatcher` 尾随 Steam 的 `<Steam>\logs\content_log.txt`，匹配 `BYldRequestDepotManifest(...)` 形态的行并可提取失败原因；内核日志与其他行不匹配。它只在 GUI 存活时工作，`Manifests.FeedEnabled` 为真且存在可用点播源时启动，否则设置页显示原因，源可用后自动接上。轮询重解析路径，首次挂接或路径变化时从当前文件末尾开始，不回放历史；轮转或截断时从头读，只处理完整行。

命中行按 `(depotId, gid)` 去重并限制单并发与请求间隔：根目录已有同名清单算完成；只有持久层有时原子复制到根；两边都无才下载并双写。成功记入已处理集合，失败只移出在途集合，等下次失败行重试，没有定时重试。按当前源码，`Stop` 清空已处理与批次集合但不清在途集合，取消时卡在等待名额的任务可能留下去重标记；只成功写入一层也算完成。这两条源码边界未实测。

## Sudama 密钥与令牌缓存

`SudamaKeyCache` 维护 `%LOCALAPPDATA%\OSTGUI\cache` 下的 `depotkey_cache.json`（depot ID 到 64 字符密钥）与 `token_cache.json`（AppID 到十进制令牌）。程序写 `{"Data":{...}}`，读兼容包装与平铺字典。缓存存在且可解析时直接使用，不自动过期或补齐缺失 ID；解析失败或文件不存在才下载，失败再尝试旧缓存。

入库读取走 `ScanWantedAsync`：调用方给出关心的 ID 集合，`Utf8JsonReader` 分块扫描只收集浅层字符串键值对；扫描前要求最后非空白字节为 `}`，否则按损坏处理，避免截断缓存被静默当成少了一批密钥。下载带 gzip/deflate 自动解压、超时与一次重试；`RefreshAsync` 并行刷新两份文件，`ImportFilesAsync` 按文件名或值形态识别密钥/令牌并逐文件写入，部分失败时整体返回失败但成功文件已写，两者都经 `WriteCacheAsync` 原子写入。旧缓存文件启动时由 `DataPaths` 迁入 `cache\`，现名存在时不覆盖。

## 请求码源与 manifest.lua

内核在 `Hooks_NetPacket_Manifest` 拦截 `GetManifestRequestCode`：请求带 depot 与 manifest ID 且 depot 在 Lua 声明集合中时，异步调用 `ManifestClient::FetchManifestRequestCode`；回包只写入非零码，超时、异常或 0 码时保留原始响应，钩子对所有已入库 depot 生效。取码顺序为 `fetch_manifest_code_ex(app_id, depot_id, gid)`（仅当 appId、depotId 非零且函数存在）、`fetch_manifest_code(gid)`，最后回落到内置 `[manifest] url` provider。Lua 返回非法值或 `nil` 时继续下一步；返回 `"0"` 被视为合法码而不再回落内置源，但钩子不改响应，Steam 仍收到原始应答。

预置请求码源为 `20770407`、`manifestdex`、`wudrm`、`steamrun`，顺序即级联；其中 `20770407` 需 depot 参数，`manifestdex` 需特定 UA，`steamrun` 返回 JSON。预置源默认全启用，只持久化 `DisabledRequestCodeSources`。`ManifestLuaService` 以 `OSTGUI_` 全局表保存启用源，两个入口函数调用级联：跳过缺 depot 的源、按源附带 UA、要求 HTTP 200、解析裸数字或 `"content"` 字段、过滤 0 码；脚本带预算，超时或全失败返回 `nil`。顶层不能有 `local`，否则内核逐行加载会丢弃其作用域；写盘用 `.tmp` 换名，相同内容不写，不备份；全关时生成两个入口都返回 `"0"` 的短路版，阻断第三方码注入。

设置页只回显启用集合，勾选变化立即重写 `manifest.lua`。请求码源「测活」由 `ManifestLuaService.ProbeAsync` 用固定真实配对请求，只验 HTTP 200 与数字码格式，不向 CDN 验码；运行时失败只在 kernel 日志留下 `returned nil` 等记录。级联不会在 CDN 拒绝格式合法的码后换源重试。

## 依据与验证

核对入口：`main/Models/ManifestSource.cs`、`RequestCodeSource.cs`，`main/Services/` 下配置、清单、监听、缓存与 `ManifestLuaService`、`DataPaths`，以及内核 NetPacket、ManifestClient、LuaConfig。`--trainer-selftest` 覆盖 `ManifestSource`、`ManifestDownloadService`、`ManifestLuaService`、`ConfigService` 自检；`ManifestLogWatcher.SelfCheck` 由 `Start` 触发，不在自检链；`SudamaKeyCache` 无自检。手工验证覆盖测活、投喂、请求码源开关与缓存导入刷新；本轮未构建，未实测真实源与客户端。

## 未确认与边界

- 外部站点状态、请求码有效期与校验、平台侧锁版本与根 depotcache 行为均属既有结论，本轮未复测。
- `manifest.lua` 只有返回 `nil` 才回落内置源；短路版返回 `"0"` 只是不注入第三方码。
- 复制部分失败、投喂单层成功仍记完成、Sudama 写缓存失败被忽略且旧缓存只认 `Data` 包装等属源码边界；整包源与 `Stop` 在途集合问题未实测。
