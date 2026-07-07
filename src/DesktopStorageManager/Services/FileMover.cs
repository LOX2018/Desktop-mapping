using DesktopStorageManager.Utils;

namespace DesktopStorageManager.Services;

/// <summary>
/// 文件移动服务，支持重试和同名冲突处理
/// </summary>
public class FileMover
{
    /// <summary>
    /// 移动文件到目标目录
    /// </summary>
    public string? Move(string sourcePath, string targetDir, int maxRetries = 3)
    {
        if (!File.Exists(sourcePath))
        {
            Logger.Warn($"源文件不存在: {sourcePath}");
            return null;
        }

        var fileName = Path.GetFileName(sourcePath);
        var destPath = Path.Combine(targetDir, fileName);
        destPath = ResolveConflict(destPath, targetDir, fileName);

        for (int attempt = 1; attempt <= maxRetries; attempt++)
        {
            try
            {
                Directory.CreateDirectory(targetDir);
                File.Move(sourcePath, destPath);
                Logger.Info($"文件移动: {sourcePath} -> {destPath}");
                
                // 通知资源管理器刷新显示
                ShellHelper.NotifyFileRenamed(sourcePath, destPath);
                
                return destPath;
            }
            catch (IOException ex) when (attempt < maxRetries)
            {
                var delay = attempt * 500;
                Logger.Warn($"文件移动失败（第{attempt}次），{delay}ms 后重试: {ex.Message}");
                Thread.Sleep(delay);
            }
            catch (Exception ex)
            {
                Logger.Error($"文件移动失败: {sourcePath} -> {destPath}", ex);
                return null;
            }
        }

        Logger.Error($"文件移动失败，已达最大重试次数: {sourcePath}");
        return null;
    }

    private static string ResolveConflict(string destPath, string targetDir, string fileName)
    {
        if (!File.Exists(destPath)) return destPath;

        var nameWithoutExt = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        int counter = 2;
        string newPath;
        do
        {
            newPath = Path.Combine(targetDir, $"{nameWithoutExt}({counter}){ext}");
            counter++;
        } while (File.Exists(newPath));

        Logger.Info($"文件同名冲突，重命名为: {Path.GetFileName(newPath)}");
        return newPath;
    }
}
