using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using DesktopStorageManager.Utils;
using Microsoft.Win32;

namespace DesktopStorageManager.Watcher;

/// <summary>
/// 桌面监听器，支持文件夹和各类文件
/// 
/// 核心策略：
///   默认名的项（文件夹/文件）→ 等待用户确认（Enter 或重命名）
///   非默认名的项 → 短防抖后处理
/// 
/// 用户确认默认名的方式：
///   1. 按 Enter 确认 → 键盘钩子检测到 → 直接处理（保留默认名）
///   2. 输入新名称后 Enter → Renamed 事件 → 处理（使用新名称）
///   3. 按 Esc 取消 → 保留默认名但不触发（用户放弃操作）
///      注意：Esc 不会触发 Renamed，也不会触发 Enter，所以不处理
/// </summary>
public class DesktopWatcher : IDisposable
{
    // ========== P/Invoke: 键盘钩子 ==========
    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int hookId, HookProc proc, IntPtr hMod, uint threadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int VK_RETURN = 0x0D;

    // ========== 字段 ==========

    private FileSystemWatcher? _watcher;
    private readonly string _desktopPath;

    // 跟踪中的默认名项（等待用户确认）
    private readonly HashSet<string> _trackedDefaultItems = new();

    // 等待稳定的项（路径 → 计时器）
    private readonly Dictionary<string, System.Timers.Timer> _pendingReady = new();
    private readonly object _lock = new();

    // 已处理完成的路径
    private readonly HashSet<string> _processedPaths = new();

    // 快捷方式路径 → 目标路径 的持久化索引（落盘到 AppData，重启后仍有效）
    private readonly ShortcutIndexStore _shortcutStore = new();

    // 排除的扩展名列表
    private HashSet<string> _excludedExtensions = new(StringComparer.OrdinalIgnoreCase);

    // 默认文件夹名模式
    private readonly Regex _defaultFolderNamePattern;

    // 键盘钩子
    private IntPtr _hookId = IntPtr.Zero;
    private HookProc? _hookProc;

    /// <summary>防抖间隔（毫秒）</summary>
    public int StableIntervalMs { get; set; } = 330;

    /// <summary>
    /// 当项就绪时触发。参数：(完整路径, 是否为文件夹)
    /// </summary>
    public event Action<string, bool>? ItemReady;

    /// <summary>
    /// 当快捷方式被删除且目标文件已清理时触发。参数：(快捷方式名, 是否成功)
    /// </summary>
    public event Action<string, bool>? ShortcutCleanupCompleted;

    public DesktopWatcher()
    {
        _desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        var folderTemplate = GetDefaultFolderNameTemplate();
        var escaped = Regex.Escape(folderTemplate);
        _defaultFolderNamePattern = new Regex($"^{escaped}(\\s*\\(\\d+\\))?$");
        Logger.Info($"桌面路径: {_desktopPath}, 默认文件夹名模板: {folderTemplate}");
    }

    // ========== 公开方法 ==========

    public void UpdateExclusions(IEnumerable<string> excludedExtensions)
    {
        lock (_lock)
        {
            _excludedExtensions = new HashSet<string>(
                excludedExtensions ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
        }
        Logger.Info($"排除列表已更新: [{string.Join(", ", _excludedExtensions)}]");
    }

    public void Start()
    {
        Stop();
        try
        {
            // 启动 FileSystemWatcher
            _watcher = new FileSystemWatcher(_desktopPath)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.CreationTime,
                IncludeSubdirectories = false,
                EnableRaisingEvents = true
            };

            _watcher.Created += OnCreated;
            _watcher.Renamed += OnRenamed;
            _watcher.Deleted += OnDeleted;
            _watcher.Error += OnError;

            // 安装键盘钩子（监听 Enter 键）
            InstallKeyboardHook();

            // 加载持久化索引。若是首次运行（磁盘上尚无索引文件），
            // 则扫描桌面已有的归档快捷方式做一次迁移写入索引；
            // 之后重启都直接读 JSON，不再扫描桌面。
            bool hadStore = _shortcutStore.HasPersistedStore();
            _shortcutStore.Load();
            if (!hadStore)
                ReconcileShortcutIndex();

            Logger.Info("桌面监听已启动（含键盘钩子）");
        }
        catch (Exception ex)
        {
            Logger.Error("启动监听失败", ex);
        }
    }

    public void Stop()
    {
        // 卸载键盘钩子
        UninstallKeyboardHook();

        if (_watcher != null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Created -= OnCreated;
            _watcher.Renamed -= OnRenamed;
            _watcher.Deleted -= OnDeleted;
            _watcher.Error -= OnError;
            _watcher.Dispose();
            _watcher = null;
        }
        lock (_lock)
        {
            foreach (var t in _pendingReady.Values) { t.Stop(); t.Dispose(); }
            _pendingReady.Clear();
            _trackedDefaultItems.Clear();
            _processedPaths.Clear();
            // 注意：不清除 _shortcutStore，它是持久化索引，需跨重启保留
        }
        Logger.Info("桌面监听已停止");
    }

    // ========== 键盘钩子 ==========

    private void InstallKeyboardHook()
    {
        _hookProc = HookCallback;
        // 低级别钩子需传入包含回调过程的模块句柄。
        // 使用 GetModuleHandle(null) 返回当前进程 EXE 基址，
        // 在单文件自包含发布与多文件发布下均有效（原先按 .dll 名查找在单文件发布下会失败）。
        _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc,
            GetModuleHandle(null), 0);
        if (_hookId != IntPtr.Zero)
            Logger.Info("键盘钩子已安装");
        else
            Logger.Warn($"键盘钩子安装失败，错误码: {Marshal.GetLastWin32Error()}");
    }

    private void UninstallKeyboardHook()
    {
        if (_hookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
            Logger.Info("键盘钩子已卸载");
        }
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam == (IntPtr)WM_KEYDOWN)
        {
            int vkCode = Marshal.ReadInt32(lParam);
            if (vkCode == VK_RETURN && IsDesktopOrExplorerFocused())
            {
                OnEnterPressed();
            }
        }
        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    /// <summary>
    /// 检查当前前台窗口是否为桌面或 Explorer（确保只在桌面操作时响应 Enter）
    /// </summary>
    private static bool IsDesktopOrExplorerFocused()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;

            var className = new System.Text.StringBuilder(256);
            GetClassName(hwnd, className, className.Capacity);
            var cls = className.ToString();

            // Progman = 桌面, WorkerW = 桌面(Win10/11), CabinetWClass = Explorer 窗口
            return cls is "Progman" or "WorkerW" or "CabinetWClass";
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Enter 键被按下：检查是否有正在跟踪的默认名项
    /// 如果有，启动防抖（用户确认了默认名）
    /// 如果用户随后又重命名了，Renamed 事件会覆盖这个防抖
    /// </summary>
    private void OnEnterPressed()
    {
        List<string> items;
        lock (_lock)
        {
            if (_trackedDefaultItems.Count == 0) return;
            items = new List<string>(_trackedDefaultItems);
        }

        foreach (var path in items)
        {
            bool isDir = Directory.Exists(path);
            Logger.Info($"检测到 Enter 确认默认名: {Path.GetFileName(path)}");
            StartDebounce(path, isDir); // 如果后续有 Renamed，会被覆盖
        }
    }

    // ========== 默认名检测 ==========

    private bool IsDefaultFolderName(string name) => _defaultFolderNamePattern.IsMatch(name);

    private bool IsDefaultFileName(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (string.IsNullOrEmpty(ext)) return false;

        var nameWithoutExt = Path.GetFileNameWithoutExtension(fileName);

        // 策略1：从注册表读取 ShellNew 默认名
        var shellNewDefault = GetShellNewDefaultName(ext);
        if (shellNewDefault != null)
        {
            var shellNameWithoutExt = Path.GetFileNameWithoutExtension(shellNewDefault);
            var escaped = Regex.Escape(shellNameWithoutExt);
            if (Regex.IsMatch(nameWithoutExt, $"^{escaped}(\\s*\\(\\d+\\))?$"))
                return true;
        }

        // 策略2：模式匹配 —— 名称以"新建"或"New"开头
        if (Regex.IsMatch(nameWithoutExt, @"^(新建|New)(\s+.*)?$", RegexOptions.IgnoreCase))
            return true;

        return false;
    }

    private static string? GetShellNewDefaultName(string ext)
    {
        try
        {
            using var shellNewKey = Registry.ClassesRoot.OpenSubKey($@".{ext.TrimStart('.')}\ShellNew");
            if (shellNewKey != null)
            {
                var itemName = shellNewKey.GetValue("ItemName") as string;
                if (!string.IsNullOrWhiteSpace(itemName))
                {
                    if (!itemName.Contains('\\') && !itemName.Contains('/'))
                        return itemName;
                    return Path.GetFileName(itemName);
                }

                var fileName = shellNewKey.GetValue("FileName") as string;
                if (!string.IsNullOrWhiteSpace(fileName) && !fileName.Contains('\\'))
                    return fileName;
            }
        }
        catch { }
        return null;
    }

    // ========== 排除检测 ==========

    private bool IsExcluded(string path)
    {
        if (Directory.Exists(path)) return false;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (string.IsNullOrEmpty(ext)) return false;
        lock (_lock)
        {
            return _excludedExtensions.Contains(ext);
        }
    }

    // ========== FileSystemWatcher 事件 ==========

    private void OnCreated(object sender, FileSystemEventArgs e)
    {
        try
        {
            // 缓存快捷方式的目标路径（在文件被删除前记录）
            if (e.FullPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                CacheShortcutTarget(e.FullPath);
            }

            if (IsExcluded(e.FullPath))
            {
                Logger.Info($"排除类型，跳过: {Path.GetFileName(e.FullPath)}");
                return;
            }

            bool isDir = Directory.Exists(e.FullPath);
            var fileName = Path.GetFileName(e.FullPath);

            if (isDir)
            {
                if (IsDefaultFolderName(fileName))
                {
                    lock (_lock) { _trackedDefaultItems.Add(e.FullPath); }
                    Logger.Info($"新建默认名文件夹: {fileName}（等待 Enter 确认或重命名）");
                }
                else
                {
                    Logger.Info($"新建文件夹: {fileName}");
                    StartDebounce(e.FullPath, true);
                }
            }
            else
            {
                if (IsDefaultFileName(fileName))
                {
                    lock (_lock) { _trackedDefaultItems.Add(e.FullPath); }
                    Logger.Info($"新建默认名文件: {fileName}（等待 Enter 确认或重命名）");
                }
                else
                {
                    Logger.Info($"新建文件: {fileName}");
                    StartDebounce(e.FullPath, false);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"Created 事件异常: {e.FullPath}", ex);
        }
    }

    private void OnRenamed(object sender, RenamedEventArgs e)
    {
        try
        {
            // 归档快捷方式被重命名：同步更新索引键（旧路径 -> 新路径），
            // 否则之后删除该快捷方式会因索引键不匹配而无法联动删除目标文件。
            if (e.OldFullPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) &&
                e.FullPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) &&
                _shortcutStore.TryGet(e.OldFullPath, out var tgt) && !string.IsNullOrWhiteSpace(tgt))
            {
                _shortcutStore.Remove(e.OldFullPath);
                _shortcutStore.Add(e.FullPath, tgt);
                Logger.Info($"归档快捷方式已重命名，索引同步: {Path.GetFileName(e.OldFullPath)} -> {Path.GetFileName(e.FullPath)}");
            }

            if (IsExcluded(e.FullPath))
            {
                lock (_lock)
                {
                    _trackedDefaultItems.Remove(e.OldFullPath);
                    if (_pendingReady.Remove(e.OldFullPath, out var timer))
                    {
                        timer.Stop();
                        timer.Dispose();
                    }
                }
                return;
            }

            lock (_lock)
            {
                // 默认名项被重命名 → 用户输入了新名称
                if (_trackedDefaultItems.Remove(e.OldFullPath))
                {
                    bool isDir = Directory.Exists(e.FullPath);
                    Logger.Info($"用户重命名: {Path.GetFileName(e.OldFullPath)} -> {Path.GetFileName(e.FullPath)} ({(isDir ? "文件夹" : "文件")})");
                    // StartDebounce 会覆盖 Enter 键触发的防抖（如果有的话）
                    StartDebounce(e.FullPath, isDir);
                    return;
                }

                // 已在处理中的项被再次重命名 → 重置计时器
                if (_pendingReady.Remove(e.OldFullPath, out var timer))
                {
                    timer.Stop();
                    timer.Dispose();
                    Logger.Info($"项被再次重命名: {Path.GetFileName(e.OldFullPath)} -> {Path.GetFileName(e.FullPath)}");
                    StartDebounce(e.FullPath, Directory.Exists(e.FullPath));
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"Renamed 事件异常: {e.FullPath}", ex);
        }
    }

    private void OnDeleted(object sender, FileSystemEventArgs e)
    {
        try
        {
            lock (_lock)
            {
                _trackedDefaultItems.Remove(e.FullPath);
                _processedPaths.Remove(e.FullPath); // 允许同名文件重新处理
                if (_pendingReady.Remove(e.FullPath, out var timer))
                {
                    timer.Stop();
                    timer.Dispose();
                }
            }

            // 如果是 .lnk 文件被删除，从缓存读取目标路径并同步删除
            if (e.FullPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                HandleShortcutDeleted(e.FullPath);
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"Deleted 事件异常: {e.FullPath}", ex);
        }
    }

    /// <summary>
    /// 仅对“磁盘上存在、但索引中缺失”的归档快捷方式做一次性迁移写入索引。
    /// 用于首次运行（或索引文件被清空）时把旧版已存在的归档快捷方式纳入持久化索引。
    /// 日常重启因索引已存在而跳过本方法，不再扫描桌面。
    /// </summary>
    private void ReconcileShortcutIndex()
    {
        try
        {
            if (!Directory.Exists(_desktopPath))
            {
                Logger.Warn($"桌面目录不存在，跳过快捷方式索引迁移: {_desktopPath}");
                return;
            }

            int added = 0, skipped = 0;
            foreach (var lnk in Directory.EnumerateFiles(_desktopPath, "*.lnk", SearchOption.TopDirectoryOnly))
            {
                if (_shortcutStore.ContainsKey(lnk))
                {
                    skipped++;
                    continue;
                }
                CacheShortcutTarget(lnk);
                // CacheShortcutTarget 命中归档项会写入索引，这里用前后计数判断
                // 简化：直接统计（非归档项不会写入，skip 计数在 CacheShortcutTarget 内日志体现）
                if (_shortcutStore.ContainsKey(lnk)) added++;
                else skipped++;
            }
            Logger.Info($"快捷方式索引迁移完成：新增 {added} 个，忽略 {skipped} 个");
        }
        catch (Exception ex)
        {
            Logger.Error("快捷方式索引迁移失败", ex);
        }
    }

    /// <summary>
    /// 读取快捷方式目标路径并写入持久化索引（仅归档快捷方式）
    /// </summary>
    private void CacheShortcutTarget(string shortcutPath)
    {
        try
        {
            if (!File.Exists(shortcutPath)) return;

            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;

            dynamic shellObj = Activator.CreateInstance(shellType)!;
            dynamic shortcut = shellObj.CreateShortcut(shortcutPath)!;
            string target = shortcut.TargetPath;
            string description = shortcut.Description ?? "";
            Marshal.ReleaseComObject(shortcut);
            Marshal.ReleaseComObject(shellObj);

            // 仅登记本程序创建的归档快捷方式（Description 含标记），
            // 避免用户手动放置的其它快捷方式在被删除时误删其指向的源文件。
            if (!description.Contains(Services.ShortcutCreator.ShortcutMarker))
            {
                Logger.Info($"非归档快捷方式，忽略联动: {Path.GetFileName(shortcutPath)}");
                return;
            }

            if (!string.IsNullOrWhiteSpace(target))
            {
                _shortcutStore.Add(shortcutPath, target);
                Logger.Info($"登记归档快捷方式目标: {Path.GetFileName(shortcutPath)} -> {target}");
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"登记快捷方式目标失败: {shortcutPath}", ex);
        }
    }

    /// <summary>
    /// 快捷方式被删除，读取目标路径并同步删除
    /// </summary>
    private void HandleShortcutDeleted(string shortcutPath)
    {
        if (!_shortcutStore.TryGet(shortcutPath, out var targetPath) || string.IsNullOrWhiteSpace(targetPath))
        {
            Logger.Info($"快捷方式已删除，索引中无目标路径: {Path.GetFileName(shortcutPath)}");
            return;
        }

        // 一经确认是归档快捷方式，立即从索引移除，避免重复处理或残留
        _shortcutStore.Remove(shortcutPath);

        try
        {
            if (!File.Exists(targetPath) && !Directory.Exists(targetPath))
            {
                Logger.Info($"快捷方式已删除，目标已不存在: {targetPath}");
                return;
            }

            if (Directory.Exists(targetPath))
            {
                Directory.Delete(targetPath, true);
                Logger.Info($"已同步删除目标文件夹: {targetPath}");
            }
            else
            {
                File.Delete(targetPath);
                Logger.Info($"已同步删除目标文件: {targetPath}");
            }

            ShortcutCleanupCompleted?.Invoke(Path.GetFileName(shortcutPath), true);
        }
        catch (Exception ex)
        {
            Logger.Error($"同步删除目标失败: {shortcutPath}", ex);
            ShortcutCleanupCompleted?.Invoke(Path.GetFileName(shortcutPath), false);
        }
    }

    // ========== 防抖 ==========

    private void StartDebounce(string path, bool isDir)
    {
        lock (_lock)
        {
            if (_processedPaths.Contains(path)) return;
            // 取消旧的计时器（会被新的覆盖）
            if (_pendingReady.Remove(path, out var old)) { old.Stop(); old.Dispose(); }

            var timer = new System.Timers.Timer(StableIntervalMs);
            timer.AutoReset = false;
            timer.Elapsed += (_, _) => OnItemStable(path, isDir);
            timer.Start();
            _pendingReady[path] = timer;
        }
    }

    private void OnItemStable(string path, bool isDir)
    {
        lock (_lock)
        {
            _pendingReady.Remove(path);
            _processedPaths.Add(path);
            _trackedDefaultItems.Remove(path); // 清理跟踪
        }

        // 防抖只保证“文件名已确认”，无法保证“写入/解压已完成”。
        // 解压压缩包时目标文件夹会被持续写入，若此刻移动会导致后续文件解压失败。
        // 因此在后台线程等待项真正稳定后再触发就绪，避免阻塞计时器线程。
        Task.Run(() =>
        {
            try
            {
                bool exists = isDir ? Directory.Exists(path) : File.Exists(path);
                if (!exists) return;

                if (!WaitUntilStable(path, isDir))
                {
                    Logger.Warn($"项未稳定或已消失，跳过: {Path.GetFileName(path)}");
                    return;
                }

                Logger.Info($"项就绪: {Path.GetFileName(path)} ({(isDir ? "文件夹" : "文件")})");
                ItemReady?.Invoke(path, isDir);
            }
            catch (Exception ex)
            {
                Logger.Error($"就绪处理异常: {path}", ex);
            }
        });
    }

    // ========== 稳定性检测（等待写入/解压完成） ==========

    /// <summary>轮询间隔（毫秒）</summary>
    private const int StablePollIntervalMs = 500;

    /// <summary>需要连续多少次快照一致才判定为稳定</summary>
    private const int RequiredStableChecks = 2;

    /// <summary>最长等待时间（毫秒），防止无限等待；超时后尽力放行</summary>
    private const int MaxStableWaitMs = 10 * 60 * 1000;

    /// <summary>
    /// 等待项真正稳定（写入/解压完成）后返回 true。
    /// 文件夹：递归内容（文件数 + 总大小 + 最新修改时间）在连续检测中保持不变。
    /// 文件：可以独占打开（未被其他进程占用写入）。
    /// </summary>
    private bool WaitUntilStable(string path, bool isDir)
    {
        var start = Environment.TickCount64;
        int stableCount = 0;
        (int count, long size, long ticks) last = (-1, -1, -1);

        while (Environment.TickCount64 - start < MaxStableWaitMs)
        {
            try
            {
                if (isDir)
                {
                    if (!Directory.Exists(path)) return false;
                    var snapshot = GetFolderSnapshot(path);
                    if (snapshot == last)
                    {
                        if (++stableCount >= RequiredStableChecks) return true;
                    }
                    else
                    {
                        stableCount = 0;
                        last = snapshot;
                    }
                }
                else
                {
                    if (!File.Exists(path)) return false;
                    if (IsFileReady(path))
                    {
                        if (++stableCount >= RequiredStableChecks) return true;
                    }
                    else
                    {
                        stableCount = 0;
                    }
                }
            }
            catch
            {
                stableCount = 0; // 检测过程中出现异常（文件正被写入/删除），重新计数
            }

            Thread.Sleep(StablePollIntervalMs);
        }

        Logger.Warn($"稳定性检测超时，尽力放行: {Path.GetFileName(path)}");
        return isDir ? Directory.Exists(path) : File.Exists(path);
    }

    /// <summary>
    /// 递归统计文件夹内容快照：(文件数, 总字节数, 最新修改时间 Ticks)
    /// </summary>
    private static (int count, long size, long ticks) GetFolderSnapshot(string dir)
    {
        int count = 0;
        long size = 0;
        long maxTicks = 0;

        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            try
            {
                var fi = new FileInfo(file);
                count++;
                size += fi.Length;
                var t = fi.LastWriteTimeUtc.Ticks;
                if (t > maxTicks) maxTicks = t;
            }
            catch
            {
                // 文件可能正被写入/删除，本轮视为不稳定
            }
        }

        return (count, size, maxTicks);
    }

    /// <summary>
    /// 尝试以独占方式打开文件，判断是否已写入完成（未被占用）
    /// </summary>
    private static bool IsFileReady(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false; // 文件仍被占用（正在写入）
        }
        catch
        {
            return true; // 权限等其他异常，交由后续移动逻辑处理
        }
    }

    // ========== 辅助 ==========

    private static string GetDefaultFolderNameTemplate()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\NamingTemplates");
            var val = key?.GetValue("RenameNameTemplate") as string;
            if (!string.IsNullOrWhiteSpace(val)) return val;
        }
        catch { }
        return "新建文件夹";
    }

    private void OnError(object sender, ErrorEventArgs e) =>
        Logger.Error("FileSystemWatcher 错误", e.GetException());

    public void Dispose() { Stop(); GC.SuppressFinalize(this); }
}
