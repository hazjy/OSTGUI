namespace OSTGUI.Models.Config;

/// <summary>修改器：退出 GUI 后是否继续按绑定起停，以及下载目录。</summary>
public class TrainerConfig
{
    /// <summary>开了才会起监控子进程</summary>
    public bool MonitorEnabled { get; set; }

    /// <summary>空 = 用默认 %LOCALAPPDATA%\OSTGUI\trainers</summary>
    public string DownloadDir { get; set; } = string.Empty;
}