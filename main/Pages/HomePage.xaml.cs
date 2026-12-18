using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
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
    private int? _statColumns;
    private double _recentCardWidth;
    private bool _inResponsiveLayout;

    /// <summary>无参构造：Frame.Navigate 需要它；VM 走 DI 单例，与 MainWindow.OnClosed 停轮询用的是同一份。</summary>
    public HomePage() : this(App.Services.GetRequiredService<HomeViewModel>()) { }

    public HomePage(HomeViewModel vm)
    {
        this.InitializeComponent();
        VM = vm;
        this.DataContext = VM;

        // 页眉品牌图标：与「关于」弹窗同一份随包资源，必须走流式解码到 BitmapImage
        _ = LoadHeaderLogoAsync();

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

    /// <summary>状态点与主卡右侧徽记着色。主卡在两套应用主题下都是深色底，所以这里用固定的亮色，不跟主题画刷反转。</summary>
    private void ApplyStatusVisual(string tone)
    {
        (string dot, string glyph, string glyphText) = tone switch
        {
            "caution" => ("#FFFBBF24", "#FFFDE68A", "\uE7BA"),
            "error" => ("#FFF87171", "#FFFFC7C7", "\uE7BA"),
            _ => ("#FF5EEAD4", "#FFD1FAE5", "\uE73E"),
        };

        StatusDot.Fill = BrushFromHex(dot);
        HeroStatusGlyph.Foreground = BrushFromHex(glyph);
        HeroStatusGlyph.Glyph = glyphText;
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

    private async Task LoadHeaderLogoAsync()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "logo-512.png");
            if (!File.Exists(path))
            {
                LogService.Diag($"主页：图标缺失（{path}）");
                return;
            }

            var bytes = await File.ReadAllBytesAsync(path);
            var bitmap = new BitmapImage();
            using var stream = new MemoryStream(bytes);   // 必须活到 SetSourceAsync 完成
            await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
            HeaderLogo.Source = bitmap;
        }
        catch (Exception ex)
        {
            LogService.Diag($"主页：图标加载失败 {ex.GetType().Name}：{ex.Message}");
        }
    }

    // ==================== 响应式排版 ====================

    private void HomePage_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyResponsiveLayout(ActualWidth);

    /// <summary>
    /// 按页面实际宽度（不是窗口宽度：侧栏可拖到 150–600，页面可能很窄）重排，只改布局属性、不重扫数据：
    /// - 页面 &lt; 880：页边距收紧，快捷操作移到最近更新下方、两者占满整行；窗口 &lt; 400 再收一次边距；
    /// - 内容 &lt; 700：收起主卡右侧装饰徽记；&lt; 360 主卡四边内边距收到 16 并缩小标题；&lt; 320 两枚按钮改上下排；
    /// - 页眉：&lt; 400 使用说明只留图标并保留 Tooltip / 无障碍名；&lt; 300 只留「OSTGUI」标题；&lt; 220 隐藏说明按钮；
    /// - 统计卡：内容 ≥ 650 四列，≥ 380 两列（2×2），更窄单列。
    /// 这些极端宽度只保证可读可用，不改变宽屏下的完整视觉。
    /// </summary>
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

    private void ApplyResponsiveLayoutCore(double pageWidth)
    {
        // 页面有竖向滚动条时，真正可排版的宽度是 ScrollViewer 的视口宽度，比 Page.ActualWidth 少一条滚动条。
        // 之前直接用 Page.ActualWidth 会在极窄页面高估十几像素，导致按钮 / 最近更新卡按偏宽的尺寸排版后被视口裁掉右边缘。
        double available = HomeScroll.ViewportWidth;
        if (double.IsNaN(available) || available <= 0 || available > pageWidth) available = pageWidth;

        bool compact = available < 880;
        double horizontal = available < 400 ? 16 : compact ? 24 : 40;
        var margin = new Thickness(horizontal, compact ? 20 : 24, horizontal, 20);
        if (!PageHost.Margin.Equals(margin)) PageHost.Margin = margin;

        double contentWidth = available - horizontal * 2;
        if (contentWidth > 920) contentWidth = 920;   // 与 ContentRoot.MaxWidth 对齐

        bool showHeroArt = contentWidth >= 700;
        HeroArt.Visibility = showHeroArt ? Visibility.Visible : Visibility.Collapsed;
        // 徽记收起后 Auto 列宽为 0，但 Grid.ColumnSpacing 仍会扣掉 10：极窄时按钮会被这 10 像素的隐形列距裁掉右边缘
        HeroInnerGrid.ColumnSpacing = showHeroArt ? 10 : 0;

        // 页眉：侧栏拉宽后优先保住品牌标题与入口的可点面积，再逐步收起说明文字与图标
        bool fullHeader = contentWidth >= 300;
        HeaderLogo.Visibility = fullHeader ? Visibility.Visible : Visibility.Collapsed;
        HeaderSubtitle.Visibility = fullHeader ? Visibility.Visible : Visibility.Collapsed;
        BrandStack.Spacing = fullHeader ? 14 : 0;
        HeaderTitle.FontSize = fullHeader ? 30 : contentWidth >= 220 ? 22 : 20;
        bool helpWithText = contentWidth >= 400;
        HeaderHelpText.Visibility = helpWithText ? Visibility.Visible : Visibility.Collapsed;
        HeaderHelpButton.Padding = helpWithText ? new Thickness(14, 8, 14, 8) : new Thickness(9, 8, 9, 8);
        HeaderHelpButton.Visibility = contentWidth >= 220 ? Visibility.Visible : Visibility.Collapsed;
        HeaderGrid.ColumnSpacing = helpWithText ? 16 : 10;

        // 主卡：极窄页面收紧留白；按钮一行放不下时改上下排
        bool tightHero = contentWidth < 360;
        // 极窄内边距 16：内容宽最小时仍要容得下上下排的 MinWidth 120 按钮，否则按钮圆角会被父级裁成直角
        HeroCard.Padding = tightHero ? new Thickness(16) : new Thickness(26, 18, 18, 18);
        HeroHeadline.FontSize = tightHero ? 24 : 28;
        HeroHeadline.LineHeight = tightHero ? 31 : 35;
        HeroActions.Orientation = contentWidth < 320 ? Orientation.Vertical : Orientation.Horizontal;

        if (_compactLayout != compact)
        {
            _compactLayout = compact;
            if (compact)
            {
                Grid.SetRow(QuickPanel, 1);
                Grid.SetColumn(QuickPanel, 0);
                Grid.SetColumnSpan(QuickPanel, 2);
                Grid.SetColumnSpan(RecentPanel, 2);
                LowerGrid.RowSpacing = 20;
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

        int statColumns = contentWidth >= 650 ? 4 : contentWidth >= 380 ? 2 : 1;
        if (_statColumns != statColumns)
        {
            _statColumns = statColumns;
            int rows = statColumns == 4 ? 1 : statColumns == 2 ? 2 : 4;
            // 单列需要 4 行，2×2 需要 2 行，四列只需 1 行：行定义随列数增删，空行不占 RowSpacing
            StatsGrid.RowDefinitions.Clear();
            for (int r = 0; r < rows; r++)
                StatsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var cards = new[] { StatSteamCard, StatKernelCard, StatLibraryCard, StatTrainerCard };
            for (int i = 0; i < cards.Length; i++)
            {
                Grid.SetRow(cards[i], statColumns switch { 4 => 0, 2 => i / 2, _ => i });
                Grid.SetColumn(cards[i], statColumns switch { 4 => i, 2 => (i % 2) * 2, _ => 0 });
                Grid.SetColumnSpan(cards[i], statColumns switch { 4 => 1, 2 => 2, _ => 4 });
            }
            StatsGrid.RowSpacing = rows == 1 ? 0 : 14;
        }
    }

    // ==================== 最近更新卡宽 ====================

    private const double RecentCardSpacing = 12;
    private const double RecentMinCardWidth = 150;

    /// <summary>
    /// 最近更新用 UniformGridLayout.Fill 自动分列，但它在页面极窄（可用宽 &lt; 一列的最小宽）时
    /// 会按卡片内容的期望宽度撑破容器；这里按 ItemsRepeater 同一套规则算出列数与实际卡宽，
    /// 显式写到每张卡上（默认宽屏无感，只在窄页面兜住右边缘不溢出）。
    /// </summary>
    private void RecentPanel_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateRecentCardWidths(e.NewSize.Width);

    private void RecentRepeater_ElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        if (_recentCardWidth <= 0 && RecentPanel.ActualWidth > 0)
            UpdateRecentCardWidths(RecentPanel.ActualWidth);
        if (_recentCardWidth > 0 && args.Element is FrameworkElement card)
            card.Width = _recentCardWidth;
    }

    private void UpdateRecentCardWidths(double available)
    {
        if (double.IsNaN(available) || available <= 0) return;
        int columns = Math.Clamp((int)Math.Floor((available + RecentCardSpacing) / (RecentMinCardWidth + RecentCardSpacing)), 1, 3);
        double width = (available - (columns - 1) * RecentCardSpacing) / columns;
        if (width <= 0) return;
        _recentCardWidth = width;

        for (int i = 0; i < VM.RecentGames.Count; i++)
        {
            if (RecentRepeater.TryGetElement(i) is FrameworkElement card)
                card.Width = width;
        }
    }

    // ==================== 点击入口 ====================

    /// <summary>主卡强调按钮按状态分流：就绪去搜索入库，未就绪先打开安装说明。</summary>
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
