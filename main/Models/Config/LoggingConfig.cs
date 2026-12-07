namespace OSTGUI.Models.Config;

/// <summary>日志保留规模。</summary>
public class LoggingConfig
{
    /// <summary>每份日志保留的行数，超出即轮转</summary>
    public int MaxLines { get; set; } = 1000;
}