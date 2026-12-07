using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.Json.Serialization;
using OSTGUI.Models.Config;
using OSTGUI.Services;

namespace OSTGUI.Models;

/// <summary>
/// 存量 config.json 的加载：先按新结构读，若文件是旧扁平形态则读出旧值迁进分组。
///
/// <para>判据是「新结构的分组一个都没有」，而不是 SchemaVersion —— 版本号是人写的，
/// 半新半旧的文件靠它判断会漏。这样中途出过问题、文件被旧版写回，也能再迁一次。</para>
///
/// <para><b>冲突时以新分组为准</b>：只有分组缺失才拿旧值填，已有值一律不覆盖。</para>
/// </summary>
internal static class LegacyConfigMigration
{
    /// <summary>从 JSON 文本解析配置。解析失败返回 null。</summary>
    /// <param name="migrated">true = 文件是旧扁平形态，已被迁移</param>
    public static AppConfig? Load(string json, JsonTypeInfo<AppConfig> typeInfo, out bool migrated)
    {
        migrated = false;
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;

        // 新结构：任一分组键存在就按新结构读，缺失的分组由属性初始值补
        if (HasAnyGroup(root))
            return root.Deserialize(typeInfo);

        // 旧结构：读出扁平值再逐项搬进分组
        var legacy = root.Deserialize(LegacyJsonContext.Default.LegacyFlatConfig);
        if (legacy is null) return null;
        migrated = true;
        return Convert(legacy);
    }

    private static readonly string[] GroupNames =
        ["Update", "Install", "Manifests", "NoSteam", "Appearance", "Window", "Views", "Trainer", "Logging"];

    private static bool HasAnyGroup(JsonElement root)
    {
        foreach (var name in GroupNames)
            if (root.TryGetProperty(name, out _)) return true;
        return false;
    }

    /// <summary>扁平值 → 分组。只搬真正存在的字段（可空为 null 即不存在）。</summary>
    internal static AppConfig Convert(LegacyFlatConfig old)
    {
        var cfg = AppConfig.GetDefault();

        cfg.Update.ShowVersionChangeNotifications = old.ShowVersionChangeNotifications ?? cfg.Update.ShowVersionChangeNotifications;
        cfg.Update.UpdateCheckEnabled = old.UpdateCheckEnabled ?? cfg.Update.UpdateCheckEnabled;
        cfg.Update.NotifiedUpdateVersion = old.NotifiedUpdateVersion ?? cfg.Update.NotifiedUpdateVersion;
        cfg.Update.NotifiedKernelUpdateVersion = old.NotifiedKernelUpdateVersion ?? cfg.Update.NotifiedKernelUpdateVersion;

        cfg.Install.AddAllDlc = old.DefaultAddAllDlc ?? cfg.Install.AddAllDlc;
        cfg.Install.FixedVersion = old.StFixedVersionDefault ?? cfg.Install.FixedVersion;
        cfg.Install.DownloadManifest = old.StDownloadManifestDefault ?? cfg.Install.DownloadManifest;

        cfg.Manifests.FeedEnabled = old.ManifestFeedEnabled ?? cfg.Manifests.FeedEnabled;
        // 更早的整份源对象优先迁；没有再从已分层的 state 里取
        cfg.Manifests.Sources = MigrateSourceStates(old);
        cfg.Manifests.DisabledRequestCodeSources = old.RequestCodeDisabledSources ?? cfg.Manifests.DisabledRequestCodeSources;

        cfg.NoSteam.SkipSteamless = old.SkipSteamlessDefault ?? cfg.NoSteam.SkipSteamless;
        cfg.NoSteam.SkipGBE = old.SkipGBEDefault ?? cfg.NoSteam.SkipGBE;
        cfg.NoSteam.SteamlessTimeoutMinutes = old.SteamlessTimeoutMinutesDefault ?? cfg.NoSteam.SteamlessTimeoutMinutes;

        var adv = cfg.NoSteam.Advanced;
        adv.AccountName = old.AdvancedAccountName ?? adv.AccountName;
        adv.SteamId = old.AdvancedSteamId ?? adv.SteamId;
        adv.Language = old.AdvancedLanguage ?? adv.Language;
        adv.UnlockAllDlc = old.AdvancedUnlockAllDlc ?? adv.UnlockAllDlc;
        adv.DlcList = old.AdvancedDlcList ?? adv.DlcList;
        adv.OfflineMode = old.AdvancedOfflineMode ?? adv.OfflineMode;
        adv.DisableNetworking = old.AdvancedDisableNetworking ?? adv.DisableNetworking;
        adv.SteamApiCheckBypass = old.AdvancedSteamApiCheckBypass ?? adv.SteamApiCheckBypass;

        cfg.Appearance.ThemeMode = old.ThemeMode ?? cfg.Appearance.ThemeMode;
        cfg.Appearance.BackdropMode = old.BackdropMode ?? cfg.Appearance.BackdropMode;

        cfg.Window.Width = old.WindowWidth ?? cfg.Window.Width;
        cfg.Window.Height = old.WindowHeight ?? cfg.Window.Height;
        cfg.Window.X = old.WindowX ?? cfg.Window.X;
        cfg.Window.Y = old.WindowY ?? cfg.Window.Y;
        cfg.Window.IsMaximized = old.IsWindowMaximized ?? cfg.Window.IsMaximized;
        cfg.Window.IsNavigationPaneOpen = old.IsNavigationPaneOpen ?? cfg.Window.IsNavigationPaneOpen;
        cfg.Window.NavigationPaneWidth = old.NavigationPaneWidth ?? cfg.Window.NavigationPaneWidth;

        cfg.Views.OnlineOtherMode = old.OnlineOtherMode ?? cfg.Views.OnlineOtherMode;
        cfg.Views.SessionIsDefault = old.SessionIsDefault ?? cfg.Views.SessionIsDefault;
        cfg.Views.SessionAppId = old.SessionAppId ?? cfg.Views.SessionAppId;
        cfg.Views.LibraryViewMode = old.LibraryViewMode ?? cfg.Views.LibraryViewMode;
        cfg.Views.SearchViewMode = old.SearchViewMode ?? cfg.Views.SearchViewMode;
        cfg.Views.AchievementShowLua = old.AchievementShowLua ?? cfg.Views.AchievementShowLua;
        cfg.Views.AchievementShowOwned = old.AchievementShowOwned ?? cfg.Views.AchievementShowOwned;

        cfg.Trainer.MonitorEnabled = old.TrainerMonitorEnabled ?? cfg.Trainer.MonitorEnabled;
        cfg.Trainer.DownloadDir = old.TrainerDownloadDir ?? cfg.Trainer.DownloadDir;

        cfg.Logging.MaxLines = old.LogMaxLines ?? cfg.Logging.MaxLines;

        return cfg;
    }

    /// <summary>
    /// 清单源状态的两代旧存档：v1.8.0 之前是整份源对象，v1.8.x 是分层 state。
    /// 两者都在时以前者为准（它更老，说明升级链停得更早）。
    /// </summary>
    private static List<ManifestSourceState> MigrateSourceStates(LegacyFlatConfig old)
    {
        if (old.ManifestSources is { Count: > 0 } whole)
        {
            return whole
                .Where(s => !string.IsNullOrWhiteSpace(s.Id))
                .Select(s => new ManifestSourceState
                {
                    Id = s.Id,
                    IsEnabled = s.IsEnabled,
                    ApiKey = s.ApiKey ?? string.Empty,
                    ApiKeyUpdatedAt = StripUpdatedAtPrefix(s.ApiKeyUpdatedAtText),
                })
                .ToList();
        }
        return old.ManifestSourceStates ?? new List<ManifestSourceState>();
    }

    /// <summary>旧存档把时间存成「上次更新：2026-11-28 14:16」，新结构只存时间本身。</summary>
    internal static string StripUpdatedAtPrefix(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var idx = text.IndexOf('：');
        return idx >= 0 ? text[(idx + 1)..].Trim() : text.Trim();
    }
}
