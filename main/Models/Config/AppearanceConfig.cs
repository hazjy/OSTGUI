namespace OSTGUI.Models.Config;

/// <summary>外观：主题与窗口显示效果。</summary>
public class AppearanceConfig
{
    /// <summary>light / dark / auto</summary>
    public string ThemeMode { get; set; } = "auto";

    /// <summary>none（纯色）/ mica（云母）/ acrylic（亚克力）</summary>
    public string BackdropMode { get; set; } = "acrylic";
}