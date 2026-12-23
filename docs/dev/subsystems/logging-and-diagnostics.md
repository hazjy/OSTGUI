# 日志与诊断

> 适用范围：修改日志写入、裁剪、日志面板、崩溃钩子或排查“没有日志”“功能失败”时。
> 最近核对：2026-12-23，LogService、FirstChanceTracer、App/Program 启动入口、SettingsPage 日志面板与 OnlineHost 日志。

## 单一日志流与文件

`LogService` 是静态类，应用只维护一条日志流：`Diag(message)` 与 `Event(message)` 行为完全相同，都会把同一行追加到日志文件并加入内存集合 `Logs`；保留两个名字只表达调用语义。当前没有级别过滤。源码里若还有“`Event` 只进内存、不写文件”的注释，与实现不符。

主日志默认在 `%LOCALAPPDATA%\OSTGUI\logs\ostgui.log`，路径来自 `DataPaths.LogsDir` / `LogService.DefaultPath`。`App` 构造函数在注册崩溃钩子后调用 `LogService.Initialize`；其他进程若路径未初始化，`AppendFile` 也会自动初始化默认路径。文件行以本地时间和 pid 开头，格式为 `[yyyy-MM-dd HH:mm:ss.fff] [p<pid>] [D] 消息`；内存日志省略日期、pid 和 `[D]`。`Fatal(context, ex)` 在文件写 `[D] FATAL <context>` 加完整多行 `ex.ToString()`，内存只保留一行 `[诊断] FATAL` 摘要。

GUI、监控子进程和短命子进程都写同一份 `ostgui.log`，靠 pid 区分；子进程日志只进文件，不会进入 GUI 内存日志。`--trainer-monitor` 不经过 `App` 构造函数，由 `Program.Main` 捕获异常并 `Fatal` 后返回 1；`--stats*`、`--extract-ticket`、`--trainer-selftest` 会经过 `App` 构造并使用同一日志文件。

追加使用 `FileMode.Append`、`FileShare.ReadWrite` 和进程内静态锁，首次失败后等 20 毫秒重试一次，仍失败就放弃这一行且不向调用方抛出，极端争用下可能丢单行。任意线程调用 `Diag` / `Event` 都安全；加入内存集合前通过 `App.MainWindow?.DispatcherQueue` 封送回 UI 线程，没有窗口或队列时在当前线程执行。`Fatal` 自己捕获全部异常，不能再抛回崩溃路径。`Clear()` 只清空内存集合，不截断磁盘文件。

## 保留行数与日志面板

文件保留上限是配置 `Logging.MaxLines`，默认 1000；设置页输入范围为 100 到 10000，`LogService.SetMaxLines` 自身只把小于 10 的值抬到 10。应用启动加载配置后和设置保存时调用 `SetMaxLines`。裁剪不是逐行扫描：`LogService` 按 `Clamp(MaxLines / 8, 4, 512)` 的间隔，在追加前周期性读取文件行数，文件最多会临时超出“间隔减一”行，再被重写为最后 `MaxLines` 行。早于上限的历史直接丢失，不生成 `.1` / `.2` 备份，并会删除旧版本留下的备份文件；裁剪异常被忽略，下一次追加再试。上限只约束文件，内存 `Logs` 和日志面板在 GUI 会话内持续增长。

设置页「运行日志」绑定 `SettingsViewModel.LogsText`，显示 `LogService.GetText()` 的全量文本。页面在构造时创建 100 毫秒重复计时器；`Loaded` 时先退订再订阅 `LogService.Logs.CollectionChanged` 并主动同步一次文本；日志变化只设置脏标记并排一次 UI 回调按需启动计时器；计时器触发时全量重建 `LogsText`、把文本框光标移到末尾，没有新脏标记就停表；`Unloaded` 退订并停表。这样缓存页反复进入不会重复订阅，也不会让静态事件长期持有页面。面板只显示本进程内存日志，不包含只写文件的子进程行。

「复制全部」读取完整 `LogService.GetText()`，空内容不写剪贴板；「清空」调用 `Clear()`，只清界面；「打开日志文件夹」用 `UrlLauncher.RevealFile` 定位日志文件。

## 独立日志文件

`OnlineHost.exe` 不用 GUI 的 `LogService`，它在 `OnlineHost/Program.cs` 中直接 `AppendAllText` 到 `%LOCALAPPDATA%\OSTGUI\logs\onlinehost.log`，格式为 `[yyyy-MM-dd HH:mm:ss] 消息`，没有 pid、级别或堆栈，也没有裁剪和重试。`OnlineFixService.OnlineHostLogPath` 指向同一路径；联机没有反应时，宿主内部的启动步骤和失败原因只在这个文件里。

`FirstChanceTracer` 另写 `%LOCALAPPDATA%\OSTGUI\logs\firstchance.log`，只在 `--trace-exceptions` 开启时产生，也不参与 `LogService` 的裁剪。

## 崩溃钩子与诊断开关

`App` 构造函数在加载配置和显示窗口前注册三条钩子：UI 线程 `UnhandledException` 调用 `LogService.Fatal` 后设置 `e.Handled = true`，异常被记录但进程不一定结束，界面状态可能已不一致；`AppDomain.CurrentDomain.UnhandledException` 把异常对象交给 `Fatal`；`TaskScheduler.UnobservedTaskException` 调用 `Fatal` 后 `SetObserved()`。

启动参数中任意位置出现 `--trace-exceptions`（忽略大小写）时，`Program.Main` 在 `--trainer-monitor` 分支之后、WinRT 与 `Application.Start` 之前调用 `FirstChanceTracer.Install()`。该调用幂等，向 `firstchance.log` 写带时间和 pid 的会话头，再订阅 `FirstChanceException`，把每个托管首次机会异常（包括已被 `catch` 的）连同时间、线程、计数、类型、消息和调用栈前几行追加到文件；限流键是“异常类型全名 + 消息”。它用于 WinUI stowed exception / fail-fast：这类崩溃可能以 `FailFastWithStowedExceptions` 或原生栈终止，托管的 `UnhandledException` 不一定触发。该开关日常不要常开，文件可能很大并包含本机路径和调用栈。

其他诊断入口：`OSTGUI.exe --trainer-selftest` 不建窗口执行各服务 `SelfCheck`，把“自检通过”或“自检失败：原因”写入日志并以退出码 0 / 1 返回；启动日志里的 `[Init] page=home` 和 `[Init] 初始化失败` 用于判断初始化是否走到主页；`[Window]` 记录窗口恢复等问题；`[Backdrop]` 记录实际背景类型；封面日志带 `[Cover]`；`[Hover]` 只在 `CardHover.Trace` 打开时产生。

## 依据与验证

入口在 `main/Services/LogService.cs`、`Services/FirstChanceTracer.cs`、`Program.cs`、`App.xaml.cs`、`Pages/SettingsPage.xaml(.cs)`、`ViewModels/SettingsViewModel.cs`、`Models/Config/LoggingConfig.cs`、`OnlineHost/Program.cs`、`Services/OnlineFixService.cs`。手工验证可启动应用检查 `ostgui.log` 格式与设置页刷新、复制、清空；用 `--trace-exceptions` 启动检查 `firstchance.log` 会话头和记录；用 `--trainer-selftest` 核对退出码。日志层没有自动化测试。

## 未确认与边界

- 多进程同时追加和裁剪的实际竞争表现未重新压测；源码只保证共享打开、单次重试和裁剪失败后重试，仍可能丢行或短暂超过 `MaxLines`。
- 内存日志无上限，面板每次刷新重建全量文本；长会话的刷新开销没有在本轮测量。
- `firstchance.log` 与 `onlinehost.log` 没有轮转；首次机会记录用于辅助定位，不保证覆盖所有原生崩溃或被直接终止的进程。
