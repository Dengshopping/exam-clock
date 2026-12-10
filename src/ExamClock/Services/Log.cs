namespace ExamClock.Services;

/// <summary>
/// 简单的日志：优先写到程序旁边的 logs\log.txt；
/// 如果程序所在文件夹不能写（例如放在 Program Files 里），自动改写到 %LocalAppData%\ExamClock\log.txt。
/// 超过 1MB 自动轮换。用于排查壁纸挂载等问题，不会弹出任何提示。
/// </summary>
internal static class Log
{
    private static readonly object Gate = new();

    /// <summary>程序自己的数据目录：%LocalAppData%\ExamClock（WebView2 缓存等放这里）</summary>
    public static string AppDataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ExamClock");

    private static string? _dir;
    /// <summary>日志所在文件夹（第一次写日志时确定）</summary>
    public static string Directory => _dir ??= ChooseDirectory();
    public static string FilePath => Path.Combine(Directory, "log.txt");

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);
    public static void Error(string msg, Exception? ex = null) => Write("ERROR", ex == null ? msg : msg + " | " + ex);

    /// <summary>程序旁边的 logs 文件夹能写就用它，否则退回 %LocalAppData%\ExamClock</summary>
    private static string ChooseDirectory()
    {
        try
        {
            string beside = Path.Combine(AppContext.BaseDirectory, "logs");
            System.IO.Directory.CreateDirectory(beside);
            string probe = Path.Combine(beside, ".write-test");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return beside;
        }
        catch
        {
            return AppDataDirectory;
        }
    }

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
