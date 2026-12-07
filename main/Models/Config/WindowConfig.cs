namespace OSTGUI.Models.Config;

/// <summary>窗口几何与导航栏状态，退出时整体回写。</summary>
public class WindowConfig
{
    public double Width { get; set; } = 1250;
    public double Height { get; set; } = 875;

    /// <summary>X / Y 为 -1 表示居中放置</summary>
    public double X { get; set; } = -1;
    public double Y { get; set; } = -1;

    public bool IsMaximized { get; set; }
    public bool IsNavigationPaneOpen { get; set; } = true;
    public double NavigationPaneWidth { get; set; } = 200;
}