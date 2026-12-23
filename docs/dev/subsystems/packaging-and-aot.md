# 打包与 AOT

> 适用范围：执行构建或发布、调整项目引用与发布目标、修改 XAML 绑定、集合、JSON 或原生互操作代码时。
> 最近核对：2026-12-23，构建脚本、Directory.Build.props、三个项目文件、AOT 相关源码约束及现有 publish-aot 产物。

## 构建与发布

主程序目标为 `net10.0-windows10.0.19041.0`、`win-x64`，SDK 由 `global.json` 固定。构建和发布都通过仓库根目录的批处理脚本调用 Visual Studio MSBuild，不用 `dotnet build` 代替。`Directory.Build.props` 把产物集中到 `.build\<ProjectName>\`；输出基路径必须保持绝对路径，因为 ProjectReference 会把属性传进被引用项目，相对值会被内层项目重新解析为 `<项目>\.build` 嵌套副本。

`build-jit.bat` 以 Debug 构建 `main\OSTGUI.csproj`，产物在 `.build\OSTGUI\bin\Debug\net10.0-windows10.0.19041.0\win-x64\`，完整日志写 `%TEMP%\ostgui_build.log`，`/r` 成功后启动；脚本会检查 exe 并清理嵌套 `.build`。AOT 的绑定、投影、JSON 和裁剪问题只能在发布构建中发现。

`build-aot.bat` 发布到 `.build\OSTGUI\publish-aot\`。项目文件不设置 `PublishAot`；脚本传 `PublishAot`、`SelfContained`、`RuntimeIdentifier=win-x64`、`WindowsPackageType=None`、`WindowsAppSDKSelfContained`、`PublishSingleFile=false`，不传 `PublishTrimmed`，因为 AOT 已隐含裁剪。主程序同属性先 Restore 后 Publish，出现 `coreclr.dll` 即判 AOT 被跳过并失败。`OnlineHost` 独立分两步 Restore、Publish 到同一目录，清理 PDB、XML、宿主 `runtimeconfig.json` / `.deps.json` / `OnlineHost.dll` 及嵌套 `publish`，最后无参数运行 `OnlineHost.exe`，退出码为 2 或 6 才通过。脚本不压缩 zip，发布时必须使用整个输出目录；缺少 `OSTGUI.pri`、`.xbf`、Assets、运行时文件或宿主都会导致启动或联机失败。

Restore 与 Publish 必须分开且属性一致，否则 XAML 编译可能不执行，或因资产缺 NativeAOT 运行时包而静默退化为 JIT；`coreclr.dll` 检查和宿主自检拦截这种降级。

## 发布目标与项目边界

`OSTGUI.csproj` 的 `CopyWinUIResourcesToPublish` 在 Publish 后补复制根级 `.xbf`、`OSTGUI.pri` 并递归复制其余 `.xbf`，排除发布目录与嵌套 `publish`；新增 XAML 子目录自动纳入，非 XBF 内容仍需 Content 或 Resource 声明。`CopyOnlineHostToOutput` 和非 AOT 时的 `CopyOnlineHostToPublish` 复制宿主输出目录全部文件，不能只拷 `OnlineHost.exe`；宿主缺 exe 时只报 MSBuild 警告，联机会失效。

`OnlineHost` 在 GUI 中只作构建顺序依赖（`ProjectReference` 的 `ReferenceOutputAssembly=false`），必须继续独立发布；把宿主合进 GUI 程序集会让 AOT 宿主不可用，而联机调用即发即忘，失败不报。`NoSteamLauncher` 是嵌入 `Resources\**\*` 的 `net8.0` 类库，不单独出 exe。

Windows App SDK 按需引用子包，不引用会带入未使用 AI、ML、Search、Widgets 原生负载的整包；新增组件须确认实际使用并重新做 AOT 验收。其余依赖与资源以 csproj 为准，原生封装需要项目启用的 `AllowUnsafeBlocks`。

## AOT 编码约束

### 绑定与集合

会被 `{Binding}` 读取的类型要 `partial` 并加 `[WinRT.GeneratedBindableCustomProperty]`；绑定属性和命令手写，通知用 `SetProperty` / `OnPropertyChanged`，命令在构造函数实例化。不要依赖 `[ObservableProperty]`、`[RelayCommand]` 源生成成员，AOT 绑定提供器看不到它们，值会恒为默认且不报错。不用 XAML 绑定的 `LuaEditorView`、`AboutView` 和不直接绑定的 `MainViewModel` 除外，其余绑定视图通过带特性的 ViewModel 或模型。

绑定到 `ItemsSource` 的集合属性声明为 `IList<T>`，后备字段用 `ObservableCollection<T>`，setter 写成 `value as ObservableCollection<T> ?? new(value)`；声明为 `ObservableCollection<T>` 可能让赋值抛 `E_INVALIDARG`。`SearchPage.ApplyListFallback` 在 `Loaded` 和每次搜索结束后，把 `VM.SearchResults.ToList()` 的新快照赋给 `ResultGrid.ItemsSource` 和 `ResultList.ItemsSource`；AOT 下集合变更通知传不到控件，每次必须赋全新 `List<T>`，无结果也给空列表清旧卡片，绝不能赋 `null`，否则可能在 CoreMessagingXP 崩溃。

### 投影、JSON 与原生互操作

XAML/WinRT 投影对象不要用 `is`、`as` 或硬转判断派生类型，AOT 下可能静默判负或抛 `InvalidCastException`；用 `WinRT.CastExtensions.As<T>()` 并处理失败，或只判 null 并把属性读写交给运行时名称解析。例如 `Presenter.As<OverlappedPresenter>()` 和 `CardHover` 的 `RenderTransform ??= new ScaleTransform()`。`CardHover` 使用 XAML 动画、变换与系统阴影，不能再对同一元素调用 `ElementCompositionPreview.GetElementVisual`，否则会抛 `UnauthorizedAccessException` 使悬浮无反应。

所有 `JsonSerializer` 调用必须传源生成上下文的 `JsonTypeInfo`，不用反射重载。`Services/AppJsonContext.cs` 定义 `config.json`（缩进、中文不转义）、普通缩进、紧凑三套上下文和读取旧配置的 `LegacyJsonContext`；`NoSteamLauncher` 使用 `NoSteamJsonContext`。选项不能写进特性时静态缓存 `new XxxContext(options)` 实例。新增落盘结构要补 `[JsonSerializable]`，不要序列化匿名类型或 `Dictionary<string, object>` 里的运行时对象，否则会抛 `NotSupportedException`。进程间握手沿用纯文本 `session-request.txt`、`appid-changer.txt`；`JsonDocument.Parse` 读第三方响应不受限制。

泛型 `Marshal.PtrToStructure<T>` 的 T 要加 `[DynamicallyAccessedMembers(PublicConstructors | NonPublicConstructors)]`，当前 `NativeWrapper<TNativeFunctions>`、`Callback<TParameter>` 已标注；泛型委托包装加 `where TDelegate : Delegate`，新增原生接口沿用现有 `GetDelegate<T>` 写法，避免 ILC 报 IL2091 / IL3050。

### 页面生命周期

页面全部启用 `NavigationCacheMode=Enabled`，会反复 `Loaded` / `Unloaded`。对单例 VM、静态日志集合和主窗口事件的订阅要在 `Loaded` 先 `-=` 再 `+=`、在 `Unloaded` 退订，并停掉页面计时器，否则会重复订阅或让静态对象长期持有页面；日志面板和搜索页的具体处理见 [日志与诊断](logging-and-diagnostics.md)。

## 依据与验证

`build-jit.bat` 后运行 Debug 产物 `OSTGUI.exe --trainer-selftest`，退出码必须为 0；发布运行 `build-aot.bat`，确认 `[OK] exit=0`、宿主自检返回 2 或 6，并检查 `.build\OSTGUI\publish-aot\` 含有 `OSTGUI.exe`、`OnlineHost.exe`、`OSTGUI.pri` 和各级 `.xbf`，不含 `coreclr.dll`、`OSTGUI.dll`、主程序或宿主的 `runtimeconfig.json`、`OnlineHost.deps.json`、`OnlineHost.dll`。再对发布产物运行 `OSTGUI.exe --trainer-selftest` 并从发布目录启动、操作改动涉及的页面；自检不覆盖 XAML 绑定和窗口创建。提交前运行 `tools\doc-check.ps1`；构建入口、手工检查与宿主行为见 [开发与验证](../testing.md)。

发布警告不等于失败但不能忽略：现有 AOT 日志中 `ConfigService.StructureSelfCheck` 的反射遍历会报 IL2075，它只在自检使用，不要复制到运行时路径。验收以发布成功、输出形态、自检和实际运行结果为准。

## 未确认与边界

- 本次未重跑完整 `build-aot.bat`，未重测发布体积或内存；依据脚本、项目文件与现有产物和日志核对。脚本不整体清空输出目录，只清理列出的残留，打包前宜使用全新目录。
- 宿主无参数自检假定 `%LOCALAPPDATA%\OSTGUI\session-request.txt` 不存在；宿主优先消费该请求，脚本注释里的 `session-request.json` 是旧称呼，若有未处理请求自检可能不返回 2 或 6。
- 不同 VS、MSBuild、Windows SDK 组合和干净机器还原未逐一验证；新增控件或 WinRT 投影类型后需在 AOT 产物上实测，当前没有覆盖所有类型的自动化测试。
