using System.Text.Json;
using OSTGUI.Models;

namespace OSTGUI.Services;

/// <summary>
/// 应用配置管理服务
/// </summary>
public class ConfigService
{
    private static readonly string ConfigDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OSTGUI");
    private static readonly string ConfigPath = Path.Combine(ConfigDir, "config.json");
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
        try
        {
            Directory.CreateDirectory(ConfigDir);
            if (File.Exists(ConfigPath))
            {
                var json = await File.ReadAllTextAsync(ConfigPath).ConfigureAwait(false);
                var loaded = JsonSerializer.Deserialize(json, JsonCtx.AppConfig);
                if (loaded != null)
                {
                    // 合并默认值，确保新字段有默认值
                    var defaults = AppConfig.GetDefault();
                    MergeDefaults(loaded, defaults);
                    _config = loaded;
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
        MigrateLegacyManifestSources(config);

        // 清单源：对不上预置表 Id 的（已下线 / 自定义）直接清掉。
        config.ManifestSourceStates ??= defaults.ManifestSourceStates;
        var manifestIds = ManifestSource.GetPresetSources().Select(p => p.Id).ToHashSet();
        var staleStates = config.ManifestSourceStates.Where(s => !manifestIds.Contains(s.Id)).Select(s => s.Id).ToList();
        if (staleStates.Count > 0)
        {
            LogService.Event($"清理清单源残留（已下线或自定义）：{string.Join(", ", staleStates)}");
            config.ManifestSourceStates.RemoveAll(s => !manifestIds.Contains(s.Id));
        }

        // 请求码源没有可配的东西：源表在代码里，配置只记「关掉了哪几个」。
        // 已下线的 id 顺手摘掉，免得这份名单越攒越长。
        config.RequestCodeDisabledSources ??= defaults.RequestCodeDisabledSources;
        var codeIds = RequestCodeSource.GetPresetSources().Select(p => p.Id).ToHashSet();
        var staleCodes = config.RequestCodeDisabledSources.Where(id => !codeIds.Contains(id)).ToList();
        if (staleCodes.Count > 0)
        {
            LogService.Event($"清理请求码源残留：{string.Join(", ", staleCodes)}");
            config.RequestCodeDisabledSources.RemoveAll(id => !codeIds.Contains(id));
        }

        if (config.WindowWidth <= 0) config.WindowWidth = defaults.WindowWidth;
        if (config.WindowHeight <= 0) config.WindowHeight = defaults.WindowHeight;
    }

    /// <summary>
    /// 旧版存档（整份 <see cref="ManifestSource"/>）→ <see cref="ManifestSourceState"/>。
    /// 迁完把 <see cref="AppConfig.ManifestSources"/> 置空，下次保存就不会再写那份旧结构。
    /// 只在旧键存在且新键为空时迁，避免覆盖已经升级过的配置。
    /// </summary>
    private static void MigrateLegacyManifestSources(AppConfig config)
    {
        var legacy = config.ManifestSources;
        config.ManifestSources = null;
        if (legacy is null || legacy.Count == 0) return;
        if (config.ManifestSourceStates is { Count: > 0 }) return;

        var migrated = legacy
            .Where(s => !string.IsNullOrWhiteSpace(s.Id))
            .Select(s => new ManifestSourceState
            {
                Id = s.Id,
                IsEnabled = s.IsEnabled,
                ApiKey = s.ApiKey ?? string.Empty,
                ApiKeyUpdatedAt = StripUpdatedAtPrefix(s.ApiKeyUpdatedAtText),
            })
            .ToList();

        if (migrated.Count == 0) return;
        config.ManifestSourceStates = migrated;
        LogService.Event($"清单源配置已迁移到新结构（{migrated.Count} 条，含密钥 {migrated.Count(s => s.ApiKey.Length > 0)} 条）");
    }

    /// <summary>旧存档把时间存成「上次更新：2026-11-28 14:16」，新结构只存时间本身。</summary>
    private static string StripUpdatedAtPrefix(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var idx = text.IndexOf('：');
        return idx >= 0 ? text[(idx + 1)..].Trim() : text.Trim();
    }

    /// <summary>
    /// 自检（挂 <c>OSTGUI.exe --trainer-selftest</c> 链）：<see cref="MergeDefaults"/> 的不变量——
    /// 非预置 id 被清掉、代码事实压过配置、用户数据（ApiKey / IsEnabled）不被覆盖、派生字段不落盘。
    /// 全通过返回空串。
    /// </summary>
    public static string SelfCheck()
    {
        var cfg = new AppConfig
        {
            ManifestSourceStates =
            [
                new ManifestSourceState { Id = "mhub", ApiKey = "K", IsEnabled = false, ApiKeyUpdatedAt = "2026-01-02 03:04" },
                new ManifestSourceState { Id = "sac", ApiKey = "legacy", IsEnabled = true },
            ],
            // manifestdex 关掉、外加一个已下线的 id
            RequestCodeDisabledSources = ["manifestdex", "gone"],
        };

        MergeDefaults(cfg, AppConfig.GetDefault());

        if (cfg.ManifestSourceStates.Any(s => s.Id == "sac")) return "清单源自检：已下线的源没有被清掉（sac 仍在）";

        // 拼装后代码事实必须全部来自预置表，用户三项必须原样带过来
        var composed = ManifestSource.Compose(cfg.ManifestSourceStates);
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

        // 没配过的源必须按预置表的默认值出现（新增预置源默认可用，无需写配置）
        if (!composed.Any(s => s.Id == "hubcap" && s.IsEnabled)) return "清单源自检：未配置的预置源没有以默认值出现";

        // 配置里只该有用户状态：整份 AppConfig 序列化后不得出现任何代码事实字段名
        var ctx0 = new AppJsonConfigContext(new System.Text.Json.JsonSerializerOptions());
        var stateJson = System.Text.Json.JsonSerializer.Serialize(ManifestSource.GetPresetSources()[0].ToState(), ctx0.ManifestSourceState);
        foreach (var leaked in new[] { "BaseUrl", "Priority", "PerDepotFetch", "WholeAppFetch", "RequiresToken", "ShowKeyUpdatedAt", "Description" })
            if (stateJson.Contains(leaked)) return $"清单源状态自检：代码事实 {leaked} 又被写进了 config.json";
        if (!stateJson.Contains("ApiKeyUpdatedAt")) return "清单源状态自检：密钥更新时间没进配置";

        if (cfg.RequestCodeDisabledSources.Contains("gone")) return "请求码源自检：已下线的 id 没有被清掉";
        if (!cfg.RequestCodeDisabledSources.Contains("manifestdex")) return "请求码源自检：用户的关闭状态被弄丢了";

        // 旧存档迁移：密钥与开关必须完整搬过来，旧键迁完必须清空（否则下次保存又写回去）
        var legacy = new AppConfig
        {
            ManifestSources =
            [
                new LegacyManifestSource { Id = "hubcap", IsEnabled = false, ApiKey = "OLDKEY", ApiKeyUpdatedAtText = "上次更新：2026-11-28 14:16" },
                new LegacyManifestSource { Id = "gone", IsEnabled = true, ApiKey = "x" },
            ],
        };
        MergeDefaults(legacy, AppConfig.GetDefault());
        if (legacy.ManifestSources is not null) return "迁移自检：旧的 ManifestSources 迁完没有清空";
        var hubcapState = legacy.ManifestSourceStates.FirstOrDefault(s => s.Id == "hubcap");
        if (hubcapState is null) return "迁移自检：hubcap 的密钥没有迁过来";
        if (hubcapState.ApiKey != "OLDKEY") return "迁移自检：迁移时把密钥弄丢了";
        if (hubcapState.IsEnabled) return "迁移自检：迁移时把开关状态弄丢了";
        if (hubcapState.ApiKeyUpdatedAt != "2026-11-28 14:16") return "迁移自检：迁移时没有剥掉「上次更新：」前缀";
        if (legacy.ManifestSourceStates.Any(s => s.Id == "gone")) return "迁移自检：已下线的 id 被迁进了新结构";

        // 已经升级过的配置不该被旧键覆盖
        var upgraded = new AppConfig
        {
            ManifestSourceStates = [new ManifestSourceState { Id = "mhub", ApiKey = "NEWKEY" }],
            ManifestSources = [new LegacyManifestSource { Id = "mhub", ApiKey = "OLDKEY" }],
        };
        MergeDefaults(upgraded, AppConfig.GetDefault());
        if (upgraded.ManifestSourceStates.First(s => s.Id == "mhub").ApiKey != "NEWKEY")
            return "迁移自检：已有新结构时被旧存档覆盖了";

        // 已下线的配置字段：删掉属性即可让它们从 config.json 消失，这里钉住防止有人加回来
        var cfgJson = System.Text.Json.JsonSerializer.Serialize(AppConfig.GetDefault(), ctx0.AppConfig);
        foreach (var dead in new[]
        {
            "SteamPath", "DefaultPage", "DownloadTimeout",
            "ManifestHubApiKey", "DefaultManifestSource", "ManifestSourceEnabled", "ManifestSources",
            "Extensions", "RequestCodeSources", "SudamaCacheAgeText",
        })
            if (cfgJson.Contains(dead)) return $"序列化自检：已下线的字段 {dead} 又会被写进 config.json";

        return string.Empty;
    }
}
