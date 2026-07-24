using System;
using System.Diagnostics;
using System.IO;
using DesktopStorageManager.Utils;

namespace DesktopStorageManager
{
    /// <summary>
    /// 开机自启管理：使用 Windows 任务计划程序（登录时 / 最高权限），
    /// 免 UAC 无感自启，规避直接写 HKCU\Run 启动管理员程序必弹 UAC 提权框的死穴。
    /// </summary>
    public static class AutoStartHelper
    {
        public const string TaskName = "TreasureMouseAutoStart";

        /// <summary>创建/更新登录时最高权限自启任务。带引号的 exe 路径可兼容含空格目录。返回是否成功。</summary>
        public static bool Enable(string exePath)
        {
            try
            {
                var tempHot = Path.Combine(Path.GetTempPath(), "TreasureMouseHot");
                // 关键防护：Debug 热加载临时副本路径一律不写入自启（v2.48 前真实事故）
                if (exePath.StartsWith(tempHot, StringComparison.OrdinalIgnoreCase))
                {
                    Logger.Info($"[自启] 当前运行于热加载临时副本，跳过写入自启任务: {exePath}");
                    return false;
                }
                if (!File.Exists(exePath))
                {
                    Logger.Info($"[自启] 自启目标 exe 不存在，放弃创建任务: {exePath}");
                    return false;
                }
                var psi = new ProcessStartInfo("schtasks")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                psi.ArgumentList.Add("/Create");
                psi.ArgumentList.Add("/TN"); psi.ArgumentList.Add(TaskName);
                psi.ArgumentList.Add("/SC"); psi.ArgumentList.Add("ONLOGON");
                psi.ArgumentList.Add("/RL"); psi.ArgumentList.Add("HIGHEST");
                psi.ArgumentList.Add("/TR"); psi.ArgumentList.Add($"\"{exePath}\"");
                psi.ArgumentList.Add("/F");
                using var p = Process.Start(psi)!;
                p.WaitForExit();
                var ok = p.ExitCode == 0;
                Logger.Info($"[自启] {(ok ? "已创建/更新" : "创建失败(exit=" + p.ExitCode + ")")} 自启任务 -> {exePath}");
                return ok;
            }
            catch (Exception ex)
            {
                Logger.Error("[自启] 创建自启任务异常", ex);
                return false;
            }
        }

        /// <summary>删除自启任务（关闭开机自启）。</summary>
        public static void Disable()
        {
            try
            {
                var psi = new ProcessStartInfo("schtasks")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                psi.ArgumentList.Add("/Delete");
                psi.ArgumentList.Add("/TN"); psi.ArgumentList.Add(TaskName);
                psi.ArgumentList.Add("/F");
                using var p = Process.Start(psi)!;
                p.WaitForExit();
                Logger.Info($"[自启] 已删除自启任务 (exit={p.ExitCode})");
            }
            catch (Exception ex)
            {
                Logger.Error("[自启] 删除自启任务异常", ex);
            }
        }

        /// <summary>自启任务是否已存在（即开机自启是否开启）。</summary>
        public static bool IsEnabled()
        {
            try
            {
                var psi = new ProcessStartInfo("schtasks")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                psi.ArgumentList.Add("/Query");
                psi.ArgumentList.Add("/TN"); psi.ArgumentList.Add(TaskName);
                using var p = Process.Start(psi)!;
                p.WaitForExit();
                return p.ExitCode == 0;
            }
            catch { return false; }
        }

        /// <summary>返回自启任务当前指向的 exe 路径；不存在或查询失败返回 null。</summary>
        public static string? GetTargetPath()
        {
            try
            {
                var psi = new ProcessStartInfo("schtasks")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                psi.ArgumentList.Add("/Query");
                psi.ArgumentList.Add("/TN"); psi.ArgumentList.Add(TaskName);
                psi.ArgumentList.Add("/FO"); psi.ArgumentList.Add("LIST");
                psi.ArgumentList.Add("/V");
                using var p = Process.Start(psi)!;
                var outp = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0) return null;
                foreach (var line in outp.Split('\n'))
                {
                    if (line.Contains("Task To Run", StringComparison.OrdinalIgnoreCase) ||
                        line.Contains("任务运行", StringComparison.OrdinalIgnoreCase))
                    {
                        var idx = line.IndexOf(':');
                        if (idx >= 0)
                        {
                            var v = line.Substring(idx + 1).Trim().Trim('"');
                            return string.IsNullOrEmpty(v) ? null : v;
                        }
                    }
                }
                return null;
            }
            catch { return null; }
        }
    }
}
