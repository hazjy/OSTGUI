using System.Text.Json;
using OSTGUI.Models;

namespace OSTGUI.Services;

/// <summary>
/// 应用配置管理服务
/// </summary>
public class ConfigService
{
    private static readonly string ConfigDir = DataPaths.Root;
    private static readonly string ConfigPath = DataPaths.Config;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    // AOT 源生成：把上面这套选项（缩进 + 中文不转义）塞回 context；静态缓存，别在调用点反复 new
    private static readonly AppJsonConfigContext JsonCtx = new(JsonOptions);

    private AppConfig _config = AppConfig.GetDefault();

    public AppConfig Config => _config;

    /// <summary>
    /// 配置是否已从磁盘加载完成（加载前禁止写回，防止默认值覆盖真实配置）
    /// </summary>
    public bool IsLoaded { get; private set; }

    /// <summary>
    /// 加载配置，不存在则创建默认
    /// </summary>
    public async Task<AppConfig> LoadAsync()
    {
        // 幂等：App.OnLaunched 与 MainViewModel.InitializeAsync 都会调这里，
        // 重复读盘除了浪费一次 IO 还会把迁移日志打两遍，所以加载过就直接返回。
        if (IsLoaded) return _config;

        try
        {
            Directory.CreateDirectory(ConfigDir);
            if (File.Exists(ConfigPath))
            {
                var json = await File.ReadAllTextAsync(ConfigPath).ConfigureAwait(false);
                var loaded = LegacyConfigMigration.Load(json, JsonCtx.AppConfig, out var migrated);
                if (loaded != null)
                {
                    loaded.SchemaVersion = 2;
                    // 合并默认值，确保新字段有默认值
                    var defaults = AppConfig.GetDefault();
                    MergeDefaults(loaded, defaults);
                    _config = loaded;

                    // 迁移后立刻把新结构写回：否则用户中途强杀进程，下次启动会再迁一遍（无害但日志会重复）
                    if (migrated)
                    {
                        LogService.Event("config.json 已从扁平结构迁移到分组结构");
                        IsLoaded = true;
                        await SaveAsync().ConfigureAwait(false);
                        return _config;
                    }

                    IsLoaded = true;
                    return _config;
                }
            }
            else
            {
                await SaveAsync().ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // 加载失败使用默认值
            _config = AppConfig.GetDefault();
        }
        IsLoaded = true;
        return _config;
    }

    /// <summary>
    /// 保存配置
    /// </summary>
    public async Task SaveAsync()
    {
        try
        {
            Directory.CreateDirectory(ConfigDir);
            var json = JsonSerializer.Serialize(_config, JsonCtx.AppConfig);
            await File.WriteAllTextAsync(ConfigPath, json).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"保存配置失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 更新配置并保存
    /// </summary>
    public async Task UpdateAndSaveAsync(Action<AppConfig> updateAction)
    {
        updateAction(_config);
        await SaveAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// 只改内存，不落盘——退出时由 MainWindow 统一 SaveAsync（与窗口尺寸/导航栏同一机制）。
    /// 偏好类改动（视图档位、勾选、下拉项等）都走这里，避免每改一下就写一次文件。
    /// </summary>
    public void Update(Action<AppConfig> updateAction)
    {
        try { updateAction(_config); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"更新配置失败: {ex.Message}"); }
    }

    /// <summary>
    /// 重置为默认配置
    /// </summary>
    public async Task ResetAsync()
    {
        _config = AppConfig.GetDefault();
        await SaveAsync();
    }

    /// <summary>
    /// 启动时整理配置：补默认值、把已下线的源 id 从名单里摘掉、迁走旧存档。
    /// 源的**代码事实从不落盘**（见 <see cref="ManifestSource.Compose"/>），所以这里没有"以代码为准覆写配置"
    /// 那一步——配置里压根没有会被覆写的东西。
    /// </summary>
    internal static void MergeDefaults(AppConfig config, AppConfig defaults)
    {
        // 分组为 null 时补默认实例（JSON 里显式写 null 才会走到这里）
        config.Update ??= defaults.Update;
        config.Install ??= defaults.Install;
        config.Manifests ??= defaults.Manifests;
        config.NoSteam ??= defaults.NoSteam;
        config.NoSteam.Advanced ??= defaults.NoSteam.Advanced;
        config.Appearance ??= defaults.Appearance;
        config.Window ??= defaults.Window;
        config.Views ??= defaults.Views;
        config.Trainer ??= defaults.Trainer;
        config.Logging ??= defaults.Logging;

        // 清单源：留下「预置表里有、且这个源确实有用户状态」的条目。
        // 两条都会清：已下线 / 自定义的 Id，以及不该有状态的源（密钥源 Sudama）。
        config.Manifests.Sources ??= [];
        var presets = ManifestSource.GetPresetSources();
        var configurableIds = presets.Where(p => p.IsConfigurable).Select(p => p.Id).ToHashSet();
        var staleStates = config.Manifests.Sources.Where(s => !configurableIds.Contains(s.Id)).Select(s => s.Id).ToList();
        if (staleStates.Count > 0)
        {
            LogService.Event($"清理清单源残留（已下线 / 自定义 / 无用户状态）：{string.Join(", ", staleStates)}");
            config.Manifests.Sources.RemoveAll(s => !configurableIds.Contains(s.Id));
        }

        // 请求码源没有可配的东西：源表在代码里，配置只记「关掉了哪几个」。
        config.Manifests.DisabledRequestCodeSources ??= [];
        var codeIds = RequestCodeSource.GetPresetSources().Select(p => p.Id).ToHashSet();
        var staleCodes = config.Manifests.DisabledRequestCodeSources.Where(id => !codeIds.Contains(id)).ToList();
        if (staleCodes.Count > 0)
        {
            LogService.Event($"清理请求码源残留：{string.Join(", ", staleCodes)}");
            config.Manifests.DisabledRequestCodeSources.RemoveAll(id => !codeIds.Contains(id));
        }

        if (config.Window.Width <= 0) config.Window.Width = defaults.Window.Width;
        if (config.Window.Height <= 0) config.Window.Height = defaults.Window.Height;
        config.Window.FoldedNavigationTags ??= defaults.Window.FoldedNavigationTags.ToList();
        var foldable = OSTGUI.Models.Config.WindowConfig.FoldableNavigationTags.ToHashSet(StringComparer.Ordinal);
        config.Window.FoldedNavigationTags = config.Window.FoldedNavigationTags
            .Where(foldable.Contains).Distinct(StringComparer.Ordinal).ToList();
    }


    /// <summary>
    /// 自检（挂 <c>OSTGUI.exe --trainer-selftest</c> 链）：配置结构、旧格式迁移、源状态清理。
    /// 全通过返回空串。
    /// </summary>
    public static string SelfCheck()
    {
        var pathFailure = DataPaths.SelfCheck();
        if (pathFailure.Length > 0) return pathFailure;

        var structure = StructureSelfCheck();
        if (structure.Length > 0) return structure;

        var migration = MigrationSelfCheck();
        if (migration.Length > 0) return migration;

        return SourceStateSelfCheck();
    }

    /// <summary>① 分组完整性 + ⑤ 序列化形状 + ⑥ 往返一致。</summary>
    private static string StructureSelfCheck()
    {
        // ① 每个业务字段必须落在某个分组里，且只落一次。有人加字段忘了归组会在这里失败。
        var groupTypes = new[]
        {
            typeof(OSTGUI.Models.Config.UpdateConfig), typeof(OSTGUI.Models.Config.InstallConfig),
            typeof(OSTGUI.Models.Config.ManifestsConfig), typeof(OSTGUI.Models.Config.NoSteamConfig),
            typeof(OSTGUI.Models.Config.NoSteamAdvancedConfig), typeof(OSTGUI.Models.Config.AppearanceConfig),
            typeof(OSTGUI.Models.Config.WindowConfig), typeof(OSTGUI.Models.Config.ViewsConfig),
            typeof(OSTGUI.Models.Config.TrainerConfig), typeof(OSTGUI.Models.Config.LoggingConfig),
        };
        var contained = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in groupTypes)
            foreach (var p in t.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                // 嵌套分组（NoSteam.Advanced）是容器，不算叶子字段
                if (groupTypes.Contains(p.PropertyType)) continue;
                if (!contained.Add(t.Name + "." + p.Name))
                    return $"配置结构自检：字段 {t.Name}.{p.Name} 在分组类型里重复出现";
            }

        // 叶子字段总数 41（AppConfig 自身只放分组与版本号，NoSteam.Advanced 是嵌套容器）
        if (contained.Count != 41)
            return $"配置结构自检：分组合计应有 41 个字段，实为 {contained.Count}（增删字段后请同步这条断言）";

        var ctx = new AppJsonConfigContext(new System.Text.Json.JsonSerializerOptions());
        var cfg = AppConfig.GetDefault();
        var json = System.Text.Json.JsonSerializer.Serialize(cfg, ctx.AppConfig);

        // ⑤ 序列化形状：顶层恰好 10 个键（SchemaVersion + 9 分组）
        using (var doc = System.Text.Json.JsonDocument.Parse(json))
        {
            var top = doc.RootElement.EnumerateObject().Select(p => p.Name).ToList();
            if (top.Count != 10)
                return $"配置结构自检：顶层应有 10 个键，实为 {top.Count}（{string.Join(", ", top)}）";
            foreach (var g in new[] { "Update", "Install", "Manifests", "NoSteam", "Appearance", "Window", "Views", "Trainer", "Logging" })
                if (!top.Contains(g)) return $"配置结构自检：缺分组 {g}";
        }

        // ⑤ 旧扁平字段名不该出现。按 JSON 属性名精确匹配，不用子串——
        //    DisabledRequestCodeSources 里就含 RequestCodeSources。
        var propNames = new HashSet<string>(StringComparer.Ordinal);
        void CollectNames(System.Text.Json.JsonElement e)
        {
            switch (e.ValueKind)
            {
                case System.Text.Json.JsonValueKind.Object:
                    foreach (var p in e.EnumerateObject())
                    {
                        propNames.Add(p.Name);
                        CollectNames(p.Value);
                    }
                    break;
                case System.Text.Json.JsonValueKind.Array:
                    foreach (var item in e.EnumerateArray()) CollectNames(item);
                    break;
            }
        }
        using (var doc = System.Text.Json.JsonDocument.Parse(json)) CollectNames(doc.RootElement);

        foreach (var dead in new[]
        {
            "SteamPath", "DefaultPage", "DownloadTimeout", "ManifestHubApiKey", "DefaultManifestSource",
            "ManifestSourceEnabled", "ManifestSources", "ManifestSourceStates", "RequestCodeSources",
            "RequestCodeDisabledSources", "Extensions", "SudamaCacheAgeText", "ManifestFeedEnabled",
            "AdvancedAccountName", "StFixedVersionDefault", "LogMaxLines", "WindowWidth",
        })
            if (propNames.Contains(dead)) return $"配置结构自检：已下线的扁平字段 {dead} 又会被写进 config.json";

        // ⑥ 往返一致：序列化再读回来，每个字段值不变
        var round = System.Text.Json.JsonSerializer.Deserialize(json, ctx.AppConfig);
        if (round is null) return "配置结构自检：往返反序列化返回 null";
        var roundJson = System.Text.Json.JsonSerializer.Serialize(round, ctx.AppConfig);
        if (roundJson != json) return "配置结构自检：序列化 → 反序列化 → 再序列化 不一致";

        var normalized = AppConfig.GetDefault();
        if (normalized.Window.FoldedNavigationTags.Count != 0) return "配置结构自检：导航折叠范围默认应为空";
        normalized.Window.FoldedNavigationTags = ["nosteam", "bogus", "nosteam"];
        MergeDefaults(normalized, AppConfig.GetDefault());
        if (!normalized.Window.FoldedNavigationTags.SequenceEqual(["nosteam"]))
            return "配置结构自检：折叠导航项没有过滤未知/重复 Tag";

        return string.Empty;
    }

    /// <summary>② 旧格式迁移逐字段到位 + ③ 混合格式以新分组为准。</summary>
    private static string MigrationSelfCheck()
    {
        // 一份典型的老文件：所有字段都改成非默认值，才能证明「搬对了」而不是「撞上了默认值」
        const string legacyJson = """
        {
          "ShowVersionChangeNotifications": false,
          "UpdateCheckEnabled": false,
          "NotifiedUpdateVersion": "9.9.9",
          "NotifiedKernelUpdateVersion": "8.8.8",
          "DefaultAddAllDlc": false,
          "StFixedVersionDefault": false,
          "StDownloadManifestDefault": false,
          "SkipSteamlessDefault": true,
          "SkipGBEDefault": true,
          "SteamlessTimeoutMinutesDefault": 11,
          "AdvancedAccountName": "acct",
          "AdvancedSteamId": "76561190000000000",
          "AdvancedLanguage": "english",
          "AdvancedUnlockAllDlc": false,
          "AdvancedDlcList": "123=One",
          "AdvancedOfflineMode": true,
          "AdvancedDisableNetworking": true,
          "AdvancedSteamApiCheckBypass": true,
          "ThemeMode": "dark",
          "BackdropMode": "mica",
          "WindowWidth": 1111,
          "WindowHeight": 2222,
          "WindowX": 33,
          "WindowY": 44,
          "IsWindowMaximized": true,
          "IsNavigationPaneOpen": false,
          "NavigationPaneWidth": 260,
          "OnlineOtherMode": 1,
          "SessionIsDefault": false,
          "SessionAppId": "12345",
          "LibraryViewMode": "grid",
          "SearchViewMode": "grid",
          "AchievementShowLua": false,
          "AchievementShowOwned": false,
          "TrainerMonitorEnabled": true,
          "TrainerDownloadDir": "D:\\t",
          "LogMaxLines": 500,
          "ManifestFeedEnabled": true,
          "ManifestSourceStates": [ { "Id": "mhub", "IsEnabled": false, "ApiKey": "LEGACYKEY", "ApiKeyUpdatedAt": "2026-11-28 14:16" } ],
          "RequestCodeDisabledSources": [ "manifestdex" ]
        }
        """;

        var ctx = new AppJsonConfigContext(new System.Text.Json.JsonSerializerOptions());
        var cfg = LegacyConfigMigration.Load(legacyJson, ctx.AppConfig, out var migrated);
        if (cfg is null) return "迁移自检：旧格式文件没有读出来";
        if (!migrated) return "迁移自检：旧格式文件没有被识别为需要迁移";

        if (cfg.Update.ShowVersionChangeNotifications) return "迁移自检：Update.ShowVersionChangeNotifications 没搬对";
        if (cfg.Update.UpdateCheckEnabled) return "迁移自检：Update.UpdateCheckEnabled 没搬对";
        if (cfg.Update.NotifiedUpdateVersion != "9.9.9") return "迁移自检：Update.NotifiedUpdateVersion 没搬对";
        if (cfg.Update.NotifiedKernelUpdateVersion != "8.8.8") return "迁移自检：Update.NotifiedKernelUpdateVersion 没搬对";
        if (cfg.Install.AddAllDlc) return "迁移自检：Install.AddAllDlc 没搬对";
        if (cfg.Install.FixedVersion) return "迁移自检：Install.FixedVersion 没搬对";
        if (cfg.Install.DownloadManifest) return "迁移自检：Install.DownloadManifest 没搬对";
        if (!cfg.NoSteam.SkipSteamless) return "迁移自检：NoSteam.SkipSteamless 没搬对";
        if (!cfg.NoSteam.SkipGBE) return "迁移自检：NoSteam.SkipGBE 没搬对";
        if (cfg.NoSteam.SteamlessTimeoutMinutes != 11) return "迁移自检：NoSteam.SteamlessTimeoutMinutes 没搬对";
        if (cfg.NoSteam.Advanced.AccountName != "acct") return "迁移自检：Advanced.AccountName 没搬对";
        if (cfg.NoSteam.Advanced.SteamId != "76561190000000000") return "迁移自检：Advanced.SteamId 没搬对";
        if (cfg.NoSteam.Advanced.Language != "english") return "迁移自检：Advanced.Language 没搬对";
        if (cfg.NoSteam.Advanced.UnlockAllDlc) return "迁移自检：Advanced.UnlockAllDlc 没搬对";
        if (cfg.NoSteam.Advanced.DlcList != "123=One") return "迁移自检：Advanced.DlcList 没搬对";
        if (!cfg.NoSteam.Advanced.OfflineMode) return "迁移自检：Advanced.OfflineMode 没搬对";
        if (!cfg.NoSteam.Advanced.DisableNetworking) return "迁移自检：Advanced.DisableNetworking 没搬对";
        if (!cfg.NoSteam.Advanced.SteamApiCheckBypass) return "迁移自检：Advanced.SteamApiCheckBypass 没搬对";
        if (cfg.Appearance.ThemeMode != "dark") return "迁移自检：Appearance.ThemeMode 没搬对";
        if (cfg.Appearance.BackdropMode != "mica") return "迁移自检：Appearance.BackdropMode 没搬对";
        if (cfg.Window.Width != 1111 || cfg.Window.Height != 2222) return "迁移自检：Window 宽高没搬对";
        if (cfg.Window.X != 33 || cfg.Window.Y != 44) return "迁移自检：Window 坐标没搬对";
        if (!cfg.Window.IsMaximized) return "迁移自检：Window.IsMaximized 没搬对";
        if (cfg.Window.IsNavigationPaneOpen) return "迁移自检：Window.IsNavigationPaneOpen 没搬对";
        if (cfg.Window.NavigationPaneWidth != 260) return "迁移自检：Window.NavigationPaneWidth 没搬对";
        if (cfg.Views.OnlineOtherMode != 1) return "迁移自检：Views.OnlineOtherMode 没搬对";
        if (cfg.Views.SessionIsDefault) return "迁移自检：Views.SessionIsDefault 没搬对";
        if (cfg.Views.SessionAppId != "12345") return "迁移自检：Views.SessionAppId 没搬对";
        if (cfg.Views.LibraryViewMode != "grid") return "迁移自检：Views.LibraryViewMode 没搬对";
        if (cfg.Views.SearchViewMode != "grid") return "迁移自检：Views.SearchViewMode 没搬对";
        if (cfg.Views.AchievementShowLua) return "迁移自检：Views.AchievementShowLua 没搬对";
        if (cfg.Views.AchievementShowOwned) return "迁移自检：Views.AchievementShowOwned 没搬对";
        if (!cfg.Trainer.MonitorEnabled) return "迁移自检：Trainer.MonitorEnabled 没搬对";
        if (cfg.Trainer.DownloadDir != "D:\\t") return "迁移自检：Trainer.DownloadDir 没搬对";
        if (cfg.Logging.MaxLines != 500) return "迁移自检：Logging.MaxLines 没搬对";
        if (!cfg.Manifests.FeedEnabled) return "迁移自检：Manifests.FeedEnabled 没搬对";
        if (cfg.Manifests.DisabledRequestCodeSources is not ["manifestdex"]) return "迁移自检：DisabledRequestCodeSources 没搬对";
        var mhubState = cfg.Manifests.Sources.FirstOrDefault(s => s.Id == "mhub");
        if (mhubState?.ApiKey != "LEGACYKEY") return "迁移自检：清单源密钥没搬对";
        if (mhubState.IsEnabled) return "迁移自检：清单源开关没搬对";
        if (mhubState.ApiKeyUpdatedAt != "2026-11-28 14:16") return "迁移自检：密钥时间没搬对";

        // ③ 混合格式：新分组在场时不能被旧扁平值覆盖
        const string mixedJson = """
        { "SchemaVersion": 2, "Appearance": { "ThemeMode": "light" }, "ThemeMode": "dark" }
        """;
        var mixed = LegacyConfigMigration.Load(mixedJson, ctx.AppConfig, out var mixedMigrated);
        if (mixed is null) return "迁移自检：混合格式文件没有读出来";
        if (mixedMigrated) return "迁移自检：已有新分组的文件被当成旧格式";
        if (mixed.Appearance.ThemeMode != "light") return "迁移自检：混合格式下旧扁平值覆盖了新分组";

        // 只含新分组、缺其它分组时，缺的部分由默认值补齐
        if (mixed.Window.Width != 1250) return "迁移自检：新格式缺分组时没有用默认值补齐";

        return string.Empty;
    }

    /// <summary>④ 源状态清理：已下线 / 无用户状态（Sudama）的条目都要被丢掉。</summary>
    private static string SourceStateSelfCheck()
    {
        var cfg = new AppConfig();
        cfg.Manifests.Sources =
        [
            new ManifestSourceState { Id = "mhub", ApiKey = "K", IsEnabled = false, ApiKeyUpdatedAt = "2026-01-02 03:04" },
            new ManifestSourceState { Id = "sudama", ApiKey = "ignored", IsEnabled = true },
            new ManifestSourceState { Id = "sac", ApiKey = "legacy", IsEnabled = true },
        ];
        cfg.Manifests.DisabledRequestCodeSources = ["manifestdex", "gone"];

        MergeDefaults(cfg, AppConfig.GetDefault());

        if (cfg.Manifests.Sources.Any(s => s.Id == "sac")) return "清单源自检：已下线的源没有被清掉（sac 仍在）";
        if (cfg.Manifests.Sources.Any(s => s.Id == "sudama")) return "清单源自检：无用户状态的密钥源 Sudama 仍被落盘";

        var composed = ManifestSource.Compose(cfg.Manifests.Sources);
        var mhub = composed.FirstOrDefault(s => s.Id == "mhub")
            ?? throw new InvalidOperationException("清单源自检：预置源 mhub 被误删");
        var mhubPreset = ManifestSource.GetPresetSources().First(p => p.Id == "mhub");
        if (mhub.Name != mhubPreset.Name) return "清单源自检：Name 没有来自预置表";
        if (mhub.BaseUrl != mhubPreset.BaseUrl) return "清单源自检：BaseUrl 没有来自预置表";
        if (mhub.Priority != mhubPreset.Priority) return "清单源自检：Priority 没有来自预置表";
        if (mhub.PerDepotFetch != mhubPreset.PerDepotFetch) return "清单源自检：PerDepotFetch 没有来自预置表";
        if (mhub.RequiresToken != mhubPreset.RequiresToken) return "清单源自检：RequiresToken 没有来自预置表";
        if (mhub.ApiKey != "K") return "清单源自检：用户的 ApiKey 没有带过来";
        if (mhub.IsEnabled) return "清单源自检：用户的开关状态没有带过来";
        if (mhub.ApiKeyUpdatedAt != "2026-01-02 03:04") return "清单源自检：用户的密钥时间没有带过来";

        // 没配过的源必须按预置表的默认值出现（新增预置源默认可用）
        if (!composed.Any(s => s.Id == "hubcap" && s.IsEnabled)) return "清单源自检：未配置的预置源没有以默认值出现";

        // Sudama 仍在预置表与界面里，只是不落盘
        var sudama = composed.FirstOrDefault(s => s.Id == "sudama");
        if (sudama is null) return "清单源自检：预置表里没有 Sudama（界面上的刷新 / 导入按钮会消失）";
        if (sudama.IsConfigurable) return "清单源自检：Sudama 被标成了可配置源";

        if (cfg.Manifests.DisabledRequestCodeSources.Contains("gone")) return "请求码源自检：已下线的 id 没有被清掉";
        if (!cfg.Manifests.DisabledRequestCodeSources.Contains("manifestdex")) return "请求码源自检：用户的关闭状态被弄丢了";

        // 源状态里不该出现代码事实
        var ctx0 = new AppJsonConfigContext(new System.Text.Json.JsonSerializerOptions());
        var stateJson = System.Text.Json.JsonSerializer.Serialize(mhubPreset.ToState(), ctx0.ManifestSourceState);
        foreach (var leaked in new[] { "BaseUrl", "Priority", "PerDepotFetch", "WholeAppFetch", "RequiresToken", "ShowKeyUpdatedAt", "Description" })
            if (stateJson.Contains(leaked)) return $"清单源状态自检：代码事实 {leaked} 又被写进了 config.json";
        if (!stateJson.Contains("ApiKeyUpdatedAt")) return "清单源状态自检：密钥更新时间没进配置";

        return string.Empty;
    }
}
