using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Dispatching;
using Microsoft.Extensions.DependencyInjection;
using OSTGUI.Models;
using OSTGUI.Services;

namespace OSTGUI.ViewModels;

/// <summary>
/// 主窗口 ViewModel - 管理全局状态和导航
/// </summary>
[WinRT.GeneratedBindableCustomProperty]
public partial class MainViewModel : ObservableObject
{
    public ConfigService ConfigService { get; }
    public SteamService SteamService { get; }
    private readonly SteamDllService _steamDllService;
    public GameSearchService SearchService { get; }
    public LuaConfigService LuaService { get; }
    public ManifestDownloadService ManifestService { get; }

    private string _statusMessage = "就绪";

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }
    private bool _isSteamRunning;
    public bool IsSteamRunning
    {
        get => _isSteamRunning;
        set
        {
            if (SetProperty(ref _isSteamRunning, value))
            {
                OnPropertyChanged(nameof(SteamRunningText));
                OnPropertyChanged(nameof(SteamPathDisplay)); // 也可能需要更新
            }
        }
    }

    private bool _isOstInjected;
    public bool IsOstInjected
    {
        get => _isOstInjected;
        set
        {
            if (SetProperty(ref _isOstInjected, value))
            {
                OnPropertyChanged(nameof(OstStatusText));
            }
        }
    }
    private string _steamPathDisplay = "未检测到";

    public string SteamPathDisplay
    {
        get => _steamPathDisplay;
        set => SetProperty(ref _steamPathDisplay, value);
    }
    public string OstStatusText => IsOstInjected ? "已注入" : "未注入";
    public string SteamRunningText => IsSteamRunning ? "运行中" : "未运行";

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _steamStatusTimer;

    // 子 ViewModels
    public SearchViewModel SearchVM { get; }
    public LibraryViewModel LibraryVM { get; }
    public DenuvoViewModel DenuvoVM { get; }
    public SettingsViewModel SettingsVM { get; }
    public OnlineViewModel OnlineVM { get; }

    public MainViewModel(
        ConfigService configService,
        SteamService steamService,
        GameSearchService searchService,
        SteamGameInfoService gameInfoService,
        GameNameCacheService gameNameCacheService,
        OnlineFixService onlineFixService,
        LuaConfigService luaService,
        ManifestDownloadService manifestService,
        TicketService ticketService,
        OstFileService ostFileService,
        SteamGameInfoService steamGameInfoService,
        SteamDllService steamDllService,
        SudamaKeyCache sudamaCache,
        ManifestLogWatcher manifestWatcher,
        ManifestLuaService manifestLuaService,
        CoverImageService coverImageService)
    {
        ConfigService = configService;
        SteamService = steamService;
        SearchService = searchService;
        LuaService = luaService;
        ManifestService = manifestService;
        _steamDllService = steamDllService;

        // 初始化子 ViewModel
        SearchVM = new SearchViewModel(searchService, manifestService, steamService, configService, coverImageService);
        LibraryVM = new LibraryViewModel(luaService, searchService, gameInfoService, steamService, configService, gameNameCacheService, coverImageService);
        DenuvoVM = new DenuvoViewModel(
            ticketService, luaService, ostFileService,
            steamGameInfoService, steamService);
        SettingsVM = new SettingsViewModel(configService, steamService, _steamDllService, sudamaCache, manifestWatcher, manifestLuaService, App.Services.GetRequiredService<ManifestDownloadService>());
        OnlineVM = new OnlineViewModel(
            onlineFixService, searchService, gameInfoService, configService);
    }

    /// <summary>
    /// 应用初始化
    /// </summary>
    public async Task InitializeAsync(Microsoft.UI.Dispatching.DispatcherQueue dispatcherQueue)
    {
        // 加载配置
        await ConfigService.LoadAsync();
        var config = ConfigService.Config;

        // 检测 Steam 路径（该值不落盘，每次启动都自动检测）
        var steamPath = SteamService.DetectSteamPath();

        if (!string.IsNullOrEmpty(steamPath))
        {
            SteamService.SetSteamPath(steamPath);
            SteamPathDisplay = steamPath;
            var legacyCleanup = _steamDllService.RemoveLegacyProxy();
            if (legacyCleanup.error is not null)
                LogService.Diag($"清理旧版 dwmapi.dll 代理失败：{legacyCleanup.error}");
            else if (legacyCleanup.removed)
                LogService.Event("已清理旧版 dwmapi.dll 代理");
        }
        else
        {
            // 路径只从注册表读（不提供手动指定），所以这里不给"去设置里填"这类提示（2026-10-04 修正）
            SteamPathDisplay = "未检测到 Steam，请确认已安装客户端";
        }

        // Lua 目录：以内核配置（opensteamtool.toml 的 [lua] paths）为准，没配就用默认 <Steam>\config\lua
        SteamService.SetLuaPath(_steamDllService.GetLuaPath());

        // 检查状态（注入状态 + Steam 运行中 + 主页状态文案一起算好）
        RefreshOstStatus();

        // 启动 Steam 状态轮询
        StartSteamStatusPolling(dispatcherQueue);
    }

    /// <summary>
    /// 启动 Steam 状态轮询
    /// </summary>
    public void StartSteamStatusPolling(DispatcherQueue queue)
    {
        StopSteamStatusPolling();
        _steamStatusTimer = queue.CreateTimer();
        _steamStatusTimer.Interval = TimeSpan.FromSeconds(3);
        _steamStatusTimer.Tick += OnSteamStatusTimerTick;
        _steamStatusTimer.Start();
    }

    /// <summary>
    /// 停止 Steam 状态轮询
    /// </summary>
    public void StopSteamStatusPolling()
    {
        if (_steamStatusTimer != null)
        {
            _steamStatusTimer.Stop();
            _steamStatusTimer.Tick -= OnSteamStatusTimerTick;
            _steamStatusTimer = null;
        }
    }

    private void OnSteamStatusTimerTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        // 轮询里连注入状态与状态文案一起刷：注入 / 卸载可能在设置页完成，
        // 停在本页不动时也要能反映出来（两次 File.Exists + 一次进程查询，代价可忽略）
        RefreshOstStatus();
    }

    /// <summary>
    /// 刷新 OST 注入状态、Steam 运行状态与主页状态文案。
    /// 主页 <c>Loaded</c> 与 3 秒轮询都会调它。
    /// </summary>
    public void RefreshOstStatus()
    {
        IsOstInjected = _steamDllService.IsOSTDllInjected();
        IsSteamRunning = SteamService.IsSteamRunning();
        RefreshStatusMessage();
    }

    /// <summary>
    /// 主页状态文案：**只有 Steam 目录找到、且两个内核 DLL 都在**时才显示「就绪」；
    /// 否则分别是「未发现Steam」（没路径 / 路径已失效）与「缺少关键DLL」（有目录但没注入全）。
    /// 判据与设置页的注入状态同源：<see cref="SteamService.GetSteamPath"/> +
    /// <see cref="SteamDllService.IsOSTDllInjected"/>（xinput1_4 / OpenSteamTool 两个必须齐）。
    /// </summary>
    public void RefreshStatusMessage()
    {
        var steamPath = SteamService.GetSteamPath();
        if (string.IsNullOrEmpty(steamPath) || !Directory.Exists(steamPath))
        {
            StatusMessage = "未发现Steam";
            return;
        }

        StatusMessage = _steamDllService.IsOSTDllInjected() ? "就绪" : "缺少关键DLL";
    }
}
