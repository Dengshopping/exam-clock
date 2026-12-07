using Microsoft.Win32;

namespace ExamClock.Services;

/// <summary>
/// 开机自启：写入“当前用户”的启动项（HKCU\...\Run），不需要管理员权限。
/// 开机时带 --autostart 参数启动，程序会自动恢复上次的窗口/壁纸模式。
/// </summary>
internal static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ExamClock";

    private static string Command => $"\"{Environment.ProcessPath}\" --autostart";

    /// <summary>启动项是否存在且指向当前这个 exe</summary>
    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
            return string.Equals(key?.GetValue(ValueName) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public static bool Set(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, true);
            if (enable) key.SetValue(ValueName, Command, RegistryValueKind.String);
            else if (key.GetValue(ValueName) != null) key.DeleteValue(ValueName, false);
            Log.Info($"开机自启 = {enable}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("设置开机自启失败", ex);
            return false;
        }
    }
}
