namespace ExamClock.Services;

/// <summary>
/// 简单的日志：写到 %LocalAppData%\ExamClock\log.txt，超过 1MB 自动轮换。
/// 用于排查壁纸挂载等问题，不会弹出任何提示。
/// </summary>
internal static class Log
{
    private static readonly object Gate = new();
    public static string Directory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ExamClock");
    public static string FilePath => Path.Combine(Directory, "log.txt");

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);
    public static void Error(string msg, Exception? ex = null) => Write("ERROR", ex == null ? msg : msg + " | " + ex);

    private static void Write(string level, string msg)
    {
        try
        {
            lock (Gate)
            {
                System.IO.Directory.CreateDirectory(Directory);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 1024 * 1024)
                {
                    File.Copy(FilePath, FilePath + ".1", true);
                    File.Delete(FilePath);
                }
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {msg}{Environment.NewLine}");
            }
        }
        catch { /* 日志失败不影响程序 */ }
    }
}
