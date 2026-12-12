using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ExamClock.Models;
using ExamClock.Services;
using Microsoft.Web.WebView2.Core;
using static ExamClock.Native.NativeMethods;

namespace ExamClock.UI;

/// <summary>
/// 设置窗口（第 2 轮起）：无边框窗口里放一个 WebView2，显示内嵌的 Web\settings.html（液态玻璃风格）。
/// - 约 760×520（随 DPI 缩放），不能最大化，不能拖出屏幕；记住上次位置；拔插显示器/DPI 变化后自动移回屏幕内。
/// - 每改一项就发消息给主程序立即生效并保存（没有“保存/取消”按钮）。
/// - 关闭窗口时整个 WebView2 一起释放：折射、色块、预览时钟全部停止，不再占用 CPU。
/// - 网页通过 https://examclock.local/ 这个“虚拟地址”加载（内容来自 exe 里的嵌入资源，不联网），
///   这样设置页面里可以用 iframe 直接嵌入时钟页面 index.html 做实时预览。
/// </summary>
internal sealed class SettingsForm : Form
{
    private const string Origin = "https://examclock.local/";
    private const int LogicalWidth = 760, LogicalHeight = 520;
    private static readonly JsonSerializerOptions JsonOut = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static string? _settingsHtml;

    private readonly AppController _app;
    private CoreWebView2Environment? _env;
    private CoreWebView2Controller? _controller;
    private bool _ready;          // 网页已发来 ready
    private bool _allowClose;     // 关闭动画已播完（或不需要动画），可以真正关闭
    private bool _webDisposed;
    private bool _active = true;
    private string _page;
    private readonly System.Windows.Forms.Timer _showGuard = new() { Interval = 2500 };
    private readonly System.Windows.Forms.Timer _closeGuard = new() { Interval = 700 };

    public SettingsForm(AppController app, string page)
    {
        _app = app;
        _page = page;
        Text = AppInfo.Name + " · 设置";
        Icon = AppIcon.Get();
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None; // 尺寸自己按 DPI 计算
        KeyPreview = true;
        BackColor = Theme.ClockBackground(app.Settings.Theme);
        // 先放到上次的位置（或时钟所在屏幕的中央），这样窗口句柄在正确的显示器上创建、拿到正确的 DPI
        var screen = InitialScreen();
        var wa = screen.WorkingArea;
        Location = app.Settings.SettingsX is int x && app.Settings.SettingsY is int y && Screen.AllScreens.Any(s => s.WorkingArea.Contains(x + 40, y + 20))
            ? new Point(x, y)
            : new Point(wa.Left + Math.Max(0, (wa.Width - LogicalWidth) / 2), wa.Top + Math.Max(0, (wa.Height - LogicalHeight) / 2));
        Size = new Size(LogicalWidth, LogicalHeight);

        _showGuard.Tick += (_, _) => { _showGuard.Stop(); if (!Visible && !IsDisposed) ShowAndActivate(); }; // 网页迟迟没好也先显示窗口
        _closeGuard.Tick += (_, _) => { _closeGuard.Stop(); FinishClose(); };                             // 关闭动画没有回音时直接关
    }

    private Screen InitialScreen()
    {
        if (_app.Settings.SettingsX is int x && _app.Settings.SettingsY is int y)
        {
            var s = Screen.AllScreens.FirstOrDefault(sc => sc.WorkingArea.Contains(x + 40, y + 20));
            if (s != null) return s;
        }
        return _app.ClockScreen();
    }

    // =====================================================================
    // 打开：先在后台创建窗口和网页，网页准备好后再显示（避免白屏），页面里播放弹性打开动画
    // =====================================================================
    public void Open()
    {
        _ = Handle;                 // 创建窗口句柄（还不显示）
        SyncWindow();
        ApplyDpiSize(center: _app.Settings.SettingsX == null);
        EnsureOnScreen();
        _showGuard.Start();
        _ = InitWebAsync();
    }

    private void ShowAndActivate()
    {
        if (IsDisposed) return;
        if (!Visible) Show();
        BringUp();
    }

    public void BringUp()
    {
        if (IsDisposed) return;
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        try { _controller?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic); } catch { }
    }

    private int Px(int logical) => (int)Math.Round(logical * DeviceDpi / 96.0);

    private void ApplyDpiSize(bool center)
    {
        var size = new Size(Px(LogicalWidth), Px(LogicalHeight));
        if (center)
        {
            var wa = Screen.FromPoint(Location).WorkingArea;
            Bounds = new Rectangle(wa.Left + (wa.Width - size.Width) / 2, wa.Top + (wa.Height - size.Height) / 2, size.Width, size.Height);
        }
        else Size = size;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= CS_DROPSHADOW; // 无边框窗口也有系统阴影
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (IsWindows11)
        {
            int pref = DWMWCP_ROUND; // Windows 11：系统画的平滑圆角
            try { DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int)); } catch { }
        }
    }

    private static bool IsWindows11 => RealOsVersion() is { Major: >= 10, Build: >= 22000 };

    // =====================================================================
    // WebView2
    // =====================================================================
    private async Task InitWebAsync()
    {
        try
        {
            _env = await ClockSurface.GetEnvironmentAsync();
            if (IsDisposed || _webDisposed) return;
            var c = await _env.CreateCoreWebView2ControllerAsync(Handle);
            if (IsDisposed || _webDisposed) { c.Close(); return; }
            _controller = c;
            c.DefaultBackgroundColor = BackColor; // 加载前先显示主题底色
            c.Bounds = ClientRectangle;
            c.IsVisible = true;

            var core = c.CoreWebView2;
            var st = core.Settings;
            st.AreDevToolsEnabled = false;
            st.AreDefaultContextMenusEnabled = false;
            st.AreDefaultScriptDialogsEnabled = false;
            st.IsStatusBarEnabled = false;
            st.IsZoomControlEnabled = false;
            st.IsPinchZoomEnabled = false;
            st.IsSwipeNavigationEnabled = false;
            st.AreBrowserAcceleratorKeysEnabled = false;
            st.IsGeneralAutofillEnabled = false;
            st.IsPasswordAutosaveEnabled = false;
            st.AreHostObjectsAllowed = false;
            st.IsBuiltInErrorPageEnabled = false;
            st.IsWebMessageEnabled = true;

            // 只加载我们自己的两个页面（内容来自 exe 内嵌资源，完全离线）
            core.AddWebResourceRequestedFilter(Origin + "*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += OnResourceRequested;
            core.NavigationStarting += (_, e) => { if (!IsOwn(e.Uri)) e.Cancel = true; };
            core.FrameNavigationStarting += (_, e) => { if (!IsOwn(e.Uri)) e.Cancel = true; };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.WebMessageReceived += OnWebMessage;
            core.ProcessFailed += OnProcessFailed;
            core.Navigate(Origin + "settings.html");
        }
        catch (Exception ex)
        {
            Log.Error("设置窗口（WebView2）初始化失败", ex);
            _showGuard.Stop();
            MessageBox.Show("设置窗口打开失败：\n\n" + ex.Message + "\n\n可以先用右键菜单调整常用设置；如果一直失败，请重新安装 Microsoft Edge WebView2 运行库。",
                AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _allowClose = true;
            Close();
        }
    }

    private static bool IsOwn(string uri) => uri.StartsWith(Origin, StringComparison.OrdinalIgnoreCase) || uri == "about:blank";

    private void OnResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            string path = new Uri(e.Request.Uri).AbsolutePath;
            if (path == "/img/about.webp")
            {
                // “关于”页插图：打包在 exe 里，不联网。每次打开“关于”页时由网页请求，离开后网页释放
                var img = Assembly.GetExecutingAssembly().GetManifestResourceStream("ExamClock.Web.img.about.webp");
                e.Response = img == null
                    ? _env!.CreateWebResourceResponse(null, 404, "Not Found", "")
                    : _env!.CreateWebResourceResponse(img, 200, "OK", "Content-Type: image/webp\r\nCache-Control: no-store");
                return;
            }
            string? body = path switch
            {
                "/settings.html" => SettingsHtml(),
                "/index.html" => ClockSurface.LoadHtml(),
                _ => null,
            };
            e.Response = body == null
                ? _env!.CreateWebResourceResponse(null, 404, "Not Found", "")
                : _env!.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(body)), 200, "OK",
                    "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
        }
        catch (Exception ex) { Log.Warn("设置窗口资源加载失败：" + ex.Message); }
    }

    /// <summary>settings.html（嵌入资源）+ 时钟页面开头的主题变量（保证两边颜色、玻璃参数完全一致）</summary>
    private static string SettingsHtml()
    {
        if (_settingsHtml != null) return _settingsHtml;
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ExamClock.Web.settings.html")
                      ?? throw new InvalidOperationException("找不到内嵌的 settings.html");
        using var r = new StreamReader(s);
        string raw = r.ReadToEnd();
        string html = WebAssets.ApplyAppName(WebAssets.BuildSettingsHtml(raw, ClockSurface.LoadHtml()), AppInfo.Name);
        if (ReferenceEquals(html, raw) || html == raw) Log.Warn("没能从 index.html 取到主题变量，设置窗口使用自带的后备颜色");
        return _settingsHtml = html;
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        Log.Warn($"设置窗口 WebView2 进程异常：{e.ProcessFailedKind} / {e.Reason}");
        if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            // 浏览器进程退出：整个重建（和时钟画面用同一套恢复方式）
            ClockSurface.ResetEnvironment();
            BeginInvoke(new Action(async () =>
            {
                DisposeWeb(keepFlag: true);
                await Task.Delay(800);
                if (!IsDisposed) await InitWebAsync();
            }));
        }
        else if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
        {
            _ready = false;
            try { _controller?.CoreWebView2.Reload(); } catch { }
        }
    }

    // =====================================================================
    // 网页消息
    // =====================================================================
    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var m = doc.RootElement;
            if (m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("type", out var t)) return;
            switch (t.GetString())
            {
                case "ready":
                    _ready = true;
                    Post(new { type = "init", page = _page, state = State(), info = Info() });
                    if (!_active) Post(new { type = "active", value = false });
                    _showGuard.Stop();
                    ShowAndActivate();
                    break;
                case "set":
                    string key = m.GetProperty("key").GetString() ?? "";
                    var value = m.GetProperty("value").Clone();
                    if (key == "wallpaperMode") _ = SetWallpaperAsync(value.ValueKind == JsonValueKind.True);
                    else
                    {
                        string? err = _app.ChangeSetting(key, value);
                        Post(new { type = "saved", key, error = err, state = err == null ? null : State() });
                    }
                    break;
                case "drag":
                    // 拖动是“模态循环”，不能在 WebView2 的回调里直接开始，延后到回调返回之后
                    BeginInvoke(new Action(() =>
                    {
                        ReleaseCapture();
                        SendMessage(Handle, WM_NCLBUTTONDOWN, new IntPtr(HTCAPTION), IntPtr.Zero);
                    }));
                    break;
                case "closeReady":
                    BeginInvoke(new Action(FinishClose));
                    break;
                case "openFolder":
                    OpenFolder(m.TryGetProperty("which", out var w) ? w.GetString() : null);
                    break;
                case "openRepo":
                    OpenRepo();
                    break;
                case "exam":
                {
                    var r = _app.ExamOp(m);
                    Post(new
                    {
                        type = "examResult",
                        id = m.TryGetProperty("id", out var idv) && idv.TryGetInt32(out int id) ? id : 0,
                        op = m.TryGetProperty("op", out var opv) ? opv.GetString() : null,
                        error = r.Error, field = r.Field, count = r.Count,
                        exam = r.Exam == null ? null : ExamEditor.ToJson(r.Exam),
                        removed = r.Removed.Select(ExamEditor.ToJson).ToList(),
                    });
                    if (r.Changed) _app.CommitExamChange(); // 先回结果，再推新列表
                    break;
                }
                case "log":
                    if (m.TryGetProperty("text", out var lt)) Log.Info("设置窗口：" + lt.GetString());
                    break;
            }
        }
        catch (Exception ex) { Log.Warn("处理设置窗口消息失败：" + ex.Message); }
    }

    private async Task SetWallpaperAsync(bool on)
    {
        string? err = await _app.SetWallpaperModeAsync(on);
        if (IsDisposed) return;
        Post(new { type = "saved", key = "wallpaperMode", error = err, state = State(), info = Info() });
        BringUp();
    }

    private Dictionary<string, object?> State()
    {
        var s = SettingsPatch.ToState(_app.Settings);
        s["wallpaperMode"] = _app.WallpaperActive; // 以“实际是否在壁纸模式”为准
        return s;
    }

    private object Info()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var monitors = new List<object> { new { key = "", name = "主显示器（默认）" } };
        var screens = Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            var sc = screens[i];
            monitors.Add(new { key = sc.DeviceName, name = $"显示器 {i + 1}{(sc.Primary ? "（主）" : "")}  {sc.Bounds.Width}×{sc.Bounds.Height}" });
        }
        return new
        {
            version = AppInfo.Version,
            about = AppInfo.ToJson(),
            settingsPath = _app.SettingsFilePath.Replace(appData, "%AppData%"),
            logPath = Log.Directory.Replace(localAppData, "%LocalAppData%"),
            monitors,
            wallpaperActive = _app.WallpaperActive,
            winRadius = IsWindows11 ? 8 : 0,
        };
    }

    private void OpenFolder(string? which)
    {
        try
        {
            string dir = which == "logs" ? Log.Directory : SettingsStore.DefaultDirectory;
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Warn("打开文件夹失败：" + ex.Message); }
    }

    /// <summary>“关于”里的项目地址：交给系统默认浏览器打开（不在程序内打开）。只打开 AppInfo 里写好的网址，不接受网页传来的网址。</summary>
    private static void OpenRepo()
    {
        try
        {
            if (!AppInfo.IsSafeUrl(AppInfo.RepoUrl)) { Log.Warn("项目地址不是 https 网址，未打开"); return; }
            Process.Start(new ProcessStartInfo(AppInfo.RepoUrl) { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Warn("打开项目地址失败：" + ex.Message); }
    }

    private void Post(object obj)
    {
        if (!_ready || _controller == null) return;
        try { _controller.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(obj, JsonOut)); }
        catch (Exception ex) { Log.Warn("发送消息到设置窗口失败：" + ex.Message); }
    }

    // =====================================================================
    // 主程序调用
    // =====================================================================
    /// <summary>设置在别处被修改（右键菜单、托盘、旧版考试窗口、壁纸失败回退）后，同步到网页</summary>
    public void PushState()
    {
        SyncWindow();
        Post(new { type = "state", state = State(), info = Info() });
    }

    /// <summary>窗口底色跟随主题；时钟窗口“置顶”时设置窗口也置顶，否则会被时钟挡住</summary>
    private void SyncWindow()
    {
        if (IsDisposed) return;
        var bg = Theme.ClockBackground(_app.Settings.Theme);
        if (BackColor != bg)
        {
            BackColor = bg;
            if (_controller != null) try { _controller.DefaultBackgroundColor = bg; } catch { }
        }
        bool top = _app.Settings.TopMost && !_app.WallpaperActive;
        if (TopMost != top) TopMost = top;
    }

    public void SelectPage(string page)
    {
        _page = page;
        Post(new { type = "page", page });
    }

    /// <summary>被全屏程序挡住、屏幕关闭、睡眠时暂停所有动画</summary>
    public void SetActive(bool active)
    {
        if (active == _active) return;
        _active = active;
        Post(new { type = "active", value = active });
    }

    /// <summary>程序退出时：不播动画，立即关闭</summary>
    public void CloseNow()
    {
        _allowClose = true;
        Close();
    }

    private void FinishClose()
    {
        _closeGuard.Stop();
        if (IsDisposed) return;
        _allowClose = true;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Alt+F4、任务栏关闭等：先让网页播放关闭动画并保存正在输入的内容，再真正关闭
        if (!_allowClose && _ready && Visible)
        {
            e.Cancel = true;
            Post(new { type = "close" });
            _closeGuard.Start();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _showGuard.Dispose();
        _closeGuard.Dispose();
        DisposeWeb(keepFlag: false);
        base.OnFormClosed(e);
    }

    /// <summary>释放 WebView2：折射、色块、预览时钟全部停止</summary>
    private void DisposeWeb(bool keepFlag)
    {
        _webDisposed = !keepFlag;
        _ready = false;
        try { _controller?.Close(); } catch { }
        _controller = null;
    }

    // =====================================================================
    // 窗口行为：不能最大化、不能拖出屏幕、DPI 变化
    // =====================================================================
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_controller != null) try { _controller.Bounds = ClientRectangle; } catch { }
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        try { _controller?.NotifyParentWindowPositionChanged(); } catch { }
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        try { _controller?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic); } catch { }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e); // 系统建议的位置
        ApplyDpiSize(center: false);
        EnsureOnScreen();
    }

    /// <summary>整个窗口留在某一块屏幕的可用区域里（拔掉显示器、改分辨率/缩放后也会调用）</summary>
    public void EnsureOnScreen()
    {
        if (IsDisposed) return;
        var r = Bounds;
        var wa = Screen.FromRectangle(r).WorkingArea;
        int x = Math.Clamp(r.X, wa.Left, Math.Max(wa.Left, wa.Right - r.Width));
        int y = Math.Clamp(r.Y, wa.Top, Math.Max(wa.Top, wa.Bottom - r.Height));
        if (x != r.X || y != r.Y)
        {
            Log.Info($"设置窗口移回屏幕内：{r.Location} → ({x},{y})");
            Location = new Point(x, y);
        }
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_SYSCOMMAND when ((int)m.WParam & 0xFFF0) == SC_MAXIMIZE:
            case WM_NCLBUTTONDBLCLK: // 双击拖动区域：系统默认会最大化，这里忽略
                return;
            case WM_MOVING:
            {
                // 拖动过程中：窗口不能离开所有屏幕拼起来的范围
                var rc = Marshal.PtrToStructure<RECT>(m.LParam);
                var vs = SystemInformation.VirtualScreen;
                int w = rc.Width, h = rc.Height;
                int nx = Math.Clamp(rc.Left, vs.Left, Math.Max(vs.Left, vs.Right - w));
                int ny = Math.Clamp(rc.Top, vs.Top, Math.Max(vs.Top, vs.Bottom - h));
                if (nx != rc.Left || ny != rc.Top)
                {
                    rc = new RECT(nx, ny, nx + w, ny + h);
                    Marshal.StructureToPtr(rc, m.LParam, false);
                }
                m.Result = new IntPtr(1);
                return;
            }
            case WM_EXITSIZEMOVE:
                base.WndProc(ref m);
                // 松开鼠标后：如果跨在两块屏幕之间或伸进了任务栏，整块移进最近那块屏幕的可用区域；然后记住位置
                EnsureOnScreen();
                _app.RememberSettingsPosition(Location);
                return;
        }
        base.WndProc(ref m);
    }
}
