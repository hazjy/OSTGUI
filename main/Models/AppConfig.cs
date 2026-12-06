namespace OSTGUI.Models;

/// <summary>
/// 应用全局配置模型
/// 后期可扩展添加新配置项
/// </summary>
public class AppConfig
{
    // === 基本设置 ===
    public bool ShowVersionChangeNotifications { get; set; } = true;
    // 检查更新：「接收更新推送」开关（设置页 基本设置），关掉就不做启动自动检查（手动检查不受影响）
    public bool UpdateCheckEnabled { get; set; } = true;
    // 自动检查"同一版本只提示一次"的记账（弹过就写，手动弹也算）
    public string NotifiedUpdateVersion { get; set; } = string.Empty;
    // 同上，但属于"内核（ZSteamTool）"维度：两个维度各自记账，互不影响
    public string NotifiedKernelUpdateVersion { get; set; } = string.Empty;

    // === 入库设置 ===
    public bool DefaultAddAllDlc { get; set; } = true;
    public bool StFixedVersionDefault { get; set; } = true;
    public bool StDownloadManifestDefault { get; set; } = true;

    // === 免Steam运行设置 ===
    public bool SkipSteamlessDefault { get; set; }
    public bool SkipGBEDefault { get; set; }
    public int SteamlessTimeoutMinutesDefault { get; set; } = 5;

    // === 免Steam高级配置 (GBE steam_settings) ===
    public string AdvancedAccountName { get; set; } = string.Empty;
    public string AdvancedSteamId { get; set; } = string.Empty;
    public string AdvancedLanguage { get; set; } = "schinese";
    public bool AdvancedUnlockAllDlc { get; set; } = true;
    public string AdvancedDlcList { get; set; } = string.Empty;
    public bool AdvancedOfflineMode { get; set; }
    public bool AdvancedDisableNetworking { get; set; }
    public bool AdvancedSteamApiCheckBypass { get; set; }

    // === 外观设置 ===
    public string ThemeMode { get; set; } = "auto"; // light, dark, auto
    // 窗口显示效果：none（纯色）/ mica（云母）/ acrylic（亚克力）
    public string BackdropMode { get; set; } = "acrylic";

    // === 窗口状态记忆 ===
    public double WindowWidth { get; set; } = 1250;
    public double WindowHeight { get; set; } = 875;
    public double WindowX { get; set; } = -1; // -1 表示居中
    public double WindowY { get; set; } = -1;
    public bool IsWindowMaximized { get; set; }

    public bool IsNavigationPaneOpen { get; set; } = true;
    public double NavigationPaneWidth { get; set; } = 200;
    // 联机页「其他」下拉的选中项：0 = 宿主会话（推荐），1 = 文件会话
    public int OnlineOtherMode { get; set; }
    // 联机会话身份的选择状态（**不分游戏，全局记一份**）：true = 默认（480 / Spacewar），false = 用下面的自定义值
    public bool SessionIsDefault { get; set; } = true;
    // 自定义会话身份（十进制 AppID 字符串；默认 480）
    public string SessionAppId { get; set; } = "480";
    // 入库管理视图形态：list = 列表卡片（默认），grid = 网格卡片
    public string LibraryViewMode { get; set; } = "list";
    // 搜索入库视图形态：同上（两页各自独立记忆；想联动就都读这一个键）
    public string SearchViewMode { get; set; } = "list";
    // 成就页左侧列表的两个来源勾选（lua 入库 / 正版拥有），记住上次的选择
    public bool AchievementShowLua { get; set; } = true;
    public bool AchievementShowOwned { get; set; } = true;
    // 修改器监控：退出 GUI 后仍按绑定自动起停修改器（默认关；开了才会起监控子进程）
    public bool TrainerMonitorEnabled { get; set; }
    // 修改器下载目录（空 = 用默认 %LOCALAPPDATA%\OSTGUI\trainers）
    public string TrainerDownloadDir { get; set; } = string.Empty;

    // === 应用程序设置 ===
    public int LogMaxLines { get; set; } = 1000;

    // 清单按需投喂：尾随 Steam 自己的 logs\content_log.txt（内核那份日志只在 Debug 编入，Release 连文件都没有），
    // 看到 Steam 取不到清单请求码时立刻抓一份写进 depotcache。
    // 默认关——开了就会有后台网络活动（见 ManifestLogWatcher 的类注释）。
    public bool ManifestFeedEnabled { get; set; }

    // === 清单源的**用户状态**（内置源本身在 ManifestSource 的预置表里，是代码事实） ===
    // 只存 Id / 开关 / 密钥 / 密钥更新时间；名称、地址、顺序、能力标记一律来自代码。
    public List<ManifestSourceState> ManifestSourceStates { get; set; } = new();

    // 旧版把整份源对象存这里（含 8 个代码事实字段）。只为把用户的密钥读出来，读一次即清空。
    // 不要往里写任何东西，也不要给它加逻辑——存档形态见上一条。
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<LegacyManifestSource>? ManifestSources { get; set; }

    // === 内核请求码源（GUI 渲染成 <Steam>\config\lua\manifest.lua，内核运行时级联取码） ===
    // 与上面的 ManifestSources 不是一回事：那些是入库时下载 .manifest 用的，这份是内核每次
    // 被 Steam 要请求码时跑一遍的。源本身（名称 / 地址 / UA / 顺序）全在 RequestCodeSource 的
    // 预置表里，没有可配的东西，这里只记"用户关掉了哪几个"——没记的即启用，新增预置源默认参与。
    public List<string> RequestCodeDisabledSources { get; set; } = new();

    /// <summary>
    /// 获取默极配置
    /// </summary>
    public static AppConfig GetDefault() => new()
    {
        UpdateCheckEnabled = true,
        NotifiedUpdateVersion = string.Empty,
        NotifiedKernelUpdateVersion = string.Empty,
        DefaultAddAllDlc = true,
        StFixedVersionDefault = true,
        StDownloadManifestDefault = true,
        ThemeMode = "auto",
        BackdropMode = "acrylic",
        WindowWidth = 1250,
        WindowHeight = 875,
        WindowX = -1,
        WindowY = -1,
        IsWindowMaximized = false,
        IsNavigationPaneOpen = true,
        NavigationPaneWidth = 200,
        OnlineOtherMode = 0,
        SessionIsDefault = true,
        SessionAppId = "480",
        LibraryViewMode = "list",
        SearchViewMode = "list",
        LogMaxLines = 1000,
        // NoSteam options
        SkipSteamlessDefault = false,
        SkipGBEDefault = false,
        SteamlessTimeoutMinutesDefault = 5,
        // Advanced GBE config
        AdvancedAccountName = string.Empty,
        AdvancedSteamId = string.Empty,
        AdvancedLanguage = "schinese",
        AdvancedUnlockAllDlc = true,
        AdvancedDlcList = string.Empty,
        AdvancedOfflineMode = false,
        AdvancedDisableNetworking = false,
        AdvancedSteamApiCheckBypass = false
    };
}
