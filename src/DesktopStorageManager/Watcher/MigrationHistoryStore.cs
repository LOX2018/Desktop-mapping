using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;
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
/// <summary>
/// 宽松 DateTime 转换器：兼容 ISO8601（带 T，如 2026-07-14T14:24:10）与空格分隔
/// （如 2026-07-14 14:24:10）等多种格式，避免历史文件时间格式稍有差异就导致整条记录
/// 反序列化失败、进而「已迁移记录」表格空白。
/// </summary>
public class FlexibleDateTimeConverter : JsonConverter<DateTime>
{
    private static readonly string[] Formats =
    {
        "yyyy-MM-ddTHH:mm:ss.fffffff",
        "yyyy-MM-ddTHH:mm:ss",
        "yyyy-MM-dd HH:mm:ss",
        "yyyy-MM-ddTHH:mm:ssK",
        "yyyy-MM-dd",
        "yyyy/MM/dd HH:mm:ss",
    };

    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var s = reader.GetString();
        if (string.IsNullOrWhiteSpace(s)) return default;
        if (DateTime.TryParseExact(s, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return dt;
        if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
            return dt;
        return default;
    }

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
}

public class MigrationHistoryStore
{
    private static readonly string Dir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DesktopStorageManager");
    private static readonly string Path0 = Path.Combine(Dir, "relocation_history.json");

    // 读取用反序列化选项（缓存复用，避免每次 Reload 新建实例）
    private static readonly JsonSerializerOptions _readOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };
    static MigrationHistoryStore()
    {
        _readOptions.Converters.Add(new FlexibleDateTimeConverter());
    }

    private readonly List<MigrationRecord> _records = new();
    private readonly object _lock = new();

    public MigrationHistoryStore()
    {
        Reload();
    }

    /// <summary>
    /// 从磁盘重新加载。迁移/恢复由 AppMigrationService 用另一份 Store 实例写盘，
    /// 界面侧必须在刷新前 Reload，否则会出现「已成功但记录区空白 / 仍显示可迁移」。
    /// </summary>
    public void Reload()
    {
        try
        {
            lock (_lock) _records.Clear();
            if (!File.Exists(Path0)) { Logger.Info($"[迁移] 历史文件不存在: {Path0}"); return; }
            var json = File.ReadAllText(Path0);
            Logger.Info($"[迁移] 读取历史文件: {Path0} 字节数={json.Length}");
            if (string.IsNullOrWhiteSpace(json)) { Logger.Info("[迁移] 历史文件为空"); return; }

            // 容错反序列化：大小写不敏感（兼容历史 camelCase 字段名）+ 允许尾逗号/注释
            // + 宽松时间格式。任一处格式差异都不应再导致整表空白。
            var options = _readOptions;

            List<MigrationRecord>? loaded = null;
            try
            {
                loaded = JsonSerializer.Deserialize<List<MigrationRecord>>(json, options);
            }
            catch (Exception ex)
            {
                Logger.Info($"[迁移] 整体反序列化失败，转逐条容错: {ex.Message}");
            }

            // 兜底：整体失败时不丢全部数据，逐条解析跳过坏记录
            if (loaded == null) loaded = ParseLenient(json, options);
            if (loaded == null) { Logger.Error($"[迁移] 历史文件反序列化为 null: {Path0}"); return; }

            lock (_lock) _records.AddRange(loaded);
            Logger.Info($"[迁移] 历史记录加载条数={loaded.Count}");
        }
        catch (Exception ex)
        {
            Logger.Error("加载软件迁移历史失败", ex);
        }
    }

    /// <summary>
    /// 逐条容错解析：某条记录格式损坏不应导致全部记录丢失（以前一处坏数据整表空白的根因之一）。
    /// </summary>
    private static List<MigrationRecord>? ParseLenient(string json, JsonSerializerOptions options)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            var result = new List<MigrationRecord>();
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                try
                {
                    var r = el.Deserialize<MigrationRecord>(options);
                    if (r != null) result.Add(r);
                }
                catch (Exception ex)
                {
                    Logger.Info($"[迁移] 跳过一条损坏记录: {ex.Message}");
                }
            }
            Logger.Info($"[迁移] 逐条容错解析得到 {result.Count} 条");
            return result;
        }
        catch (Exception ex)
        {
            Logger.Error("[迁移] 逐条容错解析失败", ex);
            return null;
        }
    }

    public IReadOnlyList<MigrationRecord> GetAll()
    {
        lock (_lock) return _records.ToList();
    }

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
