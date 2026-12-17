namespace OSTGUI.Services;

/// <summary>
/// OST DLL 管理服务 - 注入/卸载/状态检查
/// </summary>
public class SteamDllService
{
    private readonly SteamService _steamService;

    private static readonly string[] OstDlls = { "xinput1_4.dll", "OpenSteamTool.dll" };
    private const string LegacyProxyDll = "dwmapi.dll";
    private const string BackupSuffix = ".ostgui_bak";

    /// <summary>内核配置文件（与内核 DLL 同处 Steam 根目录）</summary>
    public const string ConfigFileName = "opensteamtool.toml";

    private const string DefaultDenuvoMode = "normal";
    private const string DefaultPresenceDisplay = "spacewar";

    public SteamDllService(SteamService steamService)
    {
        _steamService = steamService;
    }

    /// <summary>内核配置文件完整路径；Steam 路径未设置时为 null</summary>
    public string? GetConfigPath()
    {
        var steamPath = _steamService.GetSteamPath();
        return string.IsNullOrEmpty(steamPath) ? null : Path.Combine(steamPath, ConfigFileName);
    }

    /// <summary>
    /// 读取内核 [denuvo] mode（normal / compat）。
    /// 文件、段、键任一缺失或读取失败时按内核默认值 normal 处理。
    /// </summary>
    public string GetDenuvoMode()
    {
        var path = GetConfigPath();
        if (path == null || !File.Exists(path)) return DefaultDenuvoMode;

        try
        {
            var lines = File.ReadAllLines(path).ToList();
            var (start, end) = SectionRange(lines, "denuvo");
            if (start < 0) return DefaultDenuvoMode;

            for (var i = start + 1; i < end; i++)
            {
                if (TryParseModeLine(lines[i], out var mode)) return mode;
            }
        }
        catch { }
        return DefaultDenuvoMode;
    }

    /// <summary>
    /// 写入内核 [denuvo] mode。保留文件其余内容与注释，只改 mode 行；段/键缺失时按需追加。
    /// 内核 ConfigFileWatcher 监听整文件变更并热重载，因此无需重启 Steam。
    /// </summary>
    public (bool success, string message) SetDenuvoMode(string mode)
    {
        if (mode != "normal" && mode != "compat")
            return (false, $"未知的 D 加密模式：{mode}");

        var path = GetConfigPath();
        if (path == null)
            return (false, "Steam 路径未设置，无法定位 opensteamtool.toml");

        try
        {
            var text = File.Exists(path) ? File.ReadAllText(path) : "";
            var newline = text.Contains("\r\n") ? "\r\n" : "\n";
            var lines = text.Length == 0 ? new List<string>() : text.Split(newline).ToList();
            while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);

            var (start, end) = SectionRange(lines, "denuvo");
            if (start < 0)
            {
                lines.Add("[denuvo]");
                lines.Add($"mode = \"{mode}\"");
            }
            else
            {
                var replaced = false;
                for (var i = start + 1; i < end && !replaced; i++)
                {
                    if (TryParseModeLine(lines[i], out _))
                    {
                        lines[i] = $"mode = \"{mode}\"";
                        replaced = true;
                    }
                }
                if (!replaced) lines.Insert(start + 1, $"mode = \"{mode}\"");
            }

            File.WriteAllText(path, string.Join(newline, lines) + newline);
            return (true, $"已写入 {ConfigFileName}：mode = \"{mode}\"（内核立即热重载）");
        }
        catch (Exception ex)
        {
            return (false, $"写入 {ConfigFileName} 失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 读取内核 [presence] display（spacewar / none）。
    /// 缺文件、缺段、缺键或值非法时按内核默认值 spacewar 处理。
    /// </summary>
    public string GetPresenceDisplay() => ReadPresenceDisplayAt(GetConfigPath());

    /// <summary>
    /// 写入内核 [presence] display。保留文件其余内容与注释，只改 display 行；段/键缺失时按需追加。
    /// 内核 ConfigFileWatcher 监听整文件变更并热重载，因此无需重启 Steam。
    /// </summary>
    public (bool success, string message) SetPresenceDisplay(string display) =>
        WritePresenceDisplayAt(GetConfigPath(), display);

    internal static string ReadPresenceDisplayAt(string? path)
    {
        if (path == null || !File.Exists(path)) return DefaultPresenceDisplay;

        try
        {
            var lines = File.ReadAllLines(path).ToList();
            var (start, end) = SectionRange(lines, "presence");
            if (start < 0) return DefaultPresenceDisplay;

            for (var i = start + 1; i < end; i++)
            {
                if (TryParseKeyLine(lines[i], "display", out var value)
                    && (value == "spacewar" || value == "none"))
                    return value;
            }
        }
        catch { }
        return DefaultPresenceDisplay;
    }

    internal static (bool success, string message) WritePresenceDisplayAt(string? path, string display)
    {
        if (display != "spacewar" && display != "none")
            return (false, $"未知的好友显示模式：{display}");

        if (path == null)
            return (false, "Steam 路径未设置，无法定位 opensteamtool.toml");

        try
        {
            var text = File.Exists(path) ? File.ReadAllText(path) : "";
            var newline = text.Contains("\r\n") ? "\r\n" : "\n";
            var lines = text.Length == 0 ? new List<string>() : text.Split(newline).ToList();
            while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);

            var line = $"display = \"{display}\"";
            var (start, end) = SectionRange(lines, "presence");
            if (start < 0)
            {
                lines.Add("[presence]");
                lines.Add(line);
            }
            else
            {
                var replaced = false;
                for (var i = start + 1; i < end && !replaced; i++)
                {
                    if (TryParseKeyLine(lines[i], "display", out _))
                    {
                        lines[i] = line;
                        replaced = true;
                    }
                }
                if (!replaced) lines.Insert(start + 1, line);
            }

            File.WriteAllText(path, string.Join(newline, lines) + newline);
            return (true, $"已写入 {ConfigFileName}：[presence] display = \"{display}\"（内核立即热重载）");
        }
        catch (Exception ex)
        {
            return (false, $"写入 {ConfigFileName} 失败：{ex.Message}");
        }
    }

    /// <summary>定位 TOML 段行范围：段头下一行起、至下一个段头之前；不存在返回 (-1, -1)</summary>
    private static (int start, int end) SectionRange(List<string> lines, string section)
    {
        var start = lines.FindIndex(l => l.Trim() == $"[{section}]");
        if (start < 0) return (-1, -1);

        var end = lines.FindIndex(start + 1, l => l.TrimStart().StartsWith("["));
        return (start, end < 0 ? lines.Count : end);
    }

    /// <summary>
    /// 读取内核 [lua] paths 的首项 = 内核实际扫描的 Lua 目录。
    /// 未配置（缺文件 / 缺段 / 缺键 / 数组为空 / 整行注释掉）返回 null，由内核默认值兜底。
    /// </summary>
    public string? GetLuaPath()
    {
        var path = GetConfigPath();
        if (path == null || !File.Exists(path)) return null;

        try
        {
            var lines = File.ReadAllLines(path).ToList();
            var (start, end) = SectionRange(lines, "lua");
            if (start < 0) return null;

            for (var i = start + 1; i < end; i++)
            {
                var line = lines[i].Trim();
                if (line.StartsWith('#')) continue;          // 注释掉的示例行不算生效值
                if (line.StartsWith("paths") && FirstQuoted(line) is { } v) return v;
            }
        }
        catch { }
        return null;
    }

    /// <summary>
    /// 把内核 [lua] paths 写成唯一一项：内核与 GUI 共用一个 Lua 目录。
    /// 路径等于 GUI 默认目录时改为注释行（内核回落默认值），否则写入该行；内核热重载，无需重启 Steam。
    /// </summary>
    public (bool success, string message) SetLuaPath(string? path, string defaultPath, string steamPath = "")
    {
        var configPath = GetConfigPath();
        if (configPath == null)
            return (false, "Steam 路径未设置，无法定位 opensteamtool.toml");

        // TOML 基本字符串里反斜杠要转义，正斜杠内核与 Windows 都认；Steam 目录内的
        // 目录写成相对路径（内核按 Steam 目录解析），换机器/换盘也能用
        var value = ToTomlPath(path, steamPath);
        var custom = value.Length > 0 && !PathsEqual(path, defaultPath);
        var line = custom ? $"paths = [\"{value}\"]" : "# paths = []";

        try
        {
            var text = File.Exists(configPath) ? File.ReadAllText(configPath) : "";
            var newline = text.Contains("\r\n") ? "\r\n" : "\n";
            var lines = text.Length == 0 ? new List<string>() : text.Split(newline).ToList();
            while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);

            var (start, end) = SectionRange(lines, "lua");
            var at = -1;
            if (start >= 0)
            {
                for (var i = start + 1; i < end; i++)
                {
                    if (lines[i].TrimStart().TrimStart('#').TrimStart().StartsWith("paths"))
                    {
                        at = i;
                        break;
                    }
                }
            }

            if (at >= 0) lines[at] = line;
            else if (start >= 0) lines.Insert(start + 1, line);
            else { lines.Add("[lua]"); lines.Add(line); }

            File.WriteAllText(configPath, string.Join(newline, lines) + newline);
            return (true, custom
                ? $"已写入 {ConfigFileName}：[lua] paths = [\"{path}\"]（内核立即热重载）"
                : $"未设置自定义目录，内核使用默认 {defaultPath}");
        }
        catch (Exception ex)
        {
            return (false, $"写入 {ConfigFileName} 失败：{ex.Message}");
        }
    }

    /// <summary>取一行文本里的第一个引号字符串（容忍 TOML 的 " 与 '；反转义 \\）</summary>
    private static string? FirstQuoted(string line)
    {
        var eq = line.IndexOf('=');
        if (eq < 0) return null;

        var i = line.IndexOfAny(new[] { '"', '\'' }, eq);
        if (i < 0) return null;
        var close = line.IndexOf(line[i], i + 1);
        var value = close < 0 ? line[(i + 1)..] : line[(i + 1)..close];
        value = value.Replace("\\\\", "\\");   // TOML 基本字符串里反斜杠成对出现
        return value.Length == 0 ? null : value;
    }

    /// <summary>
    /// TOML 里写的路径形式：Steam 目录内 → 相对路径（config/lua），盘外 → 绝对路径。
    /// 一律用正斜杠（TOML 基本字符串里反斜杠要转义）。
    /// </summary>
    private static string ToTomlPath(string? path, string steamPath)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;

        var full = Path.GetFullPath(path.Trim());
        if (!string.IsNullOrWhiteSpace(steamPath) && Directory.Exists(steamPath))
            full = Path.GetRelativePath(Path.GetFullPath(steamPath), full);
        return full.Replace('\\', '/');
    }

    /// <summary>判断路径是否指向同一目录（大小写与结尾分隔符不敏感）</summary>
    private static bool PathsEqual(string a, string b) =>
        string.Equals(
            a.Trim().Replace('\\', '/').TrimEnd('/'),
            b.Trim().Replace('\\', '/').TrimEnd('/'),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>匹配段内的 mode = "normal|compat" 行（容忍行内注释与空白）</summary>
    private static bool TryParseModeLine(string line, out string mode)
    {
        mode = "";
        var trimmed = line.Trim();
        if (trimmed.StartsWith("#") || !trimmed.StartsWith("mode")) return false;

        var eq = trimmed.IndexOf('=');
        if (eq < 0) return false;

        var value = trimmed[(eq + 1)..];
        var hash = value.IndexOf('#');
        if (hash >= 0) value = value[..hash];
        value = value.Trim().Trim('"');

        if (value != "normal" && value != "compat") return false;
        mode = value;
        return true;
    }

    /// <summary>匹配段内的 `key = "值"` 行（跳过注释，容忍行内注释与空白，值去掉引号）</summary>
    private static bool TryParseKeyLine(string line, string key, out string value)
    {
        value = "";
        var trimmed = line.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith('#')) return false;

        var eq = trimmed.IndexOf('=');
        if (eq < 0) return false;
        if (trimmed[..eq].Trim() != key) return false;

        var raw = trimmed[(eq + 1)..];
        var hash = raw.IndexOf('#');
        if (hash >= 0) raw = raw[..hash];
        value = raw.Trim().Trim('"').Trim('\'');
        return value.Length > 0;
    }

    /// <summary>
    /// 自检（挂 <c>OSTGUI.exe --trainer-selftest</c> 链）：[presence] display 的读写往返，
    /// 以及旧版 dwmapi 代理清理的目标识别、备份保留、占用报错与注入清单排除。全通过返回空串。
    /// </summary>
    public static string SelfCheck()
    {
        var path = Path.Combine(Path.GetTempPath(),
            "ostgui-presence-selftest-" + Environment.ProcessId + ".toml");
        try
        {
            File.WriteAllText(path, string.Join("\n", new[]
            {
                "# 顶部注释",
                "[denuvo]",
                "mode = \"compat\"",
                "",
                "[presence]",
                "# 保留这行注释",
                "display = \"none\"  # 行内注释",
                "",
                "[lua]",
                "paths = [\"config/lua\"]",
                "",
            }));

            if (ReadPresenceDisplayAt(path) != "none")
                return "presence 自检：已有 display 没读到";

            if (!WritePresenceDisplayAt(path, "spacewar").success)
                return "presence 自检：写入已有段失败";
            if (ReadPresenceDisplayAt(path) != "spacewar")
                return "presence 自检：写入后回读不匹配";

            var text = File.ReadAllText(path);
            if (!text.Contains("# 保留这行注释")) return "presence 自检：段内注释被删";
            if (!text.Contains("mode = \"compat\"")) return "presence 自检：denuvo 段被改";
            if (!text.Contains("paths = [\"config/lua\"]")) return "presence 自检：lua 段被改";

            File.WriteAllText(path, "[lua]\npaths = []\n");
            if (!WritePresenceDisplayAt(path, "none").success)
                return "presence 自检：缺段追加失败";
            if (ReadPresenceDisplayAt(path) != "none")
                return "presence 自检：追加后回读不匹配";

            var before = File.ReadAllText(path);
            if (WritePresenceDisplayAt(path, "hidden").success)
                return "presence 自检：非法值未被拒绝";
            if (File.ReadAllText(path) != before)
                return "presence 自检：拒写后文件被改";

            if (Array.IndexOf(OstDlls, LegacyProxyDll) >= 0)
                return "dll 自检：旧版 dwmapi 代理仍在注入清单中";

            var dllDir = Path.Combine(Path.GetTempPath(), "ostgui-dll-selftest-" + Environment.ProcessId);
            Directory.CreateDirectory(dllDir);
            try
            {
                var legacy = Path.Combine(dllDir, LegacyProxyDll);
                var backup = legacy + BackupSuffix;

                var absent = RemoveLegacyProxyAt(dllDir);
                if (absent.removed || absent.error is not null)
                    return "dll 自检：没有旧代理时清理结果不为空";

                File.WriteAllText(backup, "keep backup");
                File.WriteAllText(legacy, "legacy proxy placeholder");
                var cleaned = RemoveLegacyProxyAt(dllDir);
                if (!cleaned.removed || cleaned.error is not null || File.Exists(legacy))
                    return "dll 自检：旧代理未被清理";
                if (!File.Exists(backup))
                    return "dll 自检：清理旧代理时误删备份";

                var systemDll = Path.Combine(Environment.SystemDirectory, LegacyProxyDll);
                if (File.Exists(systemDll))
                {
                    File.Copy(systemDll, legacy);
                    var kept = RemoveLegacyProxyAt(dllDir);
                    if (kept.removed || kept.error is not null || !File.Exists(legacy))
                        return "dll 自检：带版本信息的系统 dwmapi 被误清理";
                    File.Delete(legacy);
                }

                File.WriteAllText(legacy, "legacy proxy placeholder");
                using (var hold = new FileStream(legacy, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var blocked = RemoveLegacyProxyAt(dllDir);
                    if (blocked.removed || blocked.error is null || !File.Exists(legacy))
                        return "dll 自检：旧代理清理失败时未返回原因";
                }
            }
            finally
            {
                try { Directory.Delete(dllDir, true); } catch { }
            }

            return "";
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }

    /// <summary>
    /// 清理旧版本注入的 dwmapi.dll 代理。带厂商或产品版本资源的同名文件
    /// 按系统/用户自有文件保留；旧版留下的 .ostgui_bak 不恢复，避免把代理
    /// 或其他同名版本带回来。Steam 自带该 DLL 的引用会改从系统目录加载。
    /// </summary>
    public (bool removed, string? error) RemoveLegacyProxy()
    {
        var steamPath = _steamService.GetSteamPath();
        return string.IsNullOrEmpty(steamPath) ? (false, null) : RemoveLegacyProxyAt(steamPath);
    }

    private static (bool removed, string? error) RemoveLegacyProxyAt(string steamPath)
    {
        var path = Path.Combine(steamPath, LegacyProxyDll);
        if (!File.Exists(path)) return (false, null);

        try
        {
            var version = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            if (!string.IsNullOrWhiteSpace(version.CompanyName)
                || !string.IsNullOrWhiteSpace(version.ProductName)
                || !string.IsNullOrWhiteSpace(version.FileDescription)
                || !string.IsNullOrWhiteSpace(version.OriginalFilename))
                return (false, null);
            File.Delete(path);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// 已部署内核 DLL 的版本号（读 DLL 自带的 Windows 版本资源，如 1.1.3）。
    /// 取不到（未部署 / 内核没带版本资源）返回 null。
    /// </summary>
    public string? GetKernelVersion()
    {
        var steamPath = _steamService.GetSteamPath();
        if (string.IsNullOrEmpty(steamPath)) return null;

        var path = Path.Combine(steamPath, "OpenSteamTool.dll");
        if (!File.Exists(path)) return null;

        var version = System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileVersion;
        if (string.IsNullOrEmpty(version)) return null;

        var parts = version.Split('.');
        return parts.Length >= 3 ? $"{parts[0]}.{parts[1]}.{parts[2]}" : version;
    }

    /// <summary>
    /// 检查 OST DLL 是否已注入
    /// </summary>
    public bool IsOSTDllInjected()
    {
        var steamPath = _steamService.GetSteamPath();
        if (string.IsNullOrEmpty(steamPath)) return false;

        foreach (var dll in OstDlls)
        {
            var path = Path.Combine(steamPath, dll);
            if (!File.Exists(path)) return false;
        }
        return true;
    }

    /// <summary>
    /// 注入 OST DLL（从指定的源目录复制到 Steam 根目录）
    /// </summary>
    public async Task<(bool success, string message)> InjectOstDllAsync(string sourceDir)
    {
        var steamPath = _steamService.GetSteamPath();
        if (string.IsNullOrEmpty(steamPath))
            return (false, "Steam 路径未设置，请先在设置中配置 Steam 路径。");

        if (!Directory.Exists(sourceDir))
            return (false, $"源目录不存在：{sourceDir}");

        var (legacyRemoved, legacyError) = RemoveLegacyProxyAt(steamPath);
        if (legacyError is not null)
            return (false, $"清理旧版 {LegacyProxyDll} 代理失败：{legacyError}");

        var copied = new List<string>();
        var errors = new List<string>();

        foreach (var dll in OstDlls)
        {
            try
            {
                var src = Path.Combine(sourceDir, dll);
                var dest = Path.Combine(steamPath, dll);

                if (!File.Exists(src))
                {
                    errors.Add($"缺少文件：{dll}");
                    continue;
                }

                // 备份现有文件
                if (File.Exists(dest))
                {
                    var bak = dest + BackupSuffix;
                    File.Copy(dest, bak, true);
                }

                await Task.Run(() => File.Copy(src, dest, true));
                copied.Add(dll);
            }
            catch (Exception ex)
            {
                errors.Add($"复制 {dll} 失败：{ex.Message}");
            }
        }

        var legacyNote = legacyRemoved ? $"\n已清理旧版 {LegacyProxyDll} 代理。" : "";
        if (errors.Count > 0 && copied.Count == 0)
            return (false, $"注入失败:\n{string.Join("\n", errors)}");

        if (errors.Count > 0)
            return (true, $"部分成功：已注入 {string.Join(", ", copied)}\n警告：\n{string.Join("\n", errors)}{legacyNote}");

        return (true, $"OST DLL 已全部注入到 Steam 目录：\n{steamPath}\n\n注入文件：{string.Join(", ", copied)}{legacyNote}");
    }

    /// <summary>
    /// 卸载 OST DLL（从 Steam 根目录删除并恢复备份）
    /// </summary>
    public async Task<(bool success, string message)> UnloadOstDllAsync()
    {
        var steamPath = _steamService.GetSteamPath();
        if (string.IsNullOrEmpty(steamPath))
            return (false, "Steam 路径未设置。");

        var removed = new List<string>();
        var errors = new List<string>();

        // 旧版 dwmapi 代理只移除，不恢复它的备份；新增的两个 DLL 仍按原规则还原。
        var (legacyRemoved, legacyError) = RemoveLegacyProxyAt(steamPath);
        if (legacyRemoved) removed.Add(LegacyProxyDll);
        if (legacyError is not null) errors.Add($"删除 {LegacyProxyDll} 失败：{legacyError}");

        foreach (var dll in OstDlls)
        {
            try
            {
                var path = Path.Combine(steamPath, dll);
                if (File.Exists(path))
                {
                    await Task.Run(() => File.Delete(path));
                    removed.Add(dll);
                }

                // 恢复备份
                var bak = path + BackupSuffix;
                if (File.Exists(bak))
                {
                    File.Move(bak, path);
                }
            }
            catch (Exception ex)
            {
                errors.Add($"删除 {dll} 失败：{ex.Message}");
            }
        }

        if (errors.Count > 0 && removed.Count == 0)
            return (false, $"卸载失败:\n{string.Join("\n", errors)}");

        var msg = removed.Count > 0
            ? $"已从 Steam 目录移除：{string.Join(", ", removed)}"
            : "未发现 OST DLL 文件。";
        if (errors.Count > 0)
            msg += $"\n警告：\n{string.Join("\n", errors)}";

        return (true, msg);
    }
}
