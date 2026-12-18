using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using OSTGUI.Models;
using OSTGUI.Services;
using OSTGUI.ViewModels;
using Windows.Storage.Pickers;
using Windows.ApplicationModel.DataTransfer;
using Microsoft.Extensions.DependencyInjection;


namespace OSTGUI.Pages;

public sealed partial class SettingsPage : Page
{
    public SettingsViewModel VM { get; }

    /// <summary>无参构造：`Frame.Navigate` 需要它</summary>
    public SettingsPage() : this(App.Services.GetRequiredService<MainViewModel>().SettingsVM) { }

    public SettingsPage(SettingsViewModel vm)
    {
        this.InitializeComponent();
        VM = vm;
        this.DataContext = VM;

        // 设置分类只做滚动定位：默认高亮「常规」，初始偏移为 0
        SetCategorySelection(0);

        // 日志栏刷新的节流表（100ms = 最多 10 次/秒 ✗）：在 UI 线程上建 ✓，有变化才启动、刷完就停 ✓。
        // ⚠️ 必须建在下面两个 lambda **之前**：那两处会读它（字段是非空 readonly ✓，
        //    编译器对"lambda 先建、字段后赋"会报 CS8602 可能空引用）
        _logRefreshTimer = DispatcherQueue.CreateTimer();
        _logRefreshTimer.Interval = TimeSpan.FromMilliseconds(100);
        _logRefreshTimer.IsRepeating = true;
        _logRefreshTimer.Tick += (_, _) => FlushLogsText();

        // 拖动窗口期间不逐帧改栏宽：停手 100ms 后再按最终宽度收敛一次，避免每帧两次布局
        _resizeSettleTimer = DispatcherQueue.CreateTimer();
        _resizeSettleTimer.Interval = TimeSpan.FromMilliseconds(100);
        _resizeSettleTimer.IsRepeating = false;
        _resizeSettleTimer.Tick += (_, _) =>
        {
            _resizeSettleTimer.Stop();
            if (_inSizeMove) return;
            ApplyResponsiveLayout(_pendingRootWidth);
            SettingsRoot.UpdateLayout();
            UpdateActiveCategoryFromScroll();
        };

        // ── 页面级订阅一律走 Loaded/Unloaded 成对（2026-09-27）──────────────────────────
        // 这几个事件源是**单例/静态**的（`LogService.Logs` 是静态集合、VM 是单例）✗：
        // 在构造函数里订阅 = 静态对象把**页面实例**永久钉住 ✗（页面再也回收不掉 ✓）。
        // 而页面被 Frame 缓存（`NavigationCacheMode="Enabled"`）会**反复 Loaded** ✗
        // → 必须"先 -= 再 +="，否则每进一次页面就多订一份 ✓
        Loaded += (s, e) =>
        {
            VM.ThemeChanged -= OnThemeChanged;
            VM.ThemeChanged += OnThemeChanged;
            VM.BackdropChanged -= OnBackdropChanged;
            VM.BackdropChanged += OnBackdropChanged;
            if (App.MainWindow is MainWindow mainWindow)
            {
                mainWindow.WindowSizeMoveStarted -= OnWindowSizeMoveStarted;
                mainWindow.WindowSizeMoveStarted += OnWindowSizeMoveStarted;
                mainWindow.WindowSizeMoveEnded -= OnWindowSizeMoveEnded;
                mainWindow.WindowSizeMoveEnded += OnWindowSizeMoveEnded;
            }
            // 监听日志变更，自动更新 LogsText 并滚动到底部。
            // 必须全面防御：LogService.AddLog 可能来自任意线程（经 DispatcherQueue 封送），
            // 本处理器抛出的异常会反向炸进日志调用方，掩盖真实错误
            LogService.Logs.CollectionChanged -= OnLogsChanged;
            LogService.Logs.CollectionChanged += OnLogsChanged;

            // 每次进入页面同步一次当前日志：仅在无新日志事件时，日志栏不依赖事件也有内容
            VM.LogsText = LogService.GetText();
            VM.RefreshSudamaCacheAge();
            VM.RefreshPaths();
            VM.RefreshDenuvoModeFromKernel();
            VM.RefreshPresenceFromKernel();
            VM.RefreshManifestLuaStateQuiet();   // 只读回显 manifest.lua 状态，不写盘
        };

        Unloaded += (s, e) =>
        {
            VM.ThemeChanged -= OnThemeChanged;
            VM.BackdropChanged -= OnBackdropChanged;
            LogService.Logs.CollectionChanged -= OnLogsChanged;
            _logRefreshTimer.Stop();     // 离开页面就不再重算日志栏（重算代价固定，但没必要付 ✗）
            _resizeSettleTimer.Stop();
            if (App.MainWindow is MainWindow mainWindow)
            {
                mainWindow.WindowSizeMoveStarted -= OnWindowSizeMoveStarted;
                mainWindow.WindowSizeMoveEnded -= OnWindowSizeMoveEnded;
            }
            _inSizeMove = false;
            if (_resizePreviewActive)
            {
                _resizePreviewActive = false;
                ResizeSkeleton.Visibility = Visibility.Collapsed;
                SettingsScroll.Visibility = Visibility.Visible;
            }
        };
    }

    /// <summary>
    /// 日志栏刷新表（见构造里的说明）
    /// </summary>
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _logRefreshTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _resizeSettleTimer;

    /// <summary>有未刷新的日志变更（跨线程只写这个 bool ✓ 有意的良性竞态：最差多排一次 UI 回调）</summary>
    private volatile bool _logDirty;

    // === 设置分类导航 ===

    /// <summary>页面可用宽度低于此值时收起左侧分类栏，改用顶部分类下拉（避免右侧设置项被挤窄）。</summary>
    private const double CompactLayoutThreshold = 860;
    private const int CategoryCount = 4;

    // 宽布局的栏宽比例：内容区 : 导航栏 ≈ φ² : 1（约 2.618 : 1），夹在 208–300 之间。
    // 页面越宽栏越宽，但不让短标签的导航占掉过多内容空间。
    private const double RailGap = 28;
    private const double MinRailWidth = 208;
    private const double MaxRailWidth = 300;
    private const double GoldenRatioSquared = 2.618033988749895;

    private bool _compactLayout;
    private bool _syncingCategory;
    private int _programmaticScrollIndex = -1;
    private bool _searchNoResults;
    private bool _suppressSearchTextChanged;
    private double _pendingRootWidth;
    private bool _hasAppliedResponsiveLayout;
    private bool _inSizeMove;
    private bool _resizePreviewActive;

    // 荧光笔黄底 + 深色字：深/浅主题下都清晰，且与强调色区分
    private static readonly SolidColorBrush SearchHighlightBackground = new(Windows.UI.Color.FromArgb(255, 255, 228, 92));
    private static readonly SolidColorBrush SearchHighlightForeground = new(Windows.UI.Color.FromArgb(255, 32, 26, 0));

    private void OnWindowSizeMoveStarted(object? sender, EventArgs e)
    {
        _inSizeMove = true;
        _resizeSettleTimer.Stop();
    }

    private void OnWindowSizeMoveEnded(object? sender, EventArgs e)
    {
        _inSizeMove = false;
        if (!_resizePreviewActive) return;

        _resizePreviewActive = false;
        ResizeSkeleton.Visibility = Visibility.Collapsed;
        SettingsScroll.Visibility = Visibility.Visible;
        ApplyResponsiveLayout(_pendingRootWidth);
        SettingsRoot.UpdateLayout();
        UpdateActiveCategoryFromScroll();
    }

    private void OnPageSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width <= 0) return;
        _pendingRootWidth = e.NewSize.Width;

        // 首次布局立即按当前页面宽度算一次；之后窗口拖动/缩放只记录目标宽度，
        // 等停手 100ms 再一次性更新栏宽和紧凑状态（逐帧改 GridLength 会多触发一轮整页布局）
        if (!_hasAppliedResponsiveLayout)
        {
            _hasAppliedResponsiveLayout = true;
            ApplyResponsiveLayout(_pendingRootWidth);
            return;
        }

        // 交互式拖动窗口边框：内容区换成三块轻量骨架，只让骨架随窗口重排，
        // 避免整页卡片的换行文字逐帧重排；松手（WM_EXITSIZEMOVE）后立即恢复真实内容。
        if (_inSizeMove)
        {
            if (!_resizePreviewActive)
            {
                _resizePreviewActive = true;
                _resizeSettleTimer.Stop();
                SettingsScroll.Visibility = Visibility.Collapsed;
                ResizeSkeleton.Visibility = Visibility.Visible;
            }
            ApplyResponsiveLayout(_pendingRootWidth);
            return;
        }

        if (_resizeSettleTimer is null) { ApplyResponsiveLayout(_pendingRootWidth); return; }
        _resizeSettleTimer.Stop();
        _resizeSettleTimer.Start();
    }

    /// <summary>把响应式布局落到控件：导航栏宽、栏间距、宽/窄模式切换。值没变就不碰属性，避免无谓失效。</summary>
    private void ApplyResponsiveLayout(double rootWidth)
    {
        if (rootWidth <= 0) return;
        var compact = rootWidth < CompactLayoutThreshold;
        var railWidth = compact ? 0 : ComputeRailWidth(rootWidth);
        var spacing = compact ? 0 : RailGap;

        if (Math.Abs(RailColumn.Width.Value - railWidth) > 0.01) RailColumn.Width = new GridLength(railWidth);
        if (Math.Abs(BodyGrid.ColumnSpacing - spacing) > 0.01) BodyGrid.ColumnSpacing = spacing;

        if (compact != _compactLayout)
        {
            _compactLayout = compact;
            CategoryRail.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            CategoryCombo.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>按页面实际宽度算导航栏宽（内容:导航 ≈ 2.618:1）；页面左右 Padding 共 80 不参与分配。</summary>
    private static double ComputeRailWidth(double rootWidth)
    {
        var bodyWidth = Math.Max(0, rootWidth - 80);
        var preferred = (bodyWidth - RailGap) / (1 + GoldenRatioSquared);
        return Math.Round(Math.Clamp(preferred, MinRailWidth, MaxRailWidth));
    }

    private void OnCategorySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingCategory) return;
        var index = CategoryRail.SelectedIndex;
        if (_searchNoResults) { ClearSearchAndNavigate(index); return; }
        NavigateToCategory(index);
    }

    private void OnCategoryComboSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingCategory) return;
        var index = CategoryCombo.SelectedIndex;
        if (_searchNoResults) { ClearSearchAndNavigate(index); return; }
        NavigateToCategory(index);
    }

    /// <summary>无结果时点击分类：先清空搜索恢复全部设置，再跳到所点的分类。</summary>
    private void ClearSearchAndNavigate(int index)
    {
        SetSearchQuery(string.Empty);
        NavigateToCategory(index);
    }

    /// <summary>点击分类：同步两个入口并平滑滚到对应分区顶部（导航只做定位，内容一滚到底）。</summary>
    private void NavigateToCategory(int index)
    {
        if (index < 0) index = 0;
        if (index >= CategoryCount) index = CategoryCount - 1;
        var section = GetSection(index);
        if (section is null || section.Visibility != Visibility.Visible) return;
        SetCategorySelection(index);
        ScrollToSection(index);
    }

    private void SetCategorySelection(int index)
    {
        _syncingCategory = true;
        try
        {
            if (CategoryRail.SelectedIndex != index) CategoryRail.SelectedIndex = index;
            if (CategoryCombo.SelectedIndex != index) CategoryCombo.SelectedIndex = index;
        }
        finally
        {
            _syncingCategory = false;
        }
    }

    private FrameworkElement? GetSection(int index) => index switch
    {
        0 => PaneGeneral,
        1 => PaneAppearance,
        2 => PaneGame,
        3 => PaneOther,
        _ => null,
    };

    private void ScrollToSection(int index)
    {
        if (!IsLoaded || SettingsScroll.XamlRoot is null) return;
        var section = GetSection(index);
        if (section is null || section.Visibility != Visibility.Visible) return;

        var y = section.TransformToVisual(PaneHost).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
        _programmaticScrollIndex = index;
        SettingsScroll.ChangeView(null, Math.Max(0, y), null, false);   // 平滑滚动，不用瞬跳
    }

    /// <summary>滚动时反向更新导航高亮；程序化平滑滚动的中间帧不抢选中项。</summary>
    private void OnSettingsViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        // 拖动窗口时滚动条会随视口变化反复触发 ViewChanged；等缩放收敛后再更新高亮
        if (_resizeSettleTimer?.IsRunning == true) return;

        if (_programmaticScrollIndex >= 0)
        {
            if (e.IsIntermediate) return;
            _programmaticScrollIndex = -1;
        }
        UpdateActiveCategoryFromScroll();
    }

    private void UpdateActiveCategoryFromScroll()
    {
        if (PaneHost.ActualHeight <= 0) return;

        var offset = SettingsScroll.VerticalOffset;
        var active = -1;
        var lastVisible = -1;
        for (var i = 0; i < CategoryCount; i++)
        {
            var section = GetSection(i);
            if (section is null || section.Visibility != Visibility.Visible) continue;
            lastVisible = i;
            if (active < 0) active = i;
            var top = section.TransformToVisual(PaneHost).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
            if (top <= offset + 24) active = i;
        }
        if (active < 0) return;   // 搜索无结果：所有分区都收起，不需要更新选中项

        // 页面到底时最后一类可能永远到不了顶部，直接归到最后一类
        if (SettingsScroll.ScrollableHeight > 0
            && offset >= SettingsScroll.ScrollableHeight - 1.5)
            active = lastVisible;

        SetCategorySelection(active);
    }

    // === 设置项搜索（实时过滤卡片 + 关键字荧光笔高亮） ===

    private ListViewItem? GetRailItem(int index) => index switch
    {
        0 => RailGeneral,
        1 => RailAppearance,
        2 => RailGame,
        3 => RailOther,
        _ => null,
    };

    private ComboBoxItem? GetComboItem(int index) => index switch
    {
        0 => ComboGeneral,
        1 => ComboAppearance,
        2 => ComboGame,
        3 => ComboOther,
        _ => null,
    };

    private void OnSettingsSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (_suppressSearchTextChanged) return;
        ApplySearchFilter(sender.Text);
    }

    /// <summary>程序化改搜索词：置抑制标记避免 TextChanged 再跑一遍，然后统一过滤。</summary>
    private void SetSearchQuery(string text)
    {
        _suppressSearchTextChanged = true;
        try
        {
            if (SettingsSearchBox.Text != text) SettingsSearchBox.Text = text;
        }
        finally
        {
            _suppressSearchTextChanged = false;
        }
        ApplySearchFilter(text);
    }

    private void ClearSettingsSearch_Click(object sender, RoutedEventArgs e)
    {
        SetSearchQuery(string.Empty);
        SettingsSearchBox.Focus(FocusState.Programmatic);
    }

    private void SearchSuggestion_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string keyword }) return;
        SetSearchQuery(keyword);
        SettingsSearchBox.Focus(FocusState.Programmatic);
    }

    /// <summary>按空白拆分关键词（全部命中才算匹配）；无关键词恢复全部设置并清掉高亮。</summary>
    private void ApplySearchFilter(string? query)
    {
        if (!IsLoaded) return;

        var trimmedQuery = (query ?? string.Empty).Trim();
        var tokens = trimmedQuery
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var filtering = tokens.Length > 0;
        var visibleCards = 0;
        var sectionMatches = new bool[CategoryCount];

        for (var i = 0; i < CategoryCount; i++)
        {
            var section = GetSection(i);
            if (section is null) continue;

            var sectionHasMatch = false;
            if (section is Panel panel)
            {
                foreach (var child in panel.Children)
                {
                    if (child is not Border card) continue;

                    var texts = CollectTaggedTexts(card);
                    var haystack = string.Join("\n", texts.Select(t => t.Text ?? string.Empty));
                    var matched = !filtering || tokens.All(tok => haystack.Contains(tok, StringComparison.OrdinalIgnoreCase));

                    card.Visibility = matched ? Visibility.Visible : Visibility.Collapsed;
                    if (matched)
                    {
                        sectionHasMatch = true;
                        visibleCards++;
                    }

                    foreach (var tb in texts)
                    {
                        tb.TextHighlighters.Clear();
                        if (filtering && matched) AddSearchHighlighters(tb, tokens);
                    }
                }
            }
            sectionMatches[i] = sectionHasMatch;
        }

        var hasResults = visibleCards > 0 || !filtering;
        var firstVisibleSection = -1;
        for (var i = 0; i < CategoryCount; i++)
        {
            var section = GetSection(i);
            if (section is null) continue;

            var showSection = hasResults && sectionMatches[i];
            section.Visibility = showSection ? Visibility.Visible : Visibility.Collapsed;

            // 无结果时保留全部分类入口（点击会清除搜索并跳转），只收起内容分区；
            // 有结果时只显示有命中的分类，避免点到空分区。
            var showNav = !filtering || !hasResults || sectionMatches[i];
            var railItem = GetRailItem(i);
            if (railItem is not null) railItem.Visibility = showNav ? Visibility.Visible : Visibility.Collapsed;
            var comboItem = GetComboItem(i);
            if (comboItem is not null) comboItem.Visibility = showNav ? Visibility.Visible : Visibility.Collapsed;

            if (showSection && firstVisibleSection < 0) firstVisibleSection = i;
        }

        _searchNoResults = filtering && !hasResults;

        SearchEmptyState.Visibility = _searchNoResults ? Visibility.Visible : Visibility.Collapsed;
        if (_searchNoResults)
        {
            var shown = trimmedQuery.Length > 24 ? trimmedQuery[..24] + "…" : trimmedQuery;
            SearchEmptyDetailText.Text = $"没有包含「{shown}」的设置项。请检查关键词，或试试下面的常用词。";
        }
        SearchSummaryText.Visibility = filtering ? Visibility.Visible : Visibility.Collapsed;
        SearchSummaryText.Text = !filtering ? string.Empty : (hasResults ? $"{visibleCards} 个结果" : "无匹配");

        CategoryRail.IsEnabled = true;
        CategoryCombo.IsEnabled = true;

        // 卡片/分区刚改过可见性，先强制更新布局：否则紧接着读到的分区坐标还是折叠前的旧值，
        // 会把第一个结果滚到视口外（实测搜 mhub 时卡片标题被顶掉）
        PaneHost.UpdateLayout();

        if (!filtering)
        {
            UpdateActiveCategoryFromScroll();
            return;
        }

        if (!hasResults)
        {
            // 没有任何命中：清掉选中态，右侧显示空状态卡片；左栏保持可见
            SetCategorySelection(-1);
            return;
        }

        // 结果按分类顺序排列，第一个有结果的分类就在顶部；定位到它并同步高亮
        NavigateToCategory(firstVisibleSection);
    }

    /// <summary>收集卡片内带 Tag=search 的文字（含 DataTemplate 里的动态名称/说明）。</summary>
    private static List<TextBlock> CollectTaggedTexts(DependencyObject root)
    {
        var result = new List<TextBlock>();
        CollectTaggedTextsCore(root, result);
        return result;
    }

    private static void CollectTaggedTextsCore(DependencyObject node, List<TextBlock> result)
    {
        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is TextBlock tb && tb.Tag is "search") result.Add(tb);
            CollectTaggedTextsCore(child, result);
        }
    }

    /// <summary>用 TextHighlighter 给命中片段铺黄底；重叠/相邻的命中合并为一段。</summary>
    private static void AddSearchHighlighters(TextBlock tb, string[] tokens)
    {
        var text = tb.Text ?? string.Empty;
        if (text.Length == 0) return;

        var ranges = new List<(int Start, int End)>();
        foreach (var token in tokens)
        {
            var pos = 0;
            while (pos < text.Length)
            {
                var found = text.IndexOf(token, pos, StringComparison.OrdinalIgnoreCase);
                if (found < 0) break;
                ranges.Add((found, found + token.Length));
                pos = found + token.Length;
            }
        }
        if (ranges.Count == 0) return;

        ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
        var merged = new List<(int Start, int End)>();
        foreach (var r in ranges)
        {
            if (merged.Count > 0 && r.Start <= merged[^1].End)
            {
                var last = merged[^1];
                if (r.End > last.End) merged[^1] = (last.Start, r.End);
            }
            else
            {
                merged.Add(r);
            }
        }

        var highlighter = new TextHighlighter
        {
            Background = SearchHighlightBackground,
            Foreground = SearchHighlightForeground,
        };
        foreach (var m in merged)
            highlighter.Ranges.Add(new TextRange { StartIndex = m.Start, Length = m.End - m.Start });
        tb.TextHighlighters.Add(highlighter);
    }

    /// <summary>
    /// 日志变更（可能在**任意线程**）：只置脏 + 叫醒节流表，真正重算交给 <see cref="FlushLogsText"/>。
    /// 原来这里每来一行就 `string.Join` 全量重拼（几千行就是几十万字符 ✗ 每次都进 LOH ✗）
    /// 再刷 TextBox + Select 到底 → 日志一多就疯狂分配（2026-09-27 修成最多 10 次/秒；
    /// 2026-09-28 再加面板尾部上限（2026-10-04 按用户要求已去掉，面板改为全量））
    /// </summary>
    private void OnLogsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        try
        {
            if (_logDirty) return;      // 一次突发只排一次 UI 回调 ✓
            _logDirty = true;
            var dq = DispatcherQueue;   // 表只能在 UI 线程上启动 ✓
            if (dq == null) return;
            _ = dq.TryEnqueue(() =>
            {
                if (_logRefreshTimer.IsRunning == false) _logRefreshTimer.Start();
            });
        }
        catch { }
    }

    /// <summary>节流表的 Tick（UI 线程）：有脏才重算一次，没脏就停表 ✓</summary>
    private void FlushLogsText()
    {
        _logDirty = false;

        try
        {
            // 面板显示**全量**（2026-10-04 按用户要求去掉 2000 行上限）：
            // ⚠️ 代价是每次重算要拼全部行，行数一多这步明显变重（原截尾就是为避这个，见上面 OnLogsChanged 注释）
            VM.LogsText = LogService.GetText();
        }
        catch { }

        try
        {
            if (LogsTextBox != null && LogsTextBox.Text != null)
            {
                LogsTextBox.Select(LogsTextBox.Text.Length, 0);
            }
        }
        catch { }

        // 刷的这 100ms 里若又来了日志，_logDirty 已被重新置起 ✓ → 不停表，下一拍继续 ✓
        if (_logDirty == false) _logRefreshTimer.Stop();
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (App.MainWindow is MainWindow mw)
        {
            mw.ApplyThemeAndChrome();
        }
    }

    private void OnBackdropChanged(object? sender, EventArgs e)
    {
        if (App.MainWindow is MainWindow mw)
        {
            mw.ApplyBackdrop(VM.BackdropMode);
        }
    }

    private void ApplyNavigationPaneWidth_Click(object sender, RoutedEventArgs e)
    {
        VM.ApplyNavigationPaneWidthCommand.Execute(null);

        // 焦点移出输入框后**不清空**它：应用成功后输入值就等于配置值，按钮会随属性通知自动回灰
        //（回灰本身就是"已生效"的反馈）；框里留着刚填的数字比清空有用 —— 用户还要对照、微调。
        if (App.MainWindow is MainWindow mw && int.TryParse(VM.NavigationPaneWidthInput.Trim(), out var w))
        {
            mw.ApplyNavigationPaneWidth(w);
            (sender as Button)?.Focus(FocusState.Programmatic);
        }
    }

    /// <summary>
    /// API Key / Token 密码框：**失焦时与"上次已保存的内容"比对，有区别才刷新"上次更新"时间**。
    ///
    /// 旧实现是"聚焦时记一份旧值、失焦时比对"，只靠 <c>GotFocus</c> 那一次快照 —— 任何让快照错位的时序
    /// （页面重建 / 程序化聚焦 / 绑定晚于聚焦才写进框里 / 焦点落到模板回收后的新实例）都会算错，
    /// 而且是两个方向都错：**没改也会刷新时间**（切页、走人时顺手补一次），改了也可能不刷新。
    /// 现在三条硬条件：① 这次聚焦期间用户在框里真的动过内容（<c>PasswordChanged</c> + 框有焦点，
    /// 绑定回写发生在未聚焦时，不会被算进来）；② 内容与"已保存内容"不同；
    /// ③ **右键菜单粘贴**是例外：那时候焦点在菜单上，框已是 Unfocused，之后也不会再有那次失焦，
    /// 所以在 <c>PasswordChanged</c> 里当场比对一次（详见下面那句注释）。
    /// </summary>
    private readonly HashSet<string> _editedTokenSourceIds = new();

    private void OnTokenPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is not PasswordBox { DataContext: ManifestSource ms } pb) return;

        // 键入 / Ctrl+V：框有焦点，先记一笔，等失焦时统一比对写入（避免每敲一个字符都落盘）
        if (pb.FocusState != FocusState.Unfocused)
        {
            _editedTokenSourceIds.Add(ms.Id);
            return;
        }

        // 框没有焦点、内容却变了 —— 只有**右键菜单里的粘贴/剪切**会这样（焦点在菜单上）。
        // 这种操作之后不会再出现"用户动过"的那次失焦，所以当场比对一次；
        // 绑定把模型值回写进框时也走这里，但内容与已保存值相同，是空操作。
        _editedTokenSourceIds.Remove(ms.Id);
        VM.MarkManifestKeyUpdatedIfChanged(ms, pb.Password);
    }

    private void OnTokenLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not PasswordBox { DataContext: ManifestSource ms } pb) return;

        // 这一轮聚焦里没动过内容 → 什么都不做（连带避免"空框把 key 抹掉"）
        if (!_editedTokenSourceIds.Remove(ms.Id)) return;

        VM.MarkManifestKeyUpdatedIfChanged(ms, pb.Password);
    }

    /// <summary>Lua 路径：失焦时把输入框里的目录写进内核配置</summary>
    private void OnLuaPathLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox tb) VM.LuaPath = tb.Text ?? string.Empty;
        VM.SyncLuaPathToKernel();
    }

    /// <summary>
    /// 请求码源开关：勾选即重写 manifest.lua。
    /// 模型（<see cref="RequestCodeSource"/>）不带 INotifyPropertyChanged，所以在这里回写并触发保存；
    /// 绑定初始化/整项刷新造成的那次 Toggled 因值相同被跳过（否则进页面就会写一次盘）。
    /// </summary>
    private void OnRequestCodeToggled(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleSwitch { DataContext: RequestCodeSource source } toggle) return;
        if (source.IsEnabled == toggle.IsOn) return;

        source.IsEnabled = toggle.IsOn;
        VM.SaveAllToConfig();       // 内部同步 manifest.lua
    }

    /// <summary>清单源开关：写模型并落盘（级联下载按 IsEnabled 过滤）</summary>
    private void OnManifestSourceToggled(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleSwitch { DataContext: ManifestSource source } toggle) return;
        if (source.IsEnabled == toggle.IsOn) return;

        source.IsEnabled = toggle.IsOn;
        VM.SaveAllToConfig();
    }

    /// <summary>清单源「测活」：只打这一家源（有限额的源会消耗 1 次额度）</summary>
    private void OnManifestSourceTestClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ManifestSource source }) return;
        _ = VM.TestManifestSourceAsync(source);
    }

    /// <summary>请求码源「测活」：拿一组实测可用的 depot+gid 去问这家源</summary>
    private void OnRequestCodeTestClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: RequestCodeSource source }) return;
        _ = VM.TestRequestCodeSourceAsync(source);
    }

    private async void BrowseLua_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        picker.SuggestedStartLocation = PickerLocationId.Desktop;
        picker.FileTypeFilter.Add("*");

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

        try
        {
            var folder = await picker.PickSingleFolderAsync();
            if (folder != null)
            {
                VM.LuaPath = folder.Path;
                VM.SyncLuaPathToKernel();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("BrowseLua error: " + ex.Message);
        }
    }

    private void ClearLogs_Click(object sender, RoutedEventArgs e)
    {
        LogService.Clear();
    }

    private void CopyLogs_Click(object sender, RoutedEventArgs e)
    {
        // 复制**全量**：面板只显示尾部（PanelLines），"复制全部"必须拿到完整日志
        var text = LogService.GetText();
        if (string.IsNullOrEmpty(text)) return;

        var dataPackage = new DataPackage();
        dataPackage.SetText(text);
        Clipboard.SetContent(dataPackage);

        LogService.Event($"已复制日志到剪贴板（{LogService.Logs.Count} 行）");
    }

    private void OpenLogFile_Click(object sender, RoutedEventArgs e)
    {
        // 走 UrlLauncher：它在后台线程起 explorer，不会卡住 UI 线程
        var path = LogService.LogFilePath;
        if (string.IsNullOrEmpty(path)) return;
        UrlLauncher.RevealFile(path);
    }

    /// <summary>打开数据根目录（设置、缓存、封面、修改器都在里面）。</summary>
    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
        => UrlLauncher.OpenFolder(DataPaths.Root);

    private void OpenTokenPage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not ManifestSource source)
            return;

        var url = ManifestSource.GetTokenPageUrl(source.Id);
        if (string.IsNullOrEmpty(url))
            return;
        UrlLauncher.Open(url);
    }

    private void RefreshSudamaCache_Click(object sender, RoutedEventArgs e)
    {
        VM.RefreshSudamaCacheCommand.Execute(null);
    }

    private async void ImportSudamaCache_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker
            {
                ViewMode = Windows.Storage.Pickers.PickerViewMode.List,
                SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.ComputerFolder
            };
            picker.FileTypeFilter.Add(".json");

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

            var files = await picker.PickMultipleFilesAsync();
            if (files.Count == 0) return;

            var paths = new List<string>();
            foreach (var f in files) paths.Add(f.Path);

            await VM.ImportSudamaCacheAsync(paths);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("ImportSudamaCache error: " + ex.Message);
        }
    }
}
