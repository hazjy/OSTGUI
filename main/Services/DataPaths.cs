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

    /// <summary>depot 密钥缓存。按内容命名：里面就是 depot id → key 的对照表，与具体数据源无关。</summary>
    public static string DepotKeyCache => Path.Combine(Cache, "depotkey_cache.json");

    /// <summary>App 访问令牌缓存。</summary>
    public static string TokenCache => Path.Combine(Cache, "token_cache.json");

    /// <summary>
    /// 每个缓存文件的「现名」与「历史上用过的名字」。两边都要认：
    /// 旧名既可能躺在根目录（v1.8.x 及以前），也可能已经在 <c>cache\</c> 里（搬过目录但还没改名）。
    /// 新增缓存文件时在这里加一行；改文件名时把旧名追加进 <c>LegacyNames</c>。
    /// </summary>
    private static readonly (string Current, string[] LegacyNames)[] CacheFiles =
    [
        ("achievement-list.json", []),
        ("name_cache.json", []),
        ("depotkey_cache.json", ["sudama_cache.json"]),
        ("token_cache.json", []),
    ];

    /// <summary>把散在根目录、以及沿用旧名的缓存文件归位到 <c>cache\</c> 的现名。可重复执行。</summary>
    /// <returns>本次真正移动的文件描述（用于日志）</returns>
    public static List<string> MigrateLegacyCacheFiles() => MigrateCacheFiles(Root, Cache);

    /// <summary>迁移的实体（抽出参数只为了自检能拿临时目录真跑一遍）。</summary>
    internal static List<string> MigrateCacheFiles(string root, string cache)
    {
        var moved = new List<string>();
        try { Directory.CreateDirectory(cache); } catch { return moved; }

        foreach (var (current, legacyNames) in CacheFiles)
        {
            var to = Path.Combine(cache, current);
            if (File.Exists(to)) continue;   // 现名已在：不动（可能比旧文件更新）

            // 候选来源：旧名先看根目录（最老的布局），再看 cache 根（搬过目录没改名）
            string? from = null;
            foreach (var legacy in legacyNames)
            {
                foreach (var dir in new[] { root, cache })
                {
                    var candidate = Path.Combine(dir, legacy);
                    if (File.Exists(candidate)) { from = candidate; break; }
                }
                if (from is not null) break;
            }
            // 同名文件只需搬家（cache 目录里同名的那个就是目标本身，跳过）
            from ??= File.Exists(Path.Combine(root, current)) ? Path.Combine(root, current) : null;
            if (from is null) continue;

            try
            {
                File.Move(from, to);
                var fromName = Path.GetFileName(from);
                moved.Add(fromName == current ? current : $"{fromName} → {current}");
            }
            catch
            {
                // 被占用 / 无权限：留给下次启动，不阻断启动
            }
        }
        return moved;
    }

    /// <summary>
    /// 自检：缓存落在 <see cref="Cache"/> 下、用户数据在根目录，迁移的几种情形都正确。
    /// 迁移写错就是把用户的 18 MB 密钥缓存搬丢，不能只靠读代码。返回空串 = 全过。
    /// </summary>
    public static string SelfCheck()
    {
        // 1) 缓存路径必须在 cache\ 下、用户数据必须在根目录（路径挪错位置时这里第一道就报）
        foreach (var (name, path) in new[]
        {
            ("achievement-list.json", AchievementListCache),
            ("name_cache.json", NameCache),
            ("depotkey_cache.json", DepotKeyCache),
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

            // 2a) 最老布局：旧名文件在根目录 → 直接搬到 cache 的现名（搬家 + 改名一次完成）
            var oldestPath = Path.Combine(root, "sudama_cache.json");
            File.WriteAllText(oldestPath, "{\"k\":1}");
            var moved = MigrateCacheFiles(root, cache);
            if (moved.Count == 0) return "数据目录自检：旧缓存没有被迁走";
            if (File.Exists(oldestPath)) return "数据目录自检：迁移后旧文件还在";
            var newPath = Path.Combine(cache, "depotkey_cache.json");
            if (!File.Exists(newPath)) return "数据目录自检：迁移后新名文件不存在";
            if (File.ReadAllText(newPath) != "{\"k\":1}") return "数据目录自检：迁移把内容改坏了";

            // 2b) 幂等：再跑一次不该报错、不该重复计数
            if (MigrateCacheFiles(root, cache).Count != 0) return "数据目录自检：迁移不幂等，第二次仍在搬东西";

            // 2c) 中间态：旧名已经在 cache 里（搬过目录但没改名）→ 就地改名
            var cache2 = Path.Combine(tmp, "r2", "cache");
            Directory.CreateDirectory(cache2);
            File.WriteAllText(Path.Combine(cache2, "sudama_cache.json"), "MID");
            MigrateCacheFiles(Path.Combine(tmp, "r2"), cache2);
            if (File.Exists(Path.Combine(cache2, "sudama_cache.json"))) return "数据目录自检：cache 里的旧名文件没有改名";
            if (File.ReadAllText(Path.Combine(cache2, "depotkey_cache.json")) != "MID") return "数据目录自检：就地改名把内容改坏了";

            // 2d) 现名已存在：不覆盖（它可能比旧文件新）
            File.WriteAllText(oldestPath, "OLD");
            File.WriteAllText(newPath, "NEW");
            MigrateCacheFiles(root, cache);
            if (File.ReadAllText(newPath) != "NEW") return "数据目录自检：迁移覆盖了已有的新缓存";

            // 2e) 从未生成过任何缓存：不该凭空造文件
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