using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Extensions.DependencyInjection;
using OSTGUI.Pages;
using OSTGUI.Services;
using OSTGUI.ViewModels;
using System.Runtime.InteropServices;
using WinRT;   // .As<T>()：AOT 下 XAML 侧资源的 CLR 硬转会抛 InvalidCastException（CsWinRT #2516）

namespace OSTGUI;

public sealed partial class MainWindow : Microsoft.UI.Xaml.Window
{
    private readonly MainViewModel _mainVM;

    /// <summary>窗口进入系统级移动/缩放循环（WM_ENTERSIZEMOVE）时触发；只有交互式拖拽会走这里。</summary>
    public event EventHandler? WindowSizeMoveStarted;

    /// <summary>窗口退出移动/缩放循环（WM_EXITSIZEMOVE）时触发。</summary>
    public event EventHandler? WindowSizeMoveEnded;
    // 页面实例复用交给 Frame 的原生缓存（各页 XAML 里 NavigationCacheMode="Enabled"），
    // 不再自己维护一份 Dictionary<string, Page>（那套还会绕过 Frame 的导航过渡）

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _noticeTimer;

    /// <summary>「关于」弹窗是否已打开（防连点叠加；关闭后复位）</summary>
    private bool _aboutOpen;

    /// <summary>
    /// 应用内通知：窗口顶部弹一条 InfoBar，几秒后自动收起（区别于走系统通知中心的 Toast）。
    /// 任何页面都能调：<c>(App.MainWindow as MainWindow)?.Notify("已复制", 文件名)</c>
    /// </summary>
    public void Notify(string title, string message = "", InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        AppNotice.Severity = severity;
        AppNotice.Title = title;
        AppNotice.Message = message;
        AppNotice.IsOpen = true;

        if (_noticeTimer == null)
        {
            _noticeTimer = DispatcherQueue.CreateTimer();
            _noticeTimer.Interval = TimeSpan.FromSeconds(3.5);   // 够看清，又不长期占着顶部
            _noticeTimer.IsRepeating = false;
            _noticeTimer.Tick += (_, _) => AppNotice.IsOpen = false;
        }

        _noticeTimer.Stop();   // 连续复制时重新计时
        _noticeTimer.Start();
    }

    public MainWindow()
    {
        this.InitializeComponent();

        _mainVM = App.Services.GetRequiredService<MainViewModel>();

        // ⚠️ 主题必须赶在**窗口显示之前**落地（App.OnLaunched 紧接着就 Activate()）：
        //    - 晚一步，第一帧还是按系统主题画的 —— 系统深色 + 应用浅色时，用户看到"顶上闪一下"
        //    - 首屏页面也会在旧主题下被建出来，它里面的 {ThemeResource} 就可能停在那一套
        //    这里直接读配置而不是 SettingsVM：VM 要等 InitializeAppAsync 里的 LoadFromConfig() 才准，
        //    在那之前它只会给出默认的 "auto"。
        ApplyThemeAndChrome(refreshLibrary: false, themeMode: _mainVM.ConfigService.Config.Appearance.ThemeMode);

        // 点击空白（非输入控件区域）时把焦点收回到全局锚点，统一取消各页面输入框激活。
        // WinUI 在"已有焦点"时不会自行转移焦点（microsoft-ui-xaml #10051），需主动拉取；
        // TryEnqueue 保证在本轮指针事件的框架焦点处理之后执行，同时覆盖 #4364 的空点击误聚焦。
        RootGrid.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Root_PointerPressed), true);

        ExtendsContentIntoTitleBar = true;
        // 拖拽区 = 顶部那条透明横带，高度在 XAML 的 AppTitleBar 上（2026-11-02 由 48 调薄到 32）
        SetTitleBar(AppTitleBar);

        // ⚠️ 内容延伸到标题栏后，系统仍按 caption 的颜色画顶上那一条。这里把"背景"设透明，
        // 让标题栏区域跟窗口其余部分一样透出亚克力/云母；hover / pressed 保持系统默认，
        // 否则鼠标移到最小化/最大化/关闭上会没有反馈
        var titleBar = AppWindow.TitleBar;
        titleBar.BackgroundColor = Microsoft.UI.Colors.Transparent;
        titleBar.InactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        titleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;

        // 显示效果（亚克力/云母）要排在 caption 色设好**之后**：顺序反了，第一帧顶上会先露出一条
        // 系统 caption 色再变成透明。「无」模式那层纯色底的可见性在 ApplyBackdrop 里一并设好。
        ApplyBackdrop(_mainVM.ConfigService.Config.Appearance.BackdropMode);

        // 侧边栏是"平级切换"，没有返回语义：关掉导航栈，免得每切一次都往 BackStack 里塞一个（见 GoToPage）
        ContentFrame.IsNavigationStackEnabled = false;

        // 配置已在窗口创建前完整加载，直接应用侧边栏/窗口状态，避免启动闪烁
        ApplyWindowStateFromConfig();

        // 窗口激活时初始化应用
        this.Activated += OnWindowActivated;
        // 窗口关闭时清理临时资源
        this.Closed += OnClosed;
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        // 主页可能还停在前台（窗口关闭不一定先走页面的 Unloaded），这里显式停掉它的状态轮询
        App.Services.GetRequiredService<HomeViewModel>().Deactivate();
        SaveSizeToConfig();

        // 清理 NoSteamLauncher 临时资源
        try
        {
            var noSteamService = App.Services.GetService<NoSteamLauncherService>();
            if (noSteamService is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
        catch { }
    }

    /// <summary>
    /// 从已加载的配置中应用侧边栏展开状态、宽度与窗口大小/位置。
    /// 坐标仍是物理像素（本进程 PerMonitorV2），存的是 <c>GetWindowPlacement().rcNormalPosition</c>
    /// （**还原态**矩形，最小化/最大化关闭时也正确）。
    /// 位置必须通过 <c>AppWindow.MoveAndResize/Resize</c> 提交：直接对尚未显示的 WinUI HWND 调
    /// SetWindowPos 只改 Win32 矩形，WinUI 的窗口呈现状态仍记着创建时的默认层叠位置；冷启动
    /// 首次 Activate 可能先按旧位置露出，再跳到保存位置。
    /// ⚠️ 这里**只做尺寸/位置**，不要调 <c>Maximize()</c> 这类会显示/激活窗口的 API —— 构造函数阶段
    /// 提前激活会让后面注册的 <c>Activated</c> 订阅永久丢失（见 <see cref="ApplyStartupMaximizeIfNeeded"/>）。
    /// </summary>
    private void ApplyWindowStateFromConfig()
    {
        try
        {
            var config = _mainVM.ConfigService.Config;

            MainNavView.IsPaneOpen = config.Window.IsNavigationPaneOpen;
            // 侧边栏宽度可配置（配置文件 NavigationPaneWidth，默认 360）
            if (config.Window.NavigationPaneWidth >= 150 && config.Window.NavigationPaneWidth <= 600)
                MainNavView.OpenPaneLength = config.Window.NavigationPaneWidth;
            ApplyNavigationFolding();

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero) return;

            // 全局窗口最小尺寸（系统级锁定，WM_GETMINMAXINFO）
            if (_hwnd == IntPtr.Zero)
                SetupMinTrackSize(hwnd);

            // 最小尺寸常量是逻辑值（MinMaxInfo 里按 DPI 放大），这里要按物理像素比较
            var dpi = GetDpiForWindow(hwnd);
            var work = GetWorkArea(hwnd);
            var maxWidth = Math.Max(work.Right - work.Left, ScaleLogical(MinWindowWidth, dpi));
            var maxHeight = Math.Max(work.Bottom - work.Top, ScaleLogical(MinWindowHeight, dpi));
            var width = Math.Min(Math.Max((int)config.Window.Width, ScaleLogical(MinWindowWidth, dpi)), maxWidth);
            var height = Math.Min(Math.Max((int)config.Window.Height, ScaleLogical(MinWindowHeight, dpi)), maxHeight);

            // 位置：旧配置是 -1（从未存过）或落在已拔掉的显示器上 → 保持系统默认位置
            var hasPosition = config.Window.X >= 0 && config.Window.Y >= 0
                && IsPointOnScreen((int)config.Window.X, (int)config.Window.Y);

            var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId);
            if (appWindow is null)
            {
                LogService.Diag("[Window] 应用启动位置失败：取不到 AppWindow");
                return;
            }

            // 通过 AppWindow 提交位置，让 WinUI 的呈现状态与 HWND 一致；Activate 的首帧就在目标位置。
            if (hasPosition)
                appWindow.MoveAndResize(new Windows.Graphics.RectInt32((int)config.Window.X, (int)config.Window.Y, width, height));
            else
                appWindow.Resize(new Windows.Graphics.SizeInt32(width, height));
        }
        catch { }
    }

    /// <summary>
    /// 恢复"上次是最大化关闭"的状态。**在构造函数完成后、<c>Activate()</c> 之前调用**：
    /// <c>OverlappedPresenter.Maximize()</c> 对未显示的窗口直接以最大化状态显示（等价于
    /// <c>ShowWindow(SW_MAXIMIZE)</c>），不经过"先显示普通窗口再最大化"的过程；若先
    /// <c>Activate()</c> 再调用，窗口会先以普通状态露出再播放最大化动画。它同步抛出的
    /// <c>Activated</c> 由构造函数里已注册的订阅接住，初始化另有显式 <c>EnsureInitialized()</c> 兜底。
    /// </summary>
    public void ApplyStartupMaximizeIfNeeded()
    {
        try
        {
            if (!_mainVM.ConfigService.Config.Window.IsMaximized) return;

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero) return;

            var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
            // AOT 下对 WinRT 投影对象做 `is 派生类` 静默判负（见 docs/dev/subsystems/packaging-and-aot.md），必须走 As<T>()
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId);
            if (appWindow is null)
            {
                LogService.Diag($"[Window] 恢复最大化失败：windowId={windowId} 取不到 AppWindow");
                return;
            }

            var presenter = appWindow.Presenter.As<Microsoft.UI.Windowing.OverlappedPresenter>();
            if (presenter is null)
            {
                LogService.Diag($"[Window] 恢复最大化失败：windowId={windowId} 的 Presenter 不是 OverlappedPresenter");
                return;
            }

            presenter.Maximize();
        }
        catch (Exception ex)
        {
            LogService.Diag($"[Window] 恢复最大化失败：{ex}");
        }
    }

    /// <summary>
    /// 运行时应用侧边栏宽度（立即生效，不动窗口尺寸；重启后由 ApplyWindowStateFromConfig 复用同一值）
    /// </summary>
    public void ApplyNavigationPaneWidth(double width)
    {
        if (width >= 150 && width <= 600)
            MainNavView.OpenPaneLength = width;
    }

    private bool _suppressNavigationSelection;

    private readonly record struct NavEntry(string Tag, string Label, string Glyph, string AutomationId);
    private static readonly NavEntry[] FoldableNavEntries =
    [
        new("search", "搜索入库", "\uE721", "NavSearch"),
        new("library", "入库管理", "\uE8F1", "NavLibrary"),
        new("achievement", "成就", "\uE7C1", "NavAchievement"),
        new("trainer", "修改器", "\uE90F", "NavTrainer"),
        new("online", "联机", "\uE774", "NavOnline"),
        new("denuvo", "Denuvo", "\uEA18", "NavDenuvo"),
        new("nosteam", "模拟器", "\uEA86", "NavNoSteam"),
    ];

    // NavigationViewItem 模板把图标放进高度 16 的 Viewbox；动态创建的 FontIcon 必须显式定到
    // 同一字号，不能依赖控件默认字号（默认更大，部分重排/主题切换后字形按未缩放尺寸绘进
    // 小框，右侧笔画被裁掉；底栏静态 XAML 图标不受影响）。
    private static FontIcon CreateNavigationIcon(string glyph) =>
        new() { Glyph = glyph, FontSize = 16 };

    // AutomationId 沿用原先 XAML 的名称，现有 UIA 脚本与读屏路径依赖这些标识。
    private static NavigationViewItem CreateNavigationItem(string tag, string label, string glyph, string automationId)
    {
        var item = new NavigationViewItem { Tag = tag, Content = label, Icon = CreateNavigationIcon(glyph) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(item, automationId);
        return item;
    }

    /// <summary>
    /// 按配置重建导航：常用页在顶层，「更多工具」分组只是展开按钮。
    /// 不搬运已经生成的 NavigationViewItem：跨 MenuItems 集合搬运会让 WinUI 图标容器偶发绘制残缺，
    /// 每次都创建全新的项；全部取消勾选时连分组本身都不创建。当前页保持选中并按需展开分组。
    /// </summary>
    public void ApplyNavigationFolding()
    {
        var folded = new HashSet<string>(_mainVM.ConfigService.Config.Window.FoldedNavigationTags ?? [], StringComparer.Ordinal);
        var selectedTag = (MainNavView.SelectedItem as NavigationViewItem)?.Tag as string;
        var groupWasExpanded = MainNavView.MenuItems.OfType<NavigationViewItem>()
            .FirstOrDefault(i => i.MenuItems.Count > 0)?.IsExpanded == true;
        _suppressNavigationSelection = true;
        try
        {
            MainNavView.MenuItems.Clear();
            MainNavView.MenuItems.Add(CreateNavigationItem("home", "主页", "\uE80F", "NavHome"));

            NavigationViewItem? moreTools = null;
            // 设置页在底部菜单，不随主菜单重建；它自己也会改折叠范围，必须恢复选中。
            NavigationViewItem? restoredSelection = selectedTag == "settings" ? NavSettings : null;
            foreach (var entry in FoldableNavEntries)
            {
                var item = CreateNavigationItem(entry.Tag, entry.Label, entry.Glyph, entry.AutomationId);
                if (folded.Contains(entry.Tag))
                {
                    moreTools ??= CreateNavigationItem("more", "更多工具", "\uE712", "NavMoreTools");
                    moreTools.SelectsOnInvoked = false;
                    moreTools.MenuItems.Add(item);
                }
                else
                {
                    MainNavView.MenuItems.Add(item);
                }
                if (entry.Tag == selectedTag) restoredSelection = item;
            }

            if (moreTools is not null)
            {
                var selectedIsFoldableChild = restoredSelection is not null && folded.Contains(selectedTag ?? string.Empty);
                moreTools.IsExpanded = groupWasExpanded || selectedIsFoldableChild;
                MainNavView.MenuItems.Add(moreTools);
            }
            if (restoredSelection is not null) MainNavView.SelectedItem = restoredSelection;
        }
        finally
        {
            _suppressNavigationSelection = false;
        }
    }
    private const int MinWindowWidth = 800;
    private const int MinWindowHeight = 560;
    private const int GwlWndProc = -4;
    private const uint WmGetMinMaxInfo = 0x0024;
    private const uint WmEnterSizeMove = 0x0231;
    private const uint WmExitSizeMove = 0x0232;
    private const uint MonitorDefaultToNearest = 0x00000002;

    private IntPtr _hwnd;
    private IntPtr _oldWndProc;
    private WndProcDelegate? _wndProcHook;

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint PtReserved;
        public NativePoint PtMaxSize;
        public NativePoint PtMaxPosition;
        public NativePoint PtMinTrackSize;
        public NativePoint PtMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left; public int Top; public int Right; public int Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPlacement
    {
        public int Length;
        public int Flags;
        public int ShowCmd;
        public NativePoint MinPosition;
        public NativePoint MaxPosition;
        public Rect NormalPosition;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    /// <summary>
    /// 通过替换窗口过程设置系统级最小尺寸，拖动窗口到边界即锁定，无拉回动画
    /// </summary>
    private void SetupMinTrackSize(IntPtr hwnd)
    {
        try
        {
            _hwnd = hwnd;
            _wndProcHook = WndProcHook;
            _oldWndProc = SetWindowLongPtr(
                hwnd, GwlWndProc, Marshal.GetFunctionPointerForDelegate(_wndProcHook));
        }
        catch { }
    }

    private IntPtr WndProcHook(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (msg == WmGetMinMaxInfo)
            {
                var mmi = Marshal.PtrToStructure<MinMaxInfo>(lParam);
                var dpi = GetDpiForWindow(hWnd);
                mmi.PtMinTrackSize.X = ScaleLogical(MinWindowWidth, dpi);
                mmi.PtMinTrackSize.Y = ScaleLogical(MinWindowHeight, dpi);
                Marshal.StructureToPtr(mmi, lParam, false);
            }
            else if (msg == WmEnterSizeMove)
            {
                WindowSizeMoveStarted?.Invoke(this, EventArgs.Empty);
            }
            else if (msg == WmExitSizeMove)
            {
                WindowSizeMoveEnded?.Invoke(this, EventArgs.Empty);
            }
        }
        catch { }

        return CallWindowProc(_oldWndProc, hWnd, msg, wParam, lParam);
    }

    private static int ScaleLogical(int logical, uint dpi)
        => (int)Math.Round(logical * dpi / 96.0);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CallWindowProc(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    // ── 窗口状态持久化用的 Win32（本进程 PerMonitorV2 → 这里的数值都是物理像素）──

    [DllImport("user32.dll")]
    private static extern bool GetWindowPlacement(IntPtr hWnd, ref WindowPlacement placement);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    /// <summary>当前显示器工作区（物理像素）；取不到时返回一个"不设上限"的矩形，即不做夹取</summary>
    private static Rect GetWorkArea(IntPtr hwnd)
    {
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
            return info.Work;

        return new Rect { Left = 0, Top = 0, Right = int.MaxValue, Bottom = int.MaxValue };
    }

    private static bool IsPointOnScreen(int x, int y)
        => MonitorFromPoint(new NativePoint { X = x, Y = y }, 0) != IntPtr.Zero;

    /// <summary>
    /// 保存窗口状态。用 <c>GetWindowPlacement().rcNormalPosition</c> —— 它永远是**还原态**矩形，
    /// 最小化/最大化关闭时也能拿到正确尺寸（旧实现取 <c>AppWindow.Size</c>，最小化存 353x56、
    /// 最大化存 3868x2080，下次启动就错乱）。
    /// </summary>
    private void SaveSizeToConfig()
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero) return;

            var placement = new WindowPlacement { Length = Marshal.SizeOf<WindowPlacement>() };
            if (!GetWindowPlacement(hwnd, ref placement)) return;

            var rect = placement.NormalPosition;
            if (rect.Right - rect.Left <= 0 || rect.Bottom - rect.Top <= 0) return;

            var config = _mainVM.ConfigService.Config;
            config.Window.Width = rect.Right - rect.Left;
            config.Window.Height = rect.Bottom - rect.Top;
            config.Window.X = rect.Left;
            config.Window.Y = rect.Top;
            config.Window.IsMaximized = IsZoomed(hwnd);
            _mainVM.ConfigService.SaveAsync().GetAwaiter().GetResult();
        }
        catch { }
    }

    private void Root_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (IsInteractive(e.OriginalSource as DependencyObject)) return;
        _ = DispatcherQueue?.TryEnqueue(() => GlobalFocusAnchor.Focus(FocusState.Programmatic));
    }

    /// <summary>交互控件（及模板内部）不干预；仅空白点击才回收焦点。
    /// ponytail: 白名单按页面现有控件类型枚举；未来新增交互控件（如 Pivot/TabView/FlipView）时需补类型，否则点击它们会被当作空白抢焦点
    /// </summary>
    private static bool IsInteractive(DependencyObject? el)
    {
        while (el != null)
        {
            if (el is TextBox or PasswordBox or NumberBox or AutoSuggestBox
                or ComboBox or Slider or ToggleSwitch or ListViewBase
                or Microsoft.UI.Xaml.Controls.Primitives.ScrollBar
                or Microsoft.UI.Xaml.Controls.Primitives.ButtonBase)
                return true;
            el = VisualTreeHelper.GetParent(el);
        }
        return false;
    }

    public NavigationView NavView => MainNavView;
    public Grid Root => RootGrid;

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        EnsureInitialized();
        this.Activated -= OnWindowActivated;
    }

    private bool _initialized;

    /// <summary>
    /// 幂等的初始化入口。**不要只依赖一次性的 <c>Activated</c> 事件**：窗口在构造阶段被提前激活
    /// （例如恢复"最大化"）时那个事件可能已经抛过、订阅却还没注册，初始化就会静默丢失
    /// （症状：内容区空白、Steam 路径/DLL 为空、状态轮询与库刷新定时器都没启动）。
    /// 因此 <c>App.OnLaunched</c> 在 <c>Activate()</c> 之后也直接调一次本方法兜底。
    /// </summary>
    public void EnsureInitialized()
    {
        if (_initialized) return;
        _initialized = true;
        _ = InitializeAppAsync();
    }

    private async Task InitializeAppAsync()
    {
        try
        {
            await _mainVM.InitializeAsync();

            _mainVM.SettingsVM.LoadFromConfig();

            var config = _mainVM.ConfigService.Config;

            // 主题先于建页面落地：页面在旧主题下建出来，里面的 {ThemeResource} 可能就停在那一套
            ApplyThemeAndChrome();

            GoToPage("home");

            // 配置加载完成后重新读取入库选项，
            // 避免启动瞬间 ViewModel 用默认值初始化后覆盖真实配置
            _mainVM.SearchVM.LoadOptionsFromConfig();

            // 排查"启动后空白/数据全空"时先看这一行在不在（初始化有没有跑完）
            LogService.Event($"[Init] page=home，steam={_mainVM.SteamPathDisplay}");
        }
        catch (Exception ex)
        {
            // 以前这里静默吞掉，导致"初始化没跑"和"初始化跑了但失败"完全无法区分
            LogService.Diag($"[Init] 初始化失败：{ex}");
        }
    }

    /// <summary>
    /// 应用主题并同步窗口级外观：
    /// XAML 主题、标题栏按钮颜色、转换器深色标志、刷新库列表（触发绑定重算）
    /// </summary>
    /// <param name="refreshLibrary">
    /// 构造阶段必须传 false：库数据还没加载，跑一遍刷新命令等于提前触发一次扫描
    /// </param>
    /// <param name="themeMode">
    /// 主题取值来源，缺省读 <c>SettingsVM</c>；构造阶段必须显式传配置里的值 —— 那时 VM 还没
    /// <c>LoadFromConfig()</c>，读 VM 只会拿到默认的 "auto"（跟随系统主题）
    /// </param>
    public void ApplyThemeAndChrome(bool refreshLibrary = true, string? themeMode = null)
    {
        try
        {
            var theme = (themeMode ?? _mainVM.SettingsVM.ThemeMode) switch
            {
                "dark" => ElementTheme.Dark,
                "light" => ElementTheme.Light,
                _ => ElementTheme.Default
            };
            RootGrid.RequestedTheme = theme;

            var isDark = theme switch
            {
                ElementTheme.Light => false,
                ElementTheme.Dark => true,
                _ => Application.Current.RequestedTheme == ApplicationTheme.Dark
            };

            Helpers.ThemeColorHelper.IsDarkTheme = isDark;
            UpdateTitleBarButtonColor(isDark);
            if (refreshLibrary) RefreshLibraryIfLoaded();
        }
        catch { }
    }

    /// <summary>
    /// 显示效果：无 / 云母 / 亚克力（设置页改完即时调用；不支持的系统由框架回落纯色底）
    /// </summary>
    public void ApplyBackdrop(string mode)
    {
        SystemBackdrop = mode switch
        {
            "none" => null,
            "acrylic" => new DesktopAcrylicBackdrop(),
            _ => new MicaBackdrop(),
        };

        // 「无」时窗口底色跟的是系统主题，会和应用内主题打架，铺一层自己的纯色底（见 XAML 注释）
        SolidBackdrop.Visibility = SystemBackdrop is null ? Visibility.Visible : Visibility.Collapsed;

        // 选了没效果时先看这行日志在不在、类名对不对
        LogService.Event($"[Backdrop] {mode} -> {SystemBackdrop?.GetType().Name ?? "null"}");
    }

    /// <summary>
    /// 同步标题栏控制按钮颜色（应用内主题切换不影响系统默认按钮，需显式设置）
    /// </summary>
    private void UpdateTitleBarButtonColor(bool isDark)
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId);

            appWindow.TitleBar.ButtonForegroundColor = isDark
                ? Windows.UI.Color.FromArgb(255, 0xFF, 0xFF, 0xFF)
                : Windows.UI.Color.FromArgb(255, 0x1B, 0x1B, 0x1B);
        }
        catch { }
    }

    /// <summary>
    /// 库页面已加载时强制刷新列表，使前景色转换器按新主题重新求值。
    /// 直接对 VM 发命令：页面实例现在由 Frame 的 `NavigationCacheMode` 缓存，拿不到也不该去掏页面
    /// </summary>
    private void RefreshLibraryIfLoaded()
    {
        try
        {
            _ = _mainVM.LibraryVM.LoadLibraryCommand.ExecuteAsync(null);
        }
        catch { }
    }

    private void MainNavView_PaneOpening(object? sender, object e)
    {
        try { _mainVM.ConfigService.Config.Window.IsNavigationPaneOpen = true; } catch { }   // 只改内存，退出时统一落盘
    }

    private void MainNavView_PaneClosing(object? sender, object e)
    {
        try { _mainVM.ConfigService.Config.Window.IsNavigationPaneOpen = false; } catch { }
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_suppressNavigationSelection) return;
        if (args.SelectedItem is not NavigationViewItem item || item.Tag is not string tag)
            return;

        if (!string.IsNullOrEmpty(tag))
        {
            GoToPage(tag);
        }
    }

    private void MainNavView_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        // 每次点击设置项（含重复点击当前项）都触发齿轮旋转
        if (args.InvokedItemContainer == NavSettings)
            RotateIcon(SettingsGlyphIcon);
    }

    private void NavRestartSteam_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        if (sender is not NavigationViewItem item) return;
        RotateIcon(RestartGlyphIcon);

        var menu = RootGrid.Resources["RestartSteamMenu"].As<MenuFlyout>();
        // 弹窗右移，避免遮挡左侧图标的旋转动效
        menu.ShowAt(item, new Windows.Foundation.Point(40, item.ActualHeight));
    }

    /// <summary>
    /// 「关于」：不切页，开一个自绘外壳的弹窗（内容在 <see cref="Views.AboutView"/>）。
    /// 窄弹窗（外框 ≈360）靠 <c>Padding=0</c> + 内容固定宽（AboutView 里 358）实现。
    /// </summary>
    private async void NavAbout_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        if (_aboutOpen) return;
        _aboutOpen = true;
        try
        {
            var view = new Views.AboutView();
            var dialog = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot,
                Content = view,
                Padding = new Thickness(0),
                // 2026-10-02 实测两条：
                // ① 给 ContentDialog 设 MinWidth/MaxWidth 会把模板根（含遮罩层）一起夹窄 → 弹窗被顶到
                //    窗口左边、遮罩也不铺满；改成只约束内容宽度，并显式居中。
                // ② ContentDialog 元素本身在弹层里是**铺满窗口**的（实测 ActualWidth ≈ 窗口宽），
                //    所以"量弹窗宽度"只能量内容，量它自己没意义——那行日志已撤掉。
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
                // 不设 RequestedTheme / CloseButtonText：前者走框架默认跟随应用主题（见账号弹窗注释），
                // 后者空着才能塌掉默认按钮行，关闭由内容里的 ✕ 与 Esc 负责。
            };
            view.RequestClose += (_, _) => dialog.Hide();

            Helpers.PopupTheme.Apply(dialog);
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            LogService.Fatal("打开「关于」弹窗失败", ex);
            Notify("关于", "弹窗打开失败，详见日志", InfoBarSeverity.Error);
        }
        finally
        {
            _aboutOpen = false;
        }
    }

    /// <summary>
    /// 图标点击旋转动效（Composition 动画，0 → 360 度）
    /// </summary>
    private void RotateIcon(Microsoft.UI.Xaml.Controls.FontIcon icon)
    {
        try
        {
            var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(icon);
            var compositor = visual.Compositor;
            var animation = compositor.CreateScalarKeyFrameAnimation();
            animation.InsertKeyFrame(0f, 0f);
            animation.InsertKeyFrame(1f, 360f);
            animation.Duration = TimeSpan.FromMilliseconds(450);
            animation.Target = "RotationAngleInDegrees";

            var width = icon.ActualWidth > 0 ? icon.ActualWidth : 16;
            var height = icon.ActualHeight > 0 ? icon.ActualHeight : 16;
            visual.CenterPoint = new System.Numerics.Vector3((float)width / 2, (float)height / 2, 0f);
            visual.StartAnimation("RotationAngleInDegrees", animation);
        }
        catch { }
    }

    private async void RestartSteam_Click(object sender, RoutedEventArgs e)
    {
        var steamService = App.Services.GetRequiredService<SteamService>();
        var (success, message) = await steamService.RestartSteamAsync();

        if (success)
            Services.ToastService.ShowSuccess("重启 Steam", message);
        else
            Services.ToastService.ShowError("重启 Steam 失败", message);
    }

    private async void RestartSteamAccount_Click(object sender, RoutedEventArgs e)
    {
        var steamService = App.Services.GetRequiredService<SteamService>();
        var accounts = steamService.GetSteamAccounts();
        if (accounts.Count == 0)
        {
            Services.ToastService.ShowInfo("未找到账号", "本地未保存任何 Steam 账号");
            return;
        }

        // 画刷从 XAML 取样点读（{ThemeResource} 按应用主题解析）。
        // 不能再用 Application.Current.Resources[...]：那个走系统主题，浅色应用 + 深色系统会把弹窗染成深色。
        var secondaryBrush = ProbeSecondary.Foreground;
        var cardBrush = ProbeCard.Background;
        var strokeBrush = ProbeStroke.BorderBrush;
        var accentBrush = ProbeAccent.Background;

        var panel = new StackPanel { Spacing = 8 };
        var scroll = new ScrollViewer
        {
            MaxHeight = 280,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = panel
        };

        // 账户卡片：点击仅做选中（高亮描边），不直接触发重启
        string? selected = null;
        var cards = new List<(Button Btn, string AccountName)>();
        Button confirmBtn = null!;
        ContentDialog dialog = null!;

        foreach (var acc in accounts)
        {
            var display = string.IsNullOrEmpty(acc.PersonaName) ? acc.AccountName : acc.PersonaName;
            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(14, 10, 14, 10),
                CornerRadius = new CornerRadius(6),
                Background = cardBrush,
                BorderThickness = new Thickness(1),
                BorderBrush = strokeBrush,
                Content = new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        new TextBlock { Text = display, FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                        new TextBlock { Text = acc.AccountName, FontSize = 11, Foreground = secondaryBrush }
                    }
                }
            };

            var captured = btn;
            var accountName = acc.AccountName;
            btn.Click += (s, args) =>
            {
                selected = accountName;
                foreach (var (b, _) in cards)
                {
                    var isSelected = ReferenceEquals(b, captured);
                    b.BorderBrush = isSelected ? accentBrush : strokeBrush;
                    b.BorderThickness = new Thickness(isSelected ? 2 : 1);
                }
                // 选中即用框架自带的强调按钮样式（填充/前景色都由框架按当前主题处理）
                confirmBtn.Style = Application.Current.Resources["AccentButtonStyle"].As<Microsoft.UI.Xaml.Style>();
                confirmBtn.IsEnabled = true;
            };

            cards.Add((captured, accountName));
            panel.Children.Add(btn);
        }

        var hint = new TextBlock
        {
            Text = "选中账户后，单击「确认重启」",
            FontSize = 12,
            Foreground = secondaryBrush,
        };

        // 底部按钮行：确认按钮此刻仍为框架默认灰色，选中账户后才现场染为主题蓝
        confirmBtn = new Button
        {
            Content = "确认重启",
            Padding = new Thickness(18, 8, 18, 8),
            CornerRadius = new CornerRadius(6),
            IsEnabled = false,
        };
        confirmBtn.Click += async (s, args) =>
        {
            if (string.IsNullOrEmpty(selected)) return;
            var name = selected;
            dialog.Hide();
            await RestartToAccountAsync(name);
        };

        var cancelBtn = new Button
        {
            Content = "取消",
            Padding = new Thickness(18, 8, 18, 8),
            CornerRadius = new CornerRadius(6),
        };
        cancelBtn.Click += (s, args) => dialog.Hide();

        var buttonRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        buttonRow.Children.Add(confirmBtn);
        buttonRow.Children.Add(cancelBtn);

        var rootPanel = new StackPanel { Spacing = 10 };
        rootPanel.Children.Add(hint);
        rootPanel.Children.Add(scroll);
        rootPanel.Children.Add(buttonRow);

        dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = "选择要登录的账号",
            Content = rootPanel
            // 不显式设 RequestedTheme：2026-09-20 实测（Windows 深色 + 应用浅色）弹层**本来就跟随应用主题**
            // （弹窗 浅 #E7E7E7 / 深 #393939，菜单 浅 #F7F7F7 / 深 #362C2F），显式再设一遍数值完全一致，
            // 所以按"走框架默认"的原则不再干预。旧注释「弹窗不继承主题、刻意保留深色」与实测不符，已作废。
        };
        dialog.PrimaryButtonClick += (s, args) =>
        {
            if (!string.IsNullOrEmpty(selected))
                _ = RestartToAccountAsync(selected);
        };

        Helpers.PopupTheme.Apply(dialog);
        await dialog.ShowAsync();
    }

    private async Task RestartToAccountAsync(string accountName)
    {
        var steamService = App.Services.GetRequiredService<SteamService>();
        var (success, message) = await steamService.RestartSteamAsync(accountName);

        if (success)
            Services.ToastService.ShowSuccess("重启 Steam", message);
        else
            Services.ToastService.ShowError("重启 Steam 失败", message);
    }

    /// <summary>
    /// 切页统一入口（公开：主页的快捷操作也走这里）。**必须走 `Frame.Navigate`**：`Frame` 会自动播
    /// `NavigationThemeTransition`，默认动画就是 page refresh（内容上浮 + 淡入）；早先用
    /// `ContentFrame.Content = page` 直接换内容会绕过它，于是页面上什么进场动画都没有（2026-09-23 的结论）。
    /// 页面实例复用改由各页 XAML 的 `NavigationCacheMode="Enabled"` 负责（等价于早先那个手写字典）。
    /// </summary>
    public void GoToPage(string pageTag)
    {
        var pageType = pageTag switch
        {
            "search" => typeof(Pages.SearchPage),
            "library" => typeof(Pages.LibraryPage),
            "achievement" => typeof(Pages.AchievementPage),
            "trainer" => typeof(Pages.TrainerPage),
            "online" => typeof(Pages.OnlinePage),
            "denuvo" => typeof(Pages.DenuvoPage),
            "nosteam" => typeof(Pages.NoSteamPage),
            "settings" => typeof(Pages.SettingsPage),
            _ => typeof(Pages.HomePage),
        };

        ContentFrame.Navigate(pageType, null, new Microsoft.UI.Xaml.Media.Animation.EntranceNavigationTransitionInfo());
    }
}
