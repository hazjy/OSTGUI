using OSTGUI.Models.Config;

namespace OSTGUI.Models;

/// <summary>
/// 应用配置。按域分组，每个分组只收一个主题（见 Models/Config/*）。
///
/// <para><b>一个值只放一处</b>：能由代码推出来的（源名称、地址、顺序、能力标记）不落盘；
/// 能用别处的状态推出来的（缓存时间文案）也不落盘。落盘的只有「用户改过、丢了要重来」的东西。</para>
///
/// <para><b>旧版平铺字段</b>：本类末尾保留了 v2 之前的 40 个扁平属性，只用于把旧文件读出来迁移。
/// 迁移后它们恒为 null，且 <c>WhenWritingNull</c> 保证不会再写回文件。不要给它们加逻辑。</para>
/// </summary>
public class AppConfig
{
    /// <summary>配置结构版本。1 = 扁平（v1.8.x），2 = 分组。仅作标识，迁移不依赖它。</summary>
    public int SchemaVersion { get; set; } = 2;

    public UpdateConfig Update { get; set; } = new();
    public InstallConfig Install { get; set; } = new();
    public ManifestsConfig Manifests { get; set; } = new();
    public NoSteamConfig NoSteam { get; set; } = new();
    public AppearanceConfig Appearance { get; set; } = new();
    public WindowConfig Window { get; set; } = new();
    public ViewsConfig Views { get; set; } = new();
    public TrainerConfig Trainer { get; set; } = new();
    public LoggingConfig Logging { get; set; } = new();

    /// <summary>默认配置（各分组的属性初始值即默认值，这里只需一个新实例）。</summary>
    public static AppConfig GetDefault() => new();
}