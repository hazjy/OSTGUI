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

    private const int LayoutRegular = 0;
    private const int LayoutCompact = 1;
    private const int LayoutExpanded = 2;

    // 宽屏展开（最大化 / 大窗口）：左栏流式伸展，右栏固定在 500；内容最多 1600。
    private const double ExpandedThreshold = 1160;
    private const double ExpandedRightRail = 500;
    private const double ExpandedColumnSpacing = 18;
    private const double ExpandedMaxWidth = 1600;
    private const double RegularMaxWidth = 960;

    public HomeViewModel VM { get; }

    private bool _eventsAttached;
    private int? _layoutMode;
    private bool _inResponsiveLayout;

    // 最近更新卡的当前展示尺寸（常规 80/14/10.5/11.5；展开时随列宽按比例放大）
    private double _recentCoverHeight = 80;
    private double _recentTitleFont = 14;
    private double _recentBadgeFont = 10.5;
    private double _recentDateFont = 11.5;
    private double _quickRowHeight = 46;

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
        // 竖向滚动条出现/消失、最大化 / 还原都会改变可用宽度，所以也跟 PageHost 的实际尺寸走
        PageHost.SizeChanged += HomePage_SizeChanged;
    }

    private async void HomePage_Loaded(object sender, RoutedEventArgs e)
    {
        AttachViewModel();
        ApplyResponsiveLayout(ActualWidth);
        ApplyStatusVisual(VM.StatusTone);
        ApplyRecentMetricsToItems();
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
        else if (e.PropertyName == nameof(HomeViewModel.RecentGames))
            ApplyRecentMetricsToItems();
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
    /// 只改布局属性、不重扫数据。按滚动视口真实宽度分三档（有竖向滚动条时 ViewportWidth 才准确）：
    /// - 常规（可用宽 ≥ 880 且内容宽 &lt; 1160）：2×2，左栏 1.8*、右栏 *，内容最多 960；
    /// - 紧凑（可用宽 &lt; 880）：单列四行、每卡最多 640，内容宽 &lt; 560 收起事实列、&lt; 360 收紧状态卡；
    /// - 展开（内容宽 ≥ 1160，覆盖最大化 / 大窗口）：仍是 2×2，但左栏改为流式伸展、右栏固定 500；
    ///   状态/游戏库/快捷操作放大留白与字号，最近更新封面按真实列宽放大并保持约 460:215 的比例；内容最多 1600，两侧留白居中。
    /// 最大化或还原时 SizeChanged / PageHost.SizeChanged 会再次进入这里，按新模式重排并重新计算卡片指标。
    /// </summary>
    private void ApplyResponsiveLayoutCore(double pageWidth)
    {
        double available = HomeScroll.ViewportWidth;
        if (double.IsNaN(available) || available <= 0 || available > pageWidth) available = pageWidth;

        bool compact = available < 880;
        double horizontal = available < 400 ? 16 : compact ? 24 : 40;
        double rawWidth = available - horizontal * 2;
        int mode = compact ? LayoutCompact : rawWidth >= ExpandedThreshold ? LayoutExpanded : LayoutRegular;
        double maxWidth = mode == LayoutExpanded ? ExpandedMaxWidth : mode == LayoutRegular ? RegularMaxWidth : double.PositiveInfinity;
        double layoutWidth = Math.Min(rawWidth, maxWidth);
        if (!ContentRoot.MaxWidth.Equals(maxWidth)) ContentRoot.MaxWidth = maxWidth;

        // 展开模式有更多可用高度：页边距、区块间距与卡片留白一起放大，避免最大化后内容只缩在左上方
        double top = mode == LayoutExpanded ? 32 : compact ? 20 : 24;
        double bottom = mode == LayoutExpanded ? 24 : compact ? 16 : 16;
        var margin = new Thickness(horizontal, top, horizontal, bottom);
        if (!PageHost.Margin.Equals(margin)) PageHost.Margin = margin;
        double rootSpacing = mode == LayoutExpanded ? 28 : 20;
        if (!ContentRoot.Spacing.Equals(rootSpacing)) ContentRoot.Spacing = rootSpacing;

        ApplyHeaderLayout(layoutWidth);
        ApplyDashboardLayout(mode, layoutWidth);
        ApplyCardVisuals(mode, layoutWidth);
    }

    private void ApplyHeaderLayout(double contentWidth)
    {
        bool fullTitle = contentWidth >= 300;
        HeaderSubtitle.Visibility = fullTitle ? Visibility.Visible : Visibility.Collapsed;
        // 字标是全大写拉丁字母，墨迹比同字号中文矮；其它页标题为 32px，
        // 字标取 36px，略大一号但不会像按字高对齐那样显得过大。窄布局才逐级缩小。
        HeaderTitle.FontSize = fullTitle ? 36 : contentWidth >= 220 ? 22 : 20;

        bool helpWithText = contentWidth >= 400;
        HeaderHelpText.Visibility = helpWithText ? Visibility.Visible : Visibility.Collapsed;
        HeaderHelpButton.Padding = helpWithText ? new Thickness(12, 7, 12, 7) : new Thickness(9, 7, 9, 7);
        HeaderHelpButton.Visibility = contentWidth >= 220 ? Visibility.Visible : Visibility.Collapsed;
        HeaderGrid.ColumnSpacing = helpWithText ? 16 : 10;
    }

    /// <summary>网格定义只在模式切换时重建；同一模式下宽度连续变化只更新卡片指标，避免最大化过程中反复清空集合。</summary>
    private void ApplyDashboardLayout(int mode, double layoutWidth)
    {
        if (_layoutMode != mode)
        {
            _layoutMode = mode;

            DashboardGrid.RowDefinitions.Clear();
            DashboardGrid.ColumnDefinitions.Clear();
            int rows = mode == LayoutCompact ? 4 : 2;
            for (int i = 0; i < rows; i++)
                DashboardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            if (mode == LayoutExpanded)
            {
                DashboardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                DashboardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ExpandedRightRail) });
                DashboardGrid.ColumnSpacing = ExpandedColumnSpacing;
                DashboardGrid.RowSpacing = 22;
            }
            else
            {
                DashboardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.8, GridUnitType.Star) });
                DashboardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                DashboardGrid.ColumnSpacing = 16;
                DashboardGrid.RowSpacing = 16;
            }

            if (mode == LayoutCompact)
            {
                // 单列：每张卡跨两列并限宽 640，保持留白与可读行宽
                PlaceCard(StatusCard, row: 0, column: 0, span: 2, maxWidth: 640);
                PlaceCard(LibraryCard, row: 1, column: 0, span: 2, maxWidth: 640);
                PlaceCard(RecentCard, row: 2, column: 0, span: 2, maxWidth: 640);
                PlaceCard(QuickCard, row: 3, column: 0, span: 2, maxWidth: 640);
            }
            else
            {
                // 2×2：左上状态 + 右上库摘要；左下最近更新 + 右下快捷操作（展开模式左右列宽由上面的列定义决定）
                PlaceCard(StatusCard, row: 0, column: 0, span: 1, maxWidth: double.PositiveInfinity);
                PlaceCard(LibraryCard, row: 0, column: 1, span: 1, maxWidth: double.PositiveInfinity);
                PlaceCard(RecentCard, row: 1, column: 0, span: 1, maxWidth: double.PositiveInfinity);
                PlaceCard(QuickCard, row: 1, column: 1, span: 1, maxWidth: double.PositiveInfinity);
            }
        }

        UpdateResponsiveMetrics(mode, layoutWidth);
    }

    private static void PlaceCard(FrameworkElement card, int row, int column, int span, double maxWidth)
    {
        Grid.SetRow(card, row);
        Grid.SetColumn(card, column);
        Grid.SetColumnSpan(card, span);
        card.MaxWidth = maxWidth;
        card.HorizontalAlignment = HorizontalAlignment.Stretch;
    }

    /// <summary>
    /// 根据模式与内容实际宽度更新「最近更新」和快捷入口的尺寸。
    /// 展开模式右栏固定 500、列距 18，所以左栏（以及最近更新卡）宽度是确定的：左宽 = 内容宽 - 18 - 500。
    /// 卡片内可用宽再扣边框 2 与左右内边距 52；三列均分（间距 12）后按封面原生比例 460:215 反推高度，文字随列宽小幅放大。
    /// </summary>
    private void UpdateResponsiveMetrics(int mode, double layoutWidth)
    {
        double cover = 80, title = 14, badge = 10.5, date = 11.5, quickRow = 46;
        if (mode == LayoutExpanded)
        {
            double leftWidth = Math.Max(0, layoutWidth - ExpandedColumnSpacing - ExpandedRightRail);
            double recentInner = Math.Max(0, leftWidth - 54);
            double itemWidth = Math.Max(0, (recentInner - 24) / 3);
            if (itemWidth > 0)
            {
                double scale = itemWidth / 160.0;
                cover = Math.Clamp(Math.Round(itemWidth / (460.0 / 215.0)), 80, 160);
                title = Math.Clamp(14 + (scale - 1) * 4.5, 14, 19);
                badge = Math.Clamp(10.5 + (scale - 1) * 2.2, 10.5, 12.5);
                date = Math.Clamp(11.5 + (scale - 1) * 2.2, 11.5, 13.5);
                quickRow = Math.Clamp(58 + (scale - 1) * 15, 58, 74);
            }
        }

        bool changed = cover != _recentCoverHeight || title != _recentTitleFont || badge != _recentBadgeFont
                       || date != _recentDateFont || quickRow != _quickRowHeight;
        if (!changed) return;

        _recentCoverHeight = cover;
        _recentTitleFont = title;
        _recentBadgeFont = badge;
        _recentDateFont = date;
        _quickRowHeight = quickRow;
        ApplyRecentMetricsToItems();
    }

    private void ApplyRecentMetricsToItems()
    {
        foreach (var game in VM.RecentGames)
        {
            game.CoverHeight = _recentCoverHeight;
            game.TitleFontSize = _recentTitleFont;
            game.BadgeFontSize = _recentBadgeFont;
            game.DateFontSize = _recentDateFont;
        }
    }

    /// <summary>按模式设置卡片留白、字号与可见的辅助说明。每次都会写全，保证最大化 ↔ 还原后所有被改过的属性都回到对应档位。</summary>
    private void ApplyCardVisuals(int mode, double layoutWidth)
    {
        if (mode == LayoutExpanded)
        {
            // 运行状态：更宽的留白、更大的标题与按钮；三项事实从竖排改为横排以平衡展开后的宽度
            StatusCard.Padding = new Thickness(42);
            StatusTitle.FontSize = 34;
            StatusPrimaryButton.Height = 50;
            StatusPrimaryButton.MinWidth = 156;
            StatusPrimaryButton.Padding = new Thickness(22, 0, 22, 0);
            StatusPrimaryButton.Margin = new Thickness(0, 24, 0, 0);
            StatusPrimaryButton.CornerRadius = new CornerRadius(10);
            StatusPrimaryIcon.FontSize = 17;
            StatusPrimaryText.FontSize = 16.5;
            StatusDescriptionText.FontSize = 16;
            StatusDescriptionText.LineHeight = 26;
            StatusDescriptionText.Margin = new Thickness(0, 10, 0, 0);
            StatusPathRow.Margin = new Thickness(0, 18, 0, 0);
            StatusFactsPanel.Padding = new Thickness(32, 10, 0, 10);
            StatusFactsStack.Orientation = Orientation.Horizontal;
            StatusFactsStack.Spacing = 40;
            StatusFactsStack.MinWidth = 0;
            FactSteamLabel.FontSize = 13;
            FactKernelLabel.FontSize = 13;
            FactVersionLabel.FontSize = 13;
            FactSteamValue.FontSize = 19;
            FactKernelValue.FontSize = 19;
            FactVersionValue.FontSize = 19;

            // 游戏库摘要：放大数字与标题，保持左对齐的编辑感
            LibraryCard.Padding = new Thickness(34, 32, 34, 30);
            LibraryTitle.FontSize = 19;
            LibraryIcon.FontSize = 24;
            LibraryCountText.FontSize = 72;
            LibraryUnit.FontSize = 16;
            LibraryUnit.Margin = new Thickness(10, 0, 0, 14);
            LibrarySummaryText.FontSize = 15;

            // 最近更新：外卡留白与标题放大；封面/名称/徽标/日期的数值由模型属性驱动
            RecentCard.Padding = new Thickness(28, 28, 28, 24);
            RecentTitle.FontSize = 19;
            RecentBody.Margin = new Thickness(0, 20, 0, 0);

            // 快捷操作：展开时右栏 500 较宽，显示一行灰色功能说明；行高随左栏封面尺寸同步放大
            QuickCard.Padding = new Thickness(18, 26, 18, 22);
            QuickTitle.FontSize = 18;
            QuickTitle.Margin = new Thickness(14, 0, 0, 14);
            QuickLibraryButton.Height = _quickRowHeight;
            QuickAchievementButton.Height = _quickRowHeight;
            QuickTrainerButton.Height = _quickRowHeight;
            QuickOnlineButton.Height = _quickRowHeight;
            QuickLibraryButton.Padding = new Thickness(10, 0, 10, 0);
            QuickAchievementButton.Padding = new Thickness(10, 0, 10, 0);
            QuickTrainerButton.Padding = new Thickness(10, 0, 10, 0);
            QuickOnlineButton.Padding = new Thickness(10, 0, 10, 0);
            QuickLibraryButton.CornerRadius = new CornerRadius(10);
            QuickAchievementButton.CornerRadius = new CornerRadius(10);
            QuickTrainerButton.CornerRadius = new CornerRadius(10);
            QuickOnlineButton.CornerRadius = new CornerRadius(10);
            QuickLibraryIcon.FontSize = 19;
            QuickAchievementIcon.FontSize = 19;
            QuickTrainerIcon.FontSize = 19;
            QuickOnlineIcon.FontSize = 19;
            QuickLibraryTitle.FontSize = 16.5;
            QuickAchievementTitle.FontSize = 16.5;
            QuickTrainerTitle.FontSize = 16.5;
            QuickOnlineTitle.FontSize = 16.5;
            QuickLibraryDesc.Visibility = Visibility.Visible;
            QuickAchievementDesc.Visibility = Visibility.Visible;
            QuickTrainerDesc.Visibility = Visibility.Visible;
            QuickOnlineDesc.Visibility = Visibility.Visible;
            QuickLibraryDesc.FontSize = 13;
            QuickAchievementDesc.FontSize = 13;
            QuickTrainerDesc.FontSize = 13;
            QuickOnlineDesc.FontSize = 13;
            QuickTrainerMeta.FontSize = 14;
            QuickSeparator1.Margin = new Thickness(40, 0, 10, 0);
            QuickSeparator2.Margin = new Thickness(40, 0, 10, 0);
            QuickSeparator3.Margin = new Thickness(40, 0, 10, 0);
            return;
        }

        // ---------- 常规 / 紧凑：复位为紧凑列表尺寸 ----------
        bool tight = layoutWidth < 360;
        StatusCard.Padding = tight ? new Thickness(16) : new Thickness(24);
        StatusTitle.FontSize = tight ? 22 : 27;
        StatusPrimaryButton.Height = 38;
        StatusPrimaryButton.MinWidth = 120;
        StatusPrimaryButton.Padding = new Thickness(16, 0, 16, 0);
        StatusPrimaryButton.Margin = new Thickness(0, 16, 0, 0);
        StatusPrimaryButton.CornerRadius = new CornerRadius(8);
        StatusPrimaryIcon.FontSize = 14;
        StatusPrimaryText.FontSize = 13.5;
        StatusDescriptionText.FontSize = 13.5;
        StatusDescriptionText.LineHeight = 21;
        StatusDescriptionText.Margin = new Thickness(0, 5, 0, 0);
        StatusPathRow.Margin = new Thickness(0, 12, 0, 0);
        StatusFactsPanel.Padding = new Thickness(22, 2, 0, 2);
        StatusFactsStack.Orientation = Orientation.Vertical;
        StatusFactsStack.Spacing = 11;
        StatusFactsStack.MinWidth = 106;
        FactSteamLabel.FontSize = 11.5;
        FactKernelLabel.FontSize = 11.5;
        FactVersionLabel.FontSize = 11.5;
        FactSteamValue.FontSize = 14.5;
        FactKernelValue.FontSize = 14.5;
        FactVersionValue.FontSize = 14.5;

        LibraryCard.Padding = new Thickness(22, 17, 22, 16);
        LibraryTitle.FontSize = 15;
        LibraryIcon.FontSize = 18;
        LibraryCountText.FontSize = 48;
        LibraryUnit.FontSize = 13;
        LibraryUnit.Margin = new Thickness(7, 0, 0, 9);
        LibrarySummaryText.FontSize = 12;

        RecentCard.Padding = new Thickness(20, 18, 20, 16);
        RecentTitle.FontSize = 15;
        RecentBody.Margin = new Thickness(0, 12, 0, 0);

        QuickCard.Padding = new Thickness(10, 16, 10, 12);
        QuickTitle.FontSize = 15;
        QuickTitle.Margin = new Thickness(9, 0, 0, 11);
        QuickLibraryButton.Height = _quickRowHeight;
        QuickAchievementButton.Height = _quickRowHeight;
        QuickTrainerButton.Height = _quickRowHeight;
        QuickOnlineButton.Height = _quickRowHeight;
        QuickLibraryButton.Padding = new Thickness(8, 0, 8, 0);
        QuickAchievementButton.Padding = new Thickness(8, 0, 8, 0);
        QuickTrainerButton.Padding = new Thickness(8, 0, 8, 0);
        QuickOnlineButton.Padding = new Thickness(8, 0, 8, 0);
        QuickLibraryButton.CornerRadius = new CornerRadius(8);
        QuickAchievementButton.CornerRadius = new CornerRadius(8);
        QuickTrainerButton.CornerRadius = new CornerRadius(8);
        QuickOnlineButton.CornerRadius = new CornerRadius(8);
        QuickLibraryIcon.FontSize = 16;
        QuickAchievementIcon.FontSize = 16;
        QuickTrainerIcon.FontSize = 16;
        QuickOnlineIcon.FontSize = 16;
        QuickLibraryTitle.FontSize = 13.5;
        QuickAchievementTitle.FontSize = 13.5;
        QuickTrainerTitle.FontSize = 13.5;
        QuickOnlineTitle.FontSize = 13.5;
        QuickLibraryDesc.Visibility = Visibility.Collapsed;
        QuickAchievementDesc.Visibility = Visibility.Collapsed;
        QuickTrainerDesc.Visibility = Visibility.Collapsed;
        QuickOnlineDesc.Visibility = Visibility.Collapsed;
        QuickTrainerMeta.FontSize = 11.5;
        QuickSeparator1.Margin = new Thickness(34, 0, 8, 0);
        QuickSeparator2.Margin = new Thickness(34, 0, 8, 0);
        QuickSeparator3.Margin = new Thickness(34, 0, 8, 0);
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

        if (FindNavigationItem(nav.MenuItems, tag) is { } item)
        {
            nav.SelectedItem = item;
            return;
        }
        if (FindNavigationItem(nav.FooterMenuItems, tag) is { } footerItem)
        {
            nav.SelectedItem = footerItem;
        }
    }

    /// <summary>找到叶子导航项；子项在折叠分组里时先展开父项，保证选中项可见。</summary>
    private static NavigationViewItem? FindNavigationItem(IEnumerable<object> items, string tag)
    {
        foreach (var item in items.OfType<NavigationViewItem>())
        {
            if (item.Tag?.ToString() == tag) return item;
            if (FindNavigationItem(item.MenuItems, tag) is { } nested)
            {
                item.IsExpanded = true;
                return nested;
            }
        }
        return null;
    }
}
