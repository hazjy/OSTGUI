namespace OSTGUI.Models.Config;

/// <summary>免 Steam 部署的高级配置，逐项写进游戏的 steam_settings（GBE）。</summary>
public class NoSteamAdvancedConfig
{
    /// <summary>强制账户名；空 = 不指定</summary>
    public string AccountName { get; set; } = string.Empty;

    /// <summary>强制 SteamID64；空 = 不指定</summary>
    public string SteamId { get; set; } = string.Empty;

    /// <summary>对应 configs.user.ini 的 language</summary>
    public string Language { get; set; } = "schinese";

    /// <summary>全解锁所有 DLC（关掉则只解锁 DlcList 白名单）</summary>
    public bool UnlockAllDlc { get; set; } = true;

    /// <summary>DLC 白名单，每行格式 AppID=名称</summary>
    public string DlcList { get; set; } = string.Empty;

    /// <summary>configs.main.ini 的 offline=1</summary>
    public bool OfflineMode { get; set; }

    /// <summary>configs.main.ini 的 disable_networking=1</summary>
    public bool DisableNetworking { get; set; }

    /// <summary>部署 SteamAPICheckBypass（winmm 劫持 + 文件重定向）</summary>
    public bool SteamApiCheckBypass { get; set; }
}