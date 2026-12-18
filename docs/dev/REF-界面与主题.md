# REF-界面与主题（GUI 侧）

> 何时读：改显示效果三档、主页工作台、设置页布局 / 搜索 / 缩放，或核对背景采样色值时。
> 管什么：显示效果三档（无 / 云母 / 亚克力）实测、主题下拉、主页白色 SVG 图标 / 状态条 / 游戏库紧凑列表 / 响应式与设置页布局 / 搜索 / 拖拽缩放实现事实。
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

## 主页工作台（2026-12）

- **结构**：页眉只有「OSTGUI」字标与「使用说明」，不再加载 `logo-512.png`（该资源仅留给「关于」弹窗）→ 标准主题卡片上的紧凑运行状态条 → 左侧「游戏库」（标题下摘要 + 最近改动紧凑列表）与右侧「快捷操作」（单张分组卡四行入口）→ 低对比度彩蛋页脚；宽布局内容 `MaxWidth=920` 居中。已移除早先的渐变主卡、同心轨道插画、大口号、第二按钮与四张同构统计卡；两套应用主题都只用 `ThemeResource` 卡片与文字画刷，只有状态点和唯一的 `AccentButtonStyle` 操作带强调色。
- **白色线条图标**：`main/Assets/Icons/*.svg` 是 24×24 网格、1.8 描边、圆头圆角的纯白线描 SVG（`status-ready` / `status-alert` / `library` / `award` / `wrench` / `globe` 共 6 枚）；csproj 以 `Content` 复制到输出与发布目录，XAML 用 `SvgImageSource UriSource="ms-appx:///Assets/Icons/*.svg"` 读取。所有图标统一放在 `HomeInkTileBrush`（`#FF2B3038` 中性石墨，不带蓝）圆角底上：状态条 54→内图标 26，快捷入口 30→内图标 16。白色是按用户要求先试的统一图标色，两套主题都不随文字反色。
- **状态结论与事实行**：`DescribeHealth(hasSteam, injected, running)` 只产出色调 / 结论 / 主操作：就绪 = 目录有效且两个 DLL 齐全（Steam 未运行仍算就绪），结论「环境就绪」、按钮「搜索入库」；缺 DLL 为 caution「缺少关键 DLL」；无目录为 error「未发现 Steam」；未就绪时主操作改为「查看安装说明」。`BuildStatusFacts` 单独拼一行可测事实：「Steam 运行中/未运行 · 关键 DLL 已注入/未注入 · 内核版本 x.y.z」，未注入或版本未知时不拼内核段；路径行仅在 `HasSteamPath` 时显示。
- **轮询与着色**：`HomeViewModel.ActivateAsync` 立即检查并启动 3 秒 `DispatcherQueueTimer`，`Deactivate` 停表并递增快照版本丢弃在途刷新；`MainViewModel` 不持有状态轮询。`StatusTone` 触发 code-behind 只改两处：状态点颜色（ready 深 `#34D399` / 浅 `#059669`，caution 深 `#FBBF24` / 浅 `#D97706`，error 深 `#F87171` / 浅 `#DC2626`，深浅由 `ThemeColorHelper.IsDarkTheme` 判断）与状态 SVG（ready → `status-ready.svg`，caution / error → `status-alert.svg`）；图标本身始终纯白。
- **内核版本**：仅进入主页时强制重读已部署 `OpenSteamTool.dll` 的文件版本；3 秒轮询只在目录 / 注入状态变化时重读。这样在设置页原地覆盖新版 DLL 后返回主页能立刻刷新版本号，又不必每 3 秒读一次版本资源。
- **概览快照**：`LibraryScanner.ScanLibraryAsync` 供总数与最近条目，`TrainerBindingService.Load`（`Task.Run`）供绑定数；不绑定 `LibraryViewModel` 的可变集合，不触发补名、搜索过滤或主题重扫联动。摘要由 `SummarizeLibrary` 拼成「共 N 款 · 自动更新 X · 固定版本 Y」，空库为「还没有入库游戏」；修改器摘要由 `SummarizeTrainers` 挂在快捷入口「修改器」行尾（已启用 N 项 / 已启用 X / Y 项 / 尚未绑定修改器）。名称只查 `GameNameCacheService`；封面只读 `CoverImageService.CacheDir\<appid>.jpg`，缺失显示中性占位图标，不在主页下载或迁移。读不到 / 读取中给文字状态，不先闪 0。
- **最近更新列表**：`PickRecentGames` 跳过 `AppID == "N/A"` 的合成条目与 `LastModified == default` 的 `steamtools.lua` 引用条目，只按 Lua 文件修改时间倒序取前三款主游戏。每行是 124×58 圆角缩略图（≈460×215 比例）+ 名称 + 版本模式徽标 + AppID，右侧为文件修改月日（不代表入库时间）；`ItemsRepeater` 纵向默认 StackLayout，无封面墙、无自定义列宽计算。无可展示条目时在同一张 `MinHeight=222` 卡片内居中显示说明。
- **响应式**：`ApplyResponsiveLayoutCore` 取 `HomeScroll.ViewportWidth` 与 `Page.ActualWidth` 的较小值作为可用宽（有竖向滚动条时前者才是实际可排版宽度），页面 `SizeChanged` 与 `PageHost.SizeChanged` 都触发，`_inResponsiveLayout` 防重入；只改布局属性、不重扫数据。页面 `<880` 时 `QuickPanel` 移到游戏库下方并跨两列、`LowerGrid.RowSpacing=24`，两者仍限宽 620；内容宽 `<760` 唯一主按钮由右侧移到文字下方左对齐（`StatusGrid.RowSpacing=14`）；`<360` 状态卡内边距收到 16、标题字号 20；`<300` 收起状态图标、文字与按钮改跨三列且 `StatusGrid.ColumnSpacing=0`；页眉 `<400` 使用说明只留信息图标（保留 Tooltip 与无障碍名）、`<300` 只留标题、`<220` 隐藏说明按钮；内容宽 `<240` 隐藏「全部游戏」（左侧导航与快捷「入库管理」仍可达）。
- **自检**：`HomeViewModel.SelfCheck` 挂在 `--trainer-selftest`，覆盖三种环境状态的色调 / 结论 / 主操作、事实行（含未注入不显示版本、版本未知不拼空段）、库与修改器摘要（含越界夹取）、最近更新排序与过滤（跳过合成配置与无文件时间条目）。

## 相关（只是指路，不在此展开）

- **「关于」弹窗**（侧边栏 → 弹窗，不切页）：实现事实在 `main/Views/AboutView.xaml` 头注释与 `MainWindow.NavAbout_Tapped`（外壳、宽度口径、图标与许可落点、技术栈三枚官方 mark 与两套主题色）；WinUI 侧的两个坑：`ContentDialog` 别设 MinWidth/MaxWidth 见工作区 `doc/开发经验.md` §一；`KeyboardAcceleratorPlacementMode` 要 `Hidden` 见 `main/Views/AboutView.xaml` 头注释（默认 `Auto` 会把按键名拼进各处 tooltip）。
