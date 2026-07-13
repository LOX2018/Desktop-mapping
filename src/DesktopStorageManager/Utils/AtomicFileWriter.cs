using System.Text;

namespace DesktopStorageManager.Utils;

/// <summary>
/// 原子化文件写入工具（借鉴 viap 的持久化策略）。
/// 先写临时文件(.tmp)，再重命名覆盖目标文件；覆盖前自动备份上一版本到 .bak，
/// 防止断电/崩溃导致数据损坏或写入半成品 JSON。
/// </summary>
public static class AtomicFileWriter
{
    /// <summary>
    /// 原子方式写入文本到 path。写入失败抛异常，调用方负责上层兜底。
    /// </summary>
    public static void WriteAllText(string path, string content, Encoding? encoding = null)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tmp = path + ".tmp";
        var bak = path + ".bak";

        // 1) 先写临时文件，确保内容完整落盘
        File.WriteAllText(tmp, content, encoding ?? Encoding.UTF8);

        // 2) 备份上一版本（若存在且有效）
        if (File.Exists(path))
        {
            try { File.Copy(path, bak, true); }
            catch (Exception ex) { Logger.Warn($"备份旧文件失败（不影响写入）: {bak} - {ex.Message}"); }
        }

        // 3) 删除旧文件并重命名临时文件（同卷 rename 为原子操作）
        if (File.Exists(path))
            File.Delete(path);
        File.Move(tmp, path);
    }
}
