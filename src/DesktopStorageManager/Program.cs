using DesktopStorageManager;
using DesktopStorageManager.Config;
using DesktopStorageManager.UI;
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

        // 加载配置并显示欢迎界面
        var configManager = new ConfigManager();
        var config = configManager.Load();

        using (var welcomeForm = new WelcomeForm(config, configManager))
        {
            var result = welcomeForm.ShowDialog();
            if (result == DialogResult.OK && welcomeForm.ShouldOpenSettings)
            {
                // 用户点击了"打开设置"
                using var settingsForm = new SettingsForm(config, configManager);
                settingsForm.ShowDialog();
            }
        }

        // 进入系统托盘
        Application.Run(new TrayAppContext());
        Logger.Info("程序退出");
    }
}
