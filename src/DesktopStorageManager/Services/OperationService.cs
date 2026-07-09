using DesktopStorageManager.Config;
using DesktopStorageManager.Utils;

namespace DesktopStorageManager.Services;

/// <summary>
/// 操作编排服务：根据文件/文件夹类型选择目标路径，执行移动 + 创建快捷方式
/// </summary>
public class OperationService
{
    private readonly FolderMover _folderMover;
    private readonly FileMover _fileMover;
    private readonly ShortcutCreator _shortcutCreator;
    private readonly HashSet<string> _processing = new();
    private readonly object _lock = new();

    public event Action<string, bool>? OperationCompleted;

    /// <summary>
    /// 批量操作进度事件：(当前项名称, 已完成数, 总数, 消息)
    /// </summary>
    public event Action<string, int, int, string>? BatchProgress;

    public OperationService()
    {
        _folderMover = new FolderMover();
        _fileMover = new FileMover();
        _shortcutCreator = new ShortcutCreator();
    }

    /// <summary>
    /// 处理就绪的项（文件或文件夹）
    /// </summary>
    public void ProcessItem(string itemPath, bool isDirectory, AppConfig config)
    {
        var name = Path.GetFileName(itemPath);
        var typeKey = isDirectory ? "folder" : Path.GetExtension(itemPath).ToLowerInvariant();

        // 查找目标路径
        var targetPath = config.GetTargetPath(typeKey);
        if (targetPath == null)
        {
            Logger.Info($"类型 {typeKey} 未配置目标路径，跳过: {name}");
            return;
        }

        // 防重复（使用完整路径，避免不同目录下同名文件互相阻塞）
        lock (_lock)
        {
            if (!_processing.Add(itemPath)) return;
        }

        try
        {
            if (!Directory.Exists(itemPath) && !File.Exists(itemPath))
            {
                Logger.Warn($"项已不存在: {itemPath}");
                return;
            }

            // 目标目录不存在则自动创建（与批量搬家、README 承诺保持一致）
            if (!Directory.Exists(targetPath))
            {
                try
                {
                    Directory.CreateDirectory(targetPath);
                    Logger.Info($"目标路径不存在，已自动创建: {targetPath}");
                }
                catch (Exception ex)
                {
                    Logger.Error($"目标路径创建失败: {targetPath}", ex);
                    OperationCompleted?.Invoke($"目标路径创建失败: {targetPath}", false);
                    return;
                }
            }

            // 执行移动
            string? destPath;
            if (isDirectory)
            {
                destPath = _folderMover.Move(itemPath, targetPath, config.MaxRetries);
            }
            else
            {
                destPath = _fileMover.Move(itemPath, targetPath, config.MaxRetries);
            }

            if (destPath == null)
            {
                OperationCompleted?.Invoke($"移动失败: {name}", false);
                return;
            }

            // 创建快捷方式
            var shortcut = _shortcutCreator.Create(name, destPath);
            if (shortcut == null)
            {
                OperationCompleted?.Invoke($"已移动，但快捷方式创建失败: {name}", false);
                return;
            }

            Logger.Info($"归档完成: {name} -> {destPath}");
            OperationCompleted?.Invoke($"已将 {name} 归档", true);
        }
        catch (Exception ex)
        {
            Logger.Error($"处理异常: {name}", ex);
            OperationCompleted?.Invoke($"处理异常: {name}", false);
        }
        finally
        {
            lock (_lock) { _processing.Remove(itemPath); }
        }
    }

    /// <summary>
    /// 一键桌面搬家：将桌面上所有符合条件的文件和文件夹移动到目标位置
    /// 注意：只处理在设置中配置了目标路径的文件类型
    /// </summary>
    public void MoveAllDesktopItems(AppConfig config, string desktopPath)
    {
        var items = new List<(string Path, bool IsDirectory)>();

        // 未配置任何目标路径（含默认路径）时直接返回
        if (!config.HasAnyTarget())
        {
            OperationCompleted?.Invoke("未配置任何目标路径，请先在设置中添加", false);
            return;
        }

        Logger.Info($"一键搬家：默认路径={(string.IsNullOrWhiteSpace(config.DefaultPath) ? "无" : config.DefaultPath)}，单独配置类型 {config.TypePaths.Count(k => !string.IsNullOrWhiteSpace(k.Value))} 个");

        // 扫描桌面所有项，收集能解析到目标路径的文件/文件夹
        // 与实时归档保持一致：优先用类型单独路径，否则回退到 DefaultPath
        try
        {
            // 文件夹：能解析到 folder 的目标路径（单独配置或默认路径）时纳入
            if (config.GetTargetPath("folder") != null)
            {
                foreach (var dir in Directory.GetDirectories(desktopPath))
                {
                    var name = Path.GetFileName(dir);
                    if (!config.IsExcluded(name))
                        items.Add((dir, true));
                }
            }

            // 文件：能解析到目标路径（类型单独路径或默认路径）时纳入
            foreach (var file in Directory.GetFiles(desktopPath))
            {
                var name = Path.GetFileName(file);
                var ext = Path.GetExtension(file).ToLowerInvariant();

                // 跳过排除扩展名
                if (config.IsExcluded(ext))
                    continue;

                if (config.GetTargetPath(ext) != null)
                {
                    items.Add((file, false));
                }
                else
                {
                    Logger.Info($"跳过未配置目标路径的文件: {name} (类型: {ext})");
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error("扫描桌面失败", ex);
            OperationCompleted?.Invoke("扫描桌面失败", false);
            return;
        }

        if (items.Count == 0)
        {
            OperationCompleted?.Invoke("桌面没有可移动的文件或文件夹", true);
            return;
        }

        var total = items.Count;
        var completed = 0;
        var failed = 0;

        for (int i = 0; i < items.Count; i++)
        {
            var (itemPath, isDirectory) = items[i];
            var name = Path.GetFileName(itemPath);
            var typeKey = isDirectory ? "folder" : Path.GetExtension(itemPath).ToLowerInvariant();

            // 查找目标路径（已在扫描时过滤，这里应该都有）
            var targetPath = config.GetTargetPath(typeKey);
            if (targetPath == null)
            {
                Logger.Warn($"类型 {typeKey} 未配置目标路径，跳过: {name}");
                failed++;
                continue;
            }

            // 报告进度
            BatchProgress?.Invoke(name, completed + failed, total, $"正在处理: {name}");

            try
            {
                if (!Directory.Exists(itemPath) && !File.Exists(itemPath))
                {
                    Logger.Warn($"项已不存在: {itemPath}");
                    failed++;
                    continue;
                }

                // 执行移动（FileMover/FolderMover 会自动创建目标目录）
                string? destPath;
                if (isDirectory)
                {
                    destPath = _folderMover.Move(itemPath, targetPath, config.MaxRetries);
                }
                else
                {
                    destPath = _fileMover.Move(itemPath, targetPath, config.MaxRetries);
                }

                if (destPath == null)
                {
                    failed++;
                    continue;
                }

                // 创建快捷方式
                var shortcut = _shortcutCreator.Create(name, destPath);
                if (shortcut != null)
                {
                    completed++;
                    Logger.Info($"归档完成: {name} -> {destPath}");
                }
                else
                {
                    failed++;
                    Logger.Warn($"已移动，但快捷方式创建失败: {name}");
                }
            }
            catch (Exception ex)
            {
                failed++;
                Logger.Error($"处理异常: {name}", ex);
            }
        }

        var message = $"桌面搬家完成！成功: {completed}, 失败/跳过: {failed}";
        Logger.Info(message);
        OperationCompleted?.Invoke(message, failed == 0);
    }
}
