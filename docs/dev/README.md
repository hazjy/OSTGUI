# OSTGUI 开发文档

> 适用范围：接手、修改或排查 OSTGUI 时。
> 最近核对：2026-12-23，OSTGUI v1.8.11 工作区与构建脚本。

## 项目背景与性质

OSTGUI 是配套 ZSteamTool 内核使用的 Windows 桌面程序，目标是把本地入库、Lua 生成、清单与密钥准备、联机启动和免 Steam 部署等流程集中到图形界面。项目面向 Windows x64 和当前版本的 Steam 客户端，使用 WinUI 3 与 .NET 10 开发；发布构建采用 Native AOT 自包含发布，目标机器不需要另装 .NET 运行时。

项目属于第三方社区开源工具，不是 Valve、Steam 或其关联方的官方产品。本仓库提供界面和配套集成代码，不包含 ZSteamTool 内核源码、游戏文件、游戏本体资源、清单文件或服务端服务。使用时需要用户自行部署内核 DLL，并在需要时配置第三方清单源、密钥源和 API Key；程序不提供这些外部资源。

整个工具由两个仓库分工。ZSteamTool 在 Steam 客户端进程内改写本地许可判定、清单请求、票据与会话身份；OSTGUI 负责把用户操作转换成配置文件、Lua、depot cache 文件和进程启动请求，并显示内核状态。仓库内还包含 `OnlineHost` 联机宿主和 `NoSteamLauncher` 部署类库；免 Steam 部署集成了 Steamless、Goldberg 等第三方组件，成就页使用 SAM.API 读写成就，各组件的许可与归属见 [THIRD-PARTY-NOTICES.md](../../THIRD-PARTY-NOTICES.md)。

OSTGUI 在本地读写 `%LOCALAPPDATA%\OSTGUI` 和 Steam 目录，自身不运行业务服务器。部分功能依赖外部站点、账号许可、Steam 在线状态和第三方接口，能搜索到游戏或成功生成 Lua 只说明本机准备完成，实际下载、启动、存档归属和联机结果仍受内核、Steam 客户端、服务端校验及外部资源影响。Steam 客户端大更新也可能导致内核 Hook 或签名表失效。

各功能的验证程度并不一致。Denuvo、联机宿主、免 Steam 部署和部分家庭共享能力存在实验性或只做过有限实测；各文档会把已核对事实、历史实测和未确认边界分开记录，开发或交付时不要把未验证效果写成保证。

## 从这里开始

1. 先读 [架构总览](architecture.md)，了解进程、模块边界和主流程。
2. 准备环境并完成一次构建：[开发与验证](testing.md)。
3. 按任务阅读对应的[子系统文档](#子系统文档)，再进入源码。
4. 修改行为后更新对应文档，并运行构建、自检和文档检查。

## 环境与常用命令

需要 Windows 10 20H1（19041）及以上 x64、.NET 10 SDK、Visual Studio 2022 或 18（含 WinUI 工作负载）。Native AOT 发布还需要 MSVC 工具链；具体说明见 [开发与验证](testing.md)。

```bat
build-jit.bat          :: Debug 构建
build-jit.bat /r       :: Debug 构建后启动
build-aot.bat          :: Release Native AOT 发布，并检查宿主
```

构建产物统一放在仓库根 `.build\`，不写入源码目录。新增纯逻辑时要在自检中覆盖，并通过 `OSTGUI.exe --trainer-selftest` 返回 0 验证。

## 子系统文档

| 文档 | 负责范围 |
|---|---|
| [架构总览](architecture.md) | 进程、模块职责、主流程、持久化与依赖边界 |
| [开发与验证](testing.md) | 构建、发布、自检、手工验证与文档维护规则 |
| [搜索入库与 Lua](subsystems/ingest-and-lua.md) | 搜索、入库、Lua 语义、固定版本与取消边界 |
| [清单、密钥与请求码源](subsystems/manifests-and-sources.md) | 清单和 cache、depot key、访问令牌、源与级联 |
| [游戏库与创意工坊](subsystems/library-and-workshop.md) | 库扫描、Lua 编辑、版本切换、工坊范围与限制 |
| [界面与显示效果](subsystems/ui-and-appearance.md) | 主页、设置页、导航、主题、背景与响应式布局 |
| [资源与封面](subsystems/assets-and-covers.md) | 封面来源、缓存、缺失标记、缩略图与名称缓存 |
| [日志与诊断](subsystems/logging-and-diagnostics.md) | 日志写入、文件位置、崩溃与诊断入口 |
| [打包与 AOT](subsystems/packaging-and-aot.md) | 发布流程、AOT 约束、子项目与宿主打包 |
| [联机](subsystems/online.md) | 三条联机路线、OnlineHost、会话与前置条件 |
| [免 Steam 部署](subsystems/no-steam.md) | Steamless、Goldberg 模拟器、免育碧与还原 |
| [Denuvo 与授权](subsystems/denuvo.md) | `.ost` 导入导出、身份模式与内核分工 |
| [成就](subsystems/achievements.md) | 成就读取、本地保存、Steam 写入与限制 |
| [修改器](subsystems/trainers.md) | 目录、下载、绑定、监控子进程与生命周期 |

用户安装与操作说明在 [`../guide/README.md`](../guide/README.md)，各版本变化见 [GitHub Releases](https://github.com/hazjy/OSTGUI/releases)。

## 改动约定

- 构建、发布与自检命令见 [开发与验证](testing.md)；新增或修改纯逻辑时同步更新对应 `SelfCheck`，并先确认错误断言会失败。
- 纯逻辑自检不覆盖 WinUI 窗口、Steam 交互和外部服务；这些改动按 `testing.md` 手工验收，并在交付说明中写清实际验证范围。
- 通用编程、验证和文档记录纪律见工作区根目录 `PREFERENCES.md`。

## 写作与维护规则

- 稳定事实写入 `architecture.md` 或所属子系统文档；一次性调试记录、版本对比和运行日志留在提交信息、故障单或 Release。
- 每个事实只在一处完整说明，其他文档用链接指向它，避免两处各自更新后冲突。
- 代码入口写路径、类型名和函数名，不抄行号；不要手写服务数、文件数等随代码变化的计数。
- 区分已验证事实、带条件的实测结论和未确认判断。无法从源码、测试或运行结果确认的内容，明确标为“未确认”或删除。
- 说明行为边界和失败表现，不写未经测试的效果承诺。
- 新增或调整公开行为时，在同一改动中更新所属文档；旧实现被替代后直接改正文，不在正文保留历史包袱。
- 需要记录长期设计取舍时使用 [ADR 模板](adr/README.md)，不要把决策背景散落进参考文档。

提交前至少运行：

```powershell
powershell -ExecutionPolicy Bypass -File tools\doc-check.ps1
```
