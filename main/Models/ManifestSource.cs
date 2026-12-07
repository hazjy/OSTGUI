namespace OSTGUI.Models;

/// <summary>
/// 清单源配置模型
/// BaseUrl 为 URL 模板，支持以下占位符：
///   {appid}     游戏 AppID
///   {key}       该源配置的 API Key
///   {token}     同上（兼容别名）
///   {depotid}   Depot ID（下载清单时替换）
///   {manifestid} Manifest GID（下载清单时替换）
/// </summary>
[WinRT.GeneratedBindableCustomProperty]
public partial class ManifestSource
{
    public const string PlaceholderAppId = "{appid}";
    public const string PlaceholderKey = "{key}";
    public const string PlaceholderToken = "{token}";
    public const string PlaceholderDepotId = "{depotid}";
    public const string PlaceholderManifestId = "{manifestid}";

    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public bool RequiresToken { get; set; }

    /// <summary>
    /// 该源独立的 API Key / Token（在界面中配置）
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    public int Priority { get; set; } = 100;

    /// <summary>
    /// 该源是否需要手动刷新缓存的按钮（当前仅 Sudama 密钥库）
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ShowRefreshCacheButton => Id == "sudama";

    /// <summary>
    /// Sudama 缓存上次刷新/导入时间文案（仅 Sudama 行显示）
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string SudamaCacheAgeText { get; set; } = "";

    /// <summary>API Key 上次设置时间（yyyy-MM-dd HH:mm）；空 = 从未设置。来自用户状态</summary>
    public string ApiKeyUpdatedAt { get; set; } = "";

    /// <summary>
    /// 「API Key / Token」输入框的占位说明。各家对密钥的依赖不同（MHub 没 key 就不能用），
    /// 别再共用一个含糊的"留空则不使用"。
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string ApiKeyPlaceholder => Id switch
    {
        "mhub" or "hubcap" => "未配置密钥则不使用",
        _ => "可选，留空则不使用"
    };

    [System.Text.Json.Serialization.JsonIgnore]
    public bool ShowApiKeyUpdatedAt => RequiresToken && ShowKeyUpdatedAt && !string.IsNullOrEmpty(ApiKeyUpdatedAt);

    /// <summary>供界面显示的「上次更新」文案，由 <see cref="ApiKeyUpdatedAt"/> 派生</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string ApiKeyUpdatedAtText =>
        string.IsNullOrEmpty(ApiKeyUpdatedAt) ? "" : "上次更新：" + ApiKeyUpdatedAt;

    /// <summary>
    /// 获取该源 API Key / Token 的页面地址（无则返回 null）
    /// </summary>
    public static string? GetTokenPageUrl(string sourceId) => sourceId switch
    {
        "mhub" => "https://manifesthub2.filegear-sg.me/",
        "hubcap" => "https://hubcapmanifest.com/",
        "github_auiowu" => "https://github.com/settings/tokens",
        _ => null
    };

    /// <summary>
    /// 该源是否已接入入库逻辑（未接入的源仅在设置页隐藏，仍保留在配置与文档中）
    /// </summary>
    public static bool IsImplementedSource(string sourceId) => sourceId switch
    {
        "mhub" or "hubcap" or "sudama" => true,
        _ => false
    };

    /// <summary>
    /// 这一家此刻能不能真的取到一份清单：已启用 + 已接入 + 按 depot 点播 + 有接口地址 + 需要密钥时已填。
    /// **唯一判据**——清单下载级联、「清单按需投喂」的启动条件、入库前的判空都读它，
    /// 不要再各自写"mhub 有没有 key"（2026-12-02 修的就是这个：关掉 MHub 就再也开不了监听）。
    /// </summary>
    public static bool IsUsable(ManifestSource? s) =>
        s is not null
        && s.IsEnabled
        && IsImplementedSource(s.Id)
        && s.PerDepotFetch
        && !string.IsNullOrWhiteSpace(s.BaseUrl)
        && (!s.RequiresToken || !string.IsNullOrWhiteSpace(s.ApiKey));

    /// <summary>
    /// 替换 URL 模板中的占位符
    /// </summary>
    public string BuildUrl(string? appId = null, string? depotId = null, string? manifestId = null)
    {
        var url = BaseUrl;
        if (!string.IsNullOrEmpty(appId))
            url = url.Replace(PlaceholderAppId, appId);
        if (!string.IsNullOrEmpty(depotId))
            url = url.Replace(PlaceholderDepotId, depotId);
        if (!string.IsNullOrEmpty(manifestId))
            url = url.Replace(PlaceholderManifestId, manifestId);
        url = url.Replace(PlaceholderKey, ApiKey)
                   .Replace(PlaceholderToken, ApiKey);
        return url;
    }

    /// <summary>
    /// 这个源是不是"按 depot+gid 点播"的清单源。预置里显式写死：
    /// MHub = true，Sudama（密钥源，只有全量文件下载）= false。
    /// 级联下载按它筛，「测活」按钮与连通性也按它显示——不做模板字符串嗅探。
    /// </summary>
    public bool PerDepotFetch { get; set; }

    /// <summary>
    /// 这个源有没有「用户可配置的状态」。只有参与清单点播的源才有开关与密钥，
    /// 才该进 <c>config.json</c>；密钥源（Sudama）没有可拨的开关、也没有密钥要填，
    /// 它的 <see cref="IsEnabled"/> 没有任何消费方，落盘只是噪音。
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsConfigurable => PerDepotFetch;

    /// <summary>
    /// 这个源是不是"按 appid 整包"给清单：一次拿 zip，内含 `&lt;appid&gt;.lua` 与
    /// `&lt;depot&gt;_&lt;gid&gt;.manifest`。整包源不参与按 depot 的级联，只在点播源全失败后兜底。
    /// URL 模板用 <see cref="PlaceholderAppId"/> 与 <see cref="PlaceholderKey"/>。
    /// </summary>
    public bool WholeAppFetch { get; set; }

    /// <summary>
    /// 是否显示"上次更新"时间。密钥长期有效的源不必显示，否则只会误导。
    /// </summary>
    public bool ShowKeyUpdatedAt { get; set; } = true;

    /// <summary>「测活」结果文案（未测 / 测试中… / 是 / 否）。只显示，不落盘。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string ConnectivityText { get; set; } = "未测";

    /// <summary>
    /// 把代码里的预置表与配置里的用户状态拼成运行时对象列表（按 Priority 升序）。
    /// 预置表是**唯一**的代码事实来源；<paramref name="states"/> 里对不上 Id 的条目忽略。
    /// </summary>
    public static List<ManifestSource> Compose(IEnumerable<ManifestSourceState>? states)
    {
        var byId = (states ?? []).GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First());
        var list = new List<ManifestSource>();
        foreach (var preset in GetPresetSources())
        {
            // 只在可配置的源上应用用户状态：密钥源的开关没有意义，忽略
            if (preset.IsConfigurable && byId.TryGetValue(preset.Id, out var st))
            {
                preset.IsEnabled = st.IsEnabled;
                preset.ApiKey = st.ApiKey;
                preset.ApiKeyUpdatedAt = st.ApiKeyUpdatedAt;
            }
            list.Add(preset);
        }
        return list.OrderBy(s => s.Priority).ToList();
    }

    /// <summary>运行时对象里属于用户的四项，写回配置用</summary>
    public ManifestSourceState ToState() => new()
    {
        Id = Id,
        IsEnabled = IsEnabled,
        ApiKey = ApiKey,
        ApiKeyUpdatedAt = ApiKeyUpdatedAt,
    };

    /// <summary>
    /// 预置清单源列表
    /// </summary>
    public static List<ManifestSource> GetPresetSources() => new()
    {
        new()
        {
            Id = "mhub", Name = "MHub", Description = "清单源",
            BaseUrl = "https://api.manifesthub2.filegear-sg.me/manifest?apikey={key}&depotid={depotid}&manifestid={manifestid}",
            RequiresToken = true, Priority = 1, PerDepotFetch = true
        },
        new()
        {
            // 单份生成（点播腿）：直接让站点去 Steam 取这一份，返回内层清单（magic 0x71F617D0）。
            // 2026-10-30 实测：当前 gid 与旧分支 gid 都能取（CS2 1.40.8.8、BG3 patch6_hf9 字节数与 MHub 一致）。
            // 额度：单份生成 1500/日（/api/v1/generate/usage），与整包/ lua 的 25/日 是两个独立桶。
            // key 走 api_key 查询参数即可（也接受 Authorization / X-API-Key 头，模板只需查询参数）。
            Id = "hubcap", Name = "Hubcap", Description = "清单源|单份生成 1500/日",
            BaseUrl = "https://hubcapmanifest.com/api/v1/generate/manifest?depot_id={depotid}&manifest_id={manifestid}&api_key={key}",
            RequiresToken = true, Priority = 2, PerDepotFetch = true
        },
        new()
        {
            // 密钥源排在清单源之前显示（用户要求）：它不参与清单级联，Priority 只影响列表顺序
            Id = "sudama", Name = "Sudama", Description = "密钥源",
            BaseUrl = "https://api.993499094.xyz/depotkeys.json",
            Priority = 0
        },
        // 整包源目前没有启用的：Ryuu 的点播腿被站点移除后只剩整包，而清单侧已有 Hubcap
        // （直接去 Steam 取单份）覆盖，密钥侧有 Sudama，运行时还有请求码兜底，整包收益不足。
        // 能力保留在 ManifestSource.WholeAppFetch + ManifestDownloadService.DownloadWholeAppAsync，
        // 供将来只提供 zip 的源（Walftech / lua.tools）复用。理由与重开条件见
        // doc/TODO/挂起/261030-Ryuu整包腿接入.md。
    };

    /// <summary>
    /// 自检（挂 <c>OSTGUI.exe --trainer-selftest</c> 链）：内置源的接口地址是**死写在这里**的，
    /// 站点一改端点就整条静默失效（2026-10-27 与 10-30 各发生过一次，都表现为"下载失败"）。
    /// 全通过返回空串。
    /// </summary>
    public static string SelfCheck()
    {
        foreach (var s in GetPresetSources())
        {
            // 预置表里的每一家都必须"已接入"：漏了就是界面看不见、级联不参与，且没有任何报错。
            if (!IsImplementedSource(s.Id))
                return $"预置源「{s.Name}」没有进 IsImplementedSource：界面不可见、清单级联也不参与";

            if (string.IsNullOrWhiteSpace(s.BaseUrl)) return $"内置源「{s.Name}」没有接口地址";

            var url = s.BuildUrl("APPID", "DEPOTID", "MANIFESTID");
            var at = url.IndexOf('{');
            if (at >= 0) return $"内置源「{s.Name}」的地址残留未替换的占位符：{url[at..]}";

            if (s.PerDepotFetch &&
                (!s.BaseUrl.Contains(PlaceholderDepotId) || !s.BaseUrl.Contains(PlaceholderManifestId)))
                return $"点播源「{s.Name}」的地址缺少 {PlaceholderDepotId} / {PlaceholderManifestId} 占位符";

            if (s.WholeAppFetch && !s.BaseUrl.Contains(PlaceholderAppId))
                return $"整包源「{s.Name}」的地址缺少 {PlaceholderAppId} 占位符";
        }

        // IsUsable：清单级联与「清单按需投喂」的启动条件共用这一条判据。
        // 它一旦判错，症状是"明明有源却下不了清单 / 监听起不来"，所以每个分支都钉一条断言。
        var ok = GetPresetSources().First(s => s.Id == "mhub");
        ok.IsEnabled = true;
        ok.ApiKey = "K";
        if (!IsUsable(ok)) return "可用性自检：已启用并填了密钥的 MHub 应判为可用";

        var noKey = GetPresetSources().First(s => s.Id == "mhub");
        noKey.IsEnabled = true;
        noKey.ApiKey = "";
        if (IsUsable(noKey)) return "可用性自检：需要密钥却没填的源应判为不可用";

        noKey.IsEnabled = false;
        noKey.ApiKey = "K";
        if (IsUsable(noKey)) return "可用性自检：未启用的源应判为不可用";

        var keyOnly = GetPresetSources().First(s => s.Id == "sudama");
        keyOnly.IsEnabled = true;
        if (IsUsable(keyOnly)) return "可用性自检：密钥源（Sudama，不按 depot 点播）应判为不可用";

        var noUrl = GetPresetSources().First(s => s.Id == "hubcap");
        noUrl.IsEnabled = true;
        noUrl.ApiKey = "K";
        noUrl.BaseUrl = "";
        if (IsUsable(noUrl)) return "可用性自检：没有接口地址的源应判为不可用";

        if (IsUsable(null)) return "可用性自检：null 应判为不可用";

        return string.Empty;
    }
}
