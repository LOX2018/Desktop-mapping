using DesktopStorageManager.Watcher;

namespace DesktopStorageManager.Utils;

/// <summary>
/// 离线缺失快捷方式的确认清理。
/// 对“快捷方式已不在桌面、但目标仍在磁盘”的联动记录（即程序未运行时被删除/移走的 lnk），
/// 在用户显式确认后删除目标数据并清理索引。不自动执行，避免误删“被移到别处”的真实数据。
/// </summary>
public static class ShortcutCleanupHelper
{
    /// <summary>
    /// 清理所有“快捷方式缺失”的联动记录（调用方需先向用户确认）。
    /// </summary>
    /// <returns>(删除目标数, 仅清理索引数, 失败数)</returns>
    public static (int TargetDeleted, int IndexOnlyRemoved, int Failed) CleanupOfflineMissing(ShortcutIndexStore store)
    {
        store.Load();
        int targetDeleted = 0, indexOnlyRemoved = 0, failed = 0;
        foreach (var r in store.GetEntries())
        {
            // 仅处理快捷方式已不在磁盘的条目（离线删除或移走）
            if (File.Exists(r.ShortcutPath)) continue;

            if (File.Exists(r.TargetPath) || Directory.Exists(r.TargetPath))
            {
                var (ok, err) = TargetDeleter.TryDelete(r.TargetPath);
                if (ok)
                {
                    store.Remove(r.ShortcutPath);
                    targetDeleted++;
                    Logger.Info($"已清理离线缺失目标: {r.TargetPath}");
                }
                else
                {
                    failed++;
                    Logger.Error($"清理离线缺失目标失败: {r.TargetPath} - {err}");
                }
            }
            else
            {
                // 目标也已不存在：仅清理陈旧索引
                store.Remove(r.ShortcutPath);
                indexOnlyRemoved++;
                Logger.Info($"清理离线缺失索引（目标已不存在）: {r.ShortcutPath}");
            }
        }
        return (targetDeleted, indexOnlyRemoved, failed);
    }
}
