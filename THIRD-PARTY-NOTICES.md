# 第三方组件声明（THIRD-PARTY NOTICES）

本仓库随源码分发了以下第三方产物与源码，用于免 Steam 部署、免育碧部署与成就读写。各组件版权归原作者，按各自许可证分发；本项目仅做集成。

| 组件 | 上游 | 许可 | 用途 |
|---|---|---|---|
| GSE 模拟器（Goldberg Emulator fork） | https://github.com/Detanup01/gbe_fork | LGPL-3.0 | 部署到游戏目录替代官方 Steam API，提供本地模拟的 Steamworks 接口 |
| Steamless | https://github.com/K0oRui/Steamless-KR | CC BY-NC-ND 4.0 | 移除游戏 EXE 的 SteamStub 壳，使模拟器部署可行 |
| SteamAPICheckBypass | https://github.com/SteamAutoCracks/Steam-auto-crack | MIT | 向游戏自身的完整性检查隐藏模拟器痕迹 |
| Goldberg R2（免育碧） | https://github.com/Detanup01/Goldberg_r2_extended | LGPL-3.0 | 替换育碧游戏的 uplay loader，无需 Ubisoft Connect 即可启动 |
| SAM.API | https://github.com/gibbed/SteamAchievementManager | zlib | 成就页通过 steamclient 读写 Steam 成就 |

## 声明

1. 上述组件的版权与商标归各自作者所有，本项目不对其功能与安全性作任何担保。
2. 分发或二次使用本项目时，请一并保留本声明及各组件的许可证条款。
3. 本项目仅供技术学习与研究，请购买并支持正版游戏。
4. 因使用本项目产生的一切后果由使用者自行承担。
