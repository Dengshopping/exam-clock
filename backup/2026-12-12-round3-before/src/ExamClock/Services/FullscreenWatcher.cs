using System.Drawing;
using System.Text;
using static ExamClock.Native.NativeMethods;

namespace ExamClock.Services;

/// <summary>
/// 检测“时钟所在的显示器被前台程序整个挡住了”：全屏程序（游戏、视频、PPT 放映），或最大化的窗口。
/// 每 1.5 秒查一次前台窗口（两三个 Windows 调用，几乎不占资源），每次查完发出 Changed 事件。
/// 被挡住的时钟画面没人看得见，这时暂停动画和刷新，程序回到前台后立即恢复。
/// </summary>
internal sealed class FullscreenWatcher : IDisposable
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1500 };
    private readonly uint _ownPid = (uint)Environment.ProcessId;

    /// <summary>被前台程序整个挡住的那个显示器的范围；没有时为 null</summary>
    public Rectangle? FullscreenBounds { get; private set; }
    public event Action? Changed;

    public FullscreenWatcher()
    {
        _timer.Tick += (_, _) => Check();
        _timer.Start();
    }

    public void Check()
    {
        Rectangle? now = null;
        try { now = Detect(); }
        catch (Exception ex) { Log.Warn("检测全屏程序出错：" + ex.Message); }
        if (now != FullscreenBounds)
        {
            FullscreenBounds = now;
            Log.Info(now == null ? "前台全屏/最大化程序已离开，恢复动画" : $"显示器 {now} 被前台全屏/最大化程序挡住，暂停被挡住的画面");
        }
        // 每次检查后都通知一次：画面重建（崩溃恢复、壁纸重新挂载）后也能马上拿到正确的暂停状态。
        // 接收方只在状态真的变化时才给网页发消息，所以不会多耗资源。
        Changed?.Invoke();
    }

    private Rectangle? Detect()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero || IsIconic(hwnd)) return null;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == _ownPid) return null; // 自己的窗口（时钟全屏）不算

        var cls = new StringBuilder(64);
        GetClassName(hwnd, cls, cls.Capacity);
        switch (cls.ToString())
        {
            case "Progman": case "WorkerW": case "Shell_TrayWnd": case "Shell_SecondaryTrayWnd":
                return null; // 桌面、任务栏
        }

        var scr = Screen.FromHandle(hwnd);
        var screen = scr.Bounds;
        // 1) 窗口盖住了显示器的整个可用区域：全屏（连任务栏一起盖住），或者最大化（任务栏以外全部盖住）。
        //    这时桌面壁纸和这个显示器上不在最前面的时钟窗口都看不见了
        var wa = scr.WorkingArea;
        if (GetWindowRect(hwnd, out var r) && r.Left <= wa.Left && r.Top <= wa.Top && r.Right >= wa.Right && r.Bottom >= wa.Bottom)
            return screen;
        // 2) 系统报告“全屏 D3D 程序 / 演示模式”
        if (SHQueryUserNotificationState(out int st) == 0 && (st == QUNS_RUNNING_D3D_FULL_SCREEN || st == QUNS_PRESENTATION_MODE))
            return screen;
        return null;
    }

    public void Dispose() => _timer.Dispose();
}
