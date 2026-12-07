using System.Diagnostics;

namespace OSTGUI.Services;

/// <summary>
/// 打开外部链接 / 目录 / 定位文件的唯一入口。
///
/// <para><b>为什么必须走这里</b>：<c>new ProcessStartInfo { UseShellExecute = true }</c> 的
/// <c>Process.Start</c> 会在**调用线程**上同步等 shell 起来，放在 UI 线程就会卡住消息泵，
/// 表现为「点一下转圈 / 界面卡死」；卡住期间再关窗口还容易踩 WinUI 的拆解崩溃。
/// 所以链接与目录走 WinRT <c>Launcher</c>（本来就异步），必须用 explorer 的场景
/// （要「打开并选中某个文件」）则包一层 <c>Task.Run</c>。</para>
/// </summary>
public static class UrlLauncher
{
    /// <summary>异步打开；返回 false 表示系统没有能处理它的程序。异常不抛，只记日志。</summary>
    public static async Task<bool> OpenAsync(string url)
    {
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                LogService.Diag($"打开链接失败：URL 无效 {url}");
                return false;
            }

            var ok = await Windows.System.Launcher.LaunchUriAsync(uri);
            if (!ok) LogService.Diag($"打开链接失败（系统里没有可处理它的程序）：{url}");
            return ok;
        }
        catch (Exception ex)
        {
            LogService.Diag($"打开链接异常：{url} -> {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    /// <summary>发即忘版，给事件处理器用；异常已在内部处理。</summary>
    public static void Open(string url) => _ = OpenAsync(url);

    /// <summary>
    /// 用资源管理器打开一个目录。走 <c>Launcher</c> 而不是 <c>explorer.exe</c> + ShellExecute：
    /// 后者会在调用线程上同步等 shell 起来，在 UI 线程上表现为点一下卡住。
    /// 目录不存在时先建出来（用户点了「打开数据文件夹」总得看到东西）。
    /// </summary>
    public static async Task<bool> OpenFolderAsync(string folderPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(folderPath)) return false;
            Directory.CreateDirectory(folderPath);
            return await Windows.System.Launcher.LaunchFolderPathAsync(folderPath);
        }
        catch (Exception ex)
        {
            LogService.Diag($"打开目录异常：{folderPath} -> {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    /// <summary>发即忘版，给事件处理器用。</summary>
    public static void OpenFolder(string folderPath) => _ = OpenFolderAsync(folderPath);

    /// <summary>
    /// 用资源管理器打开一个目录，并选中其中的某个文件（等同 <c>explorer /select,</c>）。
    /// <c>Launcher</c> 没有「打开并选中」这个能力，只能用 explorer，但必须放到后台线程：
    /// ShellExecute 会在调用线程上同步等 shell 起来，在 UI 线程上就是「点一下转圈」。
    /// </summary>
    public static Task<bool> RevealFileAsync(string filePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(filePath)) return Task.FromResult(false);

            // 文件不存在时 explorer 会打开上级目录；先建空文件，保证 /select 有目标
            var dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (!File.Exists(filePath)) File.WriteAllText(filePath, string.Empty);

            // Task.Run：把同步等 shell 挪出 UI 线程
            return Task.Run(() =>
            {
                try
                {
                    using var p = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{filePath}\"")
                    {
                        UseShellExecute = true
                    });
                    return p is not null;
                }
                catch (Exception ex)
                {
                    LogService.Diag($"定位文件异常：{filePath} -> {ex.GetType().Name}: {ex.Message}");
                    return false;
                }
            });
        }
        catch (Exception ex)
        {
            LogService.Diag($"定位文件异常：{filePath} -> {ex.GetType().Name}: {ex.Message}");
            return Task.FromResult(false);
        }
    }

    /// <summary>发即忘版，给事件处理器用。</summary>
    public static void RevealFile(string filePath) => _ = RevealFileAsync(filePath);
}
