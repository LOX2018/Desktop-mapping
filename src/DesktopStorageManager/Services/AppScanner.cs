using DesktopStorageManager.Utils;
using Microsoft.Win32;

namespace DesktopStorageManager.Services;

/// <summary>
/// 已安装应用信息（viap 的 InstalledApp，仅保留迁移所需字段）。
/// </summary>
public class InstalledApp
{
    public string Name { get; set; } = "";
    public string InstallLocation { get; set; } = "";
    public string Publisher { get; set; } = "";
    public string? UninstallString { get; set; }
    /// <summary>注册表估计大小（字节），精确大小在迁移前重新计算</summary>
    public long EstimatedSize { get; set; }
    public string? IconPath { get; set; }
}

/// <summary>
/// 已安装应用扫描器：从注册表 Uninstall 键（HKLM/HKCU × 32/64 位）读取应用列表。
/// 对应 viap 的 scanner.rs（注册表为主、文件系统补充）。本实现以注册表为主数据源，
/// 过滤掉无安装路径、路径不存在或位于系统关键目录（Windows/ProgramData）的条目。
/// </summary>
public static class AppScanner
{
    private static readonly string[] UninstallRoots =
    {
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
        @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
        @"HKEY_CURRENT_USER\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
    };

    public static List<InstalledApp> Scan()
    {
        var result = new List<InstalledApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in UninstallRoots)
        {
            try
            {
                var parts = root.Split('\\');
                var hive = parts[0] switch
                {
                    "HKEY_LOCAL_MACHINE" => RegistryHive.LocalMachine,
                    "HKEY_CURRENT_USER" => RegistryHive.CurrentUser,
                    _ => RegistryHive.LocalMachine
                };
                var sub = string.Join("\\", parts.Skip(1));
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using var uninstallKey = baseKey.OpenSubKey(sub);
                if (uninstallKey == null) continue;

                foreach (var subName in uninstallKey.GetSubKeyNames())
                {
                    using var appKey = uninstallKey.OpenSubKey(subName);
                    if (appKey == null) continue;
                    var app = Parse(appKey);
                    if (app == null) continue;

                    // 去重：同 InstallLocation 只保留首个（注册表项优先）
                    if (!seen.Add(app.InstallLocation)) continue;
                    result.Add(app);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"扫描注册表分支失败: {root} - {ex.Message}");
            }
        }

        result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        Logger.Info($"应用扫描完成，共 {result.Count} 个有效已安装应用");
        return result;
    }

    private static InstalledApp? Parse(RegistryKey appKey)
    {
        var name = appKey.GetValue("DisplayName") as string;
        if (string.IsNullOrWhiteSpace(name)) return null;

        var location = (appKey.GetValue("InstallLocation") as string)?.Trim();
        if (string.IsNullOrWhiteSpace(location))
        {
            // DisplayIcon 回退推导安装路径（便携安装器常见）
            var icon = appKey.GetValue("DisplayIcon") as string;
            if (!string.IsNullOrWhiteSpace(icon))
            {
                icon = icon.Split(',')[0].Trim().Trim('"');
                try
                {
                    var dir = File.Exists(icon) ? Path.GetDirectoryName(icon) : icon;
                    if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                        location = dir;
                }
                catch { /* 忽略 */ }
            }
        }
        if (string.IsNullOrWhiteSpace(location) || !Directory.Exists(location)) return null;

        // 过滤系统关键目录 / 安装包缓存，避免误列不可迁移项。
        // 注意：许多 MSI/Burn/WiX 安装器的 DisplayIcon 指向 Package Cache 里的 setup.exe，
        // InstallLocation 为空时会被上面的 DisplayIcon 回退当成「安装目录」——其实只是卸载包缓存，
        // 不是真正软件目录（VC++ 运行库、.NET SDK、PowerToys 安装器等）。必须剔除。
        var full = Path.GetFullPath(location).TrimEnd('\\');
        if (full.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase))
            return null;
        if (full.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.System), StringComparison.OrdinalIgnoreCase))
            return null;
        string lower = full.ToLowerInvariant();
        if (lower.Contains(@"\package cache\") || lower.EndsWith(@"\package cache"))
            return null;
        if (lower.Contains(@"\programdata\"))
            return null; // 与迁移侧 CheckDangerousPath(ProgramData=Blocked) 对齐，勿先列出再禁止

        long estKb = appKey.GetValue("EstimatedSize") is int kb ? kb : 0;

        var iconPath = (appKey.GetValue("DisplayIcon") as string)?.Split(',')[0].Trim().Trim('"');

        return new InstalledApp
        {
            Name = name!.Trim(),
            InstallLocation = full,
            Publisher = (appKey.GetValue("Publisher") as string)?.Trim() ?? "",
            UninstallString = appKey.GetValue("UninstallString") as string,
            EstimatedSize = estKb * 1024L,
            IconPath = !string.IsNullOrWhiteSpace(iconPath) && (File.Exists(iconPath) || Directory.Exists(iconPath)) ? iconPath : null
        };
    }
}
