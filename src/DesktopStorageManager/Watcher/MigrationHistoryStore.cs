using System.Text.Json;
using DesktopStorageManager.Utils;

namespace DesktopStorageManager.Watcher;

/// <summary>
/// 软件/目录迁移记录（对应 viap 的 MigrationRecord）。一条记录描述一次软链接迁移：
/// 真实数据被搬到 TargetPath，原位置 OriginalPath（= LinkPath）处建 Junction 指回。
/// </summary>
public class MigrationRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string OriginalPath { get; set; } = "";   // 原安装/存储目录（迁移后此处变为 Junction）
    public string LinkPath { get; set; } = "";        // Junction 路径（通常等于 OriginalPath）
    public string TargetPath { get; set; } = "";      // 实际数据所在路径
    public long SizeBytes { get; set; }
    public DateTime MigratedAt { get; set; } = DateTime.Now;
    public bool Active { get; set; } = true;          // false 表示已恢复
}

/// <summary>
/// 软件迁移历史存储（对应 viap 的 storage/history.rs，原子写入 + 备份）。
/// 持久化到 %AppData%/DesktopStorageManager/relocation_history.json。
/// </summary>
public class MigrationHistoryStore
{
    private static readonly string Dir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DesktopStorageManager");
    private static readonly string Path0 = Path.Combine(Dir, "relocation_history.json");

    private readonly List<MigrationRecord> _records = new();
    private readonly object _lock = new();

    public MigrationHistoryStore()
    {
        try
        {
            if (File.Exists(Path0))
            {
                var json = File.ReadAllText(Path0);
                var loaded = JsonSerializer.Deserialize<List<MigrationRecord>>(json);
                if (loaded != null)
                {
                    lock (_lock) _records.AddRange(loaded);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error("加载软件迁移历史失败", ex);
        }
    }

    public IReadOnlyList<MigrationRecord> GetAll() => _records;

    public IReadOnlyList<MigrationRecord> GetActive()
    {
        lock (_lock) return _records.Where(r => r.Active).ToList();
    }

    public MigrationRecord? GetById(string id)
    {
        lock (_lock) return _records.FirstOrDefault(r => r.Id == id);
    }

    public void Add(MigrationRecord record)
    {
        lock (_lock) _records.Add(record);
        Save();
    }

    /// <summary>更新指定记录（按 Id 匹配）。用于标记恢复/状态变更。</summary>
    public void Update(MigrationRecord record)
    {
        lock (_lock)
        {
            var idx = _records.FindIndex(r => r.Id == record.Id);
            if (idx >= 0) _records[idx] = record;
        }
        Save();
    }

    /// <summary>移除记录（同时删除记录实体，不触碰磁盘数据）。</summary>
    public void Remove(string id)
    {
        lock (_lock) _records.RemoveAll(r => r.Id == id);
        Save();
    }

    /// <summary>是否已存在指向该原路径的活跃迁移（避免重复迁移）。</summary>
    public bool IsActiveOriginal(string originalPath)
    {
        lock (_lock)
            return _records.Any(r => r.Active &&
                string.Equals(r.OriginalPath, originalPath, StringComparison.OrdinalIgnoreCase));
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            List<MigrationRecord> snapshot;
            lock (_lock) snapshot = _records.ToList();
            var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });
            AtomicFileWriter.WriteAllText(Path0, json);
        }
        catch (Exception ex)
        {
            Logger.Error("保存软件迁移历史失败", ex);
        }
    }
}
