using System.Text.Json;
using DesktopStorageManager.Utils;

namespace DesktopStorageManager.Watcher;

/// <summary>
/// 单条联动记录
/// </summary>
/// <param name="ShortcutPath">桌面快捷方式完整路径</param>
/// <param name="TargetPath">被联动的目标文件/文件夹路径</param>
/// <param name="CreatedAt">联动建立的时间节点（取快捷方式文件创建时间）</param>
/// <param name="ShortcutMissing">快捷方式是否已不在磁盘（离线被删除/移走），需用户确认清理</param>
public record LinkageRecord(string ShortcutPath, string TargetPath, DateTime CreatedAt, bool ShortcutMissing = false);

/// <summary>
/// 索引中的单条条目（用于 JSON 序列化）
/// </summary>
public class ShortcutIndexEntry
{
    public string TargetPath { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    /// <summary>快捷方式是否已不在磁盘（离线删除/移走）。默认 false。</summary>
    public bool ShortcutMissing { get; set; }
}

/// <summary>
/// 归档快捷方式索引的持久化存储。
/// 记录 {桌面快捷方式完整路径 -> (目标路径, 建立时间)}，落盘到
/// %AppData%\DesktopStorageManager\shortcut_index.json。
///
/// 与仅存于内存的临时缓存相比：
///   1. 重启/开机后无需重新扫描桌面即可直接识别联动关系；
///   2. 映射在“移动文件并创建快捷方式”的那一刻被记录，来源可靠、无遗漏；
///   3. 启动只读一个 JSON 文件，避免逐个读取 .lnk 的 COM 开销；
///   4. 每条记录带有时间节点，可供可视化页面展示联动历史。
/// </summary>
public class ShortcutIndexStore : IDisposable
{
    private static readonly JsonSerializerOptions SaveJsonOptions = new() { WriteIndented = true };

    private readonly string _indexPath;
    private readonly Dictionary<string, ShortcutIndexEntry> _map = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public ShortcutIndexStore()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DesktopStorageManager");
        Directory.CreateDirectory(dir);
        _indexPath = Path.Combine(dir, "shortcut_index.json");
    }

    /// <summary>是否存在已持久化的索引文件（用于判断是否需要一次性迁移旧快捷方式）</summary>
    public bool HasPersistedStore() => File.Exists(_indexPath);

    public void Load()
    {
        try
        {
            if (!File.Exists(_indexPath)) return;

            var json = File.ReadAllText(_indexPath);
            if (string.IsNullOrWhiteSpace(json)) return;

            // 新格式：值为对象 { TargetPath, CreatedAt }
            try
            {
                var loaded = JsonSerializer.Deserialize<Dictionary<string, ShortcutIndexEntry>>(json);
                if (loaded != null)
                {
                    lock (_lock)
                    {
                        foreach (var kv in loaded)
                            _map[kv.Key] = kv.Value;
                    }
                    Logger.Info($"已加载快捷方式索引：{_map.Count} 条");
                    return;
                }
            }
            catch
            {
                // 落到旧版字符串格式兼容处理
            }

            // 兼容旧版纯字符串格式 { 快捷方式 -> 目标 }
            try
            {
                var old = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (old != null)
                {
                    lock (_lock)
                    {
                        foreach (var kv in old)
                            _map[kv.Key] = new ShortcutIndexEntry
                            {
                                TargetPath = kv.Value,
                                CreatedAt = DateTime.Now
                            };
                    }
                    Logger.Info($"已从旧版格式迁移索引：{_map.Count} 条");
                }
            }
            catch (Exception ex)
            {
                Logger.Error("加载快捷方式索引（旧格式）失败", ex);
            }
        }
        catch (Exception ex)
        {
            Logger.Error("加载快捷方式索引失败", ex);
        }
    }

    public void Add(string shortcutPath, string targetPath)
    {
        bool changed;
        lock (_lock)
        {
            if (_map.TryGetValue(shortcutPath, out var existing))
            {
                if (existing.TargetPath == targetPath && !existing.ShortcutMissing) return;
                existing.TargetPath = targetPath; // 保留原始建立时间
                existing.ShortcutMissing = false; // 重新归档：清除缺失标记
                changed = true;
            }
            else
            {
                var created = File.Exists(shortcutPath)
                    ? File.GetCreationTime(shortcutPath)
                    : DateTime.Now;
                _map[shortcutPath] = new ShortcutIndexEntry
                {
                    TargetPath = targetPath,
                    CreatedAt = created,
                    ShortcutMissing = false
                };
                changed = true;
            }
        }
        if (changed) Save();
    }

    /// <summary>
    /// 标记某条联动记录的快捷方式是否已离线缺失（不在磁盘）。
    /// 用于启动反向对账：lnk 不存在 → 标记 true，待用户确认清理。
    /// </summary>
    public void SetShortcutMissing(string shortcutPath, bool missing)
    {
        bool changed;
        lock (_lock)
        {
            if (_map.TryGetValue(shortcutPath, out var entry))
            {
                if (entry.ShortcutMissing == missing) { changed = false; }
                else { entry.ShortcutMissing = missing; changed = true; }
            }
            else
            {
                changed = false;
            }
        }
        if (changed) Save();
    }

    public bool TryGet(string shortcutPath, out string? targetPath)
    {
        lock (_lock)
        {
            if (_map.TryGetValue(shortcutPath, out var entry))
            {
                targetPath = entry.TargetPath;
                return true;
            }
            targetPath = null;
            return false;
        }
    }

    public void Remove(string shortcutPath)
    {
        bool changed;
        lock (_lock)
        {
            changed = _map.Remove(shortcutPath);
        }
        if (changed) Save();
    }

    /// <summary>返回当前索引快照（用于启动时一次性迁移旧快捷方式时的比对）</summary>
    public bool ContainsKey(string shortcutPath)
    {
        lock (_lock)
            return _map.ContainsKey(shortcutPath);
    }

    /// <summary>返回全部联动记录（供可视化页面展示）</summary>
    public IReadOnlyList<LinkageRecord> GetEntries()
    {
        lock (_lock)
        {
            var list = new List<LinkageRecord>(_map.Count);
            foreach (var kv in _map)
                list.Add(new LinkageRecord(kv.Key, kv.Value.TargetPath, kv.Value.CreatedAt, kv.Value.ShortcutMissing));
            return list;
        }
    }

    private void Save()
    {
        try
        {
            string json;
            lock (_lock)
                json = JsonSerializer.Serialize(_map, SaveJsonOptions);
            AtomicFileWriter.WriteAllText(_indexPath, json);
        }
        catch (Exception ex)
        {
            Logger.Error("保存快捷方式索引失败", ex);
        }
    }

    public void Dispose()
    {
        // 索引已随每次增删即时落盘，无需额外操作
        GC.SuppressFinalize(this);
    }
}
