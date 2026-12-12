using System.Drawing;
using ExamClock.Services;
using static ExamClock.Native.NativeMethods;

namespace ExamClock.Desktop;

/// <summary>
/// 动态壁纸模式的总管：
/// - 挂载 / 卸载壁纸窗口
/// - 每 2 秒巡检一次：父窗口是否还在、Z 顺序是否被打乱、显示器尺寸是否变化
/// - 监听 TaskbarCreated（Explorer 重启后系统会广播），自动重新挂载
/// - 多次重试仍失败时通知上层回退到窗口模式
/// </summary>
internal sealed class WallpaperManager : IDisposable
{
    private WallpaperWindow? _window;
    private readonly System.Windows.Forms.Timer _watchdog = new() { Interval = 2000 };
    private bool _remounting;
    private Func<Screen> _screenProvider = () => Screen.PrimaryScreen!;
    private Func<Color> _background = () => Color.Black;
    private Func<object> _webConfig = () => new object();

    public bool Active { get; private set; }

    /// <summary>当前壁纸窗口里的时钟画面（未挂载时为 null）</summary>
    public UI.ClockSurface? Surface => _window?.Surface;

    /// <summary>挂载彻底失败（参数为中文原因），上层应回退到窗口模式</summary>
    public event Action<string>? Failed;

    public WallpaperManager()
    {
        _watchdog.Tick += async (_, _) => await CheckAsync();
    }

    /// <summary>
    /// 进入壁纸模式。
    /// </summary>
    /// <param name="retrySeconds">找不到桌面层时持续重试的秒数（开机自启时 Explorer 可能还没准备好）</param>
    /// <returns>ok=成功；error 为 null 表示被用户取消（不需要提示）</returns>
    public async Task<(bool ok, string? error)> StartAsync(Func<Screen> screen, Func<Color> background,
        Func<object> webConfig, int retrySeconds)
    {
        _screenProvider = screen;
        _background = background;
        _webConfig = webConfig;
        Active = true;
        DesktopLayer.LogStructure("挂载前");

        var deadline = DateTime.UtcNow.AddSeconds(retrySeconds);
        string error;
        while (true)
        {
            (bool ok, error) = await MountAsync();
            if (ok) { _watchdog.Start(); return (true, ""); }
            if (!Active) return (false, null);
            if (DateTime.UtcNow >= deadline) break;
            await Task.Delay(2000);
        }
        Stop();
        return (false, error);
    }


    private async Task<(bool ok, string error)> MountAsync()
    {
        DisposeWindow();
        var target = await DesktopLayer.FindAsync();
        if (target == null) return (false, DesktopLayer.LastError);
        if (!Active) return (false, "已取消");

        Log.Info("挂载目标：" + target);
        try
        {
            var w = new WallpaperWindow(target, _screenProvider().Bounds, _background());
            _window = w;
            // 校验：父窗口确实是目标桌面层
            if (GetAncestor(w.Handle, GA_PARENT) != target.Parent)
            {
                DisposeWindow();
                return (false, "无法把时钟窗口放入桌面层（SetParent 校验失败）。");
            }
            w.Destroyed += OnWindowDestroyed;
            w.Surface.Lost += () => _ = RemountAsync("WebView2 进程退出");
            await w.InitSurfaceAsync(_background());
            if (_window != w || !w.IsAlive) return (false, "桌面窗口在初始化过程中发生了变化。");
            w.Surface.PostConfig(_webConfig());
            DesktopLayer.LogStructure("挂载后");
            return (true, "");
        }
        catch (Exception ex)
        {
            Log.Error("挂载壁纸窗口失败", ex);
            DisposeWindow();
            return (false, "创建壁纸窗口失败：" + ex.Message);
        }
    }

    private void OnWindowDestroyed()
    {
        // 当前正处于窗口销毁的消息处理中，稍后（回到界面线程）再重新挂载
        _ = RemountAsync("壁纸窗口被销毁", delayMs: 1500);
    }

    /// <summary>Explorer 重启（任务栏重建）时调用</summary>
    public void OnExplorerRestarted()
    {
        if (!Active) return;
        Log.Info("检测到 Explorer 重启 / 任务栏重建，准备重新挂载");
        _ = RemountAsync("Explorer 重启", delayMs: 1500);
    }

    /// <summary>显示器设置变化（分辨率、缩放、插拔显示器）时调用</summary>
    public void OnDisplayChanged()
    {
        if (!Active || _window == null) return;
        var b = _screenProvider().Bounds;
        Log.Info($"显示器设置变化，新的区域 {b}");
        // 桌面层自身也会随之调整，稍等片刻再完整检查一次
        _ = RemountIfNeededAsync(800);
    }

    private async Task RemountIfNeededAsync(int delay)
    {
        await Task.Delay(delay);
        await CheckAsync();
    }

    /// <summary>巡检：发现问题就修复或重新挂载</summary>
    private async Task CheckAsync()
    {
        if (!Active || _remounting) return;
        var w = _window;
        if (w == null || !w.IsAlive) { await RemountAsync("壁纸窗口不存在"); return; }

        var t = w.Target;
        IntPtr progman = FindWindow("Progman", null);
        if (progman != t.Progman || !IsWindow(t.Parent) || GetAncestor(w.Handle, GA_PARENT) != t.Parent)
        {
            await RemountAsync("桌面窗口已重建");
            return;
        }
        // 桌面结构是否发生了变化（例如系统更新后从传统结构变为 24H2 结构）
        var now = DesktopLayer.Detect(progman);
        if (now == null || now.Layout != t.Layout || now.Parent != t.Parent)
        {
            await RemountAsync("桌面层级结构变化");
            return;
        }
        if (!w.ZOrderLooksRight())
        {
            Log.Info("Z 顺序被打乱，重新放到图标层下方");
            w.PlaceInZOrder(false);
        }
        var b = _screenProvider().Bounds;
        if (b != w.ScreenBounds) w.UpdateBounds(b);
    }

    private async Task RemountAsync(string reason, int delayMs = 0)
    {
        if (!Active || _remounting) return;
        _remounting = true;
        try
        {
            Log.Info("重新挂载壁纸：" + reason);
            if (delayMs > 0) await Task.Delay(delayMs);
            // Explorer 重启需要一些时间，最多重试 60 秒
            var deadline = DateTime.UtcNow.AddSeconds(60);
            string error = "";
            while (Active && DateTime.UtcNow < deadline)
            {
                bool ok;
                (ok, error) = await MountAsync();
                if (ok) { Log.Info("重新挂载成功"); return; }
                await Task.Delay(2000);
            }
            if (Active)
            {
                Stop();
                Failed?.Invoke(string.IsNullOrEmpty(error) ? "桌面窗口长时间无法恢复。" : error);
            }
        }
        finally { _remounting = false; }
    }

    /// <summary>推送新配置（主题、考试场次等）</summary>
    public void UpdateConfig(object webConfig, Color background)
    {
        _webConfig = () => webConfig;
        _background = () => background;
        if (_window != null)
        {
            _window.SetBackground(background);
            _window.Surface.PostConfig(webConfig);
        }
    }

    /// <summary>退出壁纸模式：销毁窗口并让桌面重绘，恢复原样</summary>
    public void Stop()
    {
        Active = false;
        _watchdog.Stop();
        DisposeWindow();
    }

    private void DisposeWindow()
    {
        var w = _window;
        _window = null;
        if (w != null)
        {
            w.Destroyed -= OnWindowDestroyed;
            try { w.Dispose(); } catch (Exception ex) { Log.Warn("销毁壁纸窗口出错：" + ex.Message); }
        }
    }

    public void Dispose()
    {
        Stop();
        _watchdog.Dispose();
    }
}
