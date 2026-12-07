namespace OSTGUI.Models.Config;

/// <summary>免 Steam 部署的默认项与高级项。</summary>
public class NoSteamConfig
{
    /// <summary>跳过 Steamless 脱壳</summary>
    public bool SkipSteamless { get; set; }

    /// <summary>跳过 GBE 铺装</summary>
    public bool SkipGBE { get; set; }

    /// <summary>Steamless 脱壳超时（分钟）</summary>
    public int SteamlessTimeoutMinutes { get; set; } = 5;

    /// <summary>写进 steam_settings 的高级项</summary>
    public NoSteamAdvancedConfig Advanced { get; set; } = new();
}