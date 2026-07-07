using System.Text.Json;
using DesktopStorageManager.Utils;

namespace DesktopStorageManager.Config;

/// <summary>
/// 配置管理器，负责读写 JSON 配置文件，支持旧格式迁移
/// </summary>
public class ConfigManager
{
    private static readonly string ConfigDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DesktopStorageManager");

    private static readonly string ConfigPath = Path.Combine(ConfigDir, "config.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    /// <summary>
    /// 加载配置，若配置文件不存在则返回默认配置；自动迁移旧格式
    /// </summary>
    public AppConfig Load()
    {
        try
        {
            if (!File.Exists(ConfigPath))
            {
                Logger.Info("配置文件不存在，使用默认配置");
                var defaultConfig = new AppConfig();
                Save(defaultConfig);
                return defaultConfig;
            }

            var json = File.ReadAllText(ConfigPath);

            // 检查是否需要从旧格式迁移
            if (NeedsMigration(json))
            {
                Logger.Info("检测到旧版配置，正在迁移...");
                return MigrateFromOld(json);
            }

            var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
            Logger.Info($"配置加载成功: IsEnabled={config?.IsEnabled}, DefaultPath={config?.DefaultPath}, TypePaths={config?.TypePaths.Count}, Excluded={config?.ExcludedExtensions.Count}");
            return config ?? new AppConfig();
        }
        catch (Exception ex)
        {
            Logger.Error("配置加载失败，使用默认配置", ex);
            return new AppConfig();
        }
    }

    /// <summary>
    /// 保存配置到文件
    /// </summary>
    public void Save(AppConfig config)
    {
        try
        {
            Directory.CreateDirectory(ConfigDir);
            var json = JsonSerializer.Serialize(config, JsonOptions);
            File.WriteAllText(ConfigPath, json);
            Logger.Info($"配置保存成功: {ConfigPath}");
        }
        catch (Exception ex)
        {
            Logger.Error("配置保存失败", ex);
        }
    }

    /// <summary>
    /// 检测旧版配置格式（包含 TargetPath 或 DelayMilliseconds 字段）
    /// </summary>
    private static bool NeedsMigration(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            return root.TryGetProperty("TargetPath", out _)
                || root.TryGetProperty("DelayMilliseconds", out _);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 从旧版配置迁移到新格式
    /// </summary>
    private AppConfig MigrateFromOld(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var config = new AppConfig();

            // 迁移旧 TargetPath → DefaultPath
            if (root.TryGetProperty("TargetPath", out var tp))
            {
                var oldPath = tp.GetString();
                if (!string.IsNullOrWhiteSpace(oldPath))
                {
                    config.DefaultPath = oldPath;
                    Logger.Info($"迁移旧 TargetPath → DefaultPath: {oldPath}");
                }
            }

            // 迁移通用字段
            if (root.TryGetProperty("IsEnabled", out var ie)) config.IsEnabled = ie.GetBoolean();
            if (root.TryGetProperty("MaxRetries", out var mr)) config.MaxRetries = mr.GetInt32();
            if (root.TryGetProperty("AutoStart", out var as_)) config.AutoStart = as_.GetBoolean();

            // 保留旧配置中可能已有的 TypePaths
            if (root.TryGetProperty("TypePaths", out var typePathsEl) && typePathsEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in typePathsEl.EnumerateObject())
                {
                    var val = prop.Value.GetString();
                    if (!string.IsNullOrWhiteSpace(val))
                        config.TypePaths[prop.Name] = val;
                }
            }

            // 保留旧的 ExcludedExtensions
            if (root.TryGetProperty("ExcludedExtensions", out var exclEl) && exclEl.ValueKind == JsonValueKind.Array)
            {
                config.ExcludedExtensions = exclEl.EnumerateArray()
                    .Select(e => e.GetString())
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select(s => s!.ToLowerInvariant())
                    .Distinct()
                    .ToList();
            }

            Save(config);
            Logger.Info("旧配置迁移完成");
            return config;
        }
        catch (Exception ex)
        {
            Logger.Error("配置迁移失败，使用默认配置", ex);
            return new AppConfig();
        }
    }
}
