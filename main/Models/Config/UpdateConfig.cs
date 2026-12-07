namespace OSTGUI.Models.Config;

/// <summary>更新检查：开关、提示偏好、以及「同一版本只提示一次」的记账。</summary>
public class UpdateConfig
{
    /// <summary>版本变化时弹通知（设置页 基本设置）</summary>
    public bool ShowVersionChangeNotifications { get; set; } = true;

    /// <summary>「接收更新推送」：关掉就不做启动自动检查，手动检查不受影响</summary>
    public bool UpdateCheckEnabled { get; set; } = true;

    /// <summary>GUI 维度已提示过的版本，弹过就写（手动弹也算）</summary>
    public string NotifiedUpdateVersion { get; set; } = string.Empty;

    /// <summary>内核维度已提示过的版本，与上一条各自记账、互不影响</summary>
    public string NotifiedKernelUpdateVersion { get; set; } = string.Empty;
}