# REF-界面与主题（GUI 侧）

> 何时读：改显示效果三档、设置页布局 / 搜索 / 缩放，或核对背景采样色值时。
> 管什么：显示效果三档（无 / 云母 / 亚克力）实测、主题下拉与设置页布局 / 搜索 / 拖拽缩放实现事实。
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

## 相关（只是指路，不在此展开）

- **「关于」弹窗**（侧边栏 → 弹窗，不切页）：实现事实在 `main/Views/AboutView.xaml` 头注释与 `MainWindow.NavAbout_Tapped`（外壳、宽度口径、图标与许可落点、技术栈三枚官方 mark 与两套主题色）；WinUI 侧的两个坑：`ContentDialog` 别设 MinWidth/MaxWidth 见工作区 `doc/开发经验.md` §一；`KeyboardAcceleratorPlacementMode` 要 `Hidden` 见 `main/Views/AboutView.xaml` 头注释（默认 `Auto` 会把按键名拼进各处 tooltip）。
