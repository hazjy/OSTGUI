# 修改器

> 适用范围：使用或修改修改器搜索、下载、更新、进程绑定与后台监控逻辑。
> 最近核对：2026-12-23，修改器目录、下载与索引、更新、绑定、监控子进程与页面。

## 机制与边界

修改器页从 flingtrainer.com 搜索并下载 FLiNG 修改器，保存到本地并建立索引；用户可手动启动，也可把修改器绑定到游戏 exe，由后台监控子进程在游戏运行时自动启动、游戏退出时结束。下载不会自动执行，仅点「启动」或监控命中启用绑定并检测到游戏时运行。仅接入该站点，不支持封面、自动按键、功能列表、多源、自启或服务安装；站点可用性与内容由第三方决定。

## 搜索、下载与索引

搜索走官方 RSS：`https://flingtrainer.com/?s=<关键词>&feed=rss2`，解析 `item`，只留链接含 `/trainer/` 的条目，去掉标题末尾的 ` Trainer`，链接截掉查询串，日期格式化为 `yyyy.MM.dd`。抓取异常时约 1.5 秒后重试一次，仍失败由调用方处理；HTTP 非成功状态只记日志并照常解析，通常表现为无结果。

附件直链只从详情页取：匹配带 `attachment-link` 类的 `<a>` 标签并读取 `href` 与 `title`，不依赖属性顺序；相对地址补全，`title` 缺失退回链接末段，非法字符替换为下划线。

下载目录由配置 `Trainer.DownloadDir` 决定，留空使用默认 `%LOCALAPPDATA%\OSTGUI\trainers`。下载请求带浏览器 User-Agent 与详情页 Referer，手动跟随最多 5 次重定向并保留 Referer；先写 `<裸名>.part`，完成后按开头是否为 `PK` 判定 zip 或 exe，移到 `<裸名>.zip`/`.exe` 并清理 `.part`；附件标题只剥末尾的 `.exe`/`.zip`。zip 解压到同名子目录并防路径穿越，取先根后子目录的第一个 exe；失败或取消不留下 `.part`。

已下载列表来自索引 `%LOCALAPPDATA%\OSTGUI\trainers.json`，不扫描下载目录，避免把游戏自带的 exe 当成修改器。索引记录 `Name`（exe 文件名）、`Path`、`PageUrl`、`SourceUrl`、`AddedAt`，原子写回并剔除失效条目。`FindTrainerPath(name)` 按索引找仍存在的匹配项：`TrainerNames` 仅去末尾 `.exe`，只留字母数字并小写，相等或互为前缀即相同；`SearchQuery` 截取 `.v` 之前部分并去掉 `FLiNG`，供更新时搜索。

「启动」以后台线程用 `UseShellExecute = true` 启动索引里的 exe，工作目录为其所在目录，不自动提权。删除会移除索引指向的 exe、索引项及匹配的绑定，但不清 zip 或解压目录中的其他文件。修改下载目录只影响新下载；索引、绑定与监控 pid 位置固定，旧路径仍可用。

## 更新

更新是「已下载」条目的手动操作，直接重下最新附件，不做版本或日期比较，避免漏掉同版本号加新日期的重发。详情页优先用索引里的 `PageUrl`，没有时以 `SearchQuery` 搜 RSS 取名称匹配或首条结果。下载失败旧文件不变；成功后 `CommitUpdate` 在路径变化时删除旧 exe 与旧解压目录（默认目录或与新目录相同除外），更新索引，界面刷新列表与绑定解析；文件名变化时把名称匹配的绑定改为新文件名并保存。

## 绑定与监控

绑定以修改器名称为键，不保存绝对路径。`TrainerBinding` 落盘字段为 `TrainerName`、`GameName`、`GameExePath`、`IsEnabled`，路径由索引按名称解析。绑定存于 `%LOCALAPPDATA%\OSTGUI\bindings.json`，原子写回；读取失败时复制为 `.bad` 并按空列表处理。「添加绑定」要求从已下载条目复制名称并查询成功，再选游戏 exe；同一名称只留一条绑定，重复添加会替换。新增默认启用，勾选与删除绑定立即保存。

监控是独立的 `OSTGUI.exe --trainer-monitor` 进程，由 `Program.Main` 在 WinUI 初始化前分流，不建窗口。单实例由全局互斥体 `Global\OSTGUI_TrainerMonitor` 保证，pid 写入 `%LOCALAPPDATA%\OSTGUI\trainers\monitor.pid`。界面在打开修改器页、保存绑定或点运行/停止时按 `Trainer.MonitorEnabled` 同步启停：需要而找不到时启动并等待 pid，需要停止时按 pid 结束；页面每 2 秒只读 pid 刷新状态并校验进程名。监控不随主程序自动恢复，页面关闭后已启动的监控继续运行。

监控每 2 秒一轮：绑定文件修改时间变新时重载；没有启用绑定只记一次待命日志并继续等待，不再自我退出。对每条启用绑定，按 exe 文件名取同名进程并比较 `MainModule.FileName` 与绑定路径，读取失败时按名称命中；找到游戏且未记录时按名称查索引并启动，失败只写日志；游戏不存在而此前已启动时结束它。绑定禁用或删除后，其已启动的修改器也会被结束。只处理监控自己启动并记录的进程，不碰手动启动的实例；同一次游戏运行期间只启动一次，用户中途关闭修改器后不会自动重启，需等游戏退出后下次运行。

监控正常走 `finally` 时结束全部已启动修改器并删除 pid；界面「停止」按 pid 强制结束监控，不保证清理，已拉起的修改器可能残留。被外部强杀时 pid 文件可能残留，但进程不存在会被忽略，新监控会覆盖。

## 失败表现与排查

搜索或下载失败多数只写日志，界面可能无提示或列表为空；更新失败在状态行显示原因。下载内容不校验签名或哈希，按 exe 索引并可启动；来源为第三方站点。监控启停、跳过与异常写日志；绑定或索引损坏时以 `.bad` 留证。

## 依据与验证

入口：[TrainerCatalogService.cs](../../../main/Services/TrainerCatalogService.cs)、[TrainerDownloadService.cs](../../../main/Services/TrainerDownloadService.cs)、[TrainerBindingService.cs](../../../main/Services/TrainerBindingService.cs)、[TrainerMonitor.cs](../../../main/Services/TrainerMonitor.cs)、[TrainerNames.cs](../../../main/Services/TrainerNames.cs)、[TrainerViewModel.cs](../../../main/ViewModels/TrainerViewModel.cs)、[Program.cs](../../../main/Program.cs)。

`--trainer-selftest` 会运行 `TrainerNames.SelfCheck`（名称归一化、同版本与不同版本比较、搜索词推导）和 `HomeViewModel.SelfCheck`（绑定数量摘要）；抓取、下载解压、索引、绑定与监控没有自动化测试。本次仅源码核对，未连接站点或启动游戏实测；手工验证应覆盖搜索、下载、手动启动、绑定保存、游戏启停时的自动起停。手工验证见[开发与验证](../testing.md)，用户说明见[06 · 成就与修改器](../../guide/06-成就与修改器.md)。

## 未确认与边界

- 监控不会随主程序启动自动恢复；`MonitorEnabled` 为真但重启系统或监控被结束后，需要打开修改器页或点「运行」才会重新拉起。
- 界面停止监控不保证清理已启动的修改器；一次游戏运行只自动启动一次，手动关闭后不重启。读取 `MainModule` 失败时按进程名宽松匹配，可能误认同名进程。
- 绑定名称比较允许互为前缀，相近版本名可能被视为同一项；更新换名时依赖这一规则改写绑定。搜索结果中的已下载标记按显示名精确比较，与索引解析的归一化匹配不同，可能不显示标记。
- 自定义下载目录不移动索引、绑定与 pid 文件；更新跨目录且旧文件直接位于自定义下载目录根时，`CommitUpdate` 会删除整个旧目录，这是当前实现的危险边界。
- 删除只移除索引指向的 exe 及对应绑定，会留下 zip 与解压目录中的其他文件；不经过回收站。下载内容无完整性校验，第三方站点行为与限流变化不在本项目控制内。
