using System.Diagnostics;
using DesktopStorageManager;
using DesktopStorageManager.UI;
using DesktopStorageManager.Utils;

static class Program
{
    private const string MutexName = "TreasureMouse_SingleInstance";
    // 已有实例运行时，第二个进程用此事件通知它“把主界面弹出来/置前”，而不是直接静默退出
    private const string ShowEventName = "TreasureMouse_ShowEvent";
    private static Mutex? s_mutex;
    private static EventWaitHandle? s_showEvent;

    [STAThread]
    static void Main()
    {
        s_mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            // 已有实例在运行（驻留托盘）：通知它弹出主界面，然后本进程退出。
            // 否则用户点击快捷方式会“毫无反应”，误以为程序打不开。
            try
            {
                using var ev = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
                ev.Set();
            }
            catch { }
            return;
        }

        // 创建“显示主界面”事件，供已有实例监听（第二个进程会 Signal 它）
        s_showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);

        Logger.Info("程序启动");
        ApplicationConfiguration.Initialize();
        Application.EnableVisualStyles();
        // 应用统一手写主题（基础窗体样式由各窗体自行 Apply）
        Theme.ApplyGlobal();

#if DEBUG
        EnableHotReload();
#endif

        // 启动自愈：若开机自启项被写成了 Debug 热加载临时副本路径
        // （%TEMP%\TreasureMouseHot\...，历史 bug 遗留），自动修正为当前正式 exe 路径。
        FixAutoStartPath();

        // 解析命令行参数：--migrate 表示以管理员身份提权重启后直接打开「软件迁移」页
        var args = Environment.GetCommandLineArgs();
        bool openRelocation = args.Any(a => string.Equals(a, "--migrate", StringComparison.OrdinalIgnoreCase));

        // 进入系统托盘，并启动即打开主界面（联动记录页，已融入原欢迎页的内容）；
        // 无论点击快捷方式、开机自启动还是安装完成后运行，都直接展示主页面。
        Application.Run(new TrayAppContext(openRelocation, s_showEvent));
        Logger.Info("程序退出");
    }

    /// <summary>
    /// 自启路径自愈：设置页保存时曾用 Application.ExecutablePath 直接写自启注册表，
    /// 若当时运行在 Debug 热加载临时副本（%TEMP%\TreasureMouseHot\&lt;guid&gt;\）里，
    /// 自启项就会指向临时目录的旧版本——开机后旧版先占单实例锁，用户双击新安装版
    /// 只会唤醒旧窗口，看起来"更新永远不生效"。此处在每次启动时检测并纠正。
    /// </summary>
    private static void FixAutoStartPath()
    {
        try
        {
            var exePath = Application.ExecutablePath;
            var tempHot = Path.Combine(Path.GetTempPath(), "TreasureMouseHot");
            // 当前进程若本身就在热加载副本里运行，不做任何写入（避免再次污染）
            if (exePath.StartsWith(tempHot, StringComparison.OrdinalIgnoreCase)) return;

            // 清理旧的注册表 Run 自启项（历史遗留：会弹 UAC 且与任务计划双触发）
            try
            {
                using var runKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
                runKey?.DeleteValue("DesktopStorageManager", false);
            }
            catch { /* 忽略：注册表项可能不存在 */ }

            // 若任务计划已存在但指向失效路径（热加载副本/已删除），重写为当前正式 exe
            var cur = AutoStartHelper.GetTargetPath();
            if (cur != null && (cur.StartsWith(tempHot, StringComparison.OrdinalIgnoreCase) || !File.Exists(cur)))
            {
                AutoStartHelper.Enable(exePath);
            }
        }
        catch (Exception ex)
        {
            Logger.Error("[自启] 修正自启路径失败", ex);
        }
    }

    /// <summary>
    /// 释放单实例互斥锁。用于「以管理员身份重新运行」场景：当前（非管理员）实例在拉起
    /// 提权后的新进程后调用，使新进程能顺利获取锁，随后当前实例退出。
    /// </summary>
    public static void ReleaseSingleInstance()
    {
        try { s_mutex?.ReleaseMutex(); } catch { }
    }

#if DEBUG
    private static System.Windows.Forms.Timer? s_hotTimer;
    private static DateTime s_lastBuild;
    private static string? s_hotDll;

    /// <summary>
    /// Debug 热加载（影子复制 + 轮询）：
    /// .NET 进程会锁定自身的 exe/dll，导致重建时被文件锁阻塞、且无法在原地热更。
    /// 因此首次启动把自己递归复制到 %TEMP%/TreasureMouseHot 并从临时副本运行，
    /// 原始生成目录从此不被任何运行进程占用；临时副本轮询原始目录的 dll 写入时间，
    /// 一旦发现比启动时更新（即重新编译完成），就把新版本复制到新临时目录并重启自身，
    /// 实现"改完即刷"的热加载（轮询比 FileSystemWatcher 更可靠，避免漏事件）。
    /// </summary>
    private static void EnableHotReload()
    {
        var originalDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        var hotMarker = Path.Combine(originalDir, ".hot");
        if (!File.Exists(hotMarker))
        {
            // 第一次启动：复制到临时目录并从那里运行
            var tempRoot = Path.Combine(Path.GetTempPath(), "TreasureMouseHot");
            Directory.CreateDirectory(tempRoot);
            var tempDir = Path.Combine(tempRoot, Guid.NewGuid().ToString("N"));
            CopyDir(originalDir, tempDir);
            File.WriteAllText(Path.Combine(tempDir, ".hot"), originalDir); // 记录原始生成目录
            try { s_mutex?.ReleaseMutex(); } catch { }
            Process.Start(Path.Combine(tempDir, "TreasureMouse.exe"));
            Environment.Exit(0);
            return;
        }

        // 已在临时副本运行：轮询原始生成目录的 dll 写入时间
        var watchDir = File.ReadAllText(hotMarker).Trim();
        s_hotDll = Path.Combine(watchDir, "TreasureMouse.dll");
        s_lastBuild = File.Exists(s_hotDll) ? File.GetLastWriteTimeUtc(s_hotDll) : DateTime.UtcNow;
        s_hotTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        s_hotTimer.Tick += (_, _) =>
        {
            if (!File.Exists(s_hotDll)) return;
            var t = File.GetLastWriteTimeUtc(s_hotDll);
            if (t <= s_lastBuild.AddSeconds(1)) return; // 尚无新构建
            s_hotTimer.Stop();
            Logger.Info("检测到重新编译，Debug 热加载：自动重启");
            var tempRoot = Path.Combine(Path.GetTempPath(), "TreasureMouseHot");
            var newTemp = Path.Combine(tempRoot, Guid.NewGuid().ToString("N"));
            try
            {
                CopyDir(watchDir, newTemp);
                File.WriteAllText(Path.Combine(newTemp, ".hot"), watchDir);
                Process.Start(Path.Combine(newTemp, "TreasureMouse.exe"));
            }
            catch (Exception ex)
            {
                Logger.Error("热加载重启失败", ex);
            }
            try { s_mutex?.ReleaseMutex(); } catch { }
            Application.Exit();
        };
        s_hotTimer.Start();
        Logger.Info("Debug 热加载已启用（轮询），监视: " + s_hotDll);
    }

    private static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(src))
            File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(src))
        {
            var name = Path.GetFileName(d);
            if (name is "obj" or "bin") continue; // 跳过可能混入的构建中间目录
            CopyDir(d, Path.Combine(dst, name));
        }
    }
#endif
}
