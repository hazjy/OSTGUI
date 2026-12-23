# 游戏库与创意工坊

> 适用范围：库扫描、版本模式切换、补齐版本配置、删除、Lua 编辑器与创意工坊支持边界。
> 最近核对：2026-12-23，库扫描、Lua 配置与编辑器、内核 Lua 加载监听与工坊钩子。

## 库扫描与条目

库页不维护数据库，直接扫描生效 Lua 目录（默认 `<Steam>\config\lua`，实际取 `SteamService.GetEffectiveLuaDir`）。`LibraryScanner.ScanLibraryAsync` 先解析普通 `.lua`，以第一个 `addappid` 的 ID 为 AppId，无匹配则不产生条目（正常的 `manifest.lua` 不出现）；再处理 `steamtools.lua` 生成核心配置项及未登记 ID 引用；最后解析 `.lua.disabled`，同一 AppId 有启用文件时以启用文件为准。`InstalledAppIds` 收同文件其余 `addappid`；`VersionMode` 看未注释的 `setManifestid`；`UnlockDisabled` 看是否为 `.lua.disabled`。解析依赖固定正则，省略密钥的两参数 `addappid` 不被识别，`setmanifestid` 需行首形式与数字 gid，变量或表达式拼接可能漏识别。

`LibraryViewModel.LoadLibraryAsync` 用名称缓存填名并为默认名的启用主游戏后台补名；DLC 列表仅在打开入库信息弹窗时查询，按 `InstalledAppIds` 标记是否入库，取名失败显示 `DLC <id>`；视图选择存于 `Views.LibraryViewMode`。

## 禁用、版本模式与补齐

`LuaConfigService.SetUnlockDisabled` 把 `<appid>.lua` 改名为 `<appid>.lua.disabled` 或反向切换。内核 watcher 只处理 `.lua` 后缀，改名会卸载或重新解析，无需重启 Steam。禁用期间仍可读取和编辑：启用文件不存在时 `ReadLuaContentAsync` 回退读 `.lua.disabled`，`WriteLuaFileAsync` 在只有禁用文件时写回 `.disabled`，不会顺手启用。

版本模式以文件内容为准：有未注释的 `setManifestid` 即固定版本，否则为自动更新（只有注释形式也算自动）。`ToggleVersionModeAsync` 固定转自动时给未注释的 `setManifestid` 行加 `--`；自动转固定必须至少有一条注释形式，否则返回“切换失败：Lua 缺少固定版本配置”，存在则取消所有注释行的注释。没有逐 depot 覆盖检查，没有 `setManifestid` 的 depot 不会被固定。`LibraryViewModel.ToggleVersionAsync` 对多选逐项调用，成功通知受配置控制，失败始终提示。

「补齐版本配置」经 `SteamGameInfoService` 取当前 gid 后调用 `RepairVersionConfigAsync`：主 AppID 是第一个 `addappid`，参与补齐的是 `-- 所有 DLC` 之前（无此标记时为其余全部）的 `addappid`；只为详情中有 gid 的 depot 生成 `--setManifestid(depotId, "gid")`，不写大小，已有标题块替换否则追加，不下载清单也不切换模式。它依赖该结构标记，改 `LuaBuilder` 的 DLC 标题或行格式时需同步检查。GUI 不提供历史版本选择，固定其它 gid 只能手工编辑 Lua。

`DeleteLibraryItemAsync` 删除 `FileName` 及对应 `.disabled` 文件；存在 `steamtools.lua` 时同时移除该 AppID 的 `addappid` 引用并原子写回；不删 depotcache、密钥或令牌缓存。视图模型忽略单条失败并继续，批量删除失败时没有逐条提示。

## 应用内 Lua 编辑器

库页「编辑 Lua」由 `LibraryPage.EditLua_Click` 打开 `ContentDialog` 承载的 `LuaEditorView`，先 `LoadAsync`，失败提示无法编辑。保存按钮仅在内容变化时可用，关闭不写盘；保存失败不关闭弹窗；Ctrl+S 与主按钮走同一路径，成功后关闭弹窗并刷新列表。保存经 `LuaConfigService.WriteLuaFileAsync` 原子写入按规则确定的启用或禁用文件，再由内核 `LuaFileWatcher` 热重载。编辑器不检查也不执行 Lua 语法。

`LuaTextCodec` 是磁盘、内部模型与控件的唯一换行转换点：磁盘按第一个换行符判定风格（CRLF、LF、CR，无换行默认 LF），模型统一 LF，`RichEditBox` 以 CR 作段分隔符，保存时还原打开风格；混合换行会统一为首个风格，文件按 UTF-8 无 BOM 写入。`ToggleComment` 按选区整行判断：所有有内容的行都已注释时去掉第一个 `--` 及可选空格，否则给每个非空行加 `-- `；空行不动，混合选区会给已注释行再加一层。

撤销使用 `EditorHistory` 的整段文本快照，不使用 `RichEditBox` 原生撤销（重设前景色会污染原生撤销栈）。打开时重置基线，重复快照忽略，写新快照丢弃重做尾巴，超容量裁剪最旧；Ctrl+Z、Ctrl+Y 走它，撤销重做不重置历史。键入在停顿后入栈并重绘，插入、注释切换和 Tab 立即入栈；脏状态由当前模型与上次打开或保存的模型全文比较，驱动保存按钮与状态栏。

`LuaHighlighter` 识别行/块注释、单双引号字符串及转义、长字符串、十进制与十六进制数字，以及大小写不敏感的内核注册函数名与 Lua 控制字；深浅两套配色随主题切换，文件超过 `MaxHighlightLength` 时跳过。快速插入提供 `addappid`、带密钥的 `addappid`、`addtoken`、`setmanifestid` 和注释切换；光标行有内容时在下一行插入，空行则替换本行，Tab 插入四空格。不提供行号槽、查找替换和自动补全。视图不使用 `{Binding}`，AOT 约束见[打包与 AOT](packaging-and-aot.md)。

## 创意工坊支持范围

GUI 无独立工坊页面，工坊内容依赖两条通用链路：`GetManifestRequestCode` 钩子对所有已声明 depot 生效，工坊 gid 能否取到码取决于请求码源是否收录、码是否被 CDN 接受；`ConfigStoreGetBinary` 钩子识别 `...\<depotId>\DecryptionKey` 并从 Lua 的 `DepotKeySet` 返回密钥。按既有排查，Steam 下载订阅工坊内容时把 depot 视为消费者 AppID，所以主游戏行需要 `addappid(AppID, 1, "<64 字符密钥>")`；`LuaBuilder` 会查 Sudama 缓存中 AppID 自身密钥并写入主游戏行，旧文件只有 `addappid(AppID)` 时需重新入库或手工补密钥。

这套流程只使用缓存中已有的 AppID 密钥，GUI 没有单独的工坊密钥入口，缓存没有该密钥时新入库也不会带密钥。老式独立工坊 depot 有自己的 depot ID 和密钥，当前入库、补齐与缓存查询都不专门处理，默认不覆盖，手工声明属未验证用法。限制匿名访问的工坊需要拥有游戏的账号换码，GUI 无法绕过；客户端按 AppID 读取密钥、缺密钥导致“内容仍处于加密”等属既有记录，本轮未用真实工坊订阅验证。

## 依据与验证

核对入口为 `main/Services/` 下的 `LibraryScanner`、`LibraryViewModel`、`LuaConfigService`、`LuaTextCodec`、`EditorHistory`、`LuaHighlighter`，`LuaEditorView`、`LibraryPage`，以及 `ZSteamTool/src/` 的 Lua 配置、watcher 与 NetPacket、Decryption 钩子。`--trainer-selftest` 覆盖 `LuaHighlighter`、`LuaTextCodec`、`EditorHistory` 的自检；扫描、文件服务、视图模型和编辑器控件无自检。手工验收应覆盖禁用/启用改名与热重载、版本互切与缺注释失败提示、补齐配置、删除清理 `steamtools.lua`、保存换行与无 BOM、禁用文件编辑后仍禁用、混合注释选区和撤销重做。本轮未重新构建，也未在真实 Steam 客户端验证交互与热重载。

## 未确认与边界

- 版本切换与补齐没有逐 depot 覆盖保证；补齐只针对当前 gid，不能选历史版本或分支，扫描、切换、补齐和删除都基于固定正则，不能理解任意合法 Lua。
- 编辑器只负责文本编辑与保存，不校验语法，也不保证内核一定能加载；内核解析失败时文件仍会按原样写盘，错误体现在内核日志。
- 创意工坊的客户端 depot 映射、缺密钥时的加密表现、匿名限制与独立工坊 depot 不覆盖来自既有记录；热重载依赖文件系统事件，GUI 只确认原子写入完成，不等待也不回读内核加载结果。
