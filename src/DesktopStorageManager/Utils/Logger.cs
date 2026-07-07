namespace DesktopStorageManager.Utils;

/// <summary>
/// 简单文件日志工具，记录操作日志到文件
/// </summary>
public static class Logger
{
    private static readonly object _lock = new();
    private static string _logDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DesktopStorageManager", "logs");

    public static void SetLogDirectory(string dir)
    {
        _logDir = dir;
        Directory.CreateDirectory(_logDir);
    }

    public static void Info(string message) => WriteLog("INFO", message);
    public static void Warn(string message) => WriteLog("WARN", message);
    public static void Error(string message) => WriteLog("ERROR", message);
    public static void Error(string message, Exception ex) => WriteLog("ERROR", $"{message}: {ex}");

    private static void WriteLog(string level, string message)
    {
        lock (_lock)
        {
            try
            {
                Directory.CreateDirectory(_logDir);
                var logFile = Path.Combine(_logDir, $"{DateTime.Now:yyyy-MM-dd}.log");
                var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(logFile, line);
            }
            catch
            {
                // 日志写入失败时静默处理
            }
        }
    }
}
