using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;
using OSTGUI.Models;
using OSTGUI.Services;

namespace OSTGUI.ViewModels;

/// <summary>
/// 主页仪表盘 ViewModel：只负责「当前运行状态」与「本机概览快照」。
/// 与入库管理页的 <see cref="LibraryViewModel"/> 刻意不共享可变集合：那边会随搜索过滤、
/// 主题切换重建列表并触发后台补名。主页只从本机 Lua / bindings.json 取概览，不联网、不下载封面、不主动写配置；
/// 底层扫描在目录缺失时可能补建目录、损坏的 bindings 会留 .bad 副本，属于既有服务自身行为。
/// </summary>
[WinRT.GeneratedBindableCustomProperty]
public partial class HomeViewModel : ObservableObject
{
    private const int RecentGameCount = 3;
    private const string SyntheticConfigAppId = "N/A";
    private const string GlyphSearch = "\uE721";
    private const string GlyphInfo = "\uE946";
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);

    private readonly SteamService _steamService;
    private readonly SteamDllService _steamDllService;
    private readonly LibraryScanner _libraryScanner;
    private readonly GameNameCacheService _nameCache;
    private readonly CoverImageService _coverService;
    private readonly TrainerBindingService _trainerBindingService;

    private DispatcherQueueTimer? _statusTimer;
    private int _refreshVersion;
    private (bool HasSteam, bool Injected)? _lastKernelState;

    public HomeViewModel(
        SteamService steamService,
        SteamDllService steamDllService,
        LibraryScanner libraryScanner,
        GameNameCacheService nameCache,
        CoverImageService coverService,
        TrainerBindingService trainerBindingService)
    {
        _steamService = steamService;
        _steamDllService = steamDllService;
        _libraryScanner = libraryScanner;
        _nameCache = nameCache;
        _coverService = coverService;
        _trainerBindingService = trainerBindingService;
    }

    // ==================== 运行状态（3 秒轮询） ====================

    private string _steamPathDisplay = "正在检测 Steam…";
    public string SteamPathDisplay
    {
        get => _steamPathDisplay;
        set => SetProperty(ref _steamPathDisplay, value);
    }

    private bool _isSteamRunning;
    public bool IsSteamRunning
    {
        get => _isSteamRunning;
        private set
        {
            if (SetProperty(ref _isSteamRunning, value))
                OnPropertyChanged(nameof(SteamRunningText));
        }
    }

    public string SteamRunningText => IsSteamRunning ? "运行中" : "未运行";

    private bool _isOstInjected;
    public bool IsOstInjected
    {
        get => _isOstInjected;
        private set
        {
            if (SetProperty(ref _isOstInjected, value))
                OnPropertyChanged(nameof(OstStatusText));
        }
    }

    public string OstStatusText => IsOstInjected ? "已注入" : "未注入";

    private string _kernelSummaryText = "正在读取内核版本…";
    public string KernelSummaryText
    {
        get => _kernelSummaryText;
        set => SetProperty(ref _kernelSummaryText, value);
    }

    private string _statusMessage = "正在检查";
    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    private string _statusHeadline = "正在检查运行环境";
    public string StatusHeadline
    {
        get => _statusHeadline;
        set => SetProperty(ref _statusHeadline, value);
    }

    private string _statusDescription = "正在确认 Steam 客户端与内核组件的状态。";
    public string StatusDescription
    {
        get => _statusDescription;
        set => SetProperty(ref _statusDescription, value);
    }

    private string _statusTone = "ready";
    /// <summary>ready / caution / error；页面据此给状态点与右侧状态徽记着色。</summary>
    public string StatusTone
    {
        get => _statusTone;
        private set => SetProperty(ref _statusTone, value);
    }

    private bool _isReady;
    /// <summary>Steam 目录有效且两个内核 DLL 齐全。Steam 未运行不影响就绪。</summary>
    public bool IsReady
    {
        get => _isReady;
        private set => SetProperty(ref _isReady, value);
    }

    private string _primaryActionText = "查看安装说明";
    public string PrimaryActionText
    {
        get => _primaryActionText;
        private set => SetProperty(ref _primaryActionText, value);
    }

    private string _primaryActionGlyph = GlyphInfo;
    public string PrimaryActionGlyph
    {
        get => _primaryActionGlyph;
        private set => SetProperty(ref _primaryActionGlyph, value);
    }

    // ==================== 概览快照（进入主页时读取） ====================

    private string _totalGamesText = "…";
    public string TotalGamesText
    {
        get => _totalGamesText;
        private set => SetProperty(ref _totalGamesText, value);
    }

    private string _librarySummaryText = "正在读取游戏库…";
    public string LibrarySummaryText
    {
        get => _librarySummaryText;
        private set => SetProperty(ref _librarySummaryText, value);
    }

    private string _trainerCountText = "…";
    public string TrainerCountText
    {
        get => _trainerCountText;
        private set => SetProperty(ref _trainerCountText, value);
    }

    private string _trainerSummaryText = "正在读取绑定…";
    public string TrainerSummaryText
    {
        get => _trainerSummaryText;
        private set => SetProperty(ref _trainerSummaryText, value);
    }

    private ObservableCollection<HomeRecentGame> _recentGames = new();
    /// <summary>AOT：属性类型写 IList&lt;T&gt;，刷新时整体替换集合，不做 Clear/Add 增量通知。</summary>
    public IList<HomeRecentGame> RecentGames
    {
        get => _recentGames;
        set
        {
            var replacement = value as ObservableCollection<HomeRecentGame> ?? new ObservableCollection<HomeRecentGame>(value);
            if (SetProperty(ref _recentGames, replacement))
            {
                OnPropertyChanged(nameof(HasRecentGames));
                OnPropertyChanged(nameof(ShowRecentEmpty));
            }
        }
    }

    public bool HasRecentGames => _recentGames.Count > 0;
    public bool ShowRecentEmpty => _recentGames.Count == 0;

    private string _recentEmptyText = "正在读取游戏库…";
    public string RecentEmptyText
    {
        get => _recentEmptyText;
        private set => SetProperty(ref _recentEmptyText, value);
    }

    // ==================== 生命周期 ====================

    /// <summary>主页进入前台：立刻检查一次运行状态，启动 3 秒轮询，再读取本机概览。可重复调用。</summary>
    public async Task ActivateAsync()
    {
        // 每次回到主页都强制重读一次内核版本：在设置页重新注入/覆盖 DLL 时 (hasSteam, injected) 可能始终是 (true, true)
        RefreshStatus(refreshKernelVersion: true);
        StartStatusPolling();
        await RefreshDashboardAsync();
    }

    /// <summary>离开主页或窗口关闭：停掉轮询，并让尚未完成的概览刷新丢弃结果。</summary>
    public void Deactivate()
    {
        StopStatusPolling();
        _refreshVersion++;
    }

    private void StartStatusPolling()
    {
        if (_statusTimer is not null) return;
        var queue = DispatcherQueue.GetForCurrentThread();
        if (queue is null) return;

        _statusTimer = queue.CreateTimer();
        _statusTimer.Interval = PollInterval;
        _statusTimer.Tick += OnStatusTimerTick;
        _statusTimer.Start();
    }

    private void StopStatusPolling()
    {
        if (_statusTimer is null) return;
        _statusTimer.Stop();
        _statusTimer.Tick -= OnStatusTimerTick;
        _statusTimer = null;
    }

    private void OnStatusTimerTick(DispatcherQueueTimer sender, object args) => RefreshStatus();

    /// <summary>
    /// 刷新注入状态、Steam 进程状态与主页的状态文案。只读本机，不联网。
    /// </summary>
    /// <param name="refreshKernelVersion">
    /// true 强制重读已部署 DLL 的版本（进入主页时用）；false 仅在目录/注入状态变化时重读（3 秒轮询用），
    /// 避免原地覆盖新版 DLL 后版本号一直停在旧值。
    /// </param>
    public void RefreshStatus(bool refreshKernelVersion = false)
    {
        var path = _steamService.GetSteamPath();
        bool hasSteam = !string.IsNullOrEmpty(path) && Directory.Exists(path);
        bool injected = hasSteam && _steamDllService.IsOSTDllInjected();
        bool running = _steamService.IsSteamRunning();

        SteamPathDisplay = hasSteam ? path! : "未检测到 Steam";
        IsSteamRunning = running;
        IsOstInjected = injected;

        // 3 秒轮询只在「是否有目录 / 是否已注入」变化时重读版本；回到主页会强制刷新一次
        var kernelState = (hasSteam, injected);
        if (refreshKernelVersion || _lastKernelState != kernelState)
        {
            _lastKernelState = kernelState;
            string? version = injected ? _steamDllService.GetKernelVersion() : null;
            KernelSummaryText = !hasSteam ? "未检测到 Steam 目录"
                : !injected ? "关键文件未齐全"
                : !string.IsNullOrWhiteSpace(version) ? $"内核版本 {version}"
                : "关键文件已就位";
        }

        ApplyHealth(DescribeHealth(hasSteam, injected, running));
    }

    private void ApplyHealth(HomeHealth health)
    {
        StatusTone = health.Tone;
        StatusMessage = health.Message;
        StatusHeadline = health.Headline;
        StatusDescription = health.Description;
        IsReady = health.IsReady;
        PrimaryActionText = health.ActionText;
        PrimaryActionGlyph = health.ActionGlyph;
    }

    internal readonly record struct HomeHealth(
        string Tone, string Message, string Headline, string Description,
        bool IsReady, string ActionText, string ActionGlyph);

    /// <summary>纯逻辑：三种运行环境状态的文案与主操作，自检覆盖。</summary>
    internal static HomeHealth DescribeHealth(bool hasSteam, bool injected, bool running)
    {
        if (!hasSteam)
        {
            return new("error", "未发现 Steam", "未检测到 Steam 客户端",
                "请确认已安装 Steam 客户端。安装后可参考使用说明部署内核组件。",
                false, "查看安装说明", GlyphInfo);
        }
        if (!injected)
        {
            return new("caution", "缺少关键 DLL", "内核组件尚未部署完整",
                "Steam 目录中缺少关键 DLL，请重新部署内核组件后再查看运行状态。",
                false, "查看安装说明", GlyphInfo);
        }
        if (running)
        {
            return new("ready", "环境就绪", "一切就绪，可以开始入库",
                "Steam 正在运行，内核组件已就位。",
                true, "搜索入库", GlyphSearch);
        }
        return new("ready", "环境就绪", "环境已就绪，Steam 尚未运行",
            "内核组件已就位。启动 Steam 后即可进入已入库的游戏。",
            true, "搜索入库", GlyphSearch);
    }

    /// <summary>纯逻辑：入库总数与版本分布摘要，自检覆盖。</summary>
    internal static string SummarizeLibrary(int total, int fixedCount)
    {
        if (total <= 0) return "还没有入库游戏";
        int fixedGames = Math.Clamp(fixedCount, 0, total);
        return $"自动更新 {total - fixedGames} · 固定版本 {fixedGames}";
    }

    /// <summary>纯逻辑：修改器绑定摘要，自检覆盖。</summary>
    internal static string SummarizeTrainers(int total, int enabled)
    {
        if (total <= 0) return "尚未绑定修改器";
        int active = Math.Clamp(enabled, 0, total);
        return active == total ? $"已启用 {total} 项" : $"已启用 {active} / {total} 项";
    }

    /// <summary>
    /// 纯逻辑：按 Lua 文件修改时间倒序取最近的若干款主游戏，自检覆盖。
    /// 跳过 N/A 合成条目与没有文件时间的条目（LibraryScanner 从 steamtools.lua 补出的引用仍是 DateTime.MinValue，
    /// 不是文件，不能冒充「最近更新」显示成 1 月 1 日）。
    /// </summary>
    internal static List<LibraryItem> PickRecentGames(IEnumerable<LibraryItem> games, int limit)
    {
        if (limit <= 0) return new List<LibraryItem>();
        return games
            .Where(g => !string.IsNullOrEmpty(g.AppId) && g.AppId != SyntheticConfigAppId && g.LastModified != default)
            .OrderByDescending(g => g.LastModified)
            .ThenByDescending(g => g.AppId, StringComparer.Ordinal)
            .Take(limit)
            .ToList();
    }

    // ==================== 本机概览刷新 ====================

    /// <summary>
    /// 读取入库 Lua 列表与修改器绑定，更新计数、最近更新卡片。
    /// 仅本机、不联网：不调用 LibraryViewModel（会触发后台补名与搜索过滤），不在主页下载封面，
    /// 只使用 covers/&lt;appid&gt;.jpg 已有的缓存，缺失时给卡片占位图标。
    /// </summary>
    public async Task RefreshDashboardAsync()
    {
        int version = ++_refreshVersion;
        var path = _steamService.GetSteamPath();
        bool hasSteam = !string.IsNullOrEmpty(path) && Directory.Exists(path);

        var trainerTask = Task.Run(() =>
        {
            var bindings = _trainerBindingService.Load();
            return (Total: bindings.Count, Enabled: bindings.Count(b => b.IsEnabled));
        });

        List<LibraryItem>? games = null;
        string? libraryError = null;
        if (hasSteam)
        {
            try { games = await _libraryScanner.ScanLibraryAsync(); }
            catch (Exception ex)
            {
                libraryError = ex.Message;
                LogService.Diag($"主页：读取游戏库失败：{ex.Message}");
            }
        }

        (int Total, int Enabled) trainers;
        try { trainers = await trainerTask; }
        catch (Exception ex)
        {
            LogService.Diag($"主页：读取修改器绑定失败：{ex.Message}");
            trainers = (-1, 0);
        }
        if (version != _refreshVersion) return;

        if (trainers.Total >= 0)
        {
            TrainerCountText = trainers.Total.ToString();
            TrainerSummaryText = SummarizeTrainers(trainers.Total, trainers.Enabled);
        }
        else
        {
            TrainerCountText = "—";
            TrainerSummaryText = "无法读取修改器绑定";
        }

        if (!hasSteam)
        {
            TotalGamesText = "—";
            LibrarySummaryText = "未发现 Steam，无法读取入库";
            RecentEmptyText = "未发现 Steam，无法读取游戏库";
            RecentGames = new ObservableCollection<HomeRecentGame>();
            return;
        }
        if (libraryError is not null || games is null)
        {
            TotalGamesText = "—";
            LibrarySummaryText = "游戏库读取失败";
            RecentEmptyText = "无法读取游戏库，请稍后进入入库管理重试";
            RecentGames = new ObservableCollection<HomeRecentGame>();
            return;
        }

        var mainGames = games.Where(g => g.AppId != SyntheticConfigAppId).ToList();
        int total = mainGames.Count;
        int fixedCount = mainGames.Count(g => g.VersionMode == "fixed");
        TotalGamesText = total.ToString();
        LibrarySummaryText = SummarizeLibrary(total, fixedCount);

        if (total == 0)
        {
            RecentEmptyText = "还没有入库游戏";
            RecentGames = new ObservableCollection<HomeRecentGame>();
            return;
        }

        // 名称只查本地内存缓存；缺失时沿用扫描器给的「AppID xxxx」，不在这里发起网络请求
        foreach (var game in mainGames)
        {
            if (_nameCache.TryGet(game.AppId, out var cachedName) && !string.IsNullOrWhiteSpace(cachedName))
                game.GameName = cachedName;
        }

        var recent = PickRecentGames(mainGames, RecentGameCount);
        if (recent.Count == 0)
        {
            RecentEmptyText = "暂无可展示的最近更新";
            RecentGames = new ObservableCollection<HomeRecentGame>();
            return;
        }

        var cards = new List<HomeRecentGame>(recent.Count);
        foreach (var game in recent)
        {
            BitmapImage? cover = null;
            try
            {
                var coverPath = Path.Combine(_coverService.CacheDir, game.AppId + ".jpg");
                if (File.Exists(coverPath))
                    cover = await CreateBitmapAsync(coverPath);
            }
            catch (Exception ex)
            {
                // 封面只是锦上添花：单张读取失败仍展示占位图标，不要把整块概览打回去
                LogService.Diag($"主页：封面读取失败（{game.AppId}）：{ex.Message}");
            }
            if (version != _refreshVersion) return;

            cards.Add(new HomeRecentGame
            {
                AppId = game.AppId,
                GameName = game.GameName,
                ModeText = game.UnlockDisabled ? "已禁用解锁" : game.VersionModeText,
                ModifiedText = $"{game.LastModified.Month}月{game.LastModified.Day}日",
                Cover = cover,
            });
        }

        RecentGames = new ObservableCollection<HomeRecentGame>(cards);
    }

    /// <summary>与 LibraryViewModel 同一套封面解码：按原生 460×215 读入，不设 DecodePixelWidth（避免再次取表面时发糊）。</summary>
    private static async Task<BitmapImage> CreateBitmapAsync(string path)
    {
        var bytes = await File.ReadAllBytesAsync(path);
        var bitmap = new BitmapImage();
        using var stream = new MemoryStream(bytes);
        await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
        return bitmap;
    }

    // ==================== 自检（--trainer-selftest） ====================

    /// <summary>主页纯逻辑自检：状态文案与主操作、计数摘要、最近更新排序与过滤。失败返回原因，全部通过返回空串。</summary>
    public static string SelfCheck()
    {
        var missingSteam = DescribeHealth(hasSteam: false, injected: false, running: false);
        if (missingSteam.Tone != "error" || missingSteam.IsReady || missingSteam.ActionText != "查看安装说明"
            || missingSteam.Message != "未发现 Steam")
            return "主页：未发现 Steam 的状态映射不正确";

        var missingDll = DescribeHealth(hasSteam: true, injected: false, running: true);
        if (missingDll.Tone != "caution" || missingDll.IsReady || missingDll.ActionText != "查看安装说明"
            || missingDll.Message != "缺少关键 DLL")
            return "主页：缺少关键 DLL 的状态映射不正确";

        var readyStopped = DescribeHealth(hasSteam: true, injected: true, running: false);
        if (readyStopped.Tone != "ready" || !readyStopped.IsReady || readyStopped.ActionText != "搜索入库"
            || !readyStopped.Headline.Contains("尚未运行"))
            return "主页：Steam 未运行但内核齐全时应仍可入库";

        var readyRunning = DescribeHealth(hasSteam: true, injected: true, running: true);
        if (readyRunning.Tone != "ready" || !readyRunning.IsReady || readyRunning.ActionGlyph != GlyphSearch
            || readyRunning.Headline != "一切就绪，可以开始入库")
            return "主页：就绪状态映射不正确";

        if (SummarizeLibrary(0, 0) != "还没有入库游戏") return "主页：空库摘要不正确";
        if (SummarizeLibrary(21, 2) != "自动更新 19 · 固定版本 2") return "主页：入库版本分布摘要不正确";
        if (SummarizeLibrary(2, 9) != "自动更新 0 · 固定版本 2") return "主页：固定版本计数越界时未夹取";

        if (SummarizeTrainers(0, 0) != "尚未绑定修改器") return "主页：无绑定时摘要不正确";
        if (SummarizeTrainers(1, 1) != "已启用 1 项") return "主页：全部启用时摘要不正确";
        if (SummarizeTrainers(3, 1) != "已启用 1 / 3 项") return "主页：部分启用时摘要不正确";

        var synthetic = new LibraryItem
        {
            AppId = SyntheticConfigAppId,
            LastModified = new DateTime(2026, 12, 19, 23, 0, 0),
        };
        var games = new List<LibraryItem>
        {
            new() { AppId = "100", LastModified = new DateTime(2026, 12, 1) },
            synthetic,
            // steamtools.lua 里只有 addappid 引用的条目：扫描器不填文件时间，不能当作最近更新
            new() { AppId = "500", LastModified = default },
            new() { AppId = "300", LastModified = new DateTime(2026, 12, 3) },
            new() { AppId = "200", LastModified = new DateTime(2026, 12, 2) },
            new() { AppId = "400", LastModified = new DateTime(2026, 11, 30) },
        };
        var recent = PickRecentGames(games, 3);
        if (recent.Count != 3) return "主页：最近更新应只取 3 条";
        if (string.Join(",", recent.Select(g => g.AppId)) != "300,200,100")
            return "主页：最近更新未按修改时间倒序，或未跳过合成配置 / 无文件时间的条目";
        if (PickRecentGames(games, 0).Count != 0) return "主页：最近更新条数为 0 时仍返回了条目";
        return "";
    }
}
