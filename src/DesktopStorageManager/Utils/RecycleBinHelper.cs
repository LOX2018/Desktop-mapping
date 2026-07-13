using System.IO;
using System.Text;

namespace DesktopStorageManager.Utils;

/// <summary>
/// 回收站检测：判断某个原始路径的文件是否“最近被删除到回收站”。
///
/// 用途：区分“真正删除”与“被移动/剪切到别处”。
/// FileSystemWatcher 只能监控桌面单个目录，无法得知文件去向——
/// 把 lnk 移出桌面与删除 lnk，对桌面而言都表现为 Deleted 事件。
/// 通过检查回收站中是否存在“同一原始完整路径、且删除时间在最近窗口内”的项，
/// 即可判定这是“删除”（进回收站）还是“移动”（未进回收站）。
///
/// 实现方式：直接解析各盘 $Recycle.Bin 下的 $I 元数据文件（无需 COM），
/// 通过“完整原始路径精确比对（忽略大小写）”避免误判同名/近名文件。
/// </summary>
public static class RecycleBinHelper
{
    /// <summary>
    /// 判断 originalPath 是否在最近 within 时间窗口内被删除进了回收站。
    /// 采用完整路径精确匹配（OrdinalIgnoreCase），不会命中仅文件名相似的其它项。
    /// </summary>
    public static bool WasRecentlyRecycled(string originalPath, TimeSpan within)
    {
        if (string.IsNullOrWhiteSpace(originalPath)) return false;

        DateTime earliest = DateTime.Now - within;

        foreach (var iFile in EnumerateInfoFiles())
        {
            try
            {
                var (path, deletedAt) = ParseInfoFile(iFile);
                if (path == null) continue;

                if (string.Equals(path, originalPath, StringComparison.OrdinalIgnoreCase)
                    && deletedAt >= earliest)
                {
                    return true;
                }
            }
            catch
            {
                // 单个文件解析失败不影响整体判断
            }
        }
        return false;
    }

    /// <summary>枚举所有可访问盘符 $Recycle.Bin 下的 $I 元数据文件路径。</summary>
    private static IEnumerable<string> EnumerateInfoFiles()
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            string binRoot;
            try
            {
                if (!drive.IsReady) continue;
                binRoot = Path.Combine(drive.RootDirectory.FullName, "$Recycle.Bin");
                if (!Directory.Exists(binRoot)) continue;
            }
            catch
            {
                continue;
            }

            IEnumerable<string> sidDirs;
            try
            {
                sidDirs = Directory.EnumerateDirectories(binRoot);
            }
            catch
            {
                continue; // 无权限访问该盘回收站根，跳过
            }

            foreach (var sidDir in sidDirs)
            {
                IEnumerable<string> files;
                try
                {
                    // $I 开头的是元数据文件（记录原始路径/大小/删除时间）
                    files = Directory.EnumerateFiles(sidDir, "$I*", SearchOption.TopDirectoryOnly);
                }
                catch
                {
                    continue; // 通常是其它用户 SID 目录，无权限，跳过
                }

                foreach (var f in files)
                    yield return f;
            }
        }
    }

    /// <summary>
    /// 解析 $I 元数据文件，返回 (原始完整路径, 删除时间)。
    /// 兼容两种格式：
    ///   v1 (Vista~Win8.0)：header 版本=1，路径为固定 260 字符 UTF-16。
    ///   v2 (Win10/11)     ：header 版本=2，先 4 字节路径字符数，再变长 UTF-16 路径。
    /// 头部固定：版本(8) + 原始大小(8) + 删除时间FILETIME(8)。
    /// </summary>
    private static (string? Path, DateTime DeletedAt) ParseInfoFile(string infoFilePath)
    {
        byte[] data = File.ReadAllBytes(infoFilePath);
        if (data.Length < 24) return (null, default);

        long version = BitConverter.ToInt64(data, 0);
        long deletedFileTime = BitConverter.ToInt64(data, 16);

        DateTime deletedAt;
        try
        {
            deletedAt = DateTime.FromFileTime(deletedFileTime);
        }
        catch
        {
            deletedAt = DateTime.MinValue;
        }

        string? path = null;

        if (version >= 2)
        {
            if (data.Length < 28) return (null, deletedAt);
            int charCount = BitConverter.ToInt32(data, 24); // 含结尾的 \0
            int byteCount = charCount * 2;
            int start = 28;
            if (charCount > 0 && start + byteCount <= data.Length)
            {
                path = Encoding.Unicode.GetString(data, start, byteCount).TrimEnd('\0');
            }
        }
        else
        {
            // v1：路径为固定 520 字节（260 个 UTF-16 字符）
            int start = 24;
            int maxBytes = Math.Min(520, data.Length - start);
            if (maxBytes > 0)
            {
                path = Encoding.Unicode.GetString(data, start, maxBytes).TrimEnd('\0');
                int nul = path.IndexOf('\0');
                if (nul >= 0) path = path.Substring(0, nul);
            }
        }

        return (string.IsNullOrEmpty(path) ? null : path, deletedAt);
    }
}
