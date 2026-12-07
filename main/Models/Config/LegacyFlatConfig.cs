using System.Text.Json.Serialization;

namespace OSTGUI.Models.Config;

/// <summary>
/// v1.8.x 及以前 config.json 的**扁平形态**，只为把旧文件读出来迁进分组结构。
///
/// <para>全部字段可空：null = 该键在文件里不存在，与「存在但等于默认值」是两回事。
/// 本类型**从不序列化**，所以不需要 JsonIgnore。不要在这里加新字段。</para>
/// </summary>
internal sealed class LegacyFlatConfig
{
    public bool? ShowVersionChangeNotifications { get; set; }
    public bool? UpdateCheckEnabled { get; set; }
    public string? NotifiedUpdateVersion { get; set; }
    public string? NotifiedKernelUpdateVersion { get; set; }

    public bool? DefaultAddAllDlc { get; set; }
    public bool? StFixedVersionDefault { get; set; }
    public bool? StDownloadManifestDefault { get; set; }

    public bool? SkipSteamlessDefault { get; set; }
    public bool? SkipGBEDefault { get; set; }
    public int? SteamlessTimeoutMinutesDefault { get; set; }

    public string? AdvancedAccountName { get; set; }
    public string? AdvancedSteamId { get; set; }
    public string? AdvancedLanguage { get; set; }
    public bool? AdvancedUnlockAllDlc { get; set; }
    public string? AdvancedDlcList { get; set; }
    public bool? AdvancedOfflineMode { get; set; }
    public bool? AdvancedDisableNetworking { get; set; }
    public bool? AdvancedSteamApiCheckBypass { get; set; }

    public string? ThemeMode { get; set; }
    public string? BackdropMode { get; set; }

    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public double? WindowX { get; set; }
    public double? WindowY { get; set; }
    public bool? IsWindowMaximized { get; set; }
    public bool? IsNavigationPaneOpen { get; set; }
    public double? NavigationPaneWidth { get; set; }

    public int? OnlineOtherMode { get; set; }
    public bool? SessionIsDefault { get; set; }
    public string? SessionAppId { get; set; }
    public string? LibraryViewMode { get; set; }
    public string? SearchViewMode { get; set; }
    public bool? AchievementShowLua { get; set; }
    public bool? AchievementShowOwned { get; set; }

    public bool? TrainerMonitorEnabled { get; set; }
    public string? TrainerDownloadDir { get; set; }

    public int? LogMaxLines { get; set; }

    public bool? ManifestFeedEnabled { get; set; }
    public List<LegacyManifestSource>? ManifestSources { get; set; }
    public List<ManifestSourceState>? ManifestSourceStates { get; set; }
    public List<string>? RequestCodeDisabledSources { get; set; }
}