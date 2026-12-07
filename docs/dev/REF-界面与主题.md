# REF-界面与主题（GUI 侧）

> 何时读：改显示效果三档或核对背景采样色值时。
> 管什么：显示效果三档（无 / 云母 / 亚克力）实测。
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

## 相关（只是指路，不在此展开）

- **「关于」弹窗**（侧边栏 → 弹窗，不切页）：实现事实在 `main/Views/AboutView.xaml` 头注释与 `MainWindow.NavAbout_Tapped`（外壳、宽度口径、图标与许可落点、技术栈三枚官方 mark 与两套主题色）；WinUI 侧的两个坑：`ContentDialog` 别设 MinWidth/MaxWidth 见工作区 `doc/开发经验.md` §一；`KeyboardAcceleratorPlacementMode` 要 `Hidden` 见 `main/Views/AboutView.xaml` 头注释（默认 `Auto` 会把按键名拼进各处 tooltip）。
