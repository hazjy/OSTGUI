namespace OSTGUI.Models.Config;

/// <summary>入库页三个勾选的默认值，每次打开搜索页时套用。</summary>
public class InstallConfig
{
    /// <summary>「添加所有 DLC」</summary>
    public bool AddAllDlc { get; set; } = true;

    /// <summary>「写入固定版本配置」（Lua 里预写注释形式的 setManifestid）</summary>
    public bool FixedVersion { get; set; } = true;

    /// <summary>「下载 Manifest」</summary>
    public bool DownloadManifest { get; set; } = true;
}