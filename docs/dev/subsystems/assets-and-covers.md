# 资源与封面

> 适用范围：修改封面取值链、封面缓存与迁移、搜索缩略图、游戏名称缓存或 DLC 名称时。
> 最近核对：2026-12-23，CoverImageService、SteamGameInfoService、SearchViewModel、LibraryViewModel、HomeViewModel 与 DataPaths。

## 文件与职责

封面逻辑主要在 `CoverImageService`，官方封面地址、DLC 名称和在线名称在 `SteamGameInfoService`，名称缓存在 `GameNameCacheService`。`CoverImageService` 只返回本地文件路径或图片字节，不创建 `BitmapImage`；位图必须在 UI 线程创建和赋值。

封面目录是 `%LOCALAPPDATA%\OSTGUI\covers`（`DataPaths.CoversDir`），不放在 `cache\` 下：`<appid>.jpg` 是入库封面缓存，`<appid>.miss2` 是缺失标记，`.v3` 是尺寸迁移完成标记。入库管理通过 `LibraryViewModel.EnsureCoverAsync` 调 `EnsureCoverFileAsync`，可联网并写盘；搜索缩略图通过 `SearchViewModel.LoadThumbnailsAsync` 调 `FetchThumbnailBytesAsync`，只在内存；主页只检查已有 `<appid>.jpg`，不下载不写盘。非纯数字 AppID 一律不请求封面，`N/A` 合成条目不进入封面流程。

## 入库封面的取值与失败

`EnsureCoverFileAsync` 先等一次性迁移完成，再检查已有 `.jpg`；存在就返回路径。若对应 `.miss2` 未满 1 天，直接返回 null 且不联网。否则进入上限 4 的并发信号量，再次确认文件未被其他调用写入，然后依次尝试旧布局和新布局的 `header.jpg`、`capsule_616x353.jpg` 四条静态 cloudflare 模板。静态链失败且没有因网络异常提前退出时，调用 `SteamGameInfoService.GetHeaderImageUrlAsync`：官方 `store.steampowered.com/api/appdetails`（`filters=basic&cc=us&l=en`，无需 API key）按 `header_image`、`capsule_image`、`capsule_imagev5` 取第一个非空 URL。每次尝试 8 秒，最多两次；HTTP/网络/解析异常在两次后抛出，接口正常但没有有效图片字段则返回 null。

静态链中发生网络异常时立即停止并返回 null，不写标记也不调官方接口；官方接口抛异常时同样返回 null、不写标记。其他失败在官方兜底也失败后都会写 `<appid>.miss2`：静态链非 2xx 或空响应且官方正常返回无 URL（`api-none`），或官方给了 URL 但下载失败（`api-url`）。注意并非只有 404/403 才写标记。官方 URL 下载失败时，若主机在 `TryRewriteHost` 表中则替换为等价 cloudflare 主机并保留路径和查询串重试一次；该表只用于官方 URL 和搜索缩略图，不作用于静态模板。

修改 URL 模板、兜底来源或“无图”判定后必须把 `MissSuffix` 递增（如 `.miss2` 改 `.miss3`），否则旧标记会在有效期内挡住新逻辑。缺失标记是空文件，下载成功后删除旧标记；每次失败重写会刷新时间，写标记失败会被忽略并在下次重试。

## 写盘与迁移

下载成功后用 `System.Drawing` 解码，按 `min(460, 源图宽)` 等比例缩到 `StoreWidth = 460` 以内再以 JPEG 质量 85 落盘；源图更窄时保持原宽，capsule 兜底保留 capsule 比例，因此缓存不保证都是 460×215，只有 header 源通常如此。编码失败则把原始字节写入同一 `.jpg`，避免压缩失败丢图。缓存命中时不再校验图片内容，损坏文件仍返回路径，随后在 UI 解码失败并显示占位，不会自动替换。

每个 `CoverImageService` 实例首次取封面时后台执行一次迁移：没有 `.v3` 时扫描 `covers\*.jpg`，删除宽度小于 460 或读不出宽度的文件，不放大旧图，完成后写 `.v3` 并清理旧 `.v2`；迁移异常不写标记，下次进程重试。改变目标宽度时必须同时改名 `MigrationMarker` 触发迁移。除这次迁移外没有容量上限或过期清理。

## 搜索缩略图与展示解码

`FetchThumbnailBytesAsync` 只走两条 header 模板，再调官方 URL；不尝试 capsule，不写任何缓存或缺失标记。下载失败、非 2xx、空响应或异常都只返回 null，不做成功/缺失标记区分。服务自身没有并发闸门；`SearchViewModel.LoadThumbnailsAsync` 在搜索结束后用 `ToList()` 快照结果，自建上限 4 的信号量并发取字节，跳过已有缩略图或非纯数字 AppID，异常按占位处理。搜索页列表和网格共用同一个 `SearchResult.Thumbnail`，新搜索会清空旧结果；缩略图不使用 `SearchResult.ImageUrl`，按 AppID 重新取 header 比例图。

主页、入库管理和搜索页解码时都不设 `BitmapImage.DecodePixelWidth`，按缓存或响应图的原始尺寸建位图，再由界面缩小到列表或网格框。入库管理由列表和网格的 `ContainerContentChanging` 在卡片实体化时触发 `EnsureCoverAsync`，已有点图不再请求；主页只在本地缓存文件存在时读取。入库图用 `UniformToFill`，搜索图用 `Uniform`，以免官方兜底图比例不同时被裁切。所有 `BitmapImage` 都在 UI 线程用 `MemoryStream` 加 `SetSourceAsync` 构造，`MemoryStream` 不能提前释放。

## 名称缓存与 DLC 名称

`GameNameCacheService` 把名称存在 `%LOCALAPPDATA%\OSTGUI\cache\name_cache.json`，有效期 30 天；`Set` 不覆盖未过期的已有名称，`TryGet` 忽略过期项，损坏或读写异常按空缓存处理。`GameSearchService.SearchByAppIdAsync` 先查名称缓存，命中时只返回 AppId 和 Name；入库页批量补名走 `GetGameNamesBatchAsync`，主页只调用 `TryGet` 不触发补名；封面服务不使用名称缓存。

DLC 名称由 `SteamGameInfoService.GetDlcInfoAsync` 实时获取，不读写名称缓存：对每个 DLC 以并发 6 调 `GetGameNameOnlineAsync`，先取 SteamCMD 接口的 `name`，取不到再回退官方 appdetails 的 `data.name`（8 秒超时），都没有时显示 `DLC <id>`。每次打开 DLC 信息都重新查询，外层异常记录日志并返回空列表。

## 依据与验证

主要入口：`Services/CoverImageService.cs`、`Services/SteamGameInfoService.cs`、`Services/GameNameCacheService.cs`、`Services/GameSearchService.cs`、`Services/DataPaths.cs`、`ViewModels/SearchViewModel.cs`、`ViewModels/LibraryViewModel.cs`、`ViewModels/HomeViewModel.cs`、`Pages/LibraryPage.xaml(.cs)`、`Pages/SearchPage.xaml`。本模块没有自动化测试；验证时可在入库页打开有缓存和无缓存游戏、在搜索页确认缩略图不写入 `covers`、检查 `.jpg` 与 `.miss2` 变化，并查看 `[Cover]` 日志。

## 未确认与边界

- CDN、Steam Store API 与 SteamCMD API 的当前可达性、重定向、地区差异以及主机改写表覆盖范围未在本轮复测；源码只规定请求顺序和失败分类。
- 下载只检查 HTTP 2xx 与非空字节，不校验响应确为图片；无效字节可能先落盘再在显示阶段解码失败。
- 缓存命中不校验、不修复旧图，除一次性迁移外没有容量管理；缩略图不落盘，重新搜索会再次请求。
