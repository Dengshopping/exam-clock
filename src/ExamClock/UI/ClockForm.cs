using System.Drawing;
using ExamClock.Models;
using ExamClock.Services;
using static ExamClock.Native.NativeMethods;

namespace ExamClock.UI;

/// <summary>
/// 普通窗口模式下的时钟窗口：无边框，可拖动、可拉伸边缘调整大小、F11 全屏。
/// </summary>
internal sealed class ClockForm : Form
{
    private const int ResizeBorder = 6; // 窗口边缘可拖动调整大小的宽度（像素）

    public ClockSurface Surface { get; private set; } = new();
    private readonly AppController _app;
    private Rectangle _restoreBounds;
    private bool _restoreTopMost;
    private Task? _initTask;

    public bool IsFullscreen { get; private set; }

    /// <summary>窗口位置大小改变（用于保存设置）</summary>
    public event Action? BoundsCommitted;

    public ClockForm(AppController app)
    {
        _app = app;
        Text = AppInfo.Name;
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = false;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = true;
        MinimumSize = new Size(240, 140);
        KeyPreview = true;
        Icon = AppIcon.Get();
        DoubleBuffered = true;
        Padding = new Padding(ResizeBorder);
    }

    /// <summary>确保 WebView2 已经初始化（第一次显示窗口时调用）</summary>
    public Task EnsureSurfaceAsync()
    {
        if (_initTask != null) return _initTask;
        CreateControl();
        _initTask = InitSurfaceAsync();
        return _initTask;
    }

    private async Task InitSurfaceAsync()
    {
        Surface.Message += OnWebMessage;
        Surface.Key += OnKey;
        Surface.Lost += OnSurfaceLost;
        await Surface.InitAsync(Handle, BackColor, InnerRect());
        Surface.PostConfig(_app.WebConfig(IsFullscreen));
        if (Visible) Surface.Focus();
    }

    private async void OnSurfaceLost()
    {
        // WebView2 浏览器进程退出：重建
        Surface.Dispose();
        Surface = new ClockSurface { Visible = Visible };
        _initTask = null;
        await Task.Delay(800);
        try { await EnsureSurfaceAsync(); } catch (Exception ex) { Log.Error("重建时钟画面失败", ex); }
    }

    public void ApplyTheme(Color bg)
    {
        BackColor = bg;
        Surface.SetBackground(bg);
        Invalidate();
    }

    private Rectangle InnerRect()
    {
        var r = ClientRectangle;
        int p = IsFullscreen ? 0 : ResizeBorder;
        return new Rectangle(p, p, Math.Max(1, r.Width - 2 * p), Math.Max(1, r.Height - 2 * p));
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Surface.SetBounds(InnerRect());
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        Surface.NotifyParentMoved();
    }

    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        if (!IsFullscreen) BoundsCommitted?.Invoke();
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        Surface.Focus();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        Surface.Visible = Visible;
        Surface.SetActive(Visible);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // 用户按 Alt+F4 关闭窗口 = 退出程序（托盘图标也一并移除）
        if (e.CloseReason == CloseReason.UserClosing && !_app.IsExiting)
        {
            e.Cancel = true;
            BeginInvoke(new Action(_app.ExitApp));
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        Surface.Dispose();
        base.OnFormClosed(e);
    }

    private void OnKey(string key)
    {
        if (key == "F11") ToggleFullscreen();
        else if (key == "Escape" && IsFullscreen) SetFullscreen(false);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F11) { ToggleFullscreen(); return true; }
        if (keyData == Keys.Escape && IsFullscreen) { SetFullscreen(false); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void OnWebMessage(string msg)
    {
        switch (msg)
        {
            case "drag":
                if (!IsFullscreen)
                {
                    // 模拟按住标题栏，实现无边框窗口拖动。
                    // 拖动是一个“模态循环”，不能在 WebView2 的事件回调里直接执行，所以延后到回调返回之后
                    BeginInvoke(new Action(() =>
                    {
                        ReleaseCapture();
                        SendMessage(Handle, WM_NCLBUTTONDOWN, new IntPtr(HTCAPTION), IntPtr.Zero);
                        BoundsCommitted?.Invoke();
                    }));
                }
                break;
            case "dblclick":
                ToggleFullscreen();
                break;
            case "menu":
                _app.ShowContextMenu(Cursor.Position);
                break;
            case "fullscreen":
                ToggleFullscreen();
                break;
            case "escape":
                if (IsFullscreen) SetFullscreen(false);
                break;
        }
    }

    public void ToggleFullscreen() => SetFullscreen(!IsFullscreen);

    /// <summary>进入/退出全屏：铺满当前所在的显示器，置顶，隐藏鼠标指针（由网页 CSS 实现）</summary>
    public void SetFullscreen(bool on, Screen? screen = null)
    {
        if (on == IsFullscreen) return;
        if (on)
        {
            _restoreBounds = Bounds;
            _restoreTopMost = TopMost;
            IsFullscreen = true;
            var s = screen ?? Screen.FromHandle(Handle);
            Padding = Padding.Empty;
            Opacity = 1.0;
            TopMost = true;
            Bounds = s.Bounds;
            _app.Settings.FullscreenMonitor = s.DeviceName;
        }
        else
        {
            IsFullscreen = false;
            Padding = new Padding(ResizeBorder);
            TopMost = _app.Settings.TopMost;
            if (!_restoreBounds.IsEmpty) Bounds = _restoreBounds;
            Opacity = _app.Settings.Opacity;
        }
        Surface.SetBounds(InnerRect());
        _app.OnFullscreenChanged(on);
        Activate();
        Surface.Focus();
    }

    /// <summary>非全屏时的窗口位置（用于保存）</summary>
    public Rectangle NormalBounds => IsFullscreen ? _restoreBounds : Bounds;

    /// <summary>
    /// 边缘拉伸：WebView2 占满了中间区域，四周留出几像素由窗口自己处理命中测试，
    /// 这样无边框窗口也能用鼠标拖边缘调整大小。
    /// </summary>
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_NCHITTEST && !IsFullscreen)
        {
            base.WndProc(ref m);
            if ((int)m.Result == HTCLIENT)
            {
                var p = PointToClient(new Point(unchecked((short)(long)m.LParam), unchecked((short)((long)m.LParam >> 16))));
                int b = ResizeBorder;
                bool l = p.X < b, r = p.X >= ClientSize.Width - b, t = p.Y < b, btm = p.Y >= ClientSize.Height - b;
                int hit = t && l ? HTTOPLEFT : t && r ? HTTOPRIGHT : btm && l ? HTBOTTOMLEFT : btm && r ? HTBOTTOMRIGHT
                    : l ? HTLEFT : r ? HTRIGHT : t ? HTTOP : btm ? HTBOTTOM : HTCAPTION;
                m.Result = new IntPtr(hit);
            }
            return;
        }
        if (m.Msg == WM_NCLBUTTONDBLCLK)
        {
            ToggleFullscreen(); // 双击边缘也切换全屏，而不是系统默认的最大化
            return;
        }
        base.WndProc(ref m);
    }
}
