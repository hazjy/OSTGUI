# OSTGUI 架构总览

> 适用范围：理解进程边界、模块职责和跨功能主流程。
> 最近核对：2026-12-23，入口、DI 装配、子项目与构建配置。

## 系统边界

OSTGUI 是 Steam 与 ZSteamTool 内核的图形前端：

- 用户通过 OSTGUI 配置清单源、搜索入库、管理 Lua、联机、成就和修改器。
- OSTGUI 通过文件系统与 Steam 客户端交互，主要包括 `<Steam>\config\lua\`、depot cache、`opensteamtool.toml` 和用户目录下的配置数据。
- 内核是注入 Steam 进程的两个 DLL：`OpenSteamTool.dll` 和加载器 `xinput1_4.dll`。本仓库不包含内核源码，也不负责部署或注入它们；GUI 只读取内核状态并读写内核配置。
- 联机功能中的宿主和部分辅助任务以独立子进程运行，具体边界见子系统文档。

## 进程与入口

| 进程/入口 | 启动方式 | 职责 |
|---|---|---|
| `OSTGUI.exe` 主进程 | 用户直接启动 | WinUI 3 界面、依赖注入、配置、页面与后台服务 |
| `OSTGUI.exe --trainer-monitor` | 主程序启动的长期子进程 | 监控修改器绑定并按需拉起游戏/修改器，不初始化 WinUI |
| `OSTGUI.exe --stats...` / `--extract-ticket` | 按需启动的短命子进程 | 在创建窗口前执行成就读写或票据提取，完成后退出 |
| `OSTGUI.exe --trainer-selftest` | 开发/验证命令 | 运行纯逻辑自检并以进程退出码返回结果 |
| `OnlineHost.exe` | 联机路线按需启动的独立宿主 | 承接联机启动请求，加载 Steam API 并拉起游戏 |

`Program.Main` 由本项目自行实现，并关闭 XAML 自动生成的 `Main`。这样 `--trainer-monitor` 可以在 WinUI 初始化前直接返回，避免纯后台监控进程加载整套 UI 运行时。其余界面模式在 `Application.Start` 后进入 `App.OnLaunched`。

`App.OnLaunched` 的顺序是架构上的稳定边界：

1. 处理不创建窗口的子命令并退出。
2. 迁移旧缓存路径，建立 `ServiceCollection` 并注册服务。
3. 在创建窗口前加载 `config.json`，随后创建并激活 `MainWindow`。
4. 在窗口激活后完成页面初始化和后续异步检查，避免首帧以错误窗口状态显示。

## 模块划分

| 路径 | 责任 |
|---|---|
| `main/Program.cs`、`App.xaml.cs` | 进程入口、启动分流、服务注册、全局异常日志 |
| `main/MainWindow.xaml(.cs)`、`Views/` | 窗口外壳、导航、主题/背景、弹窗与编辑器视图 |
| `main/Pages/`、`ViewModels/` | 按页面组织的 UI 状态与用户操作；页面不包含跨领域业务逻辑 |
| `main/Services/` | 配置、Steam 交互、入库、清单/密钥、封面、部署、联机、成就、修改器、日志等具体能力 |
| `main/Models/`、`Models/Config/` | 领域模型与按分组保存的配置对象 |
| `main/SteamApi/` | 对 Steamworks 与原生接口的封装，配套的本地结构/协议假定由内核侧说明 |
| `main/Helpers/`、`Utils/` | 纯转换、弹窗主题、卡片动效与小工具函数 |
| `NoSteamLauncher/` | 免 Steam 部署类库：Steamless、Goldberg、根目录定位与启动编排 |
| `OnlineHost/` | 独立联机宿主进程的入口、会话请求和进程内启动逻辑 |

页面与服务不是一一对应的。例如 `HomeViewModel` 汇总运行状态与库概览，`LibraryViewModel` 管理已入库条目，实际扫描和文件读写由服务层完成。具体入口写在各子系统文档中。

## 主要数据流

1. **启动**：`Program.Main` / `App.OnLaunched` 准备配置和依赖，`MainWindow` 完成外壳与导航，`MainViewModel` 协调主页面与启动后的检查任务。
2. **搜索入库**：搜索页收集条件，`GameSearchService` 和 Steam 信息服务组装游戏、DLC、depot 信息；入库流程从清单源或密钥源取数据，最终由 `LuaBuilder` 写入 `<Steam>\config\lua\<AppID>.lua`。失败时记录缺失项，取消时不得留下半成品 Lua。详见 [搜索入库与 Lua](subsystems/ingest-and-lua.md) 与 [清单、密钥与请求码源](subsystems/manifests-and-sources.md)。
3. **游戏库操作**：`LibraryScanner` 从 Lua 与配置扫描条目，`LibraryViewModel` 展示；版本切换和编辑通过 Lua 服务写回并触发热重载。详见 [游戏库与创意工坊](subsystems/library-and-workshop.md)。
4. **联机与部署**：联机由 `OnlineFixService` 依据所选路线准备会话请求，必要时启动 `OnlineHost.exe`；免 Steam 部署由 `NoSteamLauncher` 实现，Denuvo 文件和身份模式由 `OstFileService` / `SteamDllService` 等协作。详见 [联机](subsystems/online.md)、[免 Steam 部署](subsystems/no-steam.md) 与 [Denuvo 与授权](subsystems/denuvo.md)。
5. **辅助功能**：成就和修改器分别通过本地存储、子进程和后台监控工作，不依赖页面存活。详见 [成就](subsystems/achievements.md) 与 [修改器](subsystems/trainers.md)。

## 数据与配置边界

- 用户配置与缓存主要位于 `%LOCALAPPDATA%\OSTGUI`，路径常量由 `Services/DataPaths.cs` 统一给出；文件清单见用户指南 [09-文件位置](../guide/09-文件位置.md)。
- 内核配置位于 `<Steam>\opensteamtool.toml`，由 `SteamDllService` 读写；GUI 不直接修改内核 DLL。
- Lua 与 `manifest.lua` 位于 Steam 配置目录，内核会监听变化；应用内 Lua 编辑保存后由内核热重载。
- 清单缓存、封面、名称缓存、成就留底等都有自己的清理语义，不能把它们统一当成可随意删除的临时文件；具体见各子系统文档。

## 跨模块约束

- GUI 的普通构建使用 JIT，发布包使用 Native AOT。AOT 对 XAML 绑定、WinRT 投影、JSON 序列化和集合类型有额外约束，改这些代码前先看 [打包与 AOT](subsystems/packaging-and-aot.md)。
- UI 线程只处理界面状态和绑定更新，网络、磁盘、长计算与进程启动不得无必要地阻塞 UI 线程。
- 失败必须留下可诊断的结果：向用户显示错误或写日志；不得用空 `catch` 静默忽略。
- `OnlineHost.exe` 是独立进程，不能靠把类型合入 GUI 来代替发布宿主，否则联机功能会失效且不一定报错。
