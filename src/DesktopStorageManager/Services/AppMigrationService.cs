using System.Diagnostics;
using System.Runtime.InteropServices;
using DesktopStorageManager.Utils;
using DesktopStorageManager.Watcher;

namespace DesktopStorageManager.Services;

/// <summary>
/// 危险路径等级（对应 viap 的 check_dangerous_path）：
/// Safe=可迁移；Warning=需用户确认（虚拟机/数据库/杀软/IDE/通讯软件/Steam 等）；
/// Blocked=绝对拦截（系统/驱动/浏览器核心等，后端兜底防前端绕过）。
/// </summary>
public enum DangerLevel { Safe, Warning, Blocked }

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
    /// 迁移前静态预检：判断源路径是否属于系统关键目录或高危软件。纯判断、不触碰磁盘。
    /// 对应 viap：BLOCKED 绝对拦截（Windows/ProgramData/驱动/浏览器/Office/.NET 等），
    /// WARNING 需用户确认（虚拟机/数据库/杀软/IDE/微信数据/Steam）。
    /// </summary>
    public static (DangerLevel Level, string Reason) CheckDangerousPath(string sourcePath, string? appName = null)
    {
        try
        {
            string path = Path.GetFullPath(sourcePath).TrimEnd('\\');
            string root = Path.GetPathRoot(path) ?? path;
            string name = (appName ?? Path.GetFileName(path)) ?? "";
            string lower = path.ToLowerInvariant();
            string lowerName = name.ToLowerInvariant();

            // 1) 磁盘根目录（如 C:\）绝对拦截 —— 不能把整块盘迁走
            if (string.Equals(path, root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                return (DangerLevel.Blocked, "目标为磁盘根目录，禁止迁移");

            // 2) Windows 系统目录（整棵 Windows 树）
            if (lower.Contains(@"\windows\") || lower.EndsWith(@"\windows"))
                return (DangerLevel.Blocked, "Windows 系统目录，禁止迁移");

            // 3) ProgramData 系统数据根目录
            if (lower.Contains(@"\programdata\") || lower.EndsWith(@"\programdata"))
                return (DangerLevel.Blocked, "ProgramData 系统数据目录，禁止迁移");

            // 4) 系统关键组件（路径命中即拦截）
            string[] blockedKeywords =
            {
                "microsoft.net", "nvidia", "amd", "ati",
                "microsoft\\edge", "google\\chrome", "microsoft office",
                "vc_redist", "directx", "windows defender", "microsoft onedrive"
            };
            foreach (var kw in blockedKeywords)
                if (lower.Contains(kw))
                    return (DangerLevel.Blocked, $"系统关键组件（{kw.Trim('\\')}），禁止迁移");

            // 5) WARNING 类：虚拟机/数据库/杀软/IDE/通讯软件/游戏平台（需用户确认）
            (string kw, string label)[] warnKeywords =
            {
                ("vmware", "虚拟机 VMware"),
                ("virtualbox", "虚拟机 VirtualBox"),
                ("oracle\\virtual", "虚拟机 VirtualBox"),
                ("hyper-v", "虚拟机 Hyper-V"),
                ("qemu", "虚拟机 QEMU"),
                ("mysql", "数据库 MySQL"),
                ("postgresql", "数据库 PostgreSQL"),
                ("sql server", "数据库 SQL Server"),
                ("mongodb", "数据库 MongoDB"),
                ("redis", "数据库 Redis"),
                ("mariadb", "数据库 MariaDB"),
                ("360", "安全软件 360"),
                ("huorong", "安全软件 火绒"),
                ("qqpcmgr", "安全软件 腾讯电脑管家"),
                ("avast", "安全软件 Avast"),
                ("mcafee", "安全软件 McAfee"),
                ("norton", "安全软件 Norton"),
                ("kaspersky", "安全软件 Kaspersky"),
                ("avg", "安全软件 AVG"),
                ("jetbrains", "开发工具 JetBrains"),
                ("visual studio", "开发工具 Visual Studio"),
                ("eclipse", "开发工具 Eclipse"),
                ("android studio", "开发工具 Android Studio"),
                ("wechat", "通讯软件 微信"),
                ("qq", "通讯软件 QQ"),
                ("tim", "通讯软件 TIM"),
                ("steam", "游戏平台 Steam"),
                ("epic games", "游戏平台 Epic"),
                ("origin", "游戏平台 Origin"),
                ("uplay", "游戏平台 Uplay"),
                ("tencent", "腾讯系软件")
            };
            foreach (var (kw, label) in warnKeywords)
                if (lower.Contains(kw) || lowerName.Contains(kw))
                    return (DangerLevel.Warning, $"{label}：迁移可能影响其运行或数据");

            return (DangerLevel.Safe, "");
        }
        catch (Exception ex)
        {
            Logger.Warn($"危险路径预检异常（放行）: {sourcePath} - {ex.Message}");
            return (DangerLevel.Safe, "");
        }
    }

    /// <summary>
    /// 迁移前占用预检（对应 viap 的占用检测）：
    /// 含 exe 的应用目录 → 用进程 exe 路径前缀匹配（exe 被内存映射，独占打开测不出）；
    /// 数据目录（无 exe）→ 用 FILE_SHARE_NONE 独占打开，仅把「共享冲突(32)」视为占用；
    /// 「拒绝访问(5)」不视作占用（ACL/杀软常误报，交给复制阶段真实失败处理）。
    /// 返回占用描述；无占用返回 null。复制前发现占用 → 直接失败，避免复制中途失败留下半迁移。
    /// </summary>
    private static string? CheckOccupancy(string sourcePath)
    {
        try
        {
            string norm = Path.GetFullPath(sourcePath).TrimEnd('\\');
            if (HasExecutable(norm))
            {
                // 进程 exe 路径边界匹配：避免 C:\Program Files\App 误匹配 AppExtra
                string prefix = norm + Path.DirectorySeparatorChar;
                try
                {
                    foreach (var p in Process.GetProcesses())
                    {
                        try
                        {
                            string? exe = p.MainModule?.FileName;
                            if (string.IsNullOrEmpty(exe)) continue;
                            string exeFull = Path.GetFullPath(exe);
                            if (exeFull.Equals(norm, StringComparison.OrdinalIgnoreCase) ||
                                exeFull.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                                return $"进程 {p.ProcessName}（{exe}）正在运行";
                        }
                        catch { /* 无法访问的进程（系统进程/权限不足）忽略 */ }
                    }
                }
                catch (Exception ex) { Logger.Warn($"进程枚举失败（跳过）: {ex.Message}"); }
            }
            else
            {
                // 数据目录：独占打开探测（限制文件数，避免超大目录卡死）
                int scanned = 0;
                const int maxFiles = 20000;
                try
                {
                    foreach (var file in Directory.EnumerateFiles(norm, "*", SearchOption.AllDirectories))
                    {
                        if (scanned++ > maxFiles)
                        {
                            Logger.Warn($"占用预检文件数超限（{maxFiles}），跳过剩余文件锁检测");
                            break;
                        }
                        try
                        {
                            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
                        }
                        catch (IOException ex) when ((Marshal.GetHRForException(ex) & 0xFFFF) == 32)
                        {
                            // ERROR_SHARING_VIOLATION：可能是真占用，也可能是开机后 Defender/索引器
                            // 短暂读取造成的瞬时冲突（误报）。短暂等待后复测一次：仍冲突才判定“被占用”。
                            try
                            {
                                System.Threading.Thread.Sleep(800);
                                using var re = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
                            }
                            catch (IOException ex2) when ((Marshal.GetHRForException(ex2) & 0xFFFF) == 32)
                            {
                                return $"文件被占用：{Path.GetFileName(file)}";
                            }
                            catch { /* 复测可打开，视为瞬时占用，放行 */ }
                        }
                        catch { /* 其它错误（权限等）忽略，交给复制阶段处理 */ }
                    }
                }
                catch (Exception ex) { Logger.Warn($"文件锁预检异常（跳过）: {ex.Message}"); }
            }
            return null;
        }
        catch (Exception ex)
        {
            Logger.Warn($"占用预检异常（放行）: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 判断目录是否含 exe。先扫顶层，再递归扫子目录（很多安装包把 exe 放在 bin/ 等子目录）；
    /// 找到第一个即返回 true，避免被误判为「数据目录」后走文件锁预检、被杀软/ACL 误杀。
    /// 无 exe 时最多下钻 4 层，避免超大纯数据目录整树枚举卡住。
    /// </summary>
    private static bool HasExecutable(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return false;
            return HasExecutableDepth(dir, depth: 0, maxDepth: 4);
        }
        catch { return false; }
    }

    private static bool HasExecutableDepth(string dir, int depth, int maxDepth)
    {
        foreach (var _ in Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly))
            return true;
        if (depth >= maxDepth) return false;
        foreach (var sub in Directory.EnumerateDirectories(dir))
        {
            try
            {
                if (HasExecutableDepth(sub, depth + 1, maxDepth)) return true;
            }
            catch { /* 无权限子目录跳过 */ }
        }
        return false;
    }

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

        string? backupPath = null;
        string? targetPath = null;
        bool junctionCreated = false;
        try
        {
            // 0) 迁移前占用预检：复制前发现占用 → 直接失败，避免复制中途失败留下半迁移残片。
            string? occ = CheckOccupancy(sourcePath);
            if (occ != null)
            {
                Finish($"源目录被占用，无法迁移：{name}（{occ}）。请关闭占用该目录的程序后重试。", false);
                return;
            }

            // 1) 计算大小
            long size = GetSize(sourcePath);
            Report(sourcePath, 0, size, $"正在分析：{name}");

            // 2) 目标盘就绪 + 空间预检。
            //    目标盘可能开机尚未就绪（移动硬盘/未自动装载的卷）：旧逻辑 HasEnoughSpace 对
            //    未就绪盘返回 true（误判空间充足）→ 带着误判继续复制必然失败，表现为“开机后迁移一直异常、
            //    重启后才恢复”。这里区分「未就绪」与「空间不足」：未就绪则重试等待（最多约 16 秒），
            //    就绪但空间不足才直接取消。
            var targetDir = relocationRoot;
            bool diskOk = false;
            long waitedReady = 0;
            const long readyTimeoutMs = 16_000;
            while (!diskOk)
            {
                var (ready, hasSpace) = CheckTargetDisk(targetDir, size);
                if (ready && hasSpace) { diskOk = true; break; }
                if (ready && !hasSpace)
                {
                    Finish($"目标磁盘空间不足，已取消迁移：{name}", false);
                    return;
                }
                if (waitedReady >= readyTimeoutMs)
                {
                    Finish($"目标磁盘不可用（可能未装载/尚未就绪），已取消迁移：{name}", false);
                    return;
                }
                Logger.Warn($"目标盘尚未就绪，等待重试（迁移 {name}）");
                Thread.Sleep(2000);
                waitedReady += 2000;
            }

            // 3) 确定目标路径（冲突自动加序号）
            string baseTarget = Path.Combine(targetDir, Path.GetFileName(sourcePath));
            targetPath = ResolveConflict(baseTarget);

            // 4) 复制（保留源），带进度 + 取消。复制过程中任何文件失败都计入 skipped 与 firstError。
            Report(sourcePath, 0, size, $"正在复制：{name}");
            string? copyError = null;
            int skipped = CopyWithProgress(sourcePath, targetPath, size, ct, ref copyError);
            ct.ThrowIfCancellationRequested();

            // 5) 完整性校验：大小不符 或 有文件复制失败都视为不完整。
            //    只要不完整就放弃迁移（源保持原样、清理已复制的目标），
            //    避免出现「源已搬走却残缺、目标不全、无记录」的半迁移残局。
            long targetSize = GetSize(targetPath);
            bool sizeMismatch = Math.Abs(targetSize - size) > Math.Max(1024 * 1024, size * 0.01);
            if (skipped > 0 || sizeMismatch)
            {
                CleanupHalf(targetPath);
                string reason = skipped > 0
                    ? $"有 {skipped} 个文件复制失败（可能被占用或无权限）"
                    : "复制后大小与源不符";
                if (!string.IsNullOrEmpty(copyError)) reason += $"（{copyError}）";
                Finish($"{reason}，已取消迁移：{name}", false);
                return;
            }

            // 6) 备份原目录（同卷重命名，原子且快速），避免直接删源的风险。
            //    注意：移动系统目录（如 C:\Program Files）需要管理员权限；若权限不足或目录被程序占用，
            //    此处会抛 IOException。必须在此就地捕获并清理已复制的目标，绝不能让异常冒泡到外层
            //    （旧逻辑会因此留下「目标已复制、源仍原样、无软链接、无记录」的半迁移残局）。
            backupPath = sourcePath + "_viap_backup";
            try
            {
                if (isDir)
                    Directory.Move(sourcePath, backupPath);
                else
                    File.Move(sourcePath, backupPath);
            }
            catch (Exception ex)
            {
                CleanupHalf(targetPath);
                if (ex is UnauthorizedAccessException || (ex is IOException && ex.Message.Contains("denied", StringComparison.OrdinalIgnoreCase)))
                    Finish($"无法移动源目录（权限不足）：请确认以管理员身份运行本程序，再执行迁移。{name}", false);
                else
                    Finish($"无法移动源目录（{ex.GetType().Name}：可能文件被占用）：请关闭占用该目录的程序后重试。{name}", false);
                return;
            }

            // 7) 建 Junction（原位置指向目标）
            if (!Junction.Create(sourcePath, targetPath))
            {
                // 回滚：把备份移回原位置，清理目标
                RollbackSource(backupPath, sourcePath, isDir);
                CleanupHalf(targetPath);
                Finish($"创建软链接（Junction）失败，已回滚：{name}", false);
                return;
            }
            junctionCreated = true;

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
            Finish($"迁移完成：{name} → {targetPath}（原路径已变为指向目标的 Junction，资源管理器中仍可见文件夹属正常）", true);
        }
        catch (OperationCanceledException)
        {
            RollbackOnFailure(backupPath, sourcePath, targetPath, isDir, junctionCreated);
            Finish($"已取消迁移：{name}", false);
        }
        catch (Exception ex)
        {
            Logger.Error($"迁移异常: {name}", ex);
            RollbackOnFailure(backupPath, sourcePath, targetPath, isDir, junctionCreated);
            Finish($"迁移失败：{name}（{ex.Message}）", false);
        }
    }

    /// <summary>
    /// 把备份（同卷重命名产生）移回原位置（原子重命名）。备份不存在则跳过。
    /// 用于 Junction 创建失败时的回滚。
    /// </summary>
    private static void RollbackSource(string backupPath, string sourcePath, bool isDir)
    {
        try
        {
            if (isDir)
            {
                if (Directory.Exists(backupPath))
                {
                    if (Directory.Exists(sourcePath)) Directory.Delete(sourcePath, true);
                    Directory.Move(backupPath, sourcePath);
                }
            }
            else
            {
                if (File.Exists(backupPath))
                {
                    if (File.Exists(sourcePath)) File.Delete(sourcePath);
                    File.Move(backupPath, sourcePath);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"回滚源目录失败（请手动恢复）：{backupPath} -> {sourcePath} - {ex.Message}");
        }
    }

    /// <summary>
    /// 任意失败时的兜底回滚：若源已被移走（备份存在）则移回原位置；若目标数据未通过软链接对外暴露则清理，
    /// 保证绝不留下「目标有数据、源仍在、无软链接、无记录」的半迁移残局。
    /// </summary>
    private void RollbackOnFailure(string? backupPath, string sourcePath, string? targetPath, bool isDir, bool junctionCreated)
    {
        // 源已被改名到备份：只有在尚未成功建立软链接时才需要把备份移回，恢复原状
        if (!junctionCreated && backupPath != null)
            RollbackSource(backupPath, sourcePath, isDir);
        // 目标数据若没被软链接指向（junction 没建好），清理掉以免占用磁盘且造成「已复制但未迁移」的假象
        if (targetPath != null && !junctionCreated)
        {
            try { CleanupHalf(targetPath); } catch (Exception ex) { Logger.Warn($"清理目标失败: {targetPath} - {ex.Message}"); }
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
    {
        // 成败都写入日志，方便用户在日志文件中追溯本次迁移结果。
        if (ok) Logger.Info($"[迁移] 成功：{msg}");
        else Logger.Warn($"[迁移] 失败：{msg}");
        Completed?.Invoke(msg, ok);
    }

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

    /// <summary>
    /// 区分“目标盘是否就绪”与“空间是否足够”的磁盘预检。
    /// 与 HasEnoughSpace 不同：未就绪（盘未挂载/未就绪）返回 ready=false，
    /// 供迁移流程判断“需要等待重试”而非“空间不足直接取消”。
    /// </summary>
    private static (bool ready, bool hasSpace) CheckTargetDisk(string targetDir, long needed)
    {
        try
        {
            var root = Path.GetPathRoot(targetDir) ?? targetDir;
            var drive = new DriveInfo(root);
            if (!drive.IsReady) return (false, false);
            return (true, drive.AvailableFreeSpace >= needed);
        }
        catch (Exception ex)
        {
            Logger.Warn($"目标盘检测异常（视为未就绪）: {targetDir} - {ex.Message}");
            return (false, false);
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

    /// <summary>递归复制，带进度/取消。任何文件/目录复制失败都计入 skipped，并把首个错误写入 firstError。</summary>
    private int CopyWithProgress(string source, string target, long totalSize, CancellationToken ct, ref string? firstError)
    {
        int skipped = 0;
        long copied = 0;

        if (File.Exists(source))
        {
            try { File.Copy(source, target, true); }
            catch (Exception ex)
            {
                skipped++;
                firstError ??= $"文件 {Path.GetFileName(source)}：{ex.Message}";
                Logger.Warn($"复制失败: {source} - {ex.Message}");
            }
            return skipped;
        }

        try { Directory.CreateDirectory(target); }
        catch (Exception ex)
        {
            skipped++;
            firstError ??= $"创建目录 {target}：{ex.Message}";
            Logger.Warn($"创建目标目录失败: {target} - {ex.Message}");
            return skipped;
        }

        // 目录枚举也可能因权限/损坏而失败：捕获为复制失败，交由上层回滚。
        string[]? files = null, dirs = null;
        try
        {
            files = Directory.GetFiles(source);
            dirs = Directory.GetDirectories(source);
        }
        catch (Exception ex)
        {
            skipped++;
            firstError ??= $"枚举目录 {Path.GetFileName(source)}：{ex.Message}";
            Logger.Warn($"枚举源目录失败: {source} - {ex.Message}");
            return skipped;
        }

        foreach (var file in files)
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
                skipped++;
                firstError ??= $"文件 {Path.GetFileName(file)}：{ex.Message}";
                Logger.Warn($"复制失败（占用/无权限）: {file} - {ex.Message}");
            }
        }
        foreach (var sub in dirs)
        {
            ct.ThrowIfCancellationRequested();
            skipped += CopyWithProgress(sub, Path.Combine(target, Path.GetFileName(sub)), totalSize, ct, ref firstError);
        }
        return skipped;
    }

    private static void CleanupHalf(string target)
    {
        try
        {
            if (Directory.Exists(target)) DeleteDirRobust(target);
            else if (File.Exists(target))
            {
                try { File.SetAttributes(target, FileAttributes.Normal); } catch { }
                File.Delete(target);
            }
        }
        catch (Exception ex) { Logger.Warn($"清理半成品失败: {target} - {ex.Message}"); }
    }

    /// <summary>
    /// 强制删除目录：先剥离只读/隐藏/系统属性（Junction 残留或安装器写入的文件常带只读），
    /// 失败则重试（应对杀软实时扫描短暂锁定），最多 3 次，避免回滚时残留半迁移文件。
    /// </summary>
    private static void DeleteDirRobust(string dir)
    {
        for (int i = 0; i < 3; i++)
        {
            try
            {
                foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { File.SetAttributes(f, FileAttributes.Normal); } catch { /* 忽略单个文件 */ }
                }
                Directory.Delete(dir, true);
                return;
            }
            catch (Exception ex)
            {
                if (i == 2) { Logger.Warn($"清理目录失败: {dir} - {ex.Message}"); return; }
                System.Threading.Thread.Sleep(300);
            }
        }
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
