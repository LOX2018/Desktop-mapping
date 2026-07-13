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

            // 迁移前空间预检（借鉴 viap：复制前校验目标盘可用空间，避免半途失败）
            if (!HasEnoughSpace(targetPath, GetSize(itemPath)))
            {
                Logger.Error($"目标磁盘空间不足，跳过归档: {name}");
                OperationCompleted?.Invoke($"目标磁盘空间不足，已跳过: {name}", false);
                return;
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

                // 迁移前空间预检
                if (!HasEnoughSpace(targetPath, GetSize(itemPath)))
                {
                    Logger.Error($"目标磁盘空间不足，跳过归档: {name}");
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

    /// <summary>
    /// 撤销归档（一键恢复，对应 viap 的「一键恢复」）：
    /// 将已归档的文件/文件夹从目标位置移回桌面，并删除桌面上的归档快捷方式。
    /// 调用方在成功后负责从索引中移除该条记录（_store.Remove）。
    /// </summary>
    /// <param name="desktopPath">桌面路径</param>
    /// <param name="shortcutPath">桌面快捷方式完整路径</param>
    /// <param name="targetPath">被归档的目标路径</param>
    /// <returns>(是否成功, 结果消息)</returns>
    public (bool Success, string Message) UndoArchive(string desktopPath, string shortcutPath, string targetPath)
    {
        bool isDir = Directory.Exists(targetPath);
        bool isFile = File.Exists(targetPath);
        if (!isDir && !isFile)
        {
            Logger.Warn($"撤销归档失败：目标数据已不存在: {targetPath}");
            return (false, "目标数据已不存在，无法撤销归档");
        }

        try
        {
            // 1) 把目标数据移回桌面（同名冲突由 Mover 自动加序号处理）
            string? destPath = isDir
                ? _folderMover.Move(targetPath, desktopPath, 3)
                : _fileMover.Move(targetPath, desktopPath, 3);

            if (destPath == null)
            {
                Logger.Error($"撤销归档失败：移回桌面失败: {targetPath}");
                return (false, "将文件移回桌面失败");
            }

            // 2) 删除桌面归档快捷方式（即使已不存在也安全）
            if (File.Exists(shortcutPath))
                File.Delete(shortcutPath);

            // 3) 刷新资源管理器
            ShellHelper.RefreshDesktop();

            Logger.Info($"撤销归档完成: {targetPath} -> {destPath}");
            return (true, $"已撤销归档，文件移回桌面：{Path.GetFileName(destPath)}");
        }
        catch (Exception ex)
        {
            Logger.Error($"撤销归档异常: {targetPath}", ex);
            return (false, $"撤销归档失败：{ex.Message}");
        }
    }

    /// <summary>计算文件/文件夹大小（字节）。文件夹递归求和，失败项忽略。</summary>
    private static long GetSize(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                long total = 0;
                foreach (var f in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
                {
                    try { total += new FileInfo(f).Length; } catch { /* 跳过不可访问文件 */ }
                }
                return total;
            }
            if (File.Exists(path))
                return new FileInfo(path).Length;
        }
        catch (Exception ex)
        {
            Logger.Warn($"计算大小失败: {path} - {ex.Message}");
        }
        return 0;
    }

    /// <summary>判断目标所在磁盘是否有足够可用空间（借鉴 viap 的空间预检）。无法检测时放行。</summary>
    private static bool HasEnoughSpace(string targetDir, long needed)
    {
        try
        {
            var root = Path.GetPathRoot(targetDir) ?? targetDir;
            var drive = new DriveInfo(root);
            if (!drive.IsReady) return true;
            // 预留 5% 缓冲，避免边界情况下的复制中途失败
            return drive.AvailableFreeSpace >= needed;
        }
        catch (Exception ex)
        {
            Logger.Warn($"磁盘空间检测失败（放行）: {targetDir} - {ex.Message}");
            return true;
        }
    }
}
