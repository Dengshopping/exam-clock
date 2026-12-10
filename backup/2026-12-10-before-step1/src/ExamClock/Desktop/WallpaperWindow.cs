using System.Drawing;
using ExamClock.Services;
using ExamClock.UI;
using static ExamClock.Native.NativeMethods;

namespace ExamClock.Desktop;

/// <summary>
/// 壁纸窗口：一个直接创建在桌面层（WorkerW / Progman）里的子窗口，里面放时钟网页。
/// - 子窗口天然不会出现在任务栏和 Alt+Tab 中，也不会被激活、不抢焦点
/// - 它位于桌面图标下方，鼠标点击会落到桌面图标层，桌面操作完全不受影响
/// </summary>
internal sealed class WallpaperWindow : NativeWindow, IDisposable
{
    public ClockSurface Surface { get; } = new();
    public DesktopTarget Target { get; }
    public Rectangle ScreenBounds { get; private set; }

    private IntPtr _brush;
    private bool _disposed;

    /// <summary>窗口被外部销毁（例如 Explorer 重启时连同父窗口一起被销毁）</summary>
    public event Action? Destroyed;

    public bool IsAlive => !_disposed && Handle != IntPtr.Zero && IsWindow(Handle);

    public WallpaperWindow(DesktopTarget target, Rectangle screenBounds, Color background)
    {
        Target = target;
        ScreenBounds = screenBounds;
        _brush = CreateSolidBrush(ToColorRef(background));

        var r = DesktopLayer.ScreenToParent(target.Parent, screenBounds);
        var cp = new CreateParams
        {
            Caption = "ExamClock Wallpaper",
            Parent = target.Parent,
            X = r.Left, Y = r.Top, Width = r.Width, Height = r.Height,
            Style = WS_CHILD | WS_CLIPCHILDREN | WS_CLIPSIBLINGS,
            ExStyle = WS_EX_NOACTIVATE,
        };
        CreateHandle(cp); // 失败时抛出 Win32Exception，由调用方处理
        PlaceInZOrder(true);
        Log.Info($"壁纸窗口已创建 0x{Handle:X}，屏幕区域 {screenBounds}，父窗口内坐标 {r}");
    }

    /// <summary>放到正确的 Z 顺序位置并显示（不激活）</summary>
    public void PlaceInZOrder(bool show)
    {
        if (!IsAlive) return;
        var r = DesktopLayer.ScreenToParent(Target.Parent, ScreenBounds);
        uint flags = SWP_NOACTIVATE | SWP_NOOWNERZORDER | (show ? SWP_SHOWWINDOW : 0);
        SetWindowPos(Handle, Target.InsertAfter, r.Left, r.Top, r.Width, r.Height, flags);
    }

    /// <summary>显示器分辨率/位置变化后调整大小</summary>
    public void UpdateBounds(Rectangle screenBounds)
    {
        ScreenBounds = screenBounds;
        PlaceInZOrder(false);
        UpdateSurfaceBounds();
    }

    public async Task InitSurfaceAsync(Color background)
    {
        GetClientRect(Handle, out var rc);
        await Surface.InitAsync(Handle, background, new Rectangle(0, 0, rc.Width, rc.Height));
    }

    public void SetBackground(Color c)
    {
        if (_brush != IntPtr.Zero) DeleteObject(_brush);
        _brush = CreateSolidBrush(ToColorRef(c));
        Surface.SetBackground(c);
        if (IsAlive) RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE);
    }

    /// <summary>检查 Z 顺序是否仍正确：在 24H2 结构下必须紧挨在图标层下方</summary>
    public bool ZOrderLooksRight()
    {
        if (!IsAlive) return false;
        if (Target.Layout == DesktopLayout.ClassicWorkerW) return true; // WorkerW 中只有我们一个子窗口
        return GetWindow(Target.InsertAfter, GW_HWNDNEXT) == Handle;
    }

    private void UpdateSurfaceBounds()
    {
        if (Handle == IntPtr.Zero) return;
        GetClientRect(Handle, out var rc);
        Surface.SetBounds(new Rectangle(0, 0, rc.Width, rc.Height));
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_ERASEBKGND:
                // 网页加载前先用主题背景色填充，避免黑块或残影
                GetClientRect(m.HWnd, out var rc);
                FillRect(m.WParam, ref rc, _brush);
                m.Result = new IntPtr(1);
                return;
            case WM_MOUSEACTIVATE:
                m.Result = new IntPtr(MA_NOACTIVATE); // 永不激活
                return;
            case WM_SIZE:
                base.WndProc(ref m);
                UpdateSurfaceBounds();
                return;
            case WM_DESTROY:
                base.WndProc(ref m);
                if (!_disposed) { Log.Warn("壁纸窗口被外部销毁（可能是 Explorer 重启）"); Destroyed?.Invoke(); }
                return;
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Surface.Dispose();
        IntPtr parent = Target.Parent;
        if (Handle != IntPtr.Zero)
        {
            if (IsWindow(Handle))
            {
                ShowWindow(Handle, SW_HIDE);
                DestroyHandle();
            }
            else ReleaseHandle();
        }
        // 让桌面重新绘制被时钟覆盖过的区域，确保不留残影
        if (parent != IntPtr.Zero && IsWindow(parent))
            RedrawWindow(parent, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW | RDW_FRAME);
        if (_brush != IntPtr.Zero) { DeleteObject(_brush); _brush = IntPtr.Zero; }
    }
}
