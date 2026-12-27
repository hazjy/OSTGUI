# 界面与显示效果

> 适用范围：修改窗口外壳、主题与显示效果、主页仪表盘、设置页布局与交互时。
> 最近核对：2026-12-27，窗口与页面 XAML、代码后置、ViewModel、配置模型与主题辅助类。

## 窗口外壳与主题

`MainWindow` 负责窗口外壳：左侧导航依次是主页、搜索入库、入库管理、修改器、联机、Denuvo、更多工具；「更多工具」是默认折叠的纯展开按钮（`NavigationViewItem`，`IsExpanded=false`、`SelectsOnInvoked=false`），`MenuItems` 默认没有子项，点击它只展开或收起，不切页也不占用导航选中强调色。`WindowConfig.FoldedNavigationTags` 保存用户选择收进该分组的页面 Tag，默认空列表即谁都不折叠，设置页「侧边栏宽度」下方提供搜索入库、入库管理、成就、修改器、联机、Denuvo、模拟器七个复选框；勾选后 `SettingsViewModel` 自动保存并调用 `MainWindow.ApplyNavigationFolding` 重排，全部取消时不创建分组，当前页被分组时恢复选中并按需展开。导航项每次由 `ApplyNavigationFolding` 创建全新 `NavigationViewItem` 实例，不跨 `MenuItems` 集合搬运已生成项；图标统一经 `CreateNavigationIcon` 创建并显式设置 `FontSize=16`，与 NavigationViewItem 模板的 16 高图标框一致。不能依赖动态 `FontIcon` 的默认字号：默认字号更大，部分重排或主题切换后会按未缩放字形绘入小框，右侧笔画被裁切；底栏静态 XAML 图标不经过这条代码路径。动态项同时设置与原 XAML 相同的 AutomationId（`NavHome`、`NavSearch`、…、`NavMoreTools`），保持 UIA 脚本与辅助技术可定位。主页与底部入口不参与。底部是重启 Steam、设置和关于。主页快捷入口切到折叠子项时由 `HomePage.FindNavigationItem` 递归定位并展开父项。`GoToPage` 通过 `Frame.Navigate` 播放原生页面过渡并关闭返回栈；页面复用依赖各页 XAML 的 `NavigationCacheMode="Enabled"`，所以事件订阅必须按 `Loaded` / `Unloaded` 成对处理。窗口最小 800×560 逻辑像素，启动时按保存的还原态位置与大小恢复并夹到显示器工作区，关闭时保存；上次最大化则在 `Activate` 前通过 `Presenter.As<OverlappedPresenter>()` 恢复。

应用主题来自 `Appearance.ThemeMode`（`light` / `dark` / `auto`，默认 `auto`），显示效果来自 `Appearance.BackdropMode`（`none` / `mica` / `acrylic`，默认 `acrylic`）。设置页的 `ThemeIndex`、`BackdropIndex` 分别映射到这些值，未识别值回落到 `auto`、`mica`。`ApplyThemeAndChrome` 写 `RootGrid.RequestedTheme`、更新 `ThemeColorHelper` 和标题栏按钮颜色，库页已加载时刷新一次，让依赖主题的转换器重新取值。

应用内主题与系统主题要分开：XAML `{ThemeResource}` 跟随 `RootGrid`，而 `Application.Current.Resources` 和代码创建的 `ContentDialog` 跟随系统主题。代码创建弹窗必须调用 `Helpers.PopupTheme.Apply`；代码搭建弹窗内容时从 `MainWindow.xaml` 的隐藏取样点 `BrushProbe` 取主题画刷。`ApplyBackdrop` 把三档分别设为 `null`、`MicaBackdrop`、`DesktopAcrylicBackdrop`。`SystemBackdrop=null` 时窗口底色跟随系统主题，因此 `none` 档显示一层取应用主题的 `SolidBackdrop`，其余档隐藏。主题与背景改动立即生效，但只写内存配置，窗口关闭时才随 `config.json` 落盘。

## 主页仪表盘

主页由 `HomePage.xaml(.cs)` 和 `HomeViewModel` 实现。页眉只有「OSTGUI」字标、副标题和使用说明按钮，不显示应用图标。主体是 2×2 卡片：运行状态与三项事实、游戏库数量与版本分布、最多三列封面内容的最近更新、四行快捷操作。卡片表面只用中性主题画刷，彩色只来自系统强调色主按钮、状态点语义色和封面图；不要把图标或整张卡片铺成强调色。最近更新没有内层卡片背景，缺封面时显示占位图标；主页的入库管理入口在快捷操作，不在最近更新卡放「全部游戏」按钮。

`HomeViewModel` 不共享 `LibraryViewModel` 的可变集合，也不触发补名、过滤或联网取封面。运行状态由 `RefreshStatus` 读取 Steam 目录、客户端进程和 `SteamDllService.IsOSTDllInjected()`，交给 `DescribeHealth(hasSteam, injected)`：无目录为 error「未发现 Steam」，有目录但未注入或 DLL 不齐为 caution「缺少关键 DLL」，两者都未就绪、主操作为「查看安装说明」；有目录且已注入为 ready「环境就绪」，主操作为「搜索入库」。是否就绪只看目录与 DLL，与 Steam 是否运行无关；就绪时 `StatusDescription` 为空，Steam 运行状态由右侧事实列显示，不再由说明行重复。`KernelVersionText` 只放版本号，未注入或读不到为「—」。状态点颜色按 `ThemeColorHelper.IsDarkTheme` 和 `StatusTone` 设置。

`ActivateAsync` 进入主页时立即强制刷新状态并启动 3 秒轮询；轮询只在目录或注入状态变化时重读内核版本，重新进入主页则强制重读。`Deactivate` 停表并递增刷新版本号，让在途概览结果失效；`HomePage.Unloaded` 和窗口关闭都会调用它。概览在 `RefreshDashboardAsync` 中只读本机：修改器绑定走 `TrainerBindingService.Load`，游戏库走 `LibraryScanner.ScanLibraryAsync`；名称只查 `GameNameCacheService`，封面只读 `CoverImageService.CacheDir` 下已有的 `<appid>.jpg`，不在主页下载。最近更新由 `PickRecentGames` 跳过 `N/A`、空 AppId 和无文件时间的条目，按 Lua 修改时间倒序取前三；日期是文件修改日，`UnlockDisabled` 为真时徽标显示「已禁用解锁」。扫描或读取失败、空库、无最近条目分别显示对应空态，不能把失败当成 0 条。`HomeViewModel.SelfCheck` 覆盖状态映射、摘要和最近条目筛选。

### 响应式布局

主页在 `SizeChanged` 中按可用宽度分三档：小于 880 为紧凑单列，四张卡各跨两列、最大宽 640；否则按内容宽确定常规 2×2（小于 1160，内容最多 960）或展开 2×2（达到 1160，右栏固定 500，内容最多 1600）。网格行列定义只在档位切换时重建；紧凑档要同步增删行定义和四张卡的位置。展开档的封面高度、字号和快捷操作行高由 `UpdateResponsiveMetrics` 按列宽推导，右栏宽度、卡片留白或三列间距变化必须同步修改计算。当前展开档固定扣除 54，而卡片实际边框加左右内边距为 58，调整时需一起核对。`ApplyCardVisuals` 每次写全所有随档位变化的属性，其他档位必须复位展开档设置，否则最大化与还原来回切换会残留属性。

## 设置页布局与交互

设置页只有一个 `SettingsScroll`，常规、外观、游戏与入库、其他是同一 `PaneHost` 中的连续分区，不是页签。左侧 `CategoryRail` 与窄布局顶部 `CategoryCombo` 只做定位：点击后同步选择并平滑滚到分区顶部，滚动时按分区顶部与视口关系反选分类；页面宽度小于 860 时收起侧栏改用下拉，宽布局按内容与侧栏约 2.618:1 计算栏宽并夹在 208–300。

设置搜索在页眉 `SettingsSearchBox` 实时过滤，关键词按空白拆分、全部命中、忽略大小写。以分区 `StackPanel` 的直接 `Border` 子项为一张卡片，只匹配后代中带 `Tag="search"` 的 `TextBlock`；三个文本样式自带标记，动态名称和密钥标签需要显式补上。命中卡片保留并加黄色 `TextHighlighter` 高亮，未命中收起；只显示有命中的分区。无命中时保留四个分类入口、清空选中并显示 `SearchEmptyState`，点击分类会先清搜索再定位。过滤后先 `PaneHost.UpdateLayout()` 再滚动定位，避免使用折叠前的旧坐标。

非交互改变宽度时用 100ms 收敛计时器；交互拖拽由 `MainWindow` 的 `WM_ENTERSIZEMOVE` / `WM_EXITSIZEMOVE` 驱动，缩放期间用三块 `ResizeSkeleton` 替代真实内容，松手后恢复真实内容并按最终宽度重排。设置页当前没有内核注入或卸载入口，内核状态由 `SteamDllService` 查询。各设置项只写内存配置，窗口关闭时统一落盘；强制结束进程可能丢失未保存修改。侧边栏宽度的「应用」按钮在命令写回配置后没有显式触发可用状态刷新，是否立即变灰未实测。

## 依据与验证

入口在 `main/MainWindow.xaml(.cs)`、`Pages/HomePage.xaml(.cs)`、`Pages/SettingsPage.xaml(.cs)`、`ViewModels/HomeViewModel.cs`、`ViewModels/SettingsViewModel.cs` 及关联的 `Models`、`Helpers`。纯逻辑验证运行 `OSTGUI.exe --trainer-selftest`，退出码必须为 0；其中 `HomeViewModel.SelfCheck` 覆盖状态、摘要和最近更新筛选，`ConfigService.SelfCheck` 覆盖配置结构与迁移。XAML 视觉、窗口恢复、拖拽预览和材质效果没有自动化测试，按 [开发与验证](../testing.md) 手工核对。

## 未确认与边界

- 本轮只对照源码与配置，没有重新截图、采样颜色或测帧耗时；不同 Windows 版本的材质表现与不支持时的回落未复测。
- `ApplyNavigationPaneWidth` 未显式发出 `CanApplyNavigationPaneWidth` 的属性变更通知，按钮变灰时机需要实测。
