namespace OSTGUI.Models.Config;

/// <summary>
/// 清单相关的全部用户状态。源本身（名称 / 地址 / 顺序 / 能力标记）在
/// <see cref="ManifestSource"/> 与 <see cref="RequestCodeSource"/> 的预置表里，是代码事实，不落盘。
/// </summary>
public class ManifestsConfig
{
    /// <summary>
    /// 清单按需投喂：尾随 Steam 的 logs\content_log.txt，看到取不到请求码就立刻补一份进 depotcache。
    /// 默认关——开了就会有后台网络活动。
    /// </summary>
    public bool FeedEnabled { get; set; }

    /// <summary>清单源的用户状态（开关 / 密钥 / 密钥时间）。只收「有用户可配状态」的源。</summary>
    public List<ManifestSourceState> Sources { get; set; } = new();

    /// <summary>
    /// 内核请求码源里被用户关掉的那几个 Id。没记的即启用——新增预置源默认参与。
    /// 源表全在代码里，这里没有可配的东西。
    /// </summary>
    public List<string> DisabledRequestCodeSources { get; set; } = new();
}