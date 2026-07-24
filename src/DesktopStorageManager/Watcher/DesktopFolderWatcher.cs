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

    // 联动删除失败但目标仍残留的待重试队列（快捷方式名, 目标路径）。
    // 用于应对“目标被占用导致首次删除失败”的场景：放入队列后由后台定时重试，
    // 待占用释放即可自动清理，避免索引丢失后目标变成永久残留。
    private readonly List<(string ShortcutName, string TargetPath)> _pendingCleanup = new();
    private System.Threading.Timer? _cleanupRetryTimer;
    private readonly object _cleanupLock = new();

    /// <summary>后台重试清理残留目标的间隔（毫秒）</summary>
    private const int CleanupRetryIntervalMs = 15000;

    // 快捷方式“疑似被删除”的延迟确认队列（快捷方式路径 → 计时器）。
    // lnk 从桌面消失后不立即联动删除，而是延迟确认它是“进了回收站（真删除）”
    // 还是“被移动/剪切到别处（不该删）”，避免把移动误判为删除而删掉真实数据。
    private readonly Dictionary<string, System.Timers.Timer> _pendingDeletion = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>lnk 消失后延迟确认删除意图的等待时间（毫秒），给回收站落盘留出时间。</summary>
    private const int DeletionConfirmDelayMs = 1500;

    /// <summary>判定“最近删除进回收站”的时间窗口。</summary>
    private static readonly TimeSpan RecycleLookbackWindow = TimeSpan.FromMinutes(3);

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
    /// 当快捷方式被删除且目标文件已清理时触发。参数：(快捷方式名, 是否成功, 失败原因；成功时为 null)
    /// </summary>
    public event Action<string, bool, string?>? ShortcutCleanupCompleted;

    /// <summary>
    /// 启动反向对账发现“离线缺失的快捷方式”（程序未运行时被删除/移走）时触发。参数：缺失数量。
    /// 用于提醒用户：这些联动目标仍留在磁盘，需确认是否清理（避免误删被移走的真实数据）。
    /// </summary>
    public event Action<int>? StaleShortcutsDetected;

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

            // 启动反向对账（每一次启动都执行）：检测“程序未运行时被删除/移走”的快捷方式，
            // 标记其索引条目为离线缺失，供用户在联动记录页确认清理。这是修复“陈旧记录残留”的关键。
            ReconcileStaleEntries();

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
            foreach (var t in _pendingDeletion.Values) { t.Stop(); t.Dispose(); }
            _pendingDeletion.Clear();
            _trackedDefaultItems.Clear();
            _processedPaths.Clear();
            // 注意：不清除 _shortcutStore，它是持久化索引，需跨重启保留
        }

        // 停止残留目标重试计时器
        if (_cleanupRetryTimer != null)
        {
            _cleanupRetryTimer.Change(Timeout.Infinite, Timeout.Infinite);
            _cleanupRetryTimer.Dispose();
            _cleanupRetryTimer = null;
        }
        // 停止批量收口计时器并清空待发批次
        if (_batchTimer != null)
        {
            _batchTimer.Change(Timeout.Infinite, Timeout.Infinite);
            _batchTimer.Dispose();
            _batchTimer = null;
        }
        _readyBatch.Clear();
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

            // 如果是 .lnk 文件从桌面消失：不立即删目标。
            // 因为“移动/剪切到别处”与“删除”对被监控目录而言都是 Deleted 事件，
            // 无法直接区分。改为延迟确认（判断是否进了回收站）后再决定是否联动删除。
            if (e.FullPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                ScheduleShortcutDeletionCheck(e.FullPath);
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"Deleted 事件异常: {e.FullPath}", ex);
        }
    }

    /// <summary>
    /// 安排对“疑似被删除的快捷方式”做延迟确认。等待极短时间让回收站落盘后，
    /// 再判断这是真正的删除（进回收站）还是移动/剪切（未进回收站）。
    /// </summary>
    private void ScheduleShortcutDeletionCheck(string shortcutPath)
    {
        // 索引里没有这条记录说明不是归档快捷方式，无需处理
        if (!_shortcutStore.TryGet(shortcutPath, out _)) return;

        lock (_lock)
        {
            if (_pendingDeletion.TryGetValue(shortcutPath, out var existing))
            {
                existing.Stop();
                existing.Dispose();
                _pendingDeletion.Remove(shortcutPath);
            }

            var timer = new System.Timers.Timer(DeletionConfirmDelayMs) { AutoReset = false };
            timer.Elapsed += (_, _) => ConfirmShortcutDeletion(shortcutPath);
            _pendingDeletion[shortcutPath] = timer;
            timer.Start();
        }
    }

    /// <summary>
    /// 延迟到期后确认快捷方式的去向：
    ///   1) lnk 又回到原位（撤销/刷新）→ 放弃，不删；
    ///   2) lnk 已进回收站（最近删除）→ 真删除 → 执行联动删除目标；
    ///   3) 既不在原位也不在回收站 → 判定为被移动/剪切（或永久删除）→ 保守保留目标数据，不删。
    /// </summary>
    private void ConfirmShortcutDeletion(string shortcutPath)
    {
        lock (_lock)
        {
            if (_pendingDeletion.Remove(shortcutPath, out var timer))
            {
                timer.Stop();
                timer.Dispose();
            }
        }

        try
        {
            // 1) 快捷方式又回到原位置：说明并非删除（可能是刷新/移动被撤销）
            if (File.Exists(shortcutPath))
            {
                Logger.Info($"快捷方式仍在原位，取消联动删除: {Path.GetFileName(shortcutPath)}");
                return;
            }

            // 2) 精确判断该 lnk 是否被删除进了回收站
            if (RecycleBinHelper.WasRecentlyRecycled(shortcutPath, RecycleLookbackWindow))
            {
                Logger.Info($"快捷方式已进回收站，判定为删除，执行联动删除: {Path.GetFileName(shortcutPath)}");
                HandleShortcutDeleted(shortcutPath);
                return;
            }

            // 3) 未进回收站：判定为被移动/剪切到别处（或永久删除），保守不删，保留真实数据
            Logger.Warn($"快捷方式已离开桌面但未进回收站，判定为移动而非删除，保留联动目标: {Path.GetFileName(shortcutPath)}");
        }
        catch (Exception ex)
        {
            Logger.Error($"确认快捷方式删除意图失败: {shortcutPath}", ex);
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
    /// 启动反向对账：检测“索引中有记录、但桌面已不存在该快捷方式”的条目（即程序未运行时被删除/移走）。
    /// 这类离线删除无法被 FileSystemWatcher 捕获，重启若不处理会导致目标永久残留且无任何提示。
    /// 处理方式：仅打标记（ShortcutMissing=true），不自动删除目标——因为 lnk 也可能是“被移到别处”，
    /// 无脑删除会误删真实数据；真正的清理交由用户在联动记录页“确认清理”。
    /// </summary>
    private void ReconcileStaleEntries()
    {
        try
        {
            var entries = _shortcutStore.GetEntries();
            int missing = 0;
            foreach (var r in entries)
            {
                bool lnkExists = File.Exists(r.ShortcutPath);
                _shortcutStore.SetShortcutMissing(r.ShortcutPath, !lnkExists);
                if (!lnkExists) missing++;
            }

            if (missing > 0)
            {
                Logger.Warn($"启动反向对账：发现 {missing} 个归档快捷方式离线缺失（可能已删除/移走），已标记待用户确认清理");
                StaleShortcutsDetected?.Invoke(missing);
            }
            else
            {
                Logger.Info("启动反向对账：所有归档快捷方式均存在，无离线缺失");
            }
        }
        catch (Exception ex)
        {
            Logger.Error("启动反向对账失败", ex);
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

        // 注意：索引仅在“删除成功”时才移除（见下方成功分支），
        // 避免删除失败（如目标被占用）时索引丢失、目标变成永久残留且再也无法自动清理。

        try
        {
            if (!File.Exists(targetPath) && !Directory.Exists(targetPath))
            {
                Logger.Info($"快捷方式已删除，目标已不存在，清理索引: {targetPath}");
                _shortcutStore.Remove(shortcutPath);
                return;
            }

            var (ok, error) = DeleteTargetWithRetry(targetPath);
            if (ok)
            {
                _shortcutStore.Remove(shortcutPath);
                Logger.Info($"已同步删除目标: {targetPath}");
                ShortcutCleanupCompleted?.Invoke(Path.GetFileName(shortcutPath), true, null);
            }
            else
            {
                Logger.Error($"同步删除目标失败: {shortcutPath} -> {targetPath}: {error}");
                // 删除失败：把残留目标加入后台重试队列，待占用释放后自动清理；
                // 索引暂不移除（lnk 已删，索引条目不会再触发，但保留以便对账）。
                EnqueuePendingCleanup(Path.GetFileName(shortcutPath), targetPath);
                ShortcutCleanupCompleted?.Invoke(Path.GetFileName(shortcutPath), false, error);
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"同步删除目标失败: {shortcutPath}", ex);
            EnqueuePendingCleanup(Path.GetFileName(shortcutPath), targetPath);
            ShortcutCleanupCompleted?.Invoke(Path.GetFileName(shortcutPath), false, ex.Message);
        }
    }

    /// <summary>
    /// 将删除失败的目标加入后台重试队列，并启动定时重试计时器。
    /// </summary>
    private void EnqueuePendingCleanup(string shortcutName, string targetPath)
    {
        lock (_cleanupLock)
        {
            if (_pendingCleanup.Exists(x => x.TargetPath == targetPath)) return;
            _pendingCleanup.Add((shortcutName, targetPath));
            Logger.Info($"已将目标加入待清理队列（共 {_pendingCleanup.Count} 项）: {targetPath}");
            EnsureCleanupTimerStarted();
        }
    }

    private void EnsureCleanupTimerStarted()
    {
        if (_cleanupRetryTimer == null)
        {
            _cleanupRetryTimer = new System.Threading.Timer(_ => RetryPendingCleanup(), null, 0, CleanupRetryIntervalMs);
        }
        else
        {
            // 已在运行，立即触发一次（无需等待下一个周期）
            _cleanupRetryTimer.Change(0, CleanupRetryIntervalMs);
        }
    }

    /// <summary>
    /// 后台线程定期尝试清理“删除失败”的残留目标（如被其它进程占用时）。
    /// 占用释放后即可自动删除成功，无需用户手动干预。
    /// </summary>
    private void RetryPendingCleanup()
    {
        List<(string ShortcutName, string TargetPath)> batch;
        lock (_cleanupLock)
        {
            if (_pendingCleanup.Count == 0)
            {
                _cleanupRetryTimer?.Change(Timeout.Infinite, Timeout.Infinite);
                return;
            }
            batch = new List<(string, string)>(_pendingCleanup);
        }

        foreach (var item in batch)
        {
            Logger.Info($"尝试清理残留目标（后台重试）: {item.TargetPath}");
            var (ok, error) = DeleteTargetWithRetry(item.TargetPath);
            if (ok)
            {
                lock (_cleanupLock)
                {
                    _pendingCleanup.RemoveAll(x => x.TargetPath == item.TargetPath);
                }
                // lnk 已不存在，仅清理残留目标，触发成功通知（气泡提示“已自动清理”）
                Logger.Info($"后台重试成功，已清理残留目标: {item.TargetPath}");
                ShortcutCleanupCompleted?.Invoke(item.ShortcutName, true, null);
            }
            else
            {
                Logger.Warn($"后台重试仍失败，将继续等待: {item.TargetPath} - {error}");
            }
        }

        lock (_cleanupLock)
        {
            if (_pendingCleanup.Count == 0)
                _cleanupRetryTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    /// <summary>当前待后台重试清理的残留目标数量（供 UI 展示）</summary>
    public int PendingCleanupCount
    {
        get { lock (_cleanupLock) return _pendingCleanup.Count; }
    }

    /// <summary>
    /// 供 UI 主动触发一次残留目标清理重试（如用户关闭占用程序后立即清理）。
    /// </summary>
    public void TriggerRetryCleanup()
    {
        Logger.Info("手动触发残留目标清理重试");
        RetryPendingCleanup();
    }

    /// <summary>
    /// 带重试地删除联动目标（文件或文件夹）。
    /// 设计目标：应对两类最常见的删除失败——
    ///   1) 目标被其它进程瞬时占用（资源管理器缩略图/预览句柄、杀软扫描等）导致的 IOException，
    ///      通过多次重试 + 间隔等待大多可自行恢复；
    ///   2) 文件/子目录被标记只读（尤其归档自安装包或带保护属性的文件）导致的拒绝访问，
    ///      删除前先递归去除只读属性。
    /// 仍失败则返回 false 并给出最后一条异常信息，供上层提示用户具体原因。
    /// </summary>
    private static (bool Success, string? Error) DeleteTargetWithRetry(string targetPath)
        => TargetDeleter.TryDelete(targetPath);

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
                // 不直接回调，而是入批：等待一小段静默窗口（BurstSettleMs）后统一处理。
                // 这样解压/批量落地产生的一连串文件不会被“落一个搬一个”，而是整体稳定后一起处理，
                // 避免“解压到一半就被挪走、剩余文件解压失败”（见 OnCreated/OnItemStable 调用方）。
                EnqueueReady(path, isDir);
            }
            catch (Exception ex)
            {
                Logger.Error($"就绪处理异常: {path}", ex);
            }
        });
    }

    // ========== 批量收口（避免解压/批量落地时“落一个搬一个”） ==========

    /// <summary>静默窗口（毫秒）：期间若持续有新项就绪则不断重置，直到“风平浪静”再统一回调。</summary>
    private const int BurstSettleMs = 1200;

    private readonly Dictionary<string, bool> _readyBatch = new();
    private System.Threading.Timer? _batchTimer;

    private void EnqueueReady(string path, bool isDir)
    {
        lock (_readyBatch)
        {
            _readyBatch[path] = isDir;
            _batchTimer ??= new System.Threading.Timer(_ => FlushReadyBatch(), null, Timeout.Infinite, Timeout.Infinite);
            // 每有新项就绪就重置静默窗口，确保整批稳定后才触发
            _batchTimer.Change(BurstSettleMs, Timeout.Infinite);
        }
    }

    private void FlushReadyBatch()
    {
        Dictionary<string, bool> batch;
        lock (_readyBatch)
        {
            batch = new Dictionary<string, bool>(_readyBatch);
            _readyBatch.Clear();
        }
        foreach (var kv in batch)
        {
            if (_processedPaths.Contains(kv.Key)) continue;
            try { ItemReady?.Invoke(kv.Key, kv.Value); }
            catch (Exception ex) { Logger.Error($"就绪回调异常: {kv.Key}", ex); }
            finally { lock (_lock) { _processedPaths.Add(kv.Key); } } // 真正回调后再标记已处理，避免 FlushReadyBatch 提前跳过（v2.50/51 回归：原先在 OnItemStable 提前 Add 导致永远跳过）
        }
    }

    // ========== 稳定性检测（等待写入/解压完成） ==========

    /// <summary>轮询间隔（毫秒）</summary>
    private const int StablePollIntervalMs = 600;

    /// <summary>需要连续多少次快照一致才判定为稳定（提高以避开解压时的短暂停顿误判）</summary>
    private const int RequiredStableChecks = 3;

    /// <summary>最长等待时间（毫秒）。已从 10 分钟大幅缩短到 90 秒：旧值会让开机后
    /// 桌面被 OneDrive/Defender/索引器持续触碰元数据的文件夹“永远不稳定”，从而等满 10 分钟，
    /// 表现为“开机后约 10 分钟都无法自动挪动”。超时仍尽力放行，避免彻底卡死。</summary>
    private const int MaxStableWaitMs = 90 * 1000;

    /// <summary>
    /// 等待项真正稳定（写入/解压完成）后返回 true。
    /// 文件夹：递归内容（文件数 + 总大小）在连续检测中保持不变。注意：不再比较“最新修改时间”，
    /// 否则开机后 OneDrive/Defender/索引器持续触碰文件元数据会让快照永远不一致、等满超时。
    /// 文件：可以独占打开（未被其他进程占用写入）。
    /// </summary>
    private bool WaitUntilStable(string path, bool isDir)
    {
        var start = Environment.TickCount64;
        int stableCount = 0;
        (int count, long size) last = (-1, -1);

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
    /// 递归统计文件夹内容快照：(文件数, 总字节数)。不含修改时间，避免元数据触碰误判为“持续变动”。
    /// </summary>
    private static (int count, long size) GetFolderSnapshot(string dir)
    {
        int count = 0;
        long size = 0;

        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            try
            {
                var fi = new FileInfo(file);
                count++;
                size += fi.Length;
            }
            catch
            {
                // 文件可能正被写入/删除，本轮视为不稳定（size 不变会导致稳定计数清零）
            }
        }

        return (count, size);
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
