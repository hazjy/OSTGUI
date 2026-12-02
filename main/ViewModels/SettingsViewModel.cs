using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using OSTGUI.Models;
using OSTGUI.Services;

namespace OSTGUI.ViewModels;

/// <summary>
/// 设置页 ViewModel
/// </summary>
[WinRT.GeneratedBindableCustomProperty]
public partial class SettingsViewModel : ObservableObject
{
    private readonly ConfigService _configService;
    private readonly SteamService _steamService;
    private readonly SteamDllService _steamDllService;
    private readonly SudamaKeyCache _sudamaCache;
    private readonly ManifestLogWatcher _manifestWatcher;
    private readonly ManifestLuaService _luaService;
    private readonly ManifestDownloadService _manifestDownloads;
    private bool _isLoading;

    // 命令手写在 VM 上：Native AOT 下 CsWinRT 绑定提供器看不到源生成成员，XAML {Binding} 会失效
    public IRelayCommand ApplyNavigationPaneWidthCommand { get; }
    public IAsyncRelayCommand RefreshSudamaCacheCommand { get; }
    public IAsyncRelayCommand SaveSettingsCommand { get; }
    public IAsyncRelayCommand ResetSettingsCommand { get; }
    public IRelayCommand RefreshOstStatusCommand { get; }
    public IAsyncRelayCommand InjectOstDllCommand { get; }
    public IAsyncRelayCommand UnloadOstDllCommand { get; }
    public IAsyncRelayCommand RestartSteamCommand { get; }

    // === 基本设置 ===
    /// <summary>GUI 写入 lua 的目录；改它会同步进内核配置，内核与 GUI 始终共用一个目录</summary>
    private string _luaPath = "";

    public string LuaPath
    {
        get => _luaPath;
        set => SetProperty(ref _luaPath, value);
    }

    private bool _updateCheckEnabled = true;

    /// <summary>「接收更新推送」：开了才在启动 5 秒后自动检查更新（手动检查不受影响）</summary>
    public bool UpdateCheckEnabled
    {
        get => _updateCheckEnabled;
        set => SetProperty(ref _updateCheckEnabled, value);
    }

    private bool _showVersionChangeNotifications = true;

    public bool ShowVersionChangeNotifications
    {
        get => _showVersionChangeNotifications;
        set => SetProperty(ref _showVersionChangeNotifications, value);
    }
    private string _defaultSource = "auto";

    public string DefaultSource
    {
        get => _defaultSource;
        set => SetProperty(ref _defaultSource, value);
    }

    // === 入库设置 ===
    private bool _defaultAddAllDlc = true;

    public bool DefaultAddAllDlc
    {
        get => _defaultAddAllDlc;
        set => SetProperty(ref _defaultAddAllDlc, value);
    }

    private bool _stFixedVersionDefault = true;

    public bool StFixedVersionDefault
    {
        get => _stFixedVersionDefault;
        set => SetProperty(ref _stFixedVersionDefault, value);
    }

    // === 外观设置 ===
    private string _themeMode = "auto";

    public string ThemeMode
    {
        get => _themeMode;
        set => SetProperty(ref _themeMode, value);
    }

    // 显示效果：0 = 无，1 = 云母，2 = 亚克力（改动即时生效并随自动保存落盘）
    private int _backdropIndex = 2;

    public int BackdropIndex
    {
        get => _backdropIndex;
        set
        {
            if (SetProperty(ref _backdropIndex, value))
            {
                OnBackdropIndexChanged(value);
            }
        }
    }

    /// <summary>显示效果的字符串形式（存进 config.json 的 BackdropMode）</summary>
    public string BackdropMode => BackdropIndex switch { 0 => "none", 2 => "acrylic", _ => "mica" };

    public event EventHandler? BackdropChanged;

    private void OnBackdropIndexChanged(int value)
    {
        OnPropertyChanged(nameof(BackdropMode));
        if (!_isLoading) BackdropChanged?.Invoke(this, EventArgs.Empty);
    }

    private string _navigationPaneWidthInput = "200";

    public string NavigationPaneWidthInput
    {
        get => _navigationPaneWidthInput;
        set
        {
            if (SetProperty(ref _navigationPaneWidthInput, value))
            {
                OnPropertyChanged(nameof(CanApplyNavigationPaneWidth));
            }
        }
    }

    /// <summary>输入为 150–600 内整数且与当前已存值不同才可应用（按钮激活条件）</summary>
    public bool CanApplyNavigationPaneWidth =>
        int.TryParse(NavigationPaneWidthInput.Trim(), out var v)
        && v is >= 150 and <= 600
        && v != (int)_configService.Config.NavigationPaneWidth;

    // === D 加密模式 ===
    // 唯一数据源是内核的 <Steam>\opensteamtool.toml（[denuvo] mode），不写进应用配置；
    // 内核热重载该文件，所以这里改完立即生效，无需重启 Steam。
    private string _denuvoMode = "normal";

    public bool IsDenuvoNormalMode
    {
        get => _denuvoMode == "normal";
        set { if (value) SetDenuvoMode("normal"); }
    }

    public bool IsDenuvoCompatMode
    {
        get => _denuvoMode == "compat";
        set { if (value) SetDenuvoMode("compat"); }
    }

    /// <summary>内核配置文件路径（界面展示，便于用户直接手改）</summary>
    private string _denuvoConfigPath = "";

    public string DenuvoConfigPath
    {
        get => _denuvoConfigPath;
        set => SetProperty(ref _denuvoConfigPath, value);
    }

    /// <summary>切换 D 加密模式：写内核配置文件；失败则回读文件真实值，避免界面与文件不一致</summary>
    private void SetDenuvoMode(string mode)
    {
        if (_denuvoMode == mode) return;

        var (ok, message) = _steamDllService.SetDenuvoMode(mode);
        if (!ok)
        {
            SetStatus(message, "Error");
            ToastService.ShowError("D 加密模式切换失败", message);
            RefreshDenuvoModeFromKernel();
            return;
        }

        _denuvoMode = mode;
        OnPropertyChanged(nameof(IsDenuvoNormalMode));
        OnPropertyChanged(nameof(IsDenuvoCompatMode));
        LogService.Event(message);
        SetStatus(message, "Success");
        (App.MainWindow as MainWindow)?.Notify("D 加密模式已切换", message);
    }

    /// <summary>从内核配置文件读回当前模式（进入设置页时调用，可覆盖外部手改）</summary>
    public void RefreshDenuvoModeFromKernel()
    {
        _denuvoMode = _steamDllService.GetDenuvoMode();
        DenuvoConfigPath = _steamDllService.GetConfigPath() ?? "（未设置 Steam 路径，无法定位 opensteamtool.toml）";
        OnPropertyChanged(nameof(IsDenuvoNormalMode));
        OnPropertyChanged(nameof(IsDenuvoCompatMode));
    }

    // === 好友显示 ===
    // 同样以内核 <Steam>\opensteamtool.toml 的 [presence] display 为唯一数据源：
    // spacewar = 改写好友广播、显示真实游戏名；none = 按服务器原始状态广播。
    private bool _presenceBroadcastEnabled = true;

    /// <summary>「向好友显示正在玩的游戏」：开启写 spacewar，关闭写 none；不写进应用配置</summary>
    public bool PresenceBroadcastEnabled
    {
        get => _presenceBroadcastEnabled;
        set
        {
            if (!SetProperty(ref _presenceBroadcastEnabled, value)) return;
            if (_isLoading) return;
            ApplyPresenceDisplay(value ? "spacewar" : "none");
        }
    }

    private void ApplyPresenceDisplay(string display)
    {
        var (ok, message) = _steamDllService.SetPresenceDisplay(display);
        if (!ok)
        {
            SetStatus(message, "Error");
            ToastService.ShowError("好友显示设置写入失败", message);
            RefreshPresenceFromKernel();
            return;
        }

        LogService.Event(message);
        SetStatus(message, "Success");
        (App.MainWindow as MainWindow)?.Notify("好友显示设置已更新", message);
    }

    /// <summary>从内核配置文件读回 [presence] display（进入设置页时调用，可覆盖外部手改）</summary>
    public void RefreshPresenceFromKernel()
    {
        _presenceBroadcastEnabled = _steamDllService.GetPresenceDisplay() != "none";
        OnPropertyChanged(nameof(PresenceBroadcastEnabled));
    }

    // === 日志显示 ===
    private string _logsText = "";

    public string LogsText
    {
        get => _logsText;
        set => SetProperty(ref _logsText, value);
    }

    // === 清单源设置 ===
    // === 清单按需投喂（开关落在设置页「清单源」卡片里）===
    private bool _manifestFeedEnabled;

    /// <summary>
    /// 清单监听开关。切换即时启停（不必等保存），持久化由 PropertyChanged → SaveAllToConfig 负责。
    /// 开关值记录的是**用户意图**：一家可用源都没有时也照开，等填好密钥后由
    /// <see cref="RefreshManifestFeedState"/> 自动接上，不必让用户再拨一次。
    /// </summary>
    public bool ManifestFeedEnabled
    {
        get => _manifestFeedEnabled;
        set
        {
            if (!SetProperty(ref _manifestFeedEnabled, value)) return;

            if (!value)
            {
                _manifestWatcher.Stop();
            }
            else if (!_manifestWatcher.Start() && !_isLoading)
            {
                // 起不来的原因已由 Start 写进日志；开关在界面上仍是开，靠状态行交代
                Services.ToastService.ShowWarning("清单监听未启动", "没有可用的清单源，请到「清单源」启用一家并填好密钥");
            }

            RefreshManifestFeedState();
        }
    }

    private string _manifestFeedStateText = "未开启";

    /// <summary>清单监听的运行态一句话（与开关本身区分：开关表达意图，这里表达实际结果）。</summary>
    public string ManifestFeedStateText
    {
        get => _manifestFeedStateText;
        private set => SetProperty(ref _manifestFeedStateText, value);
    }

    private bool _syncingFeedState;

    /// <summary>
    /// 重算监听运行态；顺带自愈"开关开着但没跑起来、而此刻已有可用源"（启动时没源、后来填了 key）。
    /// 会改 <see cref="ManifestFeedStateText"/>，因此用 <see cref="_syncingFeedState"/> 挡住
    /// PropertyChanged → SaveAllToConfig 的回路。
    /// </summary>
    public void RefreshManifestFeedState()
    {
        if (_syncingFeedState) return;
        _syncingFeedState = true;
        try
        {
            if (!ManifestFeedEnabled)
            {
                ManifestFeedStateText = "未开启";
                return;
            }

            if (!_manifestDownloads.HasUsableManifestSource)
            {
                // 源全关掉后继续跑只会每次投喂都失败刷日志；停掉，等有源了再自动接上
                if (_manifestWatcher.IsRunning) _manifestWatcher.Stop();
                ManifestFeedStateText = "未启动：没有可用的清单源";
                return;
            }

            if (!_manifestWatcher.IsRunning) _manifestWatcher.Start();
            ManifestFeedStateText = _manifestWatcher.IsRunning ? "已启动" : "未启动";
        }
        finally
        {
            _syncingFeedState = false;
        }
    }

    public ObservableCollection<ManifestSource> Sources { get; } = new();
    // 设置页只显示已接入的有效源，Sources 保留全部用于持久化
    // 声明类型用 IList<T>：WinRT 内建映射（IVector<T>），Native AOT 下无需在
    // WinRTGlobalVtableLookup 里登记闭合泛型；运行时对象仍是 ObservableCollection，
    // 集合变更通知行为不变。
    public IList<ManifestSource> VisibleSources { get; } = new ObservableCollection<ManifestSource>();

    // === 内核请求码源（GUI 渲染成 <Steam>\config\lua\manifest.lua）===
    // 与上面的清单源是两码事：那些是入库时下载 .manifest 用的，这些是内核运行时逐次要码用的
    // （见 ManifestLuaService 的类注释）。这里只管勾选与顺序，URL/UA 由预置表维护。
    private bool _syncingLua;

    /// <summary>预置的请求码源，顺序即级联顺序</summary>
    public IList<RequestCodeSource> RequestCodeSources { get; } = new ObservableCollection<RequestCodeSource>();

    private string _manifestLuaStateText = "";

    /// <summary>manifest.lua 当前状态一句话（未生成 / 现有内容非本程序生成 / 已就绪 + 当前启用的源）</summary>
    public string ManifestLuaStateText
    {
        get => _manifestLuaStateText;
        set => SetProperty(ref _manifestLuaStateText, value);
    }

    public bool IsLightTheme
    {
        get => ThemeMode == "light";
        set { if (value) SetTheme("light"); }
    }

    public bool IsDarkTheme
    {
        get => ThemeMode == "dark";
        set { if (value) SetTheme("dark"); }
    }

    public bool IsAutoTheme
    {
        get => ThemeMode == "auto";
        set { if (value) SetTheme("auto"); }
    }

    public event EventHandler? ThemeChanged;

    private void SetTheme(string mode)
    {
        if (ThemeMode == mode) return;
        ThemeMode = mode;
        OnPropertyChanged(nameof(IsLightTheme));
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(IsAutoTheme));
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ApplyTheme(FrameworkElement root)
    {
        root.RequestedTheme = ThemeMode switch
        {
            "dark" => ElementTheme.Dark,
            "light" => ElementTheme.Light,
            _ => ElementTheme.Default
        };
    }

    private double _logMaxLines = 1000;

    public double LogMaxLines
    {
        get => _logMaxLines;
        set => SetProperty(ref _logMaxLines, value);
    }

    // === OST DLL 状态 ===
    private bool _isOstInjected;

    public bool IsOstInjected
    {
        get => _isOstInjected;
        set => SetProperty(ref _isOstInjected, value);
    }

    private string _ostStatusText = "检查中…";

    public string OstStatusText
    {
        get => _ostStatusText;
        set => SetProperty(ref _ostStatusText, value);
    }

    private string _ostStatusType = "Info";

    public string OstStatusType
    {
        get => _ostStatusType;
        set => SetProperty(ref _ostStatusType, value);
    }

    private string _ostSourceDir = "";

    public string OstSourceDir
    {
        get => _ostSourceDir;
        set => SetProperty(ref _ostSourceDir, value);
    }

    private bool _isOstOperating;

    public bool IsOstOperating
    {
        get => _isOstOperating;
        set => SetProperty(ref _isOstOperating, value);
    }

    private bool _isSteamRunning;

    public bool IsSteamRunning
    {
        get => _isSteamRunning;
        set => SetProperty(ref _isSteamRunning, value);
    }

    // === 状态 ===
    private string _statusMessage = "";

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    private string _statusType = "Info";

    public string StatusType
    {
        get => _statusType;
        set => SetProperty(ref _statusType, value);
    }

    private bool _isRefreshingSudama;

    public bool IsRefreshingSudama
    {
        get => _isRefreshingSudama;
        set => SetProperty(ref _isRefreshingSudama, value);
    }

    public SettingsViewModel(ConfigService configService, SteamService steamService,
        SteamDllService steamDllService, SudamaKeyCache sudamaCache, ManifestLogWatcher manifestWatcher,
        ManifestLuaService luaService, ManifestDownloadService manifestDownloads)
    {
        _configService = configService;
        _steamService = steamService;
        _steamDllService = steamDllService;
        _sudamaCache = sudamaCache;
        _manifestWatcher = manifestWatcher;
        _luaService = luaService;
        _manifestDownloads = manifestDownloads;

        ApplyNavigationPaneWidthCommand = new RelayCommand(ApplyNavigationPaneWidth);
        RefreshSudamaCacheCommand = new AsyncRelayCommand(RefreshSudamaCache);
        SaveSettingsCommand = new AsyncRelayCommand(SaveSettingsAsync);
        ResetSettingsCommand = new AsyncRelayCommand(ResetSettingsAsync);
        RefreshOstStatusCommand = new RelayCommand(RefreshOstStatus);
        InjectOstDllCommand = new AsyncRelayCommand(InjectOstDllAsync);
        UnloadOstDllCommand = new AsyncRelayCommand(UnloadOstDllAsync);
        RestartSteamCommand = new AsyncRelayCommand(RestartSteamAsync);

        // 设置变化即自动保存（实时生效）；加载期间由 _isLoading 抑制
        PropertyChanged += (s, e) => SaveAllToConfig();
    }

    private void ApplyNavigationPaneWidth()
    {
        if (!CanApplyNavigationPaneWidth) return;
        if (int.TryParse(NavigationPaneWidthInput.Trim(), out var v) && v is >= 150 and <= 600)
            _configService.Update(c => c.NavigationPaneWidth = v);
    }

    /// <summary>
    /// 手动刷新 Sudama 缓存（密钥 + 令牌）
    /// </summary>
    private async Task RefreshSudamaCache()
    {
        if (IsRefreshingSudama) return;
        IsRefreshingSudama = true;
        try
        {
            var (ok, message) = await _sudamaCache.RefreshAsync();
            LogService.Event(message);
            SetStatus(message, ok ? "Success" : "Error");
            if (ok)
                Services.ToastService.ShowSuccess("Sudama 缓存已更新", message);
            else
                Services.ToastService.ShowError("Sudama 缓存刷新失败", message);
        }
        catch (Exception ex)
        {
            var msg = $"Sudama 缓存刷新异常：{ex.Message}";
            LogService.Event(msg);
            SetStatus(msg, "Error");
            Services.ToastService.ShowError("Sudama 缓存刷新失败", msg);
        }
        finally
        {
            IsRefreshingSudama = false;
            RefreshSudamaCacheAge();
        }
    }

    /// <summary>
    /// 手动导入本地下载的 Sudama 缓存文件（浏览器直连下载通常远快于应用内下载）
    /// </summary>
    public async Task ImportSudamaCacheAsync(IEnumerable<string> filePaths)
    {
        try
        {
            var (ok, message) = await _sudamaCache.ImportFilesAsync(filePaths);
            LogService.Event(message);
            SetStatus(message, ok ? "Success" : "Error");
            if (ok)
                Services.ToastService.ShowSuccess("Sudama 缓存导入完成", message);
            else
                Services.ToastService.ShowError("Sudama 缓存导入失败", message);
        }
        catch (Exception ex)
        {
            var msg = $"Sudama 缓存导入异常：{ex.Message}";
            LogService.Event(msg);
            SetStatus(msg, "Error");
            Services.ToastService.ShowError("Sudama 缓存导入失败", msg);
        }
        RefreshSudamaCacheAge();
    }

    /// <summary>
    /// 记录某需 token 源的 API Key 上次设置时间，并触发该行重绑定显示（仅变化才重建）。
    /// 调用时机由 <see cref="MarkManifestKeyUpdatedIfChanged"/> 决定 —— 只有内容真的变了才走这里。
    /// </summary>
    public void MarkManifestKeyUpdated(ManifestSource source)
    {
        if (!source.RequiresToken) return;
        var text = "上次更新：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm");
        if (source.ApiKeyUpdatedAtText == text) return;
        source.ApiKeyUpdatedAtText = text;
        var i = VisibleSources.IndexOf(source);
        if (i >= 0) VisibleSources[i] = VisibleSources[i];
    }

    /// <summary>
    /// 各源 API Key 的"上次已保存内容"快照（键 = 源 Id）。失焦时拿它比对，**只在实际变化时才**刷新时间。
    /// 为什么不直接比 <c>source.ApiKey</c>：密码框是 TwoWay 绑定，键入时 ApiKey 早被改写，比它永远相等。
    /// 为什么不靠"聚焦时记旧值"：那要把 GotFocus 的时序赌对（见 SettingsPage 里那段注释），
    /// 实测出现过"没改也刷新时间"。快照只跟"已经落盘的内容"走，与焦点时序无关。
    /// </summary>
    private readonly Dictionary<string, string> _savedApiKeys = new();

    /// <summary>
    /// 失焦时调用：与"已保存内容"比对，**有区别才**写回、刷新"上次更新"时间并落盘。
    /// </summary>
    /// <returns>是否发生了更新</returns>
    public bool MarkManifestKeyUpdatedIfChanged(ManifestSource source, string newValue)
    {
        if (!source.RequiresToken) return false;

        var value = newValue ?? string.Empty;
        if (_savedApiKeys.TryGetValue(source.Id, out var saved) && string.Equals(saved, value, StringComparison.Ordinal))
            return false;

        source.ApiKey = value;
        _savedApiKeys[source.Id] = value;
        MarkManifestKeyUpdated(source);
        SaveAllToConfig();
        LogService.Event($"清单源「{source.Name}」的 API Key / Token 已更新");
        return true;
    }


    /// <summary>设置页「测活」：只打这一家源，结果写进该行文案。</summary>
    public async Task TestManifestSourceAsync(ManifestSource source)
    {
        source.ConnectivityText = "测试中…";
        RefreshManifestSourceItem(source);

        var (ok, text) = await _manifestDownloads.ProbeSourceAsync(source);

        source.ConnectivityText = text;
        RefreshManifestSourceItem(source);
        LogService.Event($"清单源「{source.Name}」测活：{text}");
    }

    /// <summary>让绑定到这一项的控件重建一次（模型不带 INotifyPropertyChanged）。</summary>
    private void RefreshManifestSourceItem(ManifestSource source)
    {
        var index = VisibleSources.IndexOf(source);
        if (index >= 0) VisibleSources[index] = source;
    }

    /// <summary>
    /// 依据缓存文件修改时间刷新"上次刷新/导入时间"文案到 Sudama 源行（不引入额外存储状态）
    /// </summary>
    public void RefreshSudamaCacheAge()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OSTGUI");
        var times = new[] { "sudama_cache.json", "token_cache.json" }
            .Select(f => Path.Combine(dir, f))
            .Where(File.Exists)
            .Select(File.GetLastWriteTimeUtc)
            .ToList();

        var text = times.Count == 0
            ? "上次更新：暂无缓存"
            : $"上次更新：{times.Max().ToLocalTime():yyyy-MM-dd HH:mm}";

        // 写进 Sudama 源行自身，集合元素替换触发该行重绑定
        for (var i = 0; i < VisibleSources.Count; i++)
        {
            if (VisibleSources[i].Id == "sudama")
            {
                VisibleSources[i].SudamaCacheAgeText = text;
                VisibleSources[i] = VisibleSources[i];
            }
        }
    }

    /// <summary>
    /// 从配置加载设置
    /// </summary>
    public void LoadFromConfig()
    {
        _isLoading = true;
        try
        {
            var c = _configService.Config;
            RefreshPaths();
            DefaultSource = c.DefaultManifestSource;
            DefaultAddAllDlc = c.DefaultAddAllDlc;
            StFixedVersionDefault = c.StFixedVersionDefault;
            NavigationPaneWidthInput = ((int)c.NavigationPaneWidth).ToString();
            ThemeMode = c.ThemeMode;
            BackdropIndex = c.BackdropMode switch { "none" => 0, "acrylic" => 2, _ => 1 };
            UpdateCheckEnabled = c.UpdateCheckEnabled;
            ShowVersionChangeNotifications = c.ShowVersionChangeNotifications;
            LogMaxLines = c.LogMaxLines;
            ManifestFeedEnabled = c.ManifestFeedEnabled;

            LoadSourcesFromConfig(c);
            LoadRequestCodeSources(c);

            RefreshOstStatus();
            RefreshDenuvoModeFromKernel();
            RefreshPresenceFromKernel();
            RefreshManifestLuaStateQuiet();
        }
        finally
        {
            _isLoading = false;
        }

        RefreshManifestFeedState();
    }

    /// <summary>
    /// 加载清单源配置；旧版全局字段（GitHub Token / MHub Key）一次性迁移到对应源
    /// </summary>
    private void LoadSourcesFromConfig(AppConfig c)
    {
        var sources = c.ManifestSources;
        // 已下线 / 自定义源的残留条目不在这一步清理：ConfigService.MergeDefaults 每次启动就按
        // 预置表清完了，这里再删一遍只会变成"打不打开设置页结果不同"的第二个真相。

        if (sources == null || sources.Count == 0)
        {
            sources = ManifestSource.GetPresetSources();

            // 迁移旧全局 ManifestHub Key 到 MHub 源
            if (!string.IsNullOrEmpty(c.ManifestHubApiKey))
            {
                var mh = sources.FirstOrDefault(s => s.Id == "mhub");
                if (mh != null && string.IsNullOrEmpty(mh.ApiKey))
                    mh.ApiKey = c.ManifestHubApiKey;
            }

            // 启用状态
            foreach (var s in sources)
            {
                if (c.ManifestSourceEnabled.TryGetValue(s.Id, out var enabled))
                    s.IsEnabled = enabled;
            }

            c.ManifestSources = sources;
        }
        else
        {
            // 配置已存在：只补齐缺失的预置源。字段同步（名称/URL/顺序/能力标记）已在
            // ConfigService.MergeDefaults 里做过——启动时一次，不在这里再来一遍。
            foreach (var preset in ManifestSource.GetPresetSources())
            {
                if (sources.All(s => s.Id != preset.Id)) sources.Add(preset);
            }
        }

        // 列表顺序 = Priority（Sudama 0 在最上，其后 MHub 1）：
        // 旧配置里存的是历史序，这里统一排一次，免得"加了新源却排在老源后面"看起来像没生效。
        sources = sources.OrderBy(s => s.Priority).ToList();

        Sources.Clear();
        VisibleSources.Clear();
        foreach (var s in sources)
        {
            Sources.Add(s);
            if (ManifestSource.IsImplementedSource(s.Id))
                VisibleSources.Add(s);
        }

        // 记下"已保存内容"：失焦比对用的基准就是它（配置里的值，不是界面上的实时值）
        _savedApiKeys.Clear();
        foreach (var s in sources)
            _savedApiKeys[s.Id] = s.ApiKey ?? string.Empty;
    }

    /// <summary>
    /// 加载请求码源：补齐缺失的预置源，用户勾选保留。
    /// URL / UA / 解析方式 / 顺序以代码里的预置表为准——同步已在 <c>ConfigService.MergeDefaults</c>
    /// 启动时做过，这里不再重复；"已下线的 id 清掉"同理。
    /// </summary>
    private void LoadRequestCodeSources(AppConfig c)
    {
        var presets = RequestCodeSource.GetPresetSources();
        var sources = c.RequestCodeSources ?? new List<RequestCodeSource>();

        foreach (var preset in presets)
        {
            if (sources.All(s => s.Id != preset.Id)) sources.Add(preset);
        }
        c.RequestCodeSources = sources;

        RequestCodeSources.Clear();
        foreach (var s in sources.OrderBy(s => s.Priority)) RequestCodeSources.Add(s);
    }

    /// <summary>
    /// 只读回显 manifest.lua 状态（进设置页时调，**不写盘**）。
    /// </summary>
    public void RefreshManifestLuaStateQuiet()
    {
        if (!_configService.IsLoaded) return;

        _syncingLua = true;
        try
        {
            ManifestLuaStateText = _luaService.Inspect(RequestCodeSources);
        }
        catch (Exception ex)
        {
            ManifestLuaStateText = $"检查 manifest.lua 失败：{ex.Message}";
        }
        finally { _syncingLua = false; }
    }

    /// <summary>
    /// 把当前勾选同步进 manifest.lua（勾选变了就写，无二次确认、不留备份）。
    /// </summary>
    public void SyncManifestLua()
    {
        if (_isLoading || !_configService.IsLoaded) return;

        _syncingLua = true;
        try
        {
            var (outcome, message) = _luaService.Sync(RequestCodeSources);
            ManifestLuaStateText = message;

            if (outcome == ManifestLuaService.WriteOutcome.Written)
                LogService.Event($"已写入 {message}");
        }
        catch (Exception ex)
        {
            ManifestLuaStateText = $"写入 manifest.lua 失败：{ex.Message}";
        }
        finally { _syncingLua = false; }
    }

    /// <summary>
    /// 单源测活：卡片上只显示「连通性：是 / 否」，明细（状态码 / 拿到的码 / 失败原因）进日志——
    /// 这是本功能唯一的诊断窗口：manifest.lua 里的失败是静默的，内核日志只会留一句 "returned nil"。
    /// </summary>
    public async Task TestRequestCodeSourceAsync(RequestCodeSource source)
    {
        source.ConnectivityText = "测试中…";
        RefreshSourceItem(source);

        var (ok, text) = await _luaService.ProbeAsync(source);

        source.ConnectivityText = ok ? "是" : "否";
        RefreshSourceItem(source);
        LogService.Event($"请求码源「{source.Name}」测活：{text}");
    }

    /// <summary>
    /// 让绑定到这一项的控件重建一次（模型不带 INotifyPropertyChanged，
    /// 与 Sudama 缓存文案同一套办法：整项替换触发 CollectionChanged）
    /// </summary>
    private void RefreshSourceItem(RequestCodeSource source)
    {
        var index = RequestCodeSources.IndexOf(source);
        if (index >= 0) RequestCodeSources[index] = source;
    }

    /// <summary>
    /// 回填 Lua 路径输入框：取内核配置里写的目录，内核没写就留空
    /// （输入框显示「默认路径」，实际用的就是 &lt;Steam&gt;\config\lua）。
    /// ⚠️ 路径框只做"检测 → 回填"，**不加校验、不搞失败回滚**：09-14 给两个路径框加过一整套
    /// 失焦校验（去引号 / 验 steam.exe / 失败回滚），正常填的路径反而被改回去；精简时又把
    /// "空值自动检测回填"这个正常功能一起删了 → 设置页永久空白（用户报障）。
    /// </summary>
    public void RefreshPaths()
    {
        LuaPath = ToAbsolute(_steamDllService.GetLuaPath());
        _steamService.SetLuaPath(LuaPath);
    }

    /// <summary>内核配置里的路径可能是相对 Steam 目录写的，补成绝对路径</summary>
    private string ToAbsolute(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        if (Path.IsPathFullyQualified(path)) return path;

        var steam = _steamService.GetSteamPath();
        return string.IsNullOrEmpty(steam) ? path : Path.GetFullPath(Path.Combine(steam, path));
    }

    /// <summary>默认 Lua 目录：&lt;Steam&gt;\config\lua</summary>
    private string GetDefaultLuaDir() =>
        Path.Combine(_steamService.GetSteamPath() ?? string.Empty, "config", "lua");

    /// <summary>
    /// Lua 路径失焦：把输入框里的目录写进内核配置（内核与 GUI 共用这一处）；
    /// 留空或等于默认目录就写成注释行，内核用默认路径。
    /// </summary>
    public void SyncLuaPathToKernel()
    {
        _steamService.SetLuaPath(LuaPath);
        var (ok, message) = _steamDllService.SetLuaPath(LuaPath, GetDefaultLuaDir(), _steamService.GetSteamPath() ?? string.Empty);
        SetStatus(message, ok ? "Info" : "Warning");
    }

    /// <summary>
    /// 保存所有设置
    /// </summary>
    public void SaveAllToConfig()
    {
        // 加载中或配置未就绪时不写盘
        if (_isLoading || !_configService.IsLoaded)
            return;

        try
        {
            _configService.Update(c =>
            {
                c.DefaultManifestSource = DefaultSource;
                c.DefaultAddAllDlc = DefaultAddAllDlc;
                c.StFixedVersionDefault = StFixedVersionDefault;
                c.ThemeMode = ThemeMode;
                c.BackdropMode = BackdropMode;
                c.UpdateCheckEnabled = UpdateCheckEnabled;
                c.ShowVersionChangeNotifications = ShowVersionChangeNotifications;
                c.LogMaxLines = (int)LogMaxLines;
                LogService.SetMaxLines((int)LogMaxLines);

                // 保存完整源配置（内置 + 自定义，含 URL 模板与每源 Key）
                c.ManifestSources = Sources.ToList();
                foreach (var source in Sources)
                    c.ManifestSourceEnabled[source.Id] = source.IsEnabled;
                c.ManifestFeedEnabled = ManifestFeedEnabled;

                // 内核请求码源（勾选 + 顺序）→ 下面同步进 manifest.lua
                c.RequestCodeSources = RequestCodeSources.ToList();
            });
        }
        catch (Exception ex) { LogService.Diag($"[SaveAllToConfig] 失败：{ex.Message}"); }

        // 勾选变化 → manifest.lua（内容一致不重写）
        if (!_syncingLua) SyncManifestLua();

        // 源开关 / 密钥改动都可能让监听变得可用（或不再可用），运行态据此重算
        RefreshManifestFeedState();
    }

    /// <summary>
    /// 保存设置（兼容旧入口，行为与自动保存一致）
    /// </summary>
    private async Task SaveSettingsAsync()
    {
        SaveAllToConfig();
        try
        {
            _steamService.DetectSteamPath();      // Steam 路径只走自动检测
            RefreshOstStatus();
            SetStatus("设置已保存", "Success");
        }
        catch (Exception ex)
        {
            SetStatus($"保存失败：{ex.Message}", "Error");
        }
    }

    /// <summary>
    /// 重置为默认设置
    /// </summary>
    private async Task ResetSettingsAsync()
    {
        await _configService.ResetAsync();
        LoadFromConfig();
        SetStatus("设置已重置为默认值", "Success");
    }

    // === OST DLL 操作 ===

    /// <summary>
    /// 刷新 OST DLL 状态
    /// </summary>
    private void RefreshOstStatus()
    {
        IsSteamRunning = _steamService.IsSteamRunning();
        IsOstInjected = _steamDllService.IsOSTDllInjected();
        OstStatusText = IsOstInjected ? "已注入" : "未注入";
        OstStatusType = IsOstInjected ? "Success" : "Warning";
    }

    /// <summary>
    /// 注入 OST DLL
    /// </summary>
    private async Task InjectOstDllAsync()
    {
        IsOstOperating = true;
        SetStatus("正在注入 OST DLL…", "Info");

        try
        {
            if (string.IsNullOrEmpty(OstSourceDir))
            {
                SetStatus("请先选择 OST DLL 所在的源目录", "Warning");
                return;
            }

            if (IsSteamRunning)
            {
                SetStatus("Steam 正在运行，请先关闭 Steam 再注入 DLL", "Warning");
                return;
            }

            var (success, message) = await _steamDllService.InjectOstDllAsync(OstSourceDir);
            RefreshOstStatus();
            SetStatus(message, success ? "Success" : "Error");
        }
        catch (Exception ex)
        {
            SetStatus($"注入失败：{ex.Message}", "Error");
        }
        finally
        {
            IsOstOperating = false;
        }
    }

    /// <summary>
    /// 卸载 OST DLL
    /// </summary>
    private async Task UnloadOstDllAsync()
    {
        IsOstOperating = true;
        SetStatus("正在卸载 OST DLL…", "Info");

        try
        {
            if (IsSteamRunning)
            {
                SetStatus("Steam 正在运行，请先关闭 Steam 再卸载 DLL", "Warning");
                return;
            }

            var (success, message) = await _steamDllService.UnloadOstDllAsync();
            RefreshOstStatus();
            SetStatus(message, success ? "Success" : "Error");
        }
        catch (Exception ex)
        {
            SetStatus($"卸载失败：{ex.Message}", "Error");
        }
        finally
        {
            IsOstOperating = false;
        }
    }

    /// <summary>
    /// 重启 Steam
    /// </summary>
    private async Task RestartSteamAsync()
    {
        SetStatus("正在重启 Steam…", "Info");
        var (success, message) = await _steamService.RestartSteamAsync();
        SetStatus(message, success ? "Success" : "Error");
    }

    private void SetStatus(string message, string type)
    {
        StatusMessage = message;
        StatusType = type;
    }
}
