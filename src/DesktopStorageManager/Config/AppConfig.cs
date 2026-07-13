namespace DesktopStorageManager.Config;

/// <summary>
/// 应用配置模型
/// </summary>
public class AppConfig
{
    /// <summary>是否启用自动归档</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>最大重试次数</summary>
    public int MaxRetries { get; set; } = 3;

    /// <summary>是否开机自启动</summary>
    public bool AutoStart { get; set; } = false;

    /// <summary>
    /// 默认目标存储路径（未单独配置的类型都走这个路径）
    /// </summary>
    public string DefaultPath { get; set; } = "";

    /// <summary>
    /// 软件/目录软链接迁移的目标根路径（藏宝鼠双引擎之一：viap 式 Junction 迁移）。
    /// 真实数据搬到这里，原安装/存储位置建 Junction 透明指回。
    /// </summary>
    public string RelocationPath { get; set; } = "";

    /// <summary>
    /// 按文件类型单独配置的目标路径（覆盖 DefaultPath）
    /// Key 为类型标识（扩展名如 ".docx"，或 "folder" 表示文件夹）
    /// Value 为目标存储路径
    /// </summary>
    public Dictionary<string, string> TypePaths { get; set; } = new();

    /// <summary>
    /// 排除的扩展名列表（不处理这些文件）
    /// 存储格式为小写扩展名，如 ".lnk"、".exe"
    /// </summary>
    public List<string> ExcludedExtensions { get; set; } = new()
    {
        ".lnk", ".url", ".tmp"
    };

    /// <summary>
    /// 获取指定文件/文件夹类型的目标路径
    /// </summary>
    public string? GetTargetPath(string typeKey)
    {
        // 先查精确匹配（单独配置的路径）
        if (TypePaths.TryGetValue(typeKey, out var path) && !string.IsNullOrWhiteSpace(path))
            return path;

        // 再查默认路径
        if (!string.IsNullOrWhiteSpace(DefaultPath))
            return DefaultPath;

        return null;
    }

    /// <summary>
    /// 检查扩展名是否在排除列表中
    /// </summary>
    public bool IsExcluded(string extension)
    {
        if (string.IsNullOrWhiteSpace(extension)) return false;
        return ExcludedExtensions.Contains(extension.ToLowerInvariant());
    }

    /// <summary>
    /// 是否配置了任何有效的目标路径
    /// </summary>
    public bool HasAnyTarget()
    {
        if (!string.IsNullOrWhiteSpace(DefaultPath)) return true;
        return TypePaths.Values.Any(v => !string.IsNullOrWhiteSpace(v));
    }
}
