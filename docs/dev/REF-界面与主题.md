# REF-界面与主题（GUI 侧）

> 何时读：改显示效果三档、主页布局、设置页布局 / 搜索 / 缩放，或核对背景采样色值时。
> 管什么：显示效果三档（无 / 云母 / 亚克力）实测、主题下拉、中性 2×2 主页布局 / 状态模型 / 响应式与设置页布局 / 搜索 / 拖拽缩放实现事实。
> 不写什么：「关于」弹窗的实现见 `main/Views/AboutView.xaml` 头注释与 `MainWindow.NavAbout_Tapped`；UI 偏好与尺寸不记。

## 显示效果（无 / 云母 / 亚克力）实测

- 实现方式：给 `Window.SystemBackdrop` 赋 `null` / `MicaBackdrop` / `DesktopAcrylicBackdrop`（WASDK 1.6）；设置页下拉写 `config.json` 的 `Appearance.BackdropMode`，默认 `acrylic`。
- **关键结论：`SystemBackdrop = null` 的窗口底色跟随的是「系统主题」，不是「应用主题」**。修复前在「浅色应用主题 + 深色系统」下采样到 `#808080` / `#D9D9D9`，导航栏处直接露 `#000000`（浅色界面压在深色底上，观感发灰发脏）。修法 = `RootGrid` 里铺一层 `{ThemeResource SolidBackgroundFillColorBaseBrush}` 的 `SolidBackdrop`，只在「无」档显示（浅 `#F3F3F3` / 深 `#202020`）；云母与亚克力跟随应用主题，无需干预。
- 亚克力观感：壁纸色块明显透出且重度模糊（深浅两套主题都成立）；云母只是极淡的色调偏移；两者肉眼可区分，截图文件体积也差一档（同窗口 138 KB / 340 KB / 825 KB）。
- 系统要求：云母 Win11 22000+、亚克力 Win11 22621+；不支持时框架静默回落纯色底（不抛异常）。
- 三档采样色值（本机 Windows 11 build 26200 / 25H2，窗口 2398×1695 @2.25x，窗口内三处背景像素）：

| 应用主题 | 档位 | 内容区右上 | 内容区右下 | 导航栏中部 |
|---|---|---|---|---|
| 浅色 | 无 | `#F9F9F9` | `#FDFDFD` | `#F3F3F3` |
| 浅色 | 云母 | `#F8F9FC` | `#FDFDFE` | `#F0F3F9` |
| 浅色 | 亚克力 | `#EEEFF2` | `#FAFAFA` | `#E1EAE8`（带壁纸色偏） |
| 深色 | 无 | `#272727` | `#272727` | `#202020` |
| 深色 | 亚克力 | `#2C2F41` | `#3A3A3C` | `#2A3130`（带壁纸冷色偏） |

## 设置页布局与交互（2026-12）

- **单列锚点**：常规 / 外观 / 游戏与入库 / 其他四类同处一个 `ScrollViewer` 的 `PaneHost`，左侧 `CategoryRail` 只做定位；点击调 `ScrollViewer.ChangeView(null, sectionTop, null, false)` 平滑滚到分区顶部，`ViewChanged` 反向更新高亮（程序化滚动中间帧不抢选中项，到底归最后一类）。
- **栏宽比例**：宽布局内容区 : 导航栏 ≈ φ² : 1；`rail = round((页宽 − 80 左右内边距 − 28 栏间距) / (1 + 2.618033988749895))`，夹在 208–300 逻辑像素；XAML 初始栏宽 232、`BodyGrid.ColumnSpacing` 28。
- **窄布局**：`SettingsRoot` 实际宽度 `< 860` 时收起 `CategoryRail`（`RailColumn.Width = 0`），显示顶部 `CategoryCombo`（`PlaceholderText="选择分类"`），同一套索引驱动定位。
- **搜索**：页眉 300 宽 `AutoSuggestBox` 与「设置」标题同一行；关键词按空白拆分、全部命中（AND）、忽略大小写。匹配以卡片为最小过滤单位：各分区 `StackPanel` 的直接 `Border` 子项内所有 `Tag="search"` 的 `TextBlock` 文本。`CardTitleStyle` / `SettingTitleStyle` / `SettingDescriptionStyle` 三个 Style 自带 `Tag=search`；清单源/请求码源的动态名称、徽标和 `API Key / Token` 另行标记。
- **荧光笔**：命中片段用 `TextHighlighter`（背景 `#FFFFE45C`、前景 `#201A00`），重叠 / 相邻区间合并；未命中的卡片收起，空分区及对应分类入口隐藏；搜索框左侧显示「N 个结果 / 无匹配」。
- **无结果**：`visibleCards == 0` 时四个分类入口全部保留并取消选中，点击分类先清空搜索再定位；内容区显示卡片式 `SearchEmptyState`（放大镜 +「未找到匹配的设置项」+ 提示 + 普通「清除搜索」按钮）。
- **时序**：过滤后先 `PaneHost.UpdateLayout()` 再定位，否则读到折叠前旧坐标会把首个结果滚出视口；程序化改搜索词走 `SetSearchQuery` 抑制 `TextChanged` 重入。
- **主题下拉**：`SettingsViewModel.ThemeIndex`（0 浅色 / 1 深色 / 2 跟随系统）与 `ThemeMode` 双向映射。
- **拖拽缩放**：`MainWindow.WndProcHook` 把 `WM_ENTERSIZEMOVE / WM_EXITSIZEMOVE` 转发为 `WindowSizeMoveStarted / WindowSizeMoveEnded`（仅交互式拖拽触发）；拖拽期间首次尺寸变化收起 `SettingsScroll`、显示三块卡片式 `ResizeSkeleton`，只让骨架 / 标题 / 搜索框 / 导航随窗口重排，松手恢复真实内容并 `UpdateLayout` + 同步高亮；纯移动窗口不触发。
- **非交互尺寸变化**：由 100ms 防抖定时器在停手后一次性 `ApplyResponsiveLayout`（栏宽 / 间距没变不写属性），防抖期间 `OnSettingsViewChanged` 不更新高亮。
- **实测**（本机 AOT，150 步 × 12ms 脚本缩放循环）：整页逐帧重排约 31–33 ms CPU/步；防抖后同量级；交互骨架预览约 13 ms/步，低于 60fps 的 16.7ms 帧预算。

## 主页布局（2026-12）

- **结构与气质**：页眉只有「OSTGUI」字标与副标题（字标 36px Bold，比设置 / 入库管理等页面的 32px 中文标题略大一号，补偿全大写拉丁字母较矮的墨迹，又不至于按字高对齐后显得过大；主页不加载、不显示 `logo-512.png`，该资源仅留给「关于」弹窗）→ 2×2 非对称卡片 → 低对比度彩蛋页脚；常规窗口内容 `MaxWidth=960` 居中、顶部 24 / 底部 16、标题到内容与内容到页脚各留 20；最大化 / 大窗口进入展开模式（见下条）。**页面不使用任何彩色卡片**：左上状态卡用 `LayerFillColorDefaultBrush`，其余三张用 `CardBackgroundFillColorDefaultBrush` + `CardStrokeColorDefaultBrush`；全部大卡片统一圆角 16。装饰图标用 Fluent 字形配 `TextFillColorSecondaryBrush`（深色下为灰白、浅色下为中性灰），不再铺蓝色图标底；颜色只保留主操作按钮的系统强调色、状态点的语义色和封面图片本身。
- **2×2 布局**：`DashboardGrid` 两列 `1.8* : *`、列距 16、行距 16。左上 `StatusCard`（左：状态原点 + `StatusMessage` 27px 半粗标题 + 可选的 `StatusDescription` + 唯一主操作按钮「搜索入库 / 查看安装说明」+ 中性文件夹图标与 Steam 路径；右：左侧细分隔线后的三项事实列「Steam 客户端 / 内核组件 / 内核版本」，绑定 `SteamRunningText` / `OstStatusText` / `KernelVersionText`）；右上 `LibraryCard`（标题 + 中性图标、`TotalGamesText` 48px 大数字 +「款游戏」、底部 `LibrarySummaryText`，行定义 `Auto / * / Auto` 让数字垂直居中）；左下 `RecentCard`（只有标题「最近更新」，不再放「全部游戏 >」按钮；三张封面内容直接排在同一张卡里，无内层卡片背景，`ItemsRepeater` 用 `UniformGridLayout ItemsStretch=Fill`、`MinItemWidth=120`、`MaxRowsOrColumns=3`、间距 12、`VerticalAlignment=Center`）；右下 `QuickCard`（单张中性分组卡里四行 46px 入口：入库管理 / 成就 / 修改器 / 联机，36px 内缩分隔线；修改器行尾绑定 `TrainerSummaryText`）。右下「入库管理」是进入游戏库的唯一按钮入口（左侧导航常驻），状态卡不再放第二个入库按钮。默认及当前用户窗口实测 `HomeScroll` 竖向 `ViewSize=100%` 且 `VerticallyScrollable=false`，整页一屏饱满展示（状态卡四边内边距 24；为容纳放大后的字标，纵向节奏比初版收紧，但 2×2 结构不变）。
- **宽屏展开（最大化 / 大窗口）**：`ApplyResponsiveLayoutCore` 用视口实际宽度判定：可用宽 ≥ 880 且原始内容宽 ≥ 1160 时进入 `LayoutExpanded`，`ContentRoot.MaxWidth=1600`、左栏流式伸展、右栏固定 500、列距 18、行距 22；页边距改为顶部 32 / 底部 24，`ContentRoot.Spacing=28`。展开时状态卡四边内边距 42、标题 34px、主按钮高 50，右侧三项事实由竖排改为横排（间距 40，值 19px）；游戏库内边距 34/32/30，数字 72px；最近更新标题 19px，封面高度按 `左栏宽 = 布局宽 − 18 − 500`、`卡内宽 = 左栏宽 − 54`、`单列宽 = (卡内宽 − 24) / 3`、`封面高 = round(单列宽 / (460/215))`（夹在 80–160px）实时计算，名称 / 徽标 / 日期字号随之在 14–19 / 10.5–12.5 / 11.5–13.5px 间缩放；快捷操作行高按列宽缩放（58–74px），显示灰色单行功能说明（入库管理 / 成就 / 修改器 / 联机），标题 16.5px、图标 19px。文档绑定尺寸由 `HomeRecentGame` 的手写带通知属性 `CoverHeight` / `TitleFontSize` / `BadgeFontSize` / `DateFontSize` 提供，页面在布局变化与 `RecentGames` 更新时写入。最大化 ↔ 还原都会触发 `Page.SizeChanged` / `PageHost.SizeChanged`，每次写全对应模式属性，不会残留展开档尺寸。本机 3868×2080 最大化实测铺满宽度、整页一屏（`ViewSize=100%`、`VerticallyScrollable=false`），还原后所有卡片回到常规档。
- **状态模型**：`DescribeHealth(hasSteam, injected, running)` 只产出 `HomeHealth(Tone, Message, Description, IsReady, ActionText, ActionGlyph)`，已删掉口号式 `StatusHeadline`。就绪 = Steam 目录有效且两个内核 DLL 齐全（Steam 未运行仍算就绪）→「环境就绪」；缺 DLL → caution「缺少关键 DLL」；无目录 → error「未发现 Steam」；未就绪时唯一强调按钮改为「查看安装说明」。`StatusDescription` 只在有实际提示时显示（未就绪原因，或就绪但 Steam 未运行时提示启动客户端）；就绪且 Steam 正在运行时 Description 为空，`HasStatusDescription` 让说明行整行折叠，避免把右侧事实列再念一遍。`ActivateAsync` 立即检查并启动 3 秒 `DispatcherQueueTimer`，`Deactivate` 停表并递增快照版本丢弃在途刷新；`MainViewModel` 不持有状态轮询。`StatusTone` 在 code-behind 只改 `StatusDot.Fill`（ready 深 `#34D399` / 浅 `#059669`，caution 深 `#FBBF24` / 浅 `#D97706`，error 深 `#F87171` / 浅 `#DC2626`，深浅由 `ThemeColorHelper.IsDarkTheme` 判断）；状态卡没有次级按钮。
- **内核版本**：仅进入主页时强制重读已部署 `OpenSteamTool.dll` 的文件版本；3 秒轮询只在目录 / 注入状态变化时重读。`KernelVersionText` 只放版本号（如 `1.2.4`），未注入或读不到时为 `—`；不再拼「内核版本」前缀。
- **概览快照**：入库总数、版本分布与最近更新来自 `LibraryScanner.ScanLibraryAsync`，修改器摘要来自 `TrainerBindingService.Load`（`Task.Run`）；不绑定 `LibraryViewModel` 的可变集合，不触发补名、搜索过滤或主题重扫联动。名称只查 `GameNameCacheService` 本地缓存；封面只读 `CoverImageService.CacheDir\<appid>.jpg`，缺失显示中性占位图标，不在主页下载或迁移。读不到 / 读取中显示文字或 `—`，不先闪 0。
- **最近更新**：`PickRecentGames` 跳过 `AppID == "N/A"` 的合成条目与 `LastModified == default` 的 `steamtools.lua` 引用条目，只按 Lua 文件修改时间倒序取前三款主游戏。常规每项为 80px 高圆角 10 封面（左栏约 150–180px 宽，`UniformToFill` 裁切很小），展开时封面与文字随列宽放大（见上条）、名称、版本模式徽标与日期；日期取文件修改时间的月日，不代表入库时间。没有可展示条目时在同一张卡片里居中显示说明。旧版自定义列宽补丁 `UpdateRecentCardWidths` 已随布局重做移除。
- **响应式**：`ApplyResponsiveLayoutCore` 取 `HomeScroll.ViewportWidth` 与 `Page.ActualWidth` 的较小值（有竖向滚动条时前者才是实际可排版宽度），页面 `SizeChanged` 与 `PageHost.SizeChanged` 触发，`_inResponsiveLayout` 防重入；只改布局、不重扫数据。三种模式：`LayoutRegular`（可用宽 ≥ 880 且内容宽 < 1160，内容上限 960，2×2、左 1.8* 右 *）、`LayoutCompact`（可用宽 < 880）、`LayoutExpanded`（内容宽 ≥ 1160）。紧凑模式：`DashboardGrid.RowDefinitions` 动态增为 4 行、列定义改回 `1.8* / *`，按状态 → 游戏库 → 最近更新 → 快捷操作单列排列，每张卡跨两列、`MaxWidth=640`、`RowSpacing=16`（行定义必须同步增删，少定义会重叠、留空行会多占间距）；内容宽 `<560` 收起状态卡右侧事实列；`<360` 状态卡内边距收到 16、状态标题字号 22；页眉 `<400` 使用说明只留图标（保留 Tooltip 与无障碍名）、`<300` 只留字标并收起副标题、`<220` 隐藏说明按钮。模式切换时才清空重建行列定义，同一模式内宽度连续变化只更新卡片指标，避免最大化动画期间反复重建集合。
- **自检**：`HomeViewModel.SelfCheck` 挂在 `--trainer-selftest`，覆盖三种环境状态的色调 / 结论 / 说明 / 主操作（就绪且 Steam 运行时说明必须为空，避免重复）、入库与修改器摘要（含越界夹取）、最近更新排序与过滤（跳过合成配置与无文件时间条目）。

## 相关（只是指路，不在此展开）

- **「关于」弹窗**（侧边栏 → 弹窗，不切页）：实现事实在 `main/Views/AboutView.xaml` 头注释与 `MainWindow.NavAbout_Tapped`（外壳、宽度口径、图标与许可落点、技术栈三枚官方 mark 与两套主题色）；WinUI 侧的两个坑：`ContentDialog` 别设 MinWidth/MaxWidth 见工作区 `doc/开发经验.md` §一；`KeyboardAcceleratorPlacementMode` 要 `Hidden` 见 `main/Views/AboutView.xaml` 头注释（默认 `Auto` 会把按键名拼进各处 tooltip）。
