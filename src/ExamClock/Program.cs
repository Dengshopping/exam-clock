using System.Diagnostics;
using ExamClock.Models;
using ExamClock.Services;
using Microsoft.Web.WebView2.Core;

namespace ExamClock;

internal static class Program
{
    private const string MutexName = @"Local\ExamClock.SingleInstance.7F3A";
    private const string ActivateEventName = @"Local\ExamClock.Activate.7F3A";
    /// <summary>微软官方 WebView2 运行库（常青版引导安装程序）下载地址</summary>
    private const string WebView2Download = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

    private static AppController? _app;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    [STAThread]
    private static void Main(string[] args)
    {
        // 只允许运行一个实例：再次双击 exe 时，唤出已运行的程序
        using var mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            // 允许已运行的那个实例把窗口切到前台（Windows 默认不允许后台程序抢焦点）
            AllowSetForegroundWindow(-1);
            try { using var ev = EventWaitHandle.OpenExisting(ActivateEventName); ev.Set(); } catch { }
            return;
        }
        using var activate = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);

        ApplicationConfiguration.Initialize(); // 高 DPI（PerMonitorV2）、视觉样式、默认字体
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Error("界面线程异常", e.Exception);
        // 后台任务里没人处理的异常：记日志后忽略，不让它导致闪退
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("后台任务异常", e.Exception); e.SetObserved(); };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Error("未处理异常", e.ExceptionObject as Exception);
            _app?.EmergencyCleanup();
        };

        if (!CheckWebView2()) return;

        _app = new AppController(args);
        var sync = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        ThreadPool.RegisterWaitForSingleObject(activate, (_, _) =>
            sync.Post(_ => _app?.BringToFront(), null), null, Timeout.Infinite, false);

        Application.Run(_app);
    }

    /// <summary>检测 WebView2 运行库，缺失时给出中文提示并引导安装</summary>
    private static bool CheckWebView2()
    {
        string? version = null;
        try { version = CoreWebView2Environment.GetAvailableBrowserVersionString(); }
        catch (WebView2RuntimeNotFoundException) { }
        catch (Exception ex) { Log.Error("检测 WebView2 出错", ex); }

        if (!string.IsNullOrEmpty(version))
        {
            Log.Info("WebView2 运行库版本 " + version);
            return true;
        }

        Log.Warn("未检测到 WebView2 运行库");
        var r = MessageBox.Show(
            AppInfo.Name + "需要 Microsoft Edge WebView2 运行库来显示时钟画面，但这台电脑上没有检测到它。\n\n" +
            "Windows 11 和已更新的 Windows 10 一般都自带；如果没有，可以免费安装（微软官方，约 2 MB）。\n\n" +
            "点击“是”：用浏览器下载微软官方安装程序，下载后双击运行，装好后再重新打开" + AppInfo.Name + "。\n" +
            "点击“否”：退出。\n\n" +
            "（没有网络的电脑：可在其他电脑上从微软官网下载“WebView2 运行库独立安装程序（离线版）”，拷贝过来安装。）",
            "缺少 WebView2 运行库", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
        if (r == DialogResult.Yes)
        {
            try { Process.Start(new ProcessStartInfo(WebView2Download) { UseShellExecute = true }); }
            catch (Exception ex)
            {
                MessageBox.Show("无法打开浏览器，请手动访问：\n" + WebView2Download + "\n\n" + ex.Message, AppInfo.Name);
            }
        }
        return false;
    }
}
