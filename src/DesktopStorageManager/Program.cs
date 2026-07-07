using DesktopStorageManager;
using DesktopStorageManager.Utils;

static class Program
{
    private const string MutexName = "TreasureMouse_SingleInstance";

    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew) return;

        Logger.Info("程序启动");
        ApplicationConfiguration.Initialize();
        Application.Run(new DesktopStorageManager.TrayAppContext());
        Logger.Info("程序退出");
    }
}
