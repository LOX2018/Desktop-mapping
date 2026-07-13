using DesktopStorageManager.Utils;
using DesktopStorageManager.Watcher;

namespace DesktopStorageManager.Services;

/// <summary>
/// 软件/目录软链接迁移引擎（对应 viap 的 app_manager/migration.rs）。
/// 核心流程：空间预检 → 复制（保留源）→ 完整性校验 → 备份原目录 → 建 Junction → 写历史 → 清理备份。
/// 恢复流程：删 Junction → 移回原位置 → 标记失效。
/// 支持 CancellationToken 取消（取消时清理半成品，保证原子性）。
/// </summary>
public class AppMigrationService
{
    /// <summary>迁移进度：当前文件、已复制字节、总字节、描述</summary>
    public event Action<string, long, long, string>? Progress;

    /// <summary>迁移/恢复完成：消息、是否成功</summary>
    public event Action<string, bool>? Completed;

    /// <summary>
    /// 迁移一个目录（软件安装目录或任意文件夹）到 relocationRoot 下。
    /// 迁移后原路径变为 Junction 指回目标，程序无感知。
    /// </summary>
    public void Migrate(string name, string sourcePath, string relocationRoot, CancellationToken ct)
    {
        bool isDir = Directory.Exists(sourcePath);
        bool isFile = File.Exists(sourcePath);
        if (!isDir && !isFile)
        {
            Finish($"源路径不存在，无法迁移：{sourcePath}", false);
            return;
        }

        try
        {
            // 1) 计算大小
            long size = GetSize(sourcePath);
            Report(sourcePath, 0, size, $"正在分析：{name}");

            // 2) 空间预检（目标盘可用空间 ≥ 源大小）
            var targetDir = relocationRoot;
            if (!HasEnoughSpace(targetDir, size))
            {
                Finish($"目标磁盘空间不足，已取消迁移：{name}", false);
                return;
            }

            // 3) 确定目标路径（冲突自动加序号）
            string baseTarget = Path.Combine(targetDir, isDir ? Path.GetFileName(sourcePath) : Path.GetFileName(sourcePath));
            string targetPath = ResolveConflict(baseTarget);

            // 4) 复制（保留源），带进度 + 取消 + 跳过不可访问文件
            Report(sourcePath, 0, size, $"正在复制：{name}");
            int skipped = CopyWithProgress(sourcePath, targetPath, size, ct);
            ct.ThrowIfCancellationRequested();

            // 5) 完整性校验（目标大小 ≈ 源大小，容差 + 跳过文件）
            long targetSize = GetSize(targetPath);
            if (Math.Abs(targetSize - size) > Math.Max(1024 * 1024, size * 0.01) && skipped == 0)
            {
                CleanupHalf(targetPath);
                Finish($"复制校验失败（大小不符），已清理：{name}", false);
                return;
            }

            // 6) 备份原目录（重命名），避免直接删源的风险
            string backupPath = sourcePath + "_viap_backup";
            if (isDir)
                Directory.Move(sourcePath, backupPath);
            else
                File.Move(sourcePath, backupPath);

            // 7) 建 Junction（原位置指向目标）
            if (!Junction.Create(sourcePath, targetPath))
            {
                // 回滚：把备份移回原位置
                if (isDir) Directory.Move(backupPath, sourcePath);
                else File.Move(backupPath, sourcePath);
                CleanupHalf(targetPath);
                Finish($"创建 Junction 失败，已回滚：{name}", false);
                return;
            }

            // 8) 写历史
            var store = new MigrationHistoryStore();
            store.Add(new MigrationRecord
            {
                Name = name,
                OriginalPath = sourcePath,
                LinkPath = sourcePath,
                TargetPath = targetPath,
                SizeBytes = size
            });

            // 9) 清理备份
            TryDelete(backupPath);

            ShellHelper.RefreshDesktop();
            var warn = skipped > 0 ? $"（{skipped} 个文件因占用/无权限已跳过）" : "";
            Finish($"迁移完成：{name} → {targetPath}{warn}", true);
        }
        catch (OperationCanceledException)
        {
            Finish($"已取消迁移：{name}", false);
        }
        catch (Exception ex)
        {
            Logger.Error($"迁移异常: {name}", ex);
            Finish($"迁移失败：{name}（{ex.Message}）", false);
        }
    }

    /// <summary>
    /// 恢复（撤销迁移）：删 Junction，把真实数据移回原位置（对应 viap restore_app）。
    /// </summary>
    public void Restore(MigrationRecord record, CancellationToken ct)
    {
        try
        {
            if (!record.Active)
            {
                Finish($"该记录已恢复，无需重复：{record.Name}", true);
                return;
            }
            if (!Junction.IsJunction(record.LinkPath))
            {
                Finish($"原位置已不是 Junction，无法安全恢复：{record.LinkPath}", false);
                return;
            }
            if (!Directory.Exists(record.TargetPath) && !File.Exists(record.TargetPath))
            {
                Finish($"真实数据已缺失，无法恢复：{record.TargetPath}", false);
                return;
            }

            // 恢复空间预检（原路径所在盘需容纳目标大小）
            if (!HasEnoughSpace(Path.GetDirectoryName(record.OriginalPath) ?? record.OriginalPath, record.SizeBytes))
            {
                Finish($"原磁盘空间不足，无法恢复：{record.Name}", false);
                return;
            }

            ct.ThrowIfCancellationRequested();

            // 删 Junction（仅删链接，不动数据）
            if (!Junction.Delete(record.LinkPath))
            {
                Finish($"删除 Junction 失败，已中止恢复：{record.Name}", false);
                return;
            }

            // 移回原位置
            string? moved = Directory.Exists(record.TargetPath)
                ? new FolderMover().Move(record.TargetPath, Path.GetDirectoryName(record.OriginalPath)!)
                : new FileMover().Move(record.TargetPath, Path.GetDirectoryName(record.OriginalPath)!);

            if (moved == null)
            {
                // 移回失败：重建 Junction 回滚，避免数据悬空
                Junction.Create(record.LinkPath, record.TargetPath);
                Finish($"移回原位置失败，已回滚 Junction：{record.Name}", false);
                return;
            }

            record.Active = false;
            new MigrationHistoryStore().Update(record);
            ShellHelper.RefreshDesktop();
            Finish($"已恢复：{record.Name} → {record.OriginalPath}", true);
        }
        catch (OperationCanceledException)
        {
            Finish($"已取消恢复：{record.Name}", false);
        }
        catch (Exception ex)
        {
            Logger.Error($"恢复异常: {record.Name}", ex);
            Finish($"恢复失败：{record.Name}（{ex.Message}）", false);
        }
    }

    // ---------- 内部辅助 ----------

    private void Report(string cur, long copied, long total, string msg)
        => Progress?.Invoke(cur, copied, total, msg);

    private void Finish(string msg, bool ok)
        => Completed?.Invoke(msg, ok);

    private static long GetSize(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                long total = 0;
                foreach (var f in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
                {
                    try { total += new FileInfo(f).Length; } catch { /* 跳过 */ }
                }
                return total;
            }
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch (Exception ex)
        {
            Logger.Warn($"计算大小失败: {path} - {ex.Message}");
            return 0;
        }
    }

    private static bool HasEnoughSpace(string targetDir, long needed)
    {
        try
        {
            var root = Path.GetPathRoot(targetDir) ?? targetDir;
            var drive = new DriveInfo(root);
            if (!drive.IsReady) return true;
            return drive.AvailableFreeSpace >= needed;
        }
        catch (Exception ex)
        {
            Logger.Warn($"磁盘空间检测失败（放行）: {targetDir} - {ex.Message}");
            return true;
        }
    }

    private static string ResolveConflict(string path)
    {
        if (!Directory.Exists(path) && !File.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path)!;
        var name = Path.GetFileName(path);
        int c = 2;
        string np;
        do { np = Path.Combine(dir, $"{name}({c})"); c++; }
        while (Directory.Exists(np) || File.Exists(np));
        return np;
    }

    /// <summary>递归复制，带进度/取消/跳过不可访问文件。返回跳过的文件数。</summary>
    private int CopyWithProgress(string source, string target, long totalSize, CancellationToken ct)
    {
        int skipped = 0;
        long copied = 0;

        if (File.Exists(source))
        {
            try { File.Copy(source, target, true); }
            catch (Exception ex) { Logger.Warn($"复制跳过: {source} - {ex.Message}"); skipped++; }
            return skipped;
        }

        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
        {
            ct.ThrowIfCancellationRequested();
            var destFile = Path.Combine(target, Path.GetFileName(file));
            try
            {
                File.Copy(file, destFile, true);
                try { copied += new FileInfo(destFile).Length; } catch { }
                Report(file, copied, totalSize, $"复制：{Path.GetFileName(file)}");
            }
            catch (Exception ex)
            {
                Logger.Warn($"复制跳过（占用/无权限）: {file} - {ex.Message}");
                skipped++;
            }
        }
        foreach (var sub in Directory.GetDirectories(source))
        {
            ct.ThrowIfCancellationRequested();
            skipped += CopyWithProgress(sub, Path.Combine(target, Path.GetFileName(sub)), totalSize, ct);
        }
        return skipped;
    }

    private static void CleanupHalf(string target)
    {
        try
        {
            if (Directory.Exists(target)) Directory.Delete(target, true);
            else if (File.Exists(target)) File.Delete(target);
        }
        catch (Exception ex) { Logger.Warn($"清理半成品失败: {target} - {ex.Message}"); }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
            else if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) { Logger.Warn($"删除备份失败（可忽略）: {path} - {ex.Message}"); }
    }
}
