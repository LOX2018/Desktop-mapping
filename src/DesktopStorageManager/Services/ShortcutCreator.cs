using System.Runtime.InteropServices;
using DesktopStorageManager.Utils;

namespace DesktopStorageManager.Services;

public class ShortcutCreator
{
    public string? Create(string shortcutName, string targetPath)
    {
        try
        {
            var desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            var shortcutPath = Path.Combine(desktopPath, $"{shortcutName}.lnk");

            if (File.Exists(shortcutPath))
                File.Delete(shortcutPath);

            var shellType = Type.GetTypeFromProgID("WScript.Shell")
                ?? throw new InvalidOperationException("无法获取 WScript.Shell COM 类型");
            dynamic shellObj = Activator.CreateInstance(shellType)!;
            dynamic shortcut = shellObj.CreateShortcut(shortcutPath)!;
            shortcut.TargetPath = targetPath;
            shortcut.WorkingDirectory = targetPath;
            shortcut.Description = $"快捷方式 -> {targetPath}";
            shortcut.Save();

            Marshal.ReleaseComObject(shortcut);
            Marshal.ReleaseComObject(shellObj);

            Logger.Info($"快捷方式创建成功: {shortcutPath} -> {targetPath}");
            
            // 通知资源管理器刷新显示（桌面）
            ShellHelper.NotifyFileCreated(shortcutPath);
            
            return shortcutPath;
        }
        catch (Exception ex)
        {
            Logger.Error($"快捷方式创建失败: {shortcutName}", ex);
            return null;
        }
    }
}
