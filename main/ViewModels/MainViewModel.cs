using Microsoft.Extensions.DependencyInjection;
using OSTGUI.Models;
using OSTGUI.Services;

namespace OSTGUI.ViewModels;

/// <summary>
/// 主窗口启动协调器：加载配置、检测 Steam 路径并持有各页面共享的子 ViewModel。
/// 主页自己的运行状态与概览快照归 <see cref="HomeViewModel"/>，这里不再保留第二套轮询或状态属性。
/// </summary>
public sealed class MainViewModel
{
    public ConfigService ConfigService { get; }
    public SteamService SteamService { get; }
    private readonly SteamDllService _steamDllService;
    public GameSearchService SearchService { get; }
    public LuaConfigService LuaService { get; }
    public ManifestDownloadService ManifestService { get; }

    /// <summary>启动时检测到的 Steam 路径（未检测到时为提示文案）；初始化日志会带上它。</summary>
    public string SteamPathDisplay { get; private set; } = "未检测到";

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
    /// 应用初始化：加载配置、检测 Steam 路径、清理旧版代理并确定 Lua 配置目录。
    /// 主页的运行状态检查与轮询由 <see cref="HomeViewModel.ActivateAsync"/> 自己负责。
    /// </summary>
    public async Task InitializeAsync()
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
    }
}
