using System.Diagnostics;
using DesktopStorageManager;
using DesktopStorageManager.UI;
using DesktopStorageManager.Utils;

static class Program
{
    private const string MutexName = "TreasureMouse_SingleInstance";
    private static Mutex? s_mutex;

    [STAThread]
    static void Main()
    {
        s_mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew) return;

        Logger.Info("程序启动");
        ApplicationConfiguration.Initialize();
        Application.EnableVisualStyles();
        // 应用统一手写主题（基础窗体样式由各窗体自行 Apply）
        Theme.ApplyGlobal();

#if DEBUG
        EnableHotReload();
#endif

        // 进入系统托盘，并启动即打开主界面（联动记录页，已融入原欢迎页的内容）；
        // 无论点击快捷方式、开机自启动还是安装完成后运行，都直接展示主页面。
        Application.Run(new TrayAppContext());
        Logger.Info("程序退出");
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
