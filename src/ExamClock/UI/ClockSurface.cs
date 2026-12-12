using System.Drawing;
using System.Reflection;
using System.Text.Json;
using ExamClock.Models;
using ExamClock.Services;
using Microsoft.Web.WebView2.Core;

namespace ExamClock.UI;

/// <summary>
/// 时钟画面：在任意一个窗口句柄里放一个 WebView2，显示内嵌的 index.html。
/// 窗口模式和壁纸模式共用这一个类。
/// </summary>
internal sealed class ClockSurface : IDisposable
{
    private static Task<CoreWebView2Environment>? _envTask;
    private static string? _html;

    private CoreWebView2Controller? _controller;
    private bool _ready;           // 网页已加载并发来 "ready"
    private object? _pendingConfig;
    private bool _disposed;
    private Rectangle _bounds;
    private bool _visible = true;

    /// <summary>网页发来的消息：drag / dblclick / menu / fullscreen / escape</summary>
    public event Action<string>? Message;
    /// <summary>F11 / Esc 按键（在网页拿到之前由主程序截获）</summary>
    public event Action<string>? Key;
    /// <summary>WebView2 浏览器进程意外退出，需要重新创建</summary>
    public event Action? Lost;

    public bool IsInitialized => _controller != null;

    /// <summary>WebView2 共享环境：数据目录放在 %LocalAppData%\ExamClock\WebView2，避免在 exe 旁边产生大量缓存文件</summary>
    public static Task<CoreWebView2Environment> GetEnvironmentAsync()
    {
        if (_envTask == null || _envTask.IsFaulted || _envTask.IsCanceled)
        {
            string dataDir = Path.Combine(Log.AppDataDirectory, "WebView2");
            var opts = new CoreWebView2EnvironmentOptions
            {
                // 允许提示音在没有点击的情况下播放（只在用户开启“提示音”时才会响）
                AdditionalBrowserArguments = "--autoplay-policy=no-user-gesture-required",
                Language = "zh-CN",
            };
            _envTask = CoreWebView2Environment.CreateAsync(null, dataDir, opts);
        }
        return _envTask;
    }

    /// <summary>浏览器进程退出后丢弃旧环境，下次重新创建（设置窗口也会调用）</summary>
    public static void ResetEnvironment() => _envTask = null;

    /// <summary>读取嵌入在 exe 里的 index.html</summary>
    public static string LoadHtml()
    {
        if (_html != null) return _html;
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ExamClock.Web.index.html")
                      ?? throw new InvalidOperationException("找不到内嵌的 index.html");
        using var r = new StreamReader(s);
        return _html = WebAssets.ApplyAppName(r.ReadToEnd(), AppInfo.Name); // 页面标题里的软件名来自 AppInfo
    }

    public async Task InitAsync(IntPtr parentHwnd, Color background, Rectangle bounds)
    {
        var env = await GetEnvironmentAsync();
        if (_disposed) return;
        var controller = await env.CreateCoreWebView2ControllerAsync(parentHwnd);
        if (_disposed) { controller.Close(); return; }
        _controller = controller;

        controller.DefaultBackgroundColor = background; // 加载前先显示主题背景色，避免白屏闪烁
        controller.Bounds = _bounds.IsEmpty ? bounds : _bounds;
        controller.IsVisible = _visible;
        controller.AcceleratorKeyPressed += OnAcceleratorKey;

        var core = controller.CoreWebView2;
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

        // 只允许加载我们自己的页面，任何跳转/新窗口一律拦截（完全离线）
        core.NavigationStarting += (_, e) =>
        {
            if (_allowNav) { _allowNav = false; return; }
            if (!e.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
        };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.WebMessageReceived += OnWebMessage;
        core.ProcessFailed += OnProcessFailed;

        Navigate();
    }

    private bool _allowNav;
    private void Navigate()
    {
        _ready = false;
        _allowNav = true;
        _controller?.CoreWebView2.NavigateToString(LoadHtml());
    }

    private void OnAcceleratorKey(object? sender, CoreWebView2AcceleratorKeyPressedEventArgs e)
    {
        if (e.KeyEventKind != CoreWebView2KeyEventKind.KeyDown && e.KeyEventKind != CoreWebView2KeyEventKind.SystemKeyDown) return;
        if (e.VirtualKey == 0x7A) { e.Handled = true; if (e.PhysicalKeyStatus.WasKeyDown == 0) Key?.Invoke("F11"); }
        else if (e.VirtualKey == 0x1B) { e.Handled = true; Key?.Invoke("Escape"); }
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string msg;
        try { msg = e.TryGetWebMessageAsString(); } catch { return; }
        if (msg == "ready")
        {
            _ready = true;
            if (_pendingConfig != null) PostConfig(_pendingConfig);
            if (!_active) Post(new { type = "active", value = false }); // 页面重新加载后恢复“暂停”状态
            return;
        }
        Message?.Invoke(msg);
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        Log.Warn($"WebView2 进程异常：{e.ProcessFailedKind} / {e.Reason}");
        if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            _envTask = null; // 浏览器进程已退出，旧环境不可再用，下次重新创建
            Lost?.Invoke();
        }
        else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited ||
                 e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
        {
            // 渲染进程崩溃：重新加载页面，配置会在 ready 后重新发送
            try { Navigate(); } catch { }
        }
    }

    /// <summary>发送配置（主题、制式、考试场次等）。网页没准备好时先暂存。</summary>
    public void PostConfig(object webConfig)
    {
        _pendingConfig = webConfig;
        if (!_ready || _controller == null) return;
        Post(new { type = "config", config = webConfig, tzOffset = CurrentTzOffset() });
    }

    /// <summary>系统时间/时区变化后，立即让网页重新读取系统时间</summary>
    public void Resync()
    {
        if (!_ready) return;
        Post(new { type = "tz", offset = CurrentTzOffset() });
        Post(new { type = "resync" });
    }

    /// <summary>暂停/恢复页面刷新（隐藏、屏幕关闭、睡眠时暂停以节省资源）</summary>
    public void SetActive(bool active)
    {
        if (active == _active) return; // 状态没变就不发消息
        _active = active;
        if (_ready) Post(new { type = "active", value = active });
    }
    private bool _active = true;

    public static int CurrentTzOffset() => (int)Math.Round(TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow).TotalMinutes);

    private void Post(object obj)
    {
        try { _controller?.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(obj)); }
        catch (Exception ex) { Log.Warn("发送消息到网页失败：" + ex.Message); }
    }

    public void SetBounds(Rectangle r)
    {
        _bounds = r;
        if (_controller != null) try { _controller.Bounds = r; } catch { }
    }

    public void SetBackground(Color c)
    {
        if (_controller != null) try { _controller.DefaultBackgroundColor = c; } catch { }
    }

    public bool Visible
    {
        get => _visible;
        set
        {
            _visible = value;
            if (_controller != null) try { _controller.IsVisible = value; } catch { }
        }
    }

    public void Focus()
    {
        try { _controller?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic); } catch { }
    }

    /// <summary>父窗口移动后通知 WebView2 更新位置（影响输入法、弹出层位置等）</summary>
    public void NotifyParentMoved()
    {
        try { _controller?.NotifyParentWindowPositionChanged(); } catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _controller?.Close(); } catch { }
        _controller = null;
    }
}
