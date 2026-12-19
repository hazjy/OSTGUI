using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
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

    /// <summary>中性卡片上只给状态原点着语义色；不再有彩色主卡、蓝色图标或右侧徽记。两套主题分别取可读的绿 / 琥珀 / 红。</summary>
    private void ApplyStatusVisual(string tone)
    {
        bool dark = ThemeColorHelper.IsDarkTheme;
        string dot = tone switch
        {
            "caution" => dark ? "#FFFBBF24" : "#FFD97706",
            "error" => dark ? "#FFF87171" : "#FFDC2626",
            _ => dark ? "#FF34D399" : "#FF059669",
        };
        StatusDot.Fill = BrushFromHex(dot);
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
    /// 只改布局属性、不重扫数据。按滚动视口真实宽度分级（有竖向滚动条时 ViewportWidth 才准确）：
    /// - 页面 &lt; 880：2×2 卡片改为单列依次排列（状态 → 游戏库 → 最近更新 → 快捷操作），每张卡限宽 640；
    /// - 内容宽 &lt; 560：状态卡收起右侧事实列，结论、说明、按钮与路径占满整卡；
    /// - 内容宽 &lt; 360：状态卡四边内边距收到 16、标题缩小；&lt; 320 两枚按钮改上下排；
    /// - 页眉：&lt; 400 使用说明只留中性信息图标（保留 Tooltip 与无障碍名），&lt; 300 只留字标、副标题收起，&lt; 220 隐藏说明按钮。
    /// </summary>
    private void ApplyResponsiveLayoutCore(double pageWidth)
    {
        double available = HomeScroll.ViewportWidth;
        if (double.IsNaN(available) || available <= 0 || available > pageWidth) available = pageWidth;

        bool compact = available < 880;
        double horizontal = available < 400 ? 16 : compact ? 24 : 40;
        var margin = new Thickness(horizontal, compact ? 20 : 28, horizontal, compact ? 20 : 20);
        if (!PageHost.Margin.Equals(margin)) PageHost.Margin = margin;

        double contentWidth = available - horizontal * 2;
        if (contentWidth > 960) contentWidth = 960;   // 与 ContentRoot.MaxWidth 对齐

        ApplyHeaderLayout(contentWidth);
        ApplyStatusLayout(contentWidth);
        ApplyDashboardLayout(compact);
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
        HeaderGrid.ColumnSpacing = helpWithText ? 16 : 10;
    }

    private void ApplyStatusLayout(double contentWidth)
    {
        // 右侧三项事实是加分项：宽度不足时收起，先把结论、说明与操作保住
        bool showFacts = contentWidth >= 560;
        StatusFactsPanel.Visibility = showFacts ? Visibility.Visible : Visibility.Collapsed;

        bool tight = contentWidth < 360;
        StatusCard.Padding = tight ? new Thickness(16) : new Thickness(24, 28, 24, 28);
        StatusTitle.FontSize = tight ? 22 : 27;
        StatusActions.Orientation = contentWidth < 320 ? Orientation.Vertical : Orientation.Horizontal;
    }

    private void ApplyDashboardLayout(bool compact)
    {
        if (_compactLayout == compact) return;
        _compactLayout = compact;

        // 行定义随模式增删：紧凑模式需要 4 行，宽布局只需 2 行；留着空行会多占 RowSpacing，少定义行则卡片会重叠
        DashboardGrid.RowDefinitions.Clear();
        int rowCount = compact ? 4 : 2;
        for (int i = 0; i < rowCount; i++)
            DashboardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        DashboardGrid.RowSpacing = 17;

        if (compact)
        {
            // 单列：每张卡跨两列并限宽 640，保持留白与可读行宽
            PlaceCard(StatusCard, row: 0, column: 0, span: 2, maxWidth: 640);
            PlaceCard(LibraryCard, row: 1, column: 0, span: 2, maxWidth: 640);
            PlaceCard(RecentCard, row: 2, column: 0, span: 2, maxWidth: 640);
            PlaceCard(QuickCard, row: 3, column: 0, span: 2, maxWidth: 640);
        }
        else
        {
            // 2×2 非对称：左上状态 + 右上库摘要；左下最近更新 + 右下快捷操作
            PlaceCard(StatusCard, row: 0, column: 0, span: 1, maxWidth: double.PositiveInfinity);
            PlaceCard(LibraryCard, row: 0, column: 1, span: 1, maxWidth: double.PositiveInfinity);
            PlaceCard(RecentCard, row: 1, column: 0, span: 1, maxWidth: double.PositiveInfinity);
            PlaceCard(QuickCard, row: 1, column: 1, span: 1, maxWidth: double.PositiveInfinity);
        }
    }

    private static void PlaceCard(FrameworkElement card, int row, int column, int span, double maxWidth)
    {
        Grid.SetRow(card, row);
        Grid.SetColumn(card, column);
        Grid.SetColumnSpan(card, span);
        card.MaxWidth = maxWidth;
        card.HorizontalAlignment = HorizontalAlignment.Stretch;
    }

    // ==================== 点击入口 ====================

    /// <summary>状态卡强调按钮按状态分流：就绪去搜索入库，未就绪先打开安装说明。</summary>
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
