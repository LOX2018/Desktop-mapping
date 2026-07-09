using System.Runtime.InteropServices;
using DesktopStorageManager.Utils;

namespace DesktopStorageManager.Services;

public class ShortcutCreator
{
    /// <summary>
    /// 本程序创建的归档快捷方式标记，写入快捷方式的 Description。
    /// 用于在快捷方式被删除时区分"藏宝鼠归档快捷方式"与"用户手动放置的其它快捷方式"，
    /// 只有带此标记的快捷方式才会触发目标文件的联动删除，避免误删源文件。
    /// </summary>
    public const string ShortcutMarker = "[TreasureMouse-Archive]";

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
            // 工作目录应为目标所在的父目录（目标为文件时尤其重要）
            shortcut.WorkingDirectory = Path.GetDirectoryName(targetPath) ?? targetPath;
            shortcut.Description = $"{ShortcutMarker} -> {targetPath}";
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
