using Microsoft.UI.Xaml.Media.Imaging;

namespace OSTGUI.Models;

/// <summary>
/// 主页「最近更新」卡片的数据。由 <see cref="ViewModels.HomeViewModel"/> 在本机扫描后构造，
/// 不写盘、不参与入库管理；封面位图必须在 UI 线程创建后再赋值。
/// </summary>
[WinRT.GeneratedBindableCustomProperty]
public partial class HomeRecentGame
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

    /// <summary>紧凑列表里的次行标识，例如「AppID 2527500」</summary>
    public string AppIdDisplay => $"AppID {AppId}";
}
