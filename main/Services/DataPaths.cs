namespace OSTGUI.Services;

/// <summary>
/// 数据目录的唯一出处：<c>%LOCALAPPDATA%\OSTGUI</c> 下每个文件的路径只在这里写一次。
/// 新增文件先在这里加属性，别在调用点再拼 <c>Path.Combine</c>——拼错就是一个新的孤儿文件。
///
/// <para><b>根目录 vs cache\</b>：能随手删、删了会自动重算的放 <see cref="Cache"/>；
/// 用户的劳动成果（设置、绑定、已下载的修改器索引）放 <see cref="Root"/>。
/// 判据是「删了之后用户要不要重新做一遍」，不是文件大小。</para>
/// </summary>
public static class DataPaths
{
    /// <summary>数据根目录（与程序目录无关，覆盖升级不受影响）</summary>
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OSTGUI");

    /// <summary>缓存目录：删掉只会让程序重新算一遍</summary>
    public static string Cache { get; } = Path.Combine(Root, "cache");

    // === 用户数据（根目录） ===
    public static string Config => Path.Combine(Root, "config.json");
    public static string Bindings => Path.Combine(Root, "bindings.json");
    public static string TrainerIndex => Path.Combine(Root, "trainers.json");
    public static string AppIdChangerLog => Path.Combine(Root, "appid-changer.txt");
    public static string SessionRequest => Path.Combine(Root, "session-request.txt");

    public static string AchievementsDir => Path.Combine(Root, "achievements");
    public static string CoversDir => Path.Combine(Root, "covers");
    public static string LogsDir => Path.Combine(Root, "logs");
    public static string TrainersDir => Path.Combine(Root, "trainers");

    // === 缓存（cache\） ===
    public static string AchievementListCache => Path.Combine(Cache, "achievement-list.json");
    public static string NameCache => Path.Combine(Cache, "name_cache.json");
    public static string SudamaCache => Path.Combine(Cache, "sudama_cache.json");
    public static string TokenCache => Path.Combine(Cache, "token_cache.json");

    /// <summary>
    /// 旧版散在根目录的缓存文件 → 移进 <c>cache\</c>。每个文件独立判断，可重复执行：
    /// 目标已存在就不动（用户可能已经在用新结构），源不存在就跳过（已迁过或从未生成）。
    /// 移动失败不抛异常——最坏情况是旧文件留在原地，下次启动再试，功能不受影响。
    /// </summary>
    /// <returns>本次真正移动的文件名（用于日志）</returns>
    public static List<string> MigrateLegacyCacheFiles() => MigrateCacheFiles(Root, Cache);

    /// <summary>迁移的实体（抽出参数只为了自检能拿临时目录真跑一遍）。</summary>
    internal static List<string> MigrateCacheFiles(string root, string cache)
    {
        var moved = new List<string>();
        try { Directory.CreateDirectory(cache); } catch { return moved; }

        foreach (var name in CacheFileNames)
        {
            var from = Path.Combine(root, name);
            var to = Path.Combine(cache, name);
            try
            {
                if (!File.Exists(from)) continue;   // 没有旧文件：新装或已迁过
                if (File.Exists(to)) continue;      // 新文件已在：不做覆盖，旧的那个由用户自己清（可能更大）
                File.Move(from, to);
                moved.Add(name);
            }
            catch
            {
                // 被占用 / 无权限：留给下次启动，不阻断启动
            }
        }
        return moved;
    }

    /// <summary>会从根目录迁进 <c>cache</c> 的文件名。新增缓存文件时也要加进这里。</summary>
    private static readonly string[] CacheFileNames =
        ["achievement-list.json", "name_cache.json", "sudama_cache.json", "token_cache.json"];

    /// <summary>
    /// 自检：所有缓存文件确实落在 <see cref="Cache"/> 下（不是根目录），且迁移逻辑的四种情形都对。
    /// 迁移写错就是把用户的 18 MB 密钥缓存搬丢，不能只靠读代码。返回空串 = 全过。
    /// </summary>
    public static string SelfCheck()
    {
        // 1) 缓存路径必须在 cache\ 下、用户数据必须在根目录（路径挪错位置时这里第一道就报）
        foreach (var (name, path) in new[]
        {
            ("achievement-list.json", AchievementListCache),
            ("name_cache.json", NameCache),
            ("sudama_cache.json", SudamaCache),
            ("token_cache.json", TokenCache),
        })
        {
            if (!string.Equals(Path.GetDirectoryName(path), Cache, StringComparison.OrdinalIgnoreCase))
                return $"数据目录自检：缓存「{name}」不在 cache 目录下（{path}）";
        }
        foreach (var (name, path) in new (string, string)[]
        {
            ("config.json", Config),
            ("bindings.json", Bindings),
            ("trainers.json", TrainerIndex),
        })
        {
            if (!string.Equals(Path.GetDirectoryName(path), Root, StringComparison.OrdinalIgnoreCase))
                return $"数据目录自检：用户数据「{name}」被挪出了根目录（{path}）";
        }

        // 2) 迁移：临时目录里真跑一遍
        var tmp = Path.Combine(Path.GetTempPath(), "ostgui-datapaths-selftest-" + Environment.ProcessId);
        try
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
            var root = Path.Combine(tmp, "root");
            var cache = Path.Combine(root, "cache");
            Directory.CreateDirectory(root);

            // 2a) 旧文件在根目录 → 搬进 cache，内容不变
            var oldPath = Path.Combine(root, "sudama_cache.json");
            File.WriteAllText(oldPath, "{\"k\":1}");
            var moved = MigrateCacheFiles(root, cache);
            if (!moved.Contains("sudama_cache.json")) return "数据目录自检：旧缓存没有被迁走";
            if (File.Exists(oldPath)) return "数据目录自检：迁移后旧文件还在";
            var newPath = Path.Combine(cache, "sudama_cache.json");
            if (!File.Exists(newPath)) return "数据目录自检：迁移后新文件不存在";
            if (File.ReadAllText(newPath) != "{\"k\":1}") return "数据目录自检：迁移把内容改坏了";

            // 2b) 幂等：再跑一次不该报错、不该重复计数
            if (MigrateCacheFiles(root, cache).Count != 0) return "数据目录自检：迁移不幂等，第二次仍在搬东西";

            // 2c) 两边都有：不覆盖新文件（新的可能更新更大），旧文件留着由用户自己处理
            File.WriteAllText(oldPath, "OLD");
            File.WriteAllText(newPath, "NEW");
            MigrateCacheFiles(root, cache);
            if (File.ReadAllText(newPath) != "NEW") return "数据目录自检：迁移覆盖了已有的新缓存";
            if (File.ReadAllText(oldPath) != "OLD") return "数据目录自检：两边都有时不该动旧文件";

            // 2d) 从未生成过任何缓存：不该凭空造文件
            var emptyRoot = Path.Combine(tmp, "empty");
            Directory.CreateDirectory(emptyRoot);
            if (MigrateCacheFiles(emptyRoot, Path.Combine(emptyRoot, "cache")).Count != 0)
                return "数据目录自检：没有旧缓存时却报告迁移了文件";

            return "";
        }
        catch (Exception ex)
        {
            return $"数据目录自检异常：{ex.Message}";
        }
        finally
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); } catch { }
        }
    }
}
