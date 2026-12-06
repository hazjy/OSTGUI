namespace OSTGUI.Models;

/// <summary>
/// 旧版 config.json 里的清单源存档（v1.8.9 及以前）：整份 <see cref="ManifestSource"/> 落盘。
/// 只用于把用户的密钥与开关读出来迁进 <see cref="ManifestSourceState"/>，迁完即置空。
/// 新增功能不要再碰这个类型。
/// </summary>
public class LegacyManifestSource
{
    public string Id { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public string ApiKey { get; set; } = string.Empty;
    public string ApiKeyUpdatedAtText { get; set; } = string.Empty;
}