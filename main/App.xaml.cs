using Microsoft.UI.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OSTGUI.ViewModels;
using OSTGUI.Services;
using OSTGUI.Models;
using NoSteamLauncher.Services;
using System.Net.Http;
using System.Text.Json;

namespace OSTGUI;

public partial class App : Application
{
    public static ServiceProvider Services { get; private set; } = null!;
    public new static App Current => (App)Application.Current;
    /// <summary>
    /// 主窗口。**必须能安全返回 null**：监控子进程（<c>--trainer-monitor</c>）走自写入口点，
    /// 没有 App 实例，`Application.Current` 是 null——原来写成 ((App)Current)._window，
    /// 日志服务一句 `App.MainWindow?.DispatcherQueue` 就会 NRE，把监控进程当场炸掉
    /// （2026-09-26 实测：监控一运行就死，退出码 0xC0000005 / App.get_MainWindow NRE）。
    /// </summary>
    public static Window? MainWindow => (Application.Current as App)?._window;

    private Window? _window;

    public App()
    {
        this.InitializeComponent();

        // 三条崩溃钩子：文件里留完整堆栈（Fatal 写 ToString()），视图里只留一行摘要
        UnhandledException += (s, e) =>
        {
            LogService.Fatal("UI 线程未处理异常", e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            LogService.Fatal("AppDomain 未处理异常", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (s, e) =>
        {
            LogService.Fatal("未观察的 Task 异常", e.Exception);
            e.SetObserved();
        };

        // 初始化日志文件（本地数据目录）。监控子进程不走这里，LogService 内部会兜底用同一路径
        LogService.Initialize(LogService.DefaultPath);
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        Log("OnLaunched start");

        // 提取模式：作为子进程运行时只执行提取并退出，不创建窗口
        var cmdArgs = Environment.GetCommandLineArgs();
        if (cmdArgs.Length >= 3 &&
            cmdArgs[1].Equals("--extract-ticket", StringComparison.OrdinalIgnoreCase))
        {
            RunExtractTicketMode(cmdArgs);
            return;
        }

        // 成就读写子进程：同样不建窗口，干完即退（实现见 Services/SteamStatsChild.cs）
        if (cmdArgs.Length >= 5 && cmdArgs[1].StartsWith("--stats", StringComparison.OrdinalIgnoreCase))
        {
            Environment.Exit(SteamStatsChild.Run(cmdArgs));
            return;
        }

        // 修改器监控子进程（--trainer-monitor）**不在这里**：它走 main/Program.cs 的入口点，
        // 在 WinUI 初始化之前就返回了（否则一个纯后台进程要背 100 MB 的 UI 栈）

        // 自检：名称比对、成就列表缓存、manifest.lua 渲染、更新检查文案这些"容易悄悄错"的纯逻辑
        // （跑完即退，不建窗口；结果进日志与退出码）
        if (cmdArgs.Length >= 2 && cmdArgs[1].Equals("--trainer-selftest", StringComparison.OrdinalIgnoreCase))
        {
            var failure = TrainerNames.SelfCheck();
            if (failure.Length == 0) failure = HomeViewModel.SelfCheck();
            if (failure.Length == 0) failure = AchievementListCache.SelfCheck();
            if (failure.Length == 0) failure = ManifestLuaService.SelfCheck();
            if (failure.Length == 0) failure = UpdateService.SelfCheck();
            if (failure.Length == 0) failure = LuaHighlighter.SelfCheck();
            if (failure.Length == 0) failure = LuaTextCodec.SelfCheck();
            if (failure.Length == 0) failure = EditorHistory.SelfCheck();
            if (failure.Length == 0) failure = ManifestSource.SelfCheck();
            if (failure.Length == 0) failure = ManifestDownloadService.SelfCheck();
            if (failure.Length == 0) failure = ConfigService.SelfCheck();
            if (failure.Length == 0) failure = SteamDllService.SelfCheck();
            if (failure.Length == 0) failure = OstFileService.SelfCheck();
            LogService.Diag(failure.Length == 0 ? "自检通过" : $"自检失败：{failure}");
            Environment.Exit(failure.Length == 0 ? 0 : 1);
            return;
        }

        // 开发用：把设置页「请求码源」的渲染产物导出成 manifest.lua，便于拿真 Lua
        // （且按内核那种逐行加载方式）核验脚本——脚本语法对但内核加载器下失效过一次
        if (cmdArgs.Length >= 2 && cmdArgs[1].Equals("--dump-manifest-lua", StringComparison.OrdinalIgnoreCase))
        {
            var outPath = cmdArgs.Length >= 3
                ? cmdArgs[2]
                : Path.Combine(Path.GetTempPath(), "ostgui-manifest.lua");
            ManifestLuaService.DumpPresetLua(outPath);
            LogService.Diag($"manifest.lua 已导出：{outPath}");
            Environment.Exit(0);
            return;
        }

        // 旧版散在根目录的缓存文件搬进 cache\。必须早于任何服务被解析——
        // GameNameCacheService 在构造函数里就把缓存读进内存了。
        var movedCacheFiles = DataPaths.MigrateLegacyCacheFiles();
        if (movedCacheFiles.Count > 0)
            LogService.Event($"缓存文件已迁入 cache：{string.Join(", ", movedCacheFiles)}");

        // 先完整读取配置文件，再创建窗口，
        // 避免窗口先以默认状态显示、随后又被配置恢复导致闪烁
        var services = new ServiceCollection();
        var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        httpClient.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
        services.AddSingleton(httpClient);
        services.AddLogging(b => b.AddDebug().SetMinimumLevel(LogLevel.Information));
        services.AddSingleton<ConfigService>();
        services.AddSingleton<SteamService>();
        services.AddSingleton<SteamDllService>();
        services.AddSingleton<GameNameCacheService>();
        services.AddSingleton<SteamSearchProvider>();
        services.AddSingleton<GameSearchService>();
        services.AddSingleton<LibraryScanner>();
        services.AddSingleton<LuaConfigService>();
        services.AddSingleton<SudamaKeyCache>();
        services.AddSingleton<CoverImageService>();   // 入库管理卡片封面（磁盘缓存，见 CoverImageService）
        services.AddSingleton<SteamGameInfoService>();
        services.AddSingleton<LuaBuilder>();
        services.AddSingleton<ManifestFileService>();
        services.AddSingleton<ManifestDownloadService>();
        services.AddSingleton<ManifestLogWatcher>();
        services.AddSingleton<ManifestLuaService>();   // 生成 <Steam>\config\lua\manifest.lua（请求码源级联）
        services.AddSingleton<TicketService>();
        services.AddSingleton<OstFileService>();
        services.AddSingleton<OnlineFixService>();
        services.AddSingleton<AchievementStore>();
        services.AddSingleton<SteamStatsService>();
        services.AddSingleton<TrainerCatalogService>();
        services.AddSingleton<TrainerDownloadService>();
        services.AddSingleton<TrainerBindingService>();
        services.AddSingleton<NoSteamLauncherService>();
        services.AddSingleton<SteamlessService>();
        services.AddSingleton<GBEDeploymentService>();
        services.AddSingleton<NoSteamLaunchOrchestrator>();
        services.AddSingleton<UbisoftDeploymentService>();
        services.AddSingleton<HomeViewModel>();
        services.AddSingleton<MainViewModel>();
        services.AddTransient<SearchViewModel>();
        services.AddTransient<LibraryViewModel>();
        services.AddTransient<DenuvoViewModel>();
        services.AddTransient<NoSteamViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<AchievementViewModel>();
        services.AddTransient<TrainerViewModel>();
        Services = services.BuildServiceProvider();

        // 上次的文件会话若没还原干净（steam_appid.txt 台账残留），这里补一刀
        Services.GetRequiredService<OnlineFixService>().RestoreAppIdFileLeftover();

        var configService = Services.GetRequiredService<ConfigService>();
        await configService.LoadAsync();
        Log("Config loaded");
        LogService.SetMaxLines(configService.Config.Logging.MaxLines);

        // 清单按需投喂：上次开着就继续跟（开关在设置页「清单源」区域）
        if (configService.Config.Manifests.FeedEnabled)
            Services.GetRequiredService<ManifestLogWatcher>().Start();

        var mainWindow = new MainWindow();
        _window = mainWindow;
        Log("MainWindow created");

        // 最大化放在 Activate() 之前：对未显示的窗口 Maximize() 直接以最大化状态显示，
        // 先 Activate() 会先露出普通窗口再播放最大化过程（实测约 40ms 的普通态 + 动画）。
        // Activated 已在构造函数里订阅；初始化另由 EnsureInitialized() 幂等兜底。
        mainWindow.ApplyStartupMaximizeIfNeeded();
        _window.Activate();
        mainWindow.EnsureInitialized();

        // 检查更新：启动后延迟 5 秒再查（别跟启动抢网络与 CPU），开关在设置页「基本设置」。
        // fire-and-forget：绝不能在启动路径上 await —— 结果由 UpdateService 自己弹通知 / 写日志。
        // 注意：这里不能用 "Services.UpdateService"（Services 是本类的 ServiceProvider 属性），
        // UpdateService 是静态类，靠 using OSTGUI.Services 解析。
        if (configService.Config.Update.UpdateCheckEnabled)
            _ = UpdateService.CheckOnStartupAsync();

        Log("MainWindow activated");
    }

    /// <summary>
    /// 子进程提取模式：--extract-ticket &lt;appid&gt; "&lt;输出文件&gt;"
    /// 提取完成后立即退出，避免主进程被 Steam 识别为游戏进程
    /// </summary>
    private static void RunExtractTicketMode(string[] cmdArgs)
    {
        try
        {
            var appId = cmdArgs[2];
            var outFile = cmdArgs.Length >= 4 ? cmdArgs[3] : "";
            var extractor = new SteamTicketExtractor();
            var result = extractor.Extract(appId);

            if (!string.IsNullOrEmpty(outFile))
                File.WriteAllText(outFile, JsonSerializer.Serialize(result, AppJsonCompactContext.Default.ExtractResult));

            Log($"extract mode done：success={result.Success} {result.Message}");
        }
        catch (Exception ex)
        {
            Log($"extract mode error：{ex}");
        }
        finally
        {
            Environment.Exit(0);
        }
    }

    // App 自己的日志都是启动/退出/参数处理这类诊断信息 → Diag（写文件）
    private static void Log(string msg) => LogService.Diag(msg);
}
