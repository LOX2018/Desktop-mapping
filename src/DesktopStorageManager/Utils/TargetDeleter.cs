using System.IO;

namespace DesktopStorageManager.Utils;

/// <summary>
/// 联动目标的删除工具：递归去只读 + junction/符号链接仅删链接自身 + 重试 + 二次校验。
/// 供 Watcher（运行时自动清理）与 UI（用户确认后清理离线缺失）共用，避免逻辑重复。
/// </summary>
public static class TargetDeleter
{
    private const int MaxAttempts = 3;
    private const int RetryDelayMs = 500;

    /// <summary>
    /// 带重试地删除联动目标（文件或文件夹）。
    /// 返回 (Success, Error)：成功时 Error 为 null；失败时给出最后一条异常信息。
    /// </summary>
    public static (bool Success, string? Error) TryDelete(string targetPath)
    {
        Exception? lastEx = null;
        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                if (Directory.Exists(targetPath))
                {
                    var dirInfo = new DirectoryInfo(targetPath);
                    if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                        dirInfo.Delete(false); // junction/符号链接目录：仅删链接自身，避免误删真实数据
                    else
                    {
                        StripReadOnlyAttributes(targetPath);
                        Directory.Delete(targetPath, true);
                    }
                }
                else if (File.Exists(targetPath))
                {
                    var fi = new FileInfo(targetPath);
                    if ((fi.Attributes & FileAttributes.ReparsePoint) != 0)
                        fi.Delete(); // 符号链接文件：仅删链接本身
                    else
                    {
                        if (fi.IsReadOnly) fi.IsReadOnly = false;
                        File.Delete(targetPath);
                    }
                }
                else
                {
                    return (true, null); // 目标已不存在，视为成功
                }

                // 二次校验：确认目标真正消失（部分占用场景 Delete 不抛异常但文件残留）
                if (File.Exists(targetPath) || Directory.Exists(targetPath))
                    throw new IOException("删除已执行但目标仍存在（可能仍被占用）");

                return (true, null);
            }
            catch (Exception ex)
            {
                lastEx = ex;
                Logger.Warn($"第 {attempt}/{MaxAttempts} 次尝试删除目标失败（{(attempt < MaxAttempts ? "将重试" : "已放弃")}）: {targetPath} - {ex.Message}");
                if (attempt < MaxAttempts)
                    Thread.Sleep(RetryDelayMs);
            }
        }
        return (false, lastEx?.Message);
    }

    /// <summary>
    /// 递归去除目录树内所有文件与子目录的只读属性，避免 Directory.Delete/File.Delete 因只读拒绝访问。
    /// </summary>
    public static void StripReadOnlyAttributes(string directory)
    {
        try
        {
            var dirInfo = new DirectoryInfo(directory);
            if ((dirInfo.Attributes & FileAttributes.ReadOnly) != 0)
                dirInfo.Attributes = dirInfo.Attributes & ~FileAttributes.ReadOnly;
        }
        catch { /* 目录本身可能无只读，忽略 */ }

        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    var fi = new FileInfo(file);
                    if (fi.IsReadOnly) fi.IsReadOnly = false;
                }
                catch { /* 跳过不可访问项 */ }
            }
            foreach (var sub in Directory.EnumerateDirectories(directory, "*", SearchOption.TopDirectoryOnly))
            {
                StripReadOnlyAttributes(sub);
            }
        }
        catch { /* 跳过不可访问项 */ }
    }
}
