namespace OSTGUI.Models;

/// <summary>
/// 清单源在 <c>config.json</c> 里的**用户状态**：只存用户能改的四项。
/// 源本身（名称 / 说明 / 接口地址 / 顺序 / 能力标记）是代码事实，在 <see cref="ManifestSource"/>
/// 的预置表里；运行时用 <see cref="ManifestSource.Compose"/> 把两者拼起来。
/// 这样站点改端点只改代码，配置里不会留一条死 URL。
/// </summary>
public class ManifestSourceState
{
    /// <summary>与预置表的 Id 对齐；对不上的（已下线 / 自定义）启动时清掉</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>用户开关。没配过的源按预置表的默认值</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>该源独立的 API Key / Token</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>API Key 上次设置时间（yyyy-MM-dd HH:mm）；空 = 从未设置</summary>
    public string ApiKeyUpdatedAt { get; set; } = string.Empty;
}