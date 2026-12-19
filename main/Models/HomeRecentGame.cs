using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media.Imaging;

namespace OSTGUI.Models;

/// <summary>
/// 主页「最近更新」卡片的数据。由 <see cref="ViewModels.HomeViewModel"/> 在本机扫描后构造，
/// 不写盘、不参与入库管理；封面位图必须在 UI 线程创建后再赋值。
/// </summary>
[WinRT.GeneratedBindableCustomProperty]
public partial class HomeRecentGame : ObservableObject
{
    // AOT：被 XAML 绑定的成员必须是手写普通属性（GeneratedBindableCustomProperty 才能投影）。
    public string AppId { get; set; } = string.Empty;
    public string GameName { get; set; } = "未知游戏";

    /// <summary>版本模式徽标：自动更新 / 锁定版本；解锁被禁用时显示「已禁用解锁」</summary>
    public string ModeText { get; set; } = string.Empty;

    /// <summary>按 Lua 文件修改时间显示的日期，例如「12月14日」</summary>
    public string ModifiedText { get; set; } = string.Empty;

    /// <summary>只读取本地封面缓存；没有缓存时为 null，界面露出占位图标，不在主页触发下载</summary>
    public BitmapImage? Cover { get; set; }

    // 以下四项是响应式展示尺寸：默认是常规窗口的紧凑列表尺寸；宽屏展开时由 HomePage 按卡片实际列宽调大，
    // 让封面维持约 460×215 的比例、文字随卡片一起放大。手写带通知属性，AOT 绑定可用。
    private double _coverHeight = 80;
    public double CoverHeight
    {
        get => _coverHeight;
        set => SetProperty(ref _coverHeight, value);
    }

    private double _titleFontSize = 14;
    public double TitleFontSize
    {
        get => _titleFontSize;
        set => SetProperty(ref _titleFontSize, value);
    }

    private double _badgeFontSize = 10.5;
    public double BadgeFontSize
    {
        get => _badgeFontSize;
        set => SetProperty(ref _badgeFontSize, value);
    }

    private double _dateFontSize = 11.5;
    public double DateFontSize
    {
        get => _dateFontSize;
        set => SetProperty(ref _dateFontSize, value);
    }
}
