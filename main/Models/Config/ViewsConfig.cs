namespace OSTGUI.Models.Config;

/// <summary>各页的视图档位与上次操作状态，纯记忆、不影响业务。</summary>
public class ViewsConfig
{
    /// <summary>联机页「其他」下拉：0 = 宿主会话（推荐），1 = 文件会话</summary>
    public int OnlineOtherMode { get; set; }

    /// <summary>会话身份是否用默认（480 / Spacewar）；不分游戏，全局一份</summary>
    public bool SessionIsDefault { get; set; } = true;

    /// <summary>自定义会话身份（十进制 AppID 字符串）</summary>
    public string SessionAppId { get; set; } = "480";

    /// <summary>库页形态：list / grid</summary>
    public string LibraryViewMode { get; set; } = "list";

    /// <summary>搜索页形态：list / grid</summary>
    public string SearchViewMode { get; set; } = "list";

    /// <summary>成就页左栏是否显示 lua 入库的游戏</summary>
    public bool AchievementShowLua { get; set; } = true;

    /// <summary>成就页左栏是否显示正版拥有的游戏</summary>
    public bool AchievementShowOwned { get; set; } = true;
}