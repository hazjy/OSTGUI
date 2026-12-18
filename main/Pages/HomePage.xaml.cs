using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using OSTGUI.Helpers;
using OSTGUI.Services;
using OSTGUI.ViewModels;

namespace OSTGUI.Pages;

public sealed partial class HomePage : Page
{
    /// <summary>使用说明：GitHub 上的 docs/guide 索引页（随仓库更新，不在程序内打包）</summary>
    private const string ManualUrl = "https://github.com/hazjy/OSTGUI/blob/main/docs/guide/README.md";

    public HomeViewModel VM { get; }

    private bool _eventsAttached;
    private bool? _compactLayout;
    private bool _inResponsiveLayout;

    /// <summary>无参构造：Frame.Navigate 需要它；VM 走 DI 单例，与 MainWindow.OnClosed 停轮询用的是同一份。</summary>
    public HomePage() : this(App.Services.GetRequiredService<HomeViewModel>()) { }

    public HomePage(HomeViewModel vm)
    {
        this.InitializeComponent();
        VM = vm;
        this.DataContext = VM;

        Loaded += HomePage_Loaded;
        Unloaded += HomePage_Unloaded;
        SizeChanged += HomePage_SizeChanged;
        // 竖向滚动条出现/消失会改变可用宽度（页面本身尺寸不变），所以也跟 PageHost 的实际尺寸走
        PageHost.SizeChanged += HomePage_SizeChanged;
    }

    private async void HomePage_Loaded(object sender, RoutedEventArgs e)
    {
        AttachViewModel();
        ApplyResponsiveLayout(ActualWidth);
        ApplyStatusVisual(VM.StatusTone);
        try
        {
            await VM.ActivateAsync();
        }
        catch (Exception ex)
        {
            // VM 内部已按数据块各自兜底；这里只防未预期的异常从 async void 逃逸
            LogService.Diag($"主页：进入页面时刷新失败：{ex}");
        }
    }

    private void HomePage_Unloaded(object sender, RoutedEventArgs e)
    {
        DetachViewModel();
        VM.Deactivate();
    }

    private void AttachViewModel()
    {
        if (_eventsAttached) return;
        VM.PropertyChanged += VM_PropertyChanged;
        _eventsAttached = true;
    }

    private void DetachViewModel()
    {
        if (!_eventsAttached) return;
        VM.PropertyChanged -= VM_PropertyChanged;
        _eventsAttached = false;
    }

    private void VM_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HomeViewModel.StatusTone))
            ApplyStatusVisual(VM.StatusTone);
    }

    /// <summary>
    /// 状态点着色 + 切换深石墨图标底里的白色线描 SVG。装饰图标本身始终纯白，颜色只留给语义状态点。
    /// 文案里的「环境就绪」不再配渐变、同心轨道或口号；图标仅为圆环对勾 / 三角感叹两个状态符号。
    /// </summary>
    private void ApplyStatusVisual(string tone)
    {
        bool dark = ThemeColorHelper.IsDarkTheme;
        (string dot, string iconFile) = tone switch
        {
            "caution" => (dark ? "#FFFBBF24" : "#FFD97706", "status-alert.svg"),
            "error" => (dark ? "#FFF87171" : "#FFDC2626", "status-alert.svg"),
            _ => (dark ? "#FF34D399" : "#FF059669", "status-ready.svg"),
        };

        StatusDot.Fill = BrushFromHex(dot);
        StatusIconImage.Source = new SvgImageSource(new Uri($"ms-appx:///Assets/Icons/{iconFile}", UriKind.Absolute));
    }

    private static SolidColorBrush BrushFromHex(string hex)
    {
        hex = hex.TrimStart('#');
        return new SolidColorBrush(Windows.UI.Color.FromArgb(
            Convert.ToByte(hex.Substring(0, 2), 16),
            Convert.ToByte(hex.Substring(2, 2), 16),
            Convert.ToByte(hex.Substring(4, 2), 16),
            Convert.ToByte(hex.Substring(6, 2), 16)));
    }

    // ==================== 响应式排版 ====================

    private void HomePage_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyResponsiveLayout(ActualWidth);

    private void ApplyResponsiveLayout(double pageWidth)
    {
        if (_inResponsiveLayout || double.IsNaN(pageWidth) || pageWidth <= 0) return;
        _inResponsiveLayout = true;
        try
        {
            ApplyResponsiveLayoutCore(pageWidth);
        }
        finally
        {
            _inResponsiveLayout = false;
        }
    }

    /// <summary>
    /// 按滚动视口真实宽度分级，只改布局属性、不重扫数据：
    /// - 页面 &lt; 880：页边距收紧，快捷操作整卡移到游戏库下方，两者各占满一行（仍限宽 620 居中）；
    /// - 状态条内容宽 &lt; 760：唯一主按钮由右侧移到文字下方，避免与事实行抢宽度；
    /// - 内容宽 &lt; 360：状态卡四边内边距收到 16、标题字号缩小；&lt; 300 收起状态图标让文字占满整行；
    /// - 页眉：&lt; 400 使用说明只留中性图标（保留 Tooltip 与无障碍名），&lt; 300 只留「OSTGUI」；
    /// - 内容宽 &lt; 240 时隐藏「全部游戏」（左侧导航与右侧「入库管理」仍可进入游戏库）。
    /// </summary>
    private void ApplyResponsiveLayoutCore(double pageWidth)
    {
        // 页面有竖向滚动条时，真正可排版的宽度是 ScrollViewer 的视口宽度，比 Page.ActualWidth 少一条滚动条。
        double available = HomeScroll.ViewportWidth;
        if (double.IsNaN(available) || available <= 0 || available > pageWidth) available = pageWidth;

        bool compact = available < 880;
        double horizontal = available < 400 ? 16 : compact ? 24 : 40;
        var margin = new Thickness(horizontal, compact ? 20 : 28, horizontal, compact ? 20 : 24);
        if (!PageHost.Margin.Equals(margin)) PageHost.Margin = margin;

        double contentWidth = available - horizontal * 2;
        if (contentWidth > 920) contentWidth = 920;   // 与 ContentRoot.MaxWidth 对齐

        ApplyHeaderLayout(contentWidth);
        ApplyStatusLayout(contentWidth);

        AllGamesButton.Visibility = contentWidth >= 240 ? Visibility.Visible : Visibility.Collapsed;

        if (_compactLayout != compact)
        {
            _compactLayout = compact;
            if (compact)
            {
                Grid.SetRow(QuickPanel, 1);
                Grid.SetColumn(QuickPanel, 0);
                Grid.SetColumnSpan(QuickPanel, 2);
                Grid.SetColumnSpan(RecentPanel, 2);
                LowerGrid.RowSpacing = 24;
            }
            else
            {
                Grid.SetRow(QuickPanel, 0);
                Grid.SetColumn(QuickPanel, 1);
                Grid.SetColumnSpan(QuickPanel, 1);
                Grid.SetColumnSpan(RecentPanel, 1);
                LowerGrid.RowSpacing = 0;
            }
        }
    }

    private void ApplyHeaderLayout(double contentWidth)
    {
        bool fullTitle = contentWidth >= 300;
        HeaderSubtitle.Visibility = fullTitle ? Visibility.Visible : Visibility.Collapsed;
        HeaderTitle.FontSize = fullTitle ? 30 : contentWidth >= 220 ? 22 : 20;

        bool helpWithText = contentWidth >= 400;
        HeaderHelpText.Visibility = helpWithText ? Visibility.Visible : Visibility.Collapsed;
        HeaderHelpButton.Padding = helpWithText ? new Thickness(12, 7, 12, 7) : new Thickness(9, 7, 9, 7);
        HeaderHelpButton.Visibility = contentWidth >= 220 ? Visibility.Visible : Visibility.Collapsed;
        HeaderGrid.ColumnSpacing = helpWithText ? 12 : 10;
    }

    private void ApplyStatusLayout(double contentWidth)
    {
        bool showIcon = contentWidth >= 300;
        StatusIconTile.Visibility = showIcon ? Visibility.Visible : Visibility.Collapsed;
        StatusGrid.ColumnSpacing = showIcon ? 16 : 0;

        bool tight = contentWidth < 360;
        StatusCard.Padding = tight ? new Thickness(16) : new Thickness(22, 20, 22, 20);
        StatusTitle.FontSize = tight ? 20 : 22;

        // 图标收起后，文字与按钮都从第 0 列开始跨满三列；否则文字留在图标右侧的第 1 列
        Grid.SetRow(StatusTextPanel, 0);
        Grid.SetColumn(StatusTextPanel, showIcon ? 1 : 0);
        Grid.SetColumnSpan(StatusTextPanel, showIcon ? 1 : 3);

        bool inlineAction = contentWidth >= 760;
        if (inlineAction)
        {
            Grid.SetRow(StatusActions, 0);
            Grid.SetColumn(StatusActions, 2);
            Grid.SetColumnSpan(StatusActions, 1);
            StatusActions.HorizontalAlignment = HorizontalAlignment.Right;
            StatusActions.VerticalAlignment = VerticalAlignment.Center;
            StatusGrid.RowSpacing = 0;
        }
        else
        {
            Grid.SetRow(StatusActions, 1);
            Grid.SetColumn(StatusActions, showIcon ? 1 : 0);
            Grid.SetColumnSpan(StatusActions, showIcon ? 2 : 3);
            StatusActions.HorizontalAlignment = HorizontalAlignment.Left;
            StatusActions.VerticalAlignment = VerticalAlignment.Center;
            StatusGrid.RowSpacing = 14;
        }
    }

    // ==================== 点击入口 ====================

    /// <summary>状态条的唯一主操作按状态分流：就绪去搜索入库，未就绪先打开安装说明。</summary>
    private void PrimaryAction_Click(object sender, RoutedEventArgs e)
    {
        if (VM.IsReady)
            NavigateMain("search");
        else
            UrlLauncher.Open(ManualUrl);
    }

    private void OpenUserManual_Click(object sender, RoutedEventArgs e) => UrlLauncher.Open(ManualUrl);

    private void GoToLibrary_Click(object sender, RoutedEventArgs e) => NavigateMain("library");

    private void GoToAchievement_Click(object sender, RoutedEventArgs e) => NavigateMain("achievement");

    private void GoToTrainer_Click(object sender, RoutedEventArgs e) => NavigateMain("trainer");

    private void GoToOnline_Click(object sender, RoutedEventArgs e) => NavigateMain("online");

    private void FreeVip_Click(object sender, RoutedEventArgs e)
    {
        // 你被骗了 🎵 Never gonna give you up 🎵
        UrlLauncher.Open("https://www.bilibili.com/video/BV1GJ411x7h7");
    }

    private void NavigateMain(string tag)
    {
        // 统一走 MainWindow 的入口：那里用的 Frame.Navigate 才会播原生 page-refresh 过渡
        if (App.MainWindow is MainWindow mainWin) mainWin.GoToPage(tag);

        // 同步更新侧边栏选中状态
        SyncNavigationSelection(tag);
    }

    private static void SyncNavigationSelection(string tag)
    {
        if (App.MainWindow is not MainWindow mainWin) return;
        var nav = mainWin.NavView;

        foreach (var item in nav.MenuItems.OfType<NavigationViewItem>())
        {
            if (item.Tag?.ToString() == tag)
            {
                nav.SelectedItem = item;
                return;
            }
        }
        foreach (var item in nav.FooterMenuItems.OfType<NavigationViewItem>())
        {
            if (item.Tag?.ToString() == tag)
            {
                nav.SelectedItem = item;
                return;
            }
        }
    }
}
