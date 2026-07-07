using System.Runtime.InteropServices;

namespace DesktopStorageManager.Utils;

/// <summary>
/// Windows Shell API 辅助类，用于刷新资源管理器显示
/// </summary>
public static class ShellHelper
{
    // SHChangeNotify 相关常量
    private const uint SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNE_CREATE = 0x00000002;
    private const uint SHCNE_DELETE = 0x00000004;
    private const uint SHCNE_MKDIR = 0x00000008;
    private const uint SHCNE_RMDIR = 0x00000010;
    private const uint SHCNE_RENAMEFOLDER = 0x00020000;
    private const uint SHCNE_RENAMEITEM = 0x00000001;
    
    private const uint SHCNF_PATHW = 0x0005;
    private const uint SHCNF_IDLIST = 0x0000;

    /// <summary>
    /// 通知 Windows Shell 文件系统发生变化，触发资源管理器刷新
    /// </summary>
    /// <param name="eventId">事件类型</param>
    /// <param name="flags">标志位</param>
    /// <param name="item1">第一个项目路径（可为 null）</param>
    /// <param name="item2">第二个项目路径（可为 null，用于重命名操作）</param>
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);

    /// <summary>
    /// 通知资源管理器某个文件或文件夹已被删除
    /// </summary>
    public static void NotifyFileDeleted(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        
        try
        {
            var ptr = Marshal.StringToHGlobalUni(path);
            SHChangeNotify(SHCNE_DELETE, SHCNF_PATHW, ptr, IntPtr.Zero);
            Marshal.FreeHGlobal(ptr);
        }
        catch
        {
            // 忽略通知失败
        }
    }

    /// <summary>
    /// 通知资源管理器某个文件或文件夹已被创建
    /// </summary>
    public static void NotifyFileCreated(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        
        try
        {
            var ptr = Marshal.StringToHGlobalUni(path);
            SHChangeNotify(SHCNE_CREATE, SHCNF_PATHW, ptr, IntPtr.Zero);
            Marshal.FreeHGlobal(ptr);
        }
        catch
        {
            // 忽略通知失败
        }
    }

    /// <summary>
    /// 通知资源管理器某个文件或文件夹已被重命名/移动
    /// </summary>
    public static void NotifyFileRenamed(string oldPath, string newPath)
    {
        if (string.IsNullOrEmpty(oldPath) || string.IsNullOrEmpty(newPath)) return;
        
        try
        {
            // 分别通知删除和创建，确保资源管理器正确更新
            NotifyFileDeleted(oldPath);
            NotifyFileCreated(newPath);
        }
        catch
        {
            // 忽略通知失败
        }
    }

    /// <summary>
    /// 通知资源管理器某个文件夹已被创建
    /// </summary>
    public static void NotifyFolderCreated(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        
        try
        {
            var ptr = Marshal.StringToHGlobalUni(path);
            SHChangeNotify(SHCNE_MKDIR, SHCNF_PATHW, ptr, IntPtr.Zero);
            Marshal.FreeHGlobal(ptr);
        }
        catch
        {
            // 忽略通知失败
        }
    }

    /// <summary>
    /// 通知资源管理器某个文件夹已被删除
    /// </summary>
    public static void NotifyFolderDeleted(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        
        try
        {
            var ptr = Marshal.StringToHGlobalUni(path);
            SHChangeNotify(SHCNE_RMDIR, SHCNF_PATHW, ptr, IntPtr.Zero);
            Marshal.FreeHGlobal(ptr);
        }
        catch
        {
            // 忽略通知失败
        }
    }

    /// <summary>
    /// 强制刷新整个桌面/资源管理器视图
    /// </summary>
    public static void RefreshDesktop()
    {
        try
        {
            // 发送一个通用的变更通知，触发所有打开的资源管理器窗口刷新
            SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
        }
        catch
        {
            // 忽略通知失败
        }
    }
}
