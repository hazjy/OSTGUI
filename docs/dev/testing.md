# 开发与验证

> 适用范围：搭建环境、日常构建、发布前验收、排查测试失败。
> 最近核对：2027-01-02，`build-jit.bat`、`build-aot.bat`、`App.OnLaunched` 自检入口、项目文件与打包发布规则。

## 环境

- Windows 10 20H1（19041）及以上 x64。
- .NET 10 SDK；Visual Studio 2022 或 18，并安装 WinUI/Windows App SDK 与 C++ 桌面工具链。
- 需要可用的 Steam 安装目录和 ZSteamTool 内核才能做端到端人工验证；纯逻辑自检不需要启动 Steam。

构建脚本会自动探测本机 Visual Studio 的 MSBuild。日常迭代不要用 `dotnet build` 代替专用脚本：WinUI XAML、Native AOT 和宿主发布有独立的参数与顺序要求。

构建与打包的常见反例见工作区 `Doc/开发经验.md` 第四节。

## 日常构建（Debug / JIT）

```bat
build-jit.bat
```

- 产物位于 `.build\OSTGUI\bin\Debug\net10.0-windows10.0.19041.0\win-x64\OSTGUI.exe`。
- 构建日志写入 `%TEMP%\ostgui_build.log`；失败时脚本会打印错误摘要。
- `build-jit.bat /r` 可在构建成功后直接启动程序，适合改界面时快速查看结果。

Debug 构建用于日常编译检查；AOT 特有的绑定、投影和序列化问题只能在发布构建中发现，功能验收必须同时通过发布构建。

## 发布构建（Native AOT）

```bat
build-aot.bat
```

- 先恢复再发布，两个 MSBuild 调用分开执行，并带上 `PublishAot=true`、自包含和 RID 等属性。
- 生成 `OSTGUI.exe` 和独立的 `OnlineHost.exe`，输出到 `.build\OSTGUI\publish-aot\`。
- 脚本会检查发布目录不含 `coreclr.dll` 等 JIT 标志，并对 `OnlineHost.exe` 做无参数启动检查；宿主返回约定的参数拒绝码才视为打包成功。
- 发布目录要整目录使用，不能只拷主 exe；资源文件、XBF 和宿主运行时缺一都可能导致启动或联机失败。

AOT 编码约束不在这里重复，见 [打包与 AOT](subsystems/packaging-and-aot.md)。

## 纯逻辑自检

完成 Debug 或 AOT 构建后运行：

```powershell
& .build\OSTGUI\bin\Debug\net10.0-windows10.0.19041.0\win-x64\OSTGUI.exe --trainer-selftest
Write-Output $LASTEXITCODE
```

将路径替换成 AOT 的 `.build\OSTGUI\publish-aot\OSTGUI.exe` 可验发布版。返回码 0 表示全部通过，非 0 表示某项纯逻辑断言失败；日志写入应用日志文件。

当前自检入口在 `App.OnLaunched`，覆盖以下纯逻辑（具体用例以对应类中的 `SelfCheck` 为准）：

- `TrainerNames` 与 `HomeViewModel`：名称解析、主页状态映射与最近条目标记。
- `AchievementListCache`、`ManifestLuaService`、`UpdateService`：列表缓存、请求码源脚本渲染、版本比较。
- `LuaHighlighter`、`LuaTextCodec`、`EditorHistory`：Lua 语法着色、文本编解码、编辑撤销栈。
- `ManifestSource`、`ManifestDownloadService`：清单源可用性判定与下载校验。
- `ConfigService`、`SteamDllService`：配置合并/保留、内核配置读写与返回约定。
- `OstFileService`：`.ost` 文件解析与校验。

新增或修改纯逻辑时，应同时补 `SelfCheck` 用例，并验证断言确实会失败；脱离自检的行为（网络、线程、文件系统和 WinUI）不要伪装成纯逻辑测试。

## 打包与发布

- 中间迭代不打包；本地直接运行 Debug 构建产物或 AOT 发布目录验证，只在交付验证或正式发布时生成发布包。发布包目录只保留最新一份。
- 只从 `.build\OSTGUI\publish-aot\` 打包为 `发布包\OSTGUI-v<版本>.zip`，不使用 Debug 产物。发布包必须自包含，不能依赖目标机器安装 .NET 运行时；整份发布目录都要进包，不能只拷主程序，漏掉 XBF、PRI、宿主或运行库会导致启动、页面或联机失败。
- 正式发布前先与用户确认版本号，并同步 `main\OSTGUI.csproj` 的 `Version`、`AssemblyVersion` 与 `FileVersion`。Release 标题只写 `v<版本>`，面向用户的说明放 Release 正文，不放进安装包。
- 创建或上传 Release 后，接口短时间可能显示 0 个附件，不要据删除重建。用 Release 附件的 `digest`（SHA-256）与本地 `Get-FileHash` 结果比对，确认上传完成。
- 临时测试包与临时文件统一放工作区根 `临时文件\`，不提交进仓库。

## 手工验证

没有完整的自动化 UI 测试，以下路径需要按改动范围手工确认：

| 改动 | 最少验证 |
|---|---|
| 窗口、主题、显示效果 | 冷启动、上次窗口大小/最大化恢复、浅色/深色与背景档位、窄窗口布局 |
| 搜索与入库 | 指定测试游戏，确认搜索、入库完成、缺失清单/密钥提示和取消后的状态 |
| 清单源/请求码源 | 设置页测活结果；必要时用 `--dump-manifest-lua` 导出并和日志核对 |
| 联机 | 三条路线至少各测可走的一条，确认 `OnlineHost.exe` 是否被拉起和会话结果 |
| 修改器 | 绑定保存、手动启动、主程序退出后的监控行为 |
| 成就 | 本地留底，再在 Steam 在线状态执行一次保存 |
| 免 Steam / Denuvo | 按该子系统的步骤准备隔离测试环境，确认还原路径能恢复原状态 |

涉及真实 Steam 账号、游戏目录或外部服务时，先备份配置和目标文件，记录 Steam 客户端版本与内核版本；未实际跑过的场景在文档和交付说明中明确写成未验证。

## 结果记录与复现

- 结论要写清版本、环境和验证方式，例如“AOT 包中执行 `--trainer-selftest`，退出码 0”，不要只写“自检通过”。
- 只写抽象结论，不把本机临时路径、日志行数或一次性数字写进参考文档；需要追溯时记入提交信息、测试记录或 Release。
- 临时文件、试打包和测试数据不要提交进仓库。
- 文档改动必须通过 [文档检查](#文档检查)，涉及命令或配置键时在构建/源码中核对。

## 文档检查

仓库提供不依赖外部包的链接和文档结构检查：

```powershell
powershell -ExecutionPolicy Bypass -File tools\doc-check.ps1
```

检查项包括：Markdown 相对链接目标存在、不残留已迁移的旧文档路径、子系统文档不引用不存在的代码路径（脚本按仓库当前文件检查）。该检查只能发现路径和结构问题，机制说明是否正确仍以源码、测试和人工验证为准。
