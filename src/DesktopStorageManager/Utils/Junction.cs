using System.Runtime.InteropServices;
using System.Text;

namespace DesktopStorageManager.Utils;

/// <summary>
/// NTFS Junction（目录联接）工具。Junction 是目录级重解析点，<b>普通用户权限即可创建（无需管理员）</b>，
/// 对操作系统和所有程序透明——原路径仍是那个文件夹，读写无感知。
/// 这正是 viap「软件运行/存储目录软链接迁移」的底层能力，与藏宝鼠现有「桌面文件归档」是正交的两套能力。
/// </summary>
public static class Junction
{
    private const uint FSCTL_GET_REPARSE_POINT = 0x000900A8;
    private const uint FSCTL_SET_REPARSE_POINT = 0x000900A4;
    private const uint IO_REPARSE_TAG_MOUNT_POINT = 0xA0000003;

    private const uint OPEN_EXISTING = 3;
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint FILE_SHARE_DELETE = 0x00000004;
    private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct REPARSE_DATA_BUFFER
    {
        public uint ReparseTag;
        public ushort ReparseDataLength;
        public ushort Reserved;
        public ushort SubstituteNameOffset;
        public ushort SubstituteNameLength;
        public ushort PrintNameOffset;
        public ushort PrintNameLength;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode,
        IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice, uint dwIoControlCode, IntPtr lpInBuffer, uint nInBufferSize,
        IntPtr lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool RemoveDirectoryW(string lpPathName);

    /// <summary>判断路径是否为目录重解析点（Junction）。</summary>
    public static bool IsJunction(string path)
    {
        try
        {
            if (!Directory.Exists(path) && !File.Exists(path)) return false;
            var attr = File.GetAttributes(path);
            return (attr & FileAttributes.ReparsePoint) != 0 && (attr & FileAttributes.Directory) != 0;
        }
        catch (Exception ex)
        {
            Logger.Warn($"IsJunction 检测失败: {path} - {ex.Message}");
            return false;
        }
    }

    /// <summary>读取 Junction 指向的目标路径（去除 \??\ 等内核前缀）。失败返回 null。</summary>
    public static string? GetTarget(string path)
    {
        IntPtr h = CreateFileW(
            path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            IntPtr.Zero, OPEN_EXISTING,
            FILE_FLAG_OPEN_REPARSE_POINT | FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
        if (h == (IntPtr)(-1)) return null;
        try
        {
            int bufSize = 16 * 1024;
            IntPtr buf = Marshal.AllocHGlobal(bufSize);
            try
            {
                if (!DeviceIoControl(h, FSCTL_GET_REPARSE_POINT, IntPtr.Zero, 0, buf, (uint)bufSize, out uint returned, IntPtr.Zero))
                    return null;
                if (returned < Marshal.SizeOf<REPARSE_DATA_BUFFER>()) return null;
                var header = Marshal.PtrToStructure<REPARSE_DATA_BUFFER>(buf);
                if (header.ReparseTag != IO_REPARSE_TAG_MOUNT_POINT) return null;

                IntPtr pathBuf = IntPtr.Add(buf, Marshal.SizeOf<REPARSE_DATA_BUFFER>());
                var sub = Marshal.PtrToStringUni(
                    IntPtr.Add(pathBuf, header.SubstituteNameOffset),
                    header.SubstituteNameLength / 2);

                if (sub != null && sub.StartsWith(@"\??\", StringComparison.OrdinalIgnoreCase))
                    sub = sub.Substring(4);
                else if (sub != null && sub.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
                    sub = @"\\" + sub.Substring(8);
                return sub;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        finally { CloseHandle(h); }
    }

    /// <summary>创建 Junction：<paramref name="linkPath"/> 指向 <paramref name="targetPath"/>。linkPath 不能已存在，target 必须是已存在的目录。</summary>
    public static bool Create(string linkPath, string targetPath)
    {
        var target = targetPath.TrimEnd('\\');
        if (!Directory.Exists(target))
        {
            Logger.Warn($"Junction 目标不存在: {target}");
            return false;
        }
        if (Directory.Exists(linkPath) || File.Exists(linkPath))
        {
            Logger.Warn($"Junction 链接路径已存在，无法创建: {linkPath}");
            return false;
        }

        // 先建一个空壳目录，再把它升级为重解析点
        Directory.CreateDirectory(linkPath);
        IntPtr h = CreateFileW(
            linkPath, GENERIC_WRITE, 0, IntPtr.Zero, OPEN_EXISTING,
            FILE_FLAG_OPEN_REPARSE_POINT | FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
        if (h == (IntPtr)(-1))
        {
            Logger.Error($"打开链接目录失败: {linkPath}");
            try { Directory.Delete(linkPath); } catch { /* 回滚 */ }
            return false;
        }

        try
        {
            // Mount point reparse：路径必须用 \??\ 前缀（内核 NT 对象路径）。
            string substitute = target.StartsWith(@"\??\", StringComparison.OrdinalIgnoreCase)
                ? target
                : @"\??\" + Path.GetFullPath(target);
            string printName = Path.GetFullPath(target);

            var subBytes = Encoding.Unicode.GetBytes(substitute);
            var printBytes = Encoding.Unicode.GetBytes(printName);

            // REPARSE_DATA_BUFFER 布局：
            //   公共头 8 字节（Tag + ReparseDataLength + Reserved）
            //   + MountPoint 头 8 字节（四个 USHORT）
            //   + PathBuffer（Substitute\0 + Print\0）
            // 之前把 ReparseDataLength 只写成 PathBuffer 字节数（漏了 8），
            // 导致 DeviceIoControl(FSCTL_SET_REPARSE_POINT) 恒失败——日志「设置重解析点失败」。
            const int commonHeaderSize = 8;   // Tag + DataLength + Reserved
            const int mountPointHeader = 8;   // 四个 USHORT
            int pathBufSize = subBytes.Length + 2 + printBytes.Length + 2; // 各含 UTF-16 null
            int reparseDataLength = mountPointHeader + pathBufSize;
            int totalSize = commonHeaderSize + reparseDataLength;

            IntPtr buf = Marshal.AllocHGlobal(totalSize);
            try
            {
                var header = new REPARSE_DATA_BUFFER
                {
                    ReparseTag = IO_REPARSE_TAG_MOUNT_POINT,
                    ReparseDataLength = (ushort)reparseDataLength,
                    Reserved = 0,
                    SubstituteNameOffset = 0,
                    SubstituteNameLength = (ushort)subBytes.Length,
                    PrintNameOffset = (ushort)(subBytes.Length + 2),
                    PrintNameLength = (ushort)printBytes.Length
                };
                Marshal.StructureToPtr(header, buf, false);
                IntPtr pathBuf = IntPtr.Add(buf, commonHeaderSize + mountPointHeader);
                Marshal.Copy(subBytes, 0, pathBuf, subBytes.Length);
                Marshal.WriteInt16(IntPtr.Add(pathBuf, subBytes.Length), 0);
                var printPos = IntPtr.Add(pathBuf, subBytes.Length + 2);
                Marshal.Copy(printBytes, 0, printPos, printBytes.Length);
                Marshal.WriteInt16(IntPtr.Add(printPos, printBytes.Length), 0);

                if (!DeviceIoControl(h, FSCTL_SET_REPARSE_POINT, buf, (uint)totalSize, IntPtr.Zero, 0, out _, IntPtr.Zero))
                {
                    int err = Marshal.GetLastWin32Error();
                    Logger.Error($"设置重解析点失败（Junction 创建失败）: {linkPath} (Win32={err})");
                    return false;
                }
                Logger.Info($"Junction 创建成功: {linkPath} -> {target}");
                return true;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        finally
        {
            CloseHandle(h);
            if (!IsJunction(linkPath))
            {
                try { Directory.Delete(linkPath); } catch { /* 清理空壳 */ }
            }
        }
    }

    /// <summary>删除 Junction 链接本身（不影响目标数据）。仅当确认是重解析点时才删除，避免误删真实目录。</summary>
    public static bool Delete(string linkPath)
    {
        if (!IsJunction(linkPath))
        {
            Logger.Warn($"Delete 跳过：路径非 Junction，拒绝删除以保护数据: {linkPath}");
            return false;
        }
        try
        {
            if (RemoveDirectoryW(linkPath))
            {
                Logger.Info($"Junction 已删除（链接）: {linkPath}");
                return true;
            }
            Logger.Error($"RemoveDirectory 失败: {linkPath}");
            return false;
        }
        catch (Exception ex)
        {
            Logger.Error($"删除 Junction 失败: {linkPath}", ex);
            return false;
        }
    }
}
