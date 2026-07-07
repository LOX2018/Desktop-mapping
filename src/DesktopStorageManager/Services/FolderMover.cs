using DesktopStorageManager.Utils;

namespace DesktopStorageManager.Services;

/// <summary>
/// 文件夹移动服务，支持同盘符/跨盘符移动、同名冲突处理、重试机制
/// </summary>
public class FolderMover
{
    /// <summary>
    /// 移动文件夹到目标路径
    /// </summary>
    /// <param name="sourcePath">源文件夹完整路径</param>
    /// <param name="targetDir">目标目录（文件夹将被移入此目录）</param>
    /// <param name="maxRetries">最大重试次数</param>
    /// <returns>移动后的最终路径，失败返回 null</returns>
    public string? Move(string sourcePath, string targetDir, int maxRetries = 3)
    {
        if (!Directory.Exists(sourcePath))
        {
            Logger.Warn($"源文件夹不存在: {sourcePath}");
            return null;
        }

        var folderName = Path.GetFileName(sourcePath);
        var destPath = Path.Combine(targetDir, folderName);
        destPath = ResolveConflict(destPath, targetDir, folderName);

        for (int attempt = 1; attempt <= maxRetries; attempt++)
        {
            try
            {
                Directory.CreateDirectory(targetDir);

                if (IsSameDrive(sourcePath, destPath))
                {
                    // 同盘符：直接移动
                    Directory.Move(sourcePath, destPath);
                    Logger.Info($"[同盘符移动] {sourcePath} -> {destPath}");
                }
                else
                {
                    // 跨盘符：复制后删除
                    CopyDirectory(sourcePath, destPath);
                    Directory.Delete(sourcePath, true);
                    Logger.Info($"[跨盘符移动] {sourcePath} -> {destPath}");
                }

                // 通知资源管理器刷新显示
                ShellHelper.NotifyFileRenamed(sourcePath, destPath);

                return destPath;
            }
            catch (IOException ex) when (attempt < maxRetries)
            {
                var delay = attempt * 1000; // 指数退避：1s, 2s, 3s
                Logger.Warn($"移动失败（第{attempt}次），{delay}ms 后重试: {ex.Message}");
                Thread.Sleep(delay);
            }
            catch (Exception ex)
            {
                Logger.Error($"移动文件夹失败: {sourcePath} -> {destPath}", ex);
                return null;
            }
        }

        Logger.Error($"移动文件夹失败，已达最大重试次数: {sourcePath}");
        return null;
    }

    /// <summary>
    /// 处理同名冲突，自动添加序号后缀
    /// </summary>
    private static string ResolveConflict(string destPath, string targetDir, string folderName)
    {
        if (!Directory.Exists(destPath))
            return destPath;

        int counter = 2;
        string newPath;
        do
        {
            newPath = Path.Combine(targetDir, $"{folderName}({counter})");
            counter++;
        } while (Directory.Exists(newPath));

        Logger.Info($"同名冲突，重命名为: {newPath}");
        return newPath;
    }

    /// <summary>
    /// 判断两个路径是否在同一驱动器
    /// </summary>
    private static bool IsSameDrive(string path1, string path2)
    {
        var root1 = Path.GetPathRoot(path1);
        var root2 = Path.GetPathRoot(path2);
        return string.Equals(root1, root2, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 递归复制目录
    /// </summary>
    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);

        foreach (var file in Directory.GetFiles(sourceDir))
        {
            var destFile = Path.Combine(destDir, Path.GetFileName(file));
            File.Copy(file, destFile, true);
        }

        foreach (var subDir in Directory.GetDirectories(sourceDir))
        {
            var destSubDir = Path.Combine(destDir, Path.GetFileName(subDir));
            CopyDirectory(subDir, destSubDir);
        }
    }
}
