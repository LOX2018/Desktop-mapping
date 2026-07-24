using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DesktopStorageManager.Utils;

/// <summary>
/// 管理员权限辅助。软件迁移需要移动系统目录（如 C:\Program Files）并创建 NTFS 重解析点（Junction），
/// 二者都要求进程具备管理员特权；以普通权限运行会因「Access is denied」而失败。
/// 因此进入「软件迁移」页时需检测权限，不足则引导用户以管理员身份重新运行本程序。
/// </summary>
public static class AdminHelper
{
    // 令牌信息类与结构（用于直接查询进程令牌的“是否已提权”，
    // 比 WindowsPrincipal.IsInRole 更可靠，可避免部分提权场景下误报“非管理员”）。
    private enum TOKEN_INFORMATION_CLASS
    {
        TokenElevation = 20
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_ELEVATION
    {
        public int TokenIsElevated;
    }

    private const uint TOKEN_QUERY = 0x0008;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(
        IntPtr TokenHandle,
        TOKEN_INFORMATION_CLASS TokenInformationClass,
        IntPtr TokenInformation,
        uint TokenInformationLength,
        out uint ReturnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    /// <summary>
    /// 当前进程是否以管理员身份运行（已提权）。
    /// 通过查询进程令牌的 TokenElevation 标志判定，结果最可靠：
    /// 1) 程序未嵌入清单时普通双击为“筛选令牌”，TokenIsElevated=0 → 非管理员；
    /// 2) 通过 runas / 右键“以管理员身份运行” / 清单 requireAdministrator 提权后，
    ///    TokenIsElevated=1 → 管理员。
    /// 修复了原先 IsInRole(Administrator) 在部分提权路径下误判为非管理员、
    /// 导致已以管理员启动却仍弹出“需要管理员权限”的问题。
    /// </summary>
    public static bool IsRunningAsAdmin()
    {
        IntPtr token;
        if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, out token))
            return false;
        try
        {
            var elev = new TOKEN_ELEVATION();
            int size = Marshal.SizeOf<TOKEN_ELEVATION>();
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                if (GetTokenInformation(token, TOKEN_INFORMATION_CLASS.TokenElevation, buf, (uint)size, out _))
                {
                    elev = Marshal.PtrToStructure<TOKEN_ELEVATION>(buf);
                    return elev.TokenIsElevated != 0;
                }
                return false;
            }
            catch (Exception ex)
            {
                Logger.Warn($"检测管理员权限失败（按非管理员处理）: {ex.Message}");
                return false;
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }
        finally
        {
            CloseHandle(token);
        }
    }

    /// <summary>
    /// 以管理员身份重启当前程序（携带指定命令行参数），用于「软件迁移」页的提权。
    /// 返回 true 表示已成功发起提权重启（调用方应随后退出当前实例）。
    /// </summary>
    public static bool RestartAsAdmin(string? extraArgs = null)
    {
        try
        {
            var exe = Environment.ProcessPath ??
                      Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TreasureMouse.exe");
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = true,
                Verb = "runas",
                Arguments = extraArgs ?? ""
            };
            Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error("以管理员身份重启失败", ex);
            return false;
        }
    }
}
