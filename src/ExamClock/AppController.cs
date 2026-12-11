using System.Drawing;
using System.Text.Json;
using ExamClock.Desktop;
using ExamClock.Models;
using ExamClock.Native;
using ExamClock.Services;
using ExamClock.UI;
using Microsoft.Win32;
using static ExamClock.Native.NativeMethods;

namespace ExamClock;

/// <summary>
/// 程序的“大脑”：持有设置、托盘图标、右键菜单、时钟窗口和壁纸管理器，
/// 负责窗口模式 / 壁纸模式之间的切换，以及系统事件（时间变化、睡眠、显示器变化、Explorer 重启）。
/// </summary>
internal sealed class AppController : ApplicationContext
{
    public AppSettings Settings { get; private set; }
    public bool IsExiting { get; private set; }

    private readonly SettingsStore _store;
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu;
    private readonly ClockForm _clock;
    private readonly WallpaperManager _wallpaper = new();
    private readonly SystemWatcher _watcher;
    private readonly FullscreenWatcher _fullscreen = new();
    private bool _displayOn = true, _suspended;
    private readonly System.Windows.Forms.Timer _tzTimer = new() { Interval = 15000 };
    private readonly System.Windows.Forms.Timer _saveTimer = new() { Interval = 800 };
    private int _lastTz;
    private DateTime _lastDay = DateTime.Today;
    private SettingsForm? _settingsDialog;
    private bool _legacyOpen;
    private bool _switching;

    public AppController(string[] args)
    {
        _store = new SettingsStore(Path.Combine(SettingsStore.DefaultDirectory, "settings.json"));
        Settings = _store.Load();
        bool autostart = args.Any(a => a.Equals("--autostart", StringComparison.OrdinalIgnoreCase));
        Log.Info($"启动 v{Application.ProductVersion} Windows {NativeMethods.RealOsVersion()} 参数=[{string.Join(" ", args)}] 设置={_store.FilePath}");

        PurgeExpired();

        // 开机自启：以注册表实际状态为准；若 exe 被移动过位置则自动更新启动项路径
        if (Settings.AutoStart && !AutoStart.IsEnabled()) AutoStart.Set(true);

        _menu = BuildMenu();
        _tray = new NotifyIcon
        {
            Icon = AppIcon.Small(),
            Text = "考场时钟",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) OnTrayClick(); };

        _clock = new ClockForm(this);
        _clock.BackColor = Theme.ClockBackground(Settings.Theme);
        _clock.BoundsCommitted += () => ScheduleSave();
        RestoreWindowBounds();

        _watcher = new SystemWatcher();
        _watcher.ExplorerRestarted += () => _wallpaper.OnExplorerRestarted();
        _watcher.DisplayStateChanged += OnDisplayStateChanged;
        _wallpaper.Failed += reason => OnWallpaperFailed(reason, userInitiated: false);

        SystemEvents.TimeChanged += OnTimeChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        _fullscreen.Changed += UpdateActivity;
        _clock.DpiChanged += (_, _) => _clock.BeginInvoke(new Action(() => { EnsureClockOnScreen(); ScheduleSave(); }));
        _clock.VisibleChanged += (_, _) => UpdateActivity();
        SystemEvents.SessionEnding += (_, _) => SaveNow();

        _lastTz = ClockSurface.CurrentTzOffset();
        _tzTimer.Tick += (_, _) => CheckTimeZone();
        _tzTimer.Start();
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };

        // 启动：恢复上次的模式
        if (Settings.WallpaperMode)
            _ = EnterWallpaperAsync(userInitiated: false, retrySeconds: autostart ? 90 : 15);
        else
            ShowClockWindow(restoreFullscreen: true);
    }

    // =====================================================================
    // 网页配置
    // =====================================================================
    public object WebConfig(bool fullscreen) => Settings.ToWebConfig(fullscreen);

    /// <summary>设置变化后：保存、推送到画面、应用窗口属性</summary>
    private void ApplySettings()
    {
        Settings.Normalize();
        PurgeExpired();
        var bg = Theme.ClockBackground(Settings.Theme);
        _clock.ApplyTheme(bg);
        if (!_clock.IsFullscreen)
        {
            _clock.TopMost = Settings.TopMost;
            _clock.Opacity = Settings.Opacity;
        }
        _clock.Surface.PostConfig(WebConfig(_clock.IsFullscreen));
        _wallpaper.UpdateConfig(WebConfig(false), bg);
        if (AutoStart.IsEnabled() != Settings.AutoStart && !AutoStart.Set(Settings.AutoStart))
        {
            Settings.AutoStart = AutoStart.IsEnabled();
        }
        SaveNow();
        _settingsDialog?.PushState(); // 右键菜单等处的修改，同步到打开着的设置窗口
    }

    public void OnFullscreenChanged(bool on)
    {
        Settings.Fullscreen = on;
        _clock.Surface.PostConfig(WebConfig(on));
        ScheduleSave();
    }

    // =====================================================================
    // 窗口模式
    // =====================================================================
    private void RestoreWindowBounds()
    {
        var wa = Screen.PrimaryScreen!.WorkingArea;
        Rectangle r;
        if (Settings.WindowWidth is int w && Settings.WindowHeight is int h && Settings.WindowX is int x && Settings.WindowY is int y)
            r = new Rectangle(x, y, w, h);
        else
        {
            int ww = (int)(wa.Width * 0.6), hh = (int)(ww * 9 / 16.0);
            r = new Rectangle(wa.Left + (wa.Width - ww) / 2, wa.Top + (wa.Height - hh) / 2, ww, hh);
        }
        // 保存的位置不在任何显示器上（例如拔掉了副屏）→ 移到主显示器中央
        bool visible = Screen.AllScreens.Any(s => Rectangle.Intersect(s.WorkingArea, r) is { Width: > 80, Height: > 60 });
        if (!visible)
        {
            r.Width = Math.Min(r.Width, wa.Width); r.Height = Math.Min(r.Height, wa.Height);
            r.X = wa.Left + (wa.Width - r.Width) / 2; r.Y = wa.Top + (wa.Height - r.Height) / 2;
        }
        _clock.Bounds = r;
        _clock.TopMost = Settings.TopMost;
        _clock.Opacity = Settings.Opacity;
    }

    private void ShowClockWindow(bool restoreFullscreen = false)
    {
        if (!_clock.Visible) _clock.Show();
        if (_clock.WindowState == FormWindowState.Minimized) _clock.WindowState = FormWindowState.Normal;
        _clock.Activate();
        _ = InitClockSurfaceAsync();
        if (restoreFullscreen && Settings.Fullscreen)
        {
            var screen = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == Settings.FullscreenMonitor);
            _clock.SetFullscreen(true, screen);
        }
    }

    private async Task InitClockSurfaceAsync()
    {
        try { await _clock.EnsureSurfaceAsync(); }
        catch (Exception ex)
        {
            Log.Error("时钟画面初始化失败", ex);
            MessageBox.Show("时钟画面（WebView2）初始化失败：\n\n" + ex.Message + "\n\n请尝试重新安装 Microsoft Edge WebView2 运行库后重新打开本软件。",
                "考场时钟", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    public void ShowContextMenu(Point screenPos) => _menu.Show(screenPos);

    private void OnTrayClick()
    {
        if (_wallpaper.Active) OpenSettings(examPage: true);
        else ShowClockWindow();
    }

    // =====================================================================
    // 壁纸模式
    // =====================================================================
    private Screen WallpaperScreen() =>
        Screen.AllScreens.FirstOrDefault(s => s.DeviceName == Settings.WallpaperMonitor) ?? Screen.PrimaryScreen!;

    private async Task EnterWallpaperAsync(bool userInitiated, int retrySeconds = 5)
    {
        if (_switching || _wallpaper.Active) return;
        _switching = true;
        try
        {
            if (_clock.IsFullscreen) _clock.SetFullscreen(false);
            Settings.WallpaperMode = true;
            SaveNow();
            var (ok, error) = await _wallpaper.StartAsync(WallpaperScreen, () => Theme.ClockBackground(Settings.Theme),
                () => WebConfig(false), retrySeconds);
            if (ok)
            {
                // 壁纸挂载成功后再隐藏窗口，避免中间出现空白
                if (_clock.Visible) _clock.Hide();
                Log.Info("已进入动态壁纸模式");
                _settingsDialog?.PushState();
            }
            else if (error == null) Log.Info("进入壁纸模式的过程被取消");
            else OnWallpaperFailed(error, userInitiated);
        }
        finally { _switching = false; }
    }

    private void OnWallpaperFailed(string reason, bool userInitiated)
    {
        Log.Warn("壁纸模式失败，回退到窗口模式：" + reason);
        _wallpaper.Stop();
        Settings.WallpaperMode = false;
        SaveNow();
        ShowClockWindow();
        _settingsDialog?.PushState();
        string msg = "无法进入动态桌面壁纸模式，已自动切回普通窗口模式。\n\n原因：" + reason +
                     "\n\n可能是当前 Windows 版本的桌面结构不受支持，或资源管理器（Explorer）未正常运行。详细信息已记录在日志中。";
        if (userInitiated)
            MessageBox.Show(msg, "考场时钟", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        else if (!ExamRules.IsExamRunning(Settings, DateTime.Now)) // 考试进行中不弹任何通知
            _tray.ShowBalloonTip(8000, "考场时钟", "动态壁纸模式启动失败，已切回窗口模式。", ToolTipIcon.Warning);
    }

    private void ExitWallpaper(bool showWindow = true)
    {
        _wallpaper.Stop();
        Settings.WallpaperMode = false;
        SaveNow();
        if (showWindow) ShowClockWindow();
        Log.Info("已退出动态壁纸模式");
        _settingsDialog?.PushState();
    }

    // =====================================================================
    // 系统事件
    // =====================================================================
    private void OnTimeChanged(object? sender, EventArgs e)
    {
        // 系统时间被手动修改或时区变化：清除时区缓存，立即让画面重新读取系统时间
        TimeZoneInfo.ClearCachedData();
        _lastTz = ClockSurface.CurrentTzOffset();
        Log.Info($"系统时间/时区变化，当前偏移 {_lastTz} 分钟");
        ResyncAll();
    }

    /// <summary>“自动删除过期场次”：删除日期早于今天的场次（静默进行，不弹任何提示）</summary>
    private bool PurgeExpired()
    {
        if (!Settings.AutoDeleteExpired) return false;
        int n = ExamRules.RemoveExpired(Settings.Exams, DateOnly.FromDateTime(DateTime.Today));
        if (n > 0) Log.Info($"自动删除了 {n} 场过期的考试");
        return n > 0;
    }

    private void CheckTimeZone()
    {
        if (DateTime.Today != _lastDay) // 过了午夜（或系统日期被修改）
        {
            _lastDay = DateTime.Today;
            if (PurgeExpired())
            {
                SaveNow();
                _clock.Surface.PostConfig(WebConfig(_clock.IsFullscreen));
                _wallpaper.UpdateConfig(WebConfig(false), Theme.ClockBackground(Settings.Theme));
            }
        }
        int tz = ClockSurface.CurrentTzOffset(); // 夏令时切换等
        if (tz != _lastTz) { _lastTz = tz; ResyncAll(); }
    }

    private void ResyncAll()
    {
        _clock.Surface.Resync();
        _wallpaper.Surface?.Resync();
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
        {
            Log.Info("系统进入睡眠，暂停刷新");
            _suspended = true;
            UpdateActivity();
        }
        else if (e.Mode == PowerModes.Resume)
        {
            Log.Info("系统唤醒，重新读取系统时间");
            _suspended = false;
            UpdateActivity();
            ResyncAll();
        }
    }

    private void OnDisplayStateChanged(bool on)
    {
        // 屏幕关闭时暂停渲染，节省资源；打开时立即刷新
        Log.Info(on ? "屏幕打开" : "屏幕关闭");
        _displayOn = on;
        UpdateActivity();
        if (on) ResyncAll();
    }

    /// <summary>
    /// 根据当前情况决定每个时钟画面要不要刷新和播放动画：
    /// 屏幕关闭 / 睡眠 → 全部停下（并隐藏）；被同一显示器上的全屏程序挡住 → 只暂停（不隐藏，恢复时无闪烁）。
    /// 窗口模式下如果时钟窗口“总在最前”，全屏程序挡不住它，就不暂停。
    /// </summary>
    private void UpdateActivity()
    {
        bool sys = _displayOn && !_suspended;
        var fs = _fullscreen.FullscreenBounds;
        if (_clock.Visible)
        {
            bool covered = fs is { } b && !_clock.TopMost && Screen.FromHandle(_clock.Handle).Bounds == b;
            _clock.Surface.Visible = sys;
            _clock.Surface.SetActive(sys && !covered);
        }
        if (_wallpaper.Surface is { } s)
        {
            bool covered = fs is { } b && WallpaperScreen().Bounds == b;
            s.Visible = sys;
            s.SetActive(sys && !covered);
        }
        if (_settingsDialog is { IsDisposed: false, IsHandleCreated: true } sd)
        {
            // 设置窗口：屏幕关闭/睡眠，或所在屏幕被全屏程序挡住时，暂停折射、色块和预览时钟
            bool covered = fs is { } b && !sd.ContainsFocus && Screen.FromHandle(sd.Handle).Bounds == b;
            sd.SetActive(sys && !covered);
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        _wallpaper.OnDisplayChanged();
        if (_clock.IsFullscreen)
        {
            var s = Screen.FromHandle(_clock.Handle);
            _clock.Bounds = s.Bounds;
        }
        else EnsureClockOnScreen();
        _settingsDialog?.EnsureOnScreen();
        _settingsDialog?.PushState(); // 显示器列表可能变了
        _fullscreen.Check();
    }

    /// <summary>
    /// 拔掉显示器、改分辨率或 DPI 之后：时钟窗口如果大部分跑到了屏幕外，就移回离它最近的显示器里，
    /// 并且不超过那个显示器的可用区域。
    /// </summary>
    private void EnsureClockOnScreen()
    {
        if (_clock.IsFullscreen || _clock.WindowState != FormWindowState.Normal) return;
        var r = _clock.Bounds;
        var wa = Screen.FromRectangle(r).WorkingArea;
        var vis = Rectangle.Intersect(wa, r);
        bool mostlyVisible = vis.Width >= Math.Min(r.Width, wa.Width) * 0.6 && vis.Height >= Math.Min(r.Height, wa.Height) * 0.6;
        if (mostlyVisible && r.Width <= wa.Width && r.Height <= wa.Height) return;
        r.Width = Math.Min(r.Width, wa.Width); r.Height = Math.Min(r.Height, wa.Height);
        r.X = Math.Clamp(r.X, wa.Left, wa.Right - r.Width);
        r.Y = Math.Clamp(r.Y, wa.Top, wa.Bottom - r.Height);
        Log.Info($"显示器变化后把时钟窗口移回屏幕内：{_clock.Bounds} → {r}");
        _clock.Bounds = r;
        ScheduleSave();
    }

    // =====================================================================
    // 设置窗口（网页版，非模态：打开时时钟照常运行；每改一项立即生效并保存）
    // =====================================================================
    public void OpenSettings(bool examPage)
    {
        string page = examPage ? "exam" : "appearance";
        if (_settingsDialog is { IsDisposed: false } open)
        {
            open.SelectPage(page);
            open.BringUp();
            return;
        }
        if (_clock.IsFullscreen) _clock.SetFullscreen(false);
        Settings.AutoStart = AutoStart.IsEnabled();
        var dlg = new SettingsForm(this, page);
        _settingsDialog = dlg;
        dlg.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_settingsDialog, dlg)) _settingsDialog = null;
            ScheduleSave();
            Log.Info("设置窗口已关闭");
        };
        Log.Info("打开设置窗口");
        dlg.Open();
    }

    public bool WallpaperActive => _wallpaper.Active;
    public string SettingsFilePath => _store.FilePath;

    /// <summary>时钟窗口所在的屏幕（壁纸模式下是壁纸所在屏幕），设置窗口默认在这里居中</summary>
    public Screen ClockScreen() =>
        _wallpaper.Active ? WallpaperScreen() : _clock.IsHandleCreated && _clock.Visible ? Screen.FromHandle(_clock.Handle) : Screen.PrimaryScreen!;

    /// <summary>设置窗口改了一项：检查、写入、立即生效并保存。返回 null 表示成功，否则是中文原因。</summary>
    public string? ChangeSetting(string key, JsonElement value)
    {
        string oldMonitor = Settings.WallpaperMonitor;
        var err = SettingsPatch.Apply(Settings, key, value);
        if (err != null)
        {
            Log.Warn($"设置项 {key} 没有保存：{err}");
            return err;
        }
        ApplySettings();
        if (key == "autoStart" && Settings.AutoStart != (value.ValueKind == JsonValueKind.True))
            return "开机自启没有设置成功（可能被安全软件拦截），详细信息见日志。";
        if (key == "wallpaperMonitor" && _wallpaper.Active && oldMonitor != Settings.WallpaperMonitor) _wallpaper.OnDisplayChanged();
        return null;
    }

    /// <summary>设置窗口里的“动态壁纸模式”开关。返回 null 表示成功</summary>
    public async Task<string?> SetWallpaperModeAsync(bool on)
    {
        if (on && !_wallpaper.Active) await EnterWallpaperAsync(userInitiated: true);
        else if (!on && _wallpaper.Active) ExitWallpaper();
        if (_wallpaper.Active == on) return null;
        return on ? "没能进入动态壁纸模式，已保持窗口模式（原因见日志）。" : "没能退出动态壁纸模式。";
    }

    public void RememberSettingsPosition(Point p)
    {
        Settings.SettingsX = p.X;
        Settings.SettingsY = p.Y;
        ScheduleSave();
    }

    /// <summary>
    /// 阶段 A 的过渡做法：考试场次的添加/修改/删除暂时用旧版窗口的“考试安排”页
    /// （阶段 B 改为在设置窗口的卡片上直接编辑后去掉）。
    /// </summary>
    public void OpenLegacyExamEditor(IWin32Window owner)
    {
        if (_legacyOpen) return;
        _legacyOpen = true;
        try
        {
            Settings.AutoStart = AutoStart.IsEnabled();
            using var dlg = new LegacySettingsForm(Settings, examPage: true);
            if (dlg.ShowDialog(owner) != DialogResult.OK) return;
            string oldMonitor = Settings.WallpaperMonitor;
            var r = dlg.Result;
            // 保留旧窗口里没有的字段（当前模式、设置窗口位置、玻璃质感、时钟窗口位置）
            r.WallpaperMode = Settings.WallpaperMode;
            r.SettingsX = Settings.SettingsX; r.SettingsY = Settings.SettingsY;
            r.GlassEffect = Settings.GlassEffect;
            r.WindowX = Settings.WindowX; r.WindowY = Settings.WindowY;
            r.WindowWidth = Settings.WindowWidth; r.WindowHeight = Settings.WindowHeight;
            r.Fullscreen = Settings.Fullscreen; r.FullscreenMonitor = Settings.FullscreenMonitor;
            Settings = r;
            ApplySettings();
            if (_wallpaper.Active && oldMonitor != Settings.WallpaperMonitor) _wallpaper.OnDisplayChanged();
        }
        finally { _legacyOpen = false; }
    }

    // =====================================================================
    // 菜单（托盘图标和时钟右键共用同一个菜单）
    // =====================================================================
    private ToolStripMenuItem _miExamEnabled = null!, _miFullscreen = null!, _miDark = null!, _miLight = null!,
        _mi24 = null!, _mi12 = null!, _miSeconds = null!, _miEffects = null!, _miTopMost = null!, _miOpacity = null!, _miFont = null!,
        _miWallpaper = null!, _miWindowMode = null!, _miMonitor = null!, _miAutoStart = null!;

    private ContextMenuStrip BuildMenu()
    {
        var m = new ContextMenuStrip
        {
            Renderer = new FlatMenuRenderer(),
            Font = Theme.UiFont(9.5f),
            ShowImageMargin = true,
            ShowCheckMargin = false,
        };
        ToolStripMenuItem Item(string text, Action onClick, Keys keys = Keys.None, string? shortcut = null)
        {
            var it = new ToolStripMenuItem(text) { Padding = new Padding(0, 3, 0, 3) };
            if (shortcut != null) it.ShortcutKeyDisplayString = shortcut;
            it.Click += (_, _) => onClick();
            return it;
        }

        m.Items.Add(Item("设置考试…", () => OpenSettings(true)));
        m.Items.Add(_miExamEnabled = Item("显示考试信息", () => { Settings.ExamEnabled = !Settings.ExamEnabled; ApplySettings(); }));
        m.Items.Add(new ToolStripSeparator());

        m.Items.Add(_miFullscreen = Item("全屏显示", ToggleFullscreenFromMenu, shortcut: "F11"));
        var theme = new ToolStripMenuItem("主题") { Padding = new Padding(0, 3, 0, 3) };
        theme.DropDownItems.Add(_miDark = Item("深色（适合投影）", () => { Settings.Theme = "dark"; ApplySettings(); }));
        theme.DropDownItems.Add(_miLight = Item("浅色（适合明亮教室）", () => { Settings.Theme = "light"; ApplySettings(); }));
        m.Items.Add(theme);
        var hour = new ToolStripMenuItem("时间制式") { Padding = new Padding(0, 3, 0, 3) };
        hour.DropDownItems.Add(_mi24 = Item("24 小时制", () => { Settings.Hour12 = false; ApplySettings(); }));
        hour.DropDownItems.Add(_mi12 = Item("12 小时制", () => { Settings.Hour12 = true; ApplySettings(); }));
        m.Items.Add(hour);
        m.Items.Add(_miSeconds = Item("显示秒", () => { Settings.ShowSeconds = !Settings.ShowSeconds; ApplySettings(); }));
        // 背景漂移、冒号呼吸、秒数滚动；很旧的电脑上关掉最省资源
        m.Items.Add(_miEffects = Item("动态效果", () => { Settings.Effects = !Settings.Effects; ApplySettings(); }));
        m.Items.Add(_miTopMost = Item("窗口置顶", () => { Settings.TopMost = !Settings.TopMost; ApplySettings(); }));
        _miOpacity = new ToolStripMenuItem("透明度") { Padding = new Padding(0, 3, 0, 3) };
        foreach (int p in new[] { 100, 90, 80, 70, 60, 50 })
        {
            var it = Item($"{p}%", () => { Settings.Opacity = p / 100.0; ApplySettings(); });
            it.Tag = p / 100.0;
            _miOpacity.DropDownItems.Add(it);
        }
        m.Items.Add(_miOpacity);
        _miFont = new ToolStripMenuItem("字号") { Padding = new Padding(0, 3, 0, 3) };
        foreach (int p in new[] { 80, 90, 100, 110, 120 })
        {
            var it = Item($"{p}%", () => { Settings.FontScale = p / 100.0; ApplySettings(); });
            it.Tag = p / 100.0;
            _miFont.DropDownItems.Add(it);
        }
        m.Items.Add(_miFont);
        m.Items.Add(new ToolStripSeparator());

        m.Items.Add(_miWallpaper = Item("设为动态桌面壁纸", () =>
        {
            if (_wallpaper.Active) ExitWallpaper();
            else _ = EnterWallpaperAsync(userInitiated: true);
        }));
        m.Items.Add(_miWindowMode = Item("切回窗口模式", () =>
        {
            if (_wallpaper.Active) ExitWallpaper();
            else ShowClockWindow();
        }));
        _miMonitor = new ToolStripMenuItem("壁纸显示器") { Padding = new Padding(0, 3, 0, 3) };
        _miMonitor.DropDownItems.Add(new ToolStripMenuItem("…"));
        m.Items.Add(_miMonitor);
        m.Items.Add(_miAutoStart = Item("开机自启", () => { Settings.AutoStart = !AutoStart.IsEnabled(); ApplySettings(); }));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Item("设置…", () => OpenSettings(false)));
        m.Items.Add(Item("退出", ExitApp));

        m.Opening += (_, _) => RefreshMenu();
        return m;
    }

    private void RefreshMenu()
    {
        bool wp = _wallpaper.Active;
        _miExamEnabled.Checked = Settings.ExamEnabled;
        _miFullscreen.Checked = _clock.IsFullscreen && _clock.Visible;
        _miDark.Checked = Settings.Theme != "light";
        _miLight.Checked = Settings.Theme == "light";
        _mi24.Checked = !Settings.Hour12;
        _mi12.Checked = Settings.Hour12;
        _miSeconds.Checked = Settings.ShowSeconds;
        _miEffects.Checked = Settings.Effects;
        _miTopMost.Checked = Settings.TopMost;
        _miTopMost.Enabled = !wp;
        _miOpacity.Enabled = !wp;
        foreach (ToolStripMenuItem it in _miOpacity.DropDownItems) it.Checked = Math.Abs((double)it.Tag! - Settings.Opacity) < 0.001;
        foreach (ToolStripMenuItem it in _miFont.DropDownItems) it.Checked = Math.Abs((double)it.Tag! - Settings.FontScale) < 0.001;
        _miWallpaper.Text = wp ? "退出动态壁纸" : "设为动态桌面壁纸";
        _miWallpaper.Checked = wp;
        _miWindowMode.Enabled = wp || !_clock.Visible;
        _miAutoStart.Checked = AutoStart.IsEnabled();

        // 显示器列表
        _miMonitor.DropDownItems.Clear();
        var screens = Screen.AllScreens;
        var cur = WallpaperScreen();
        for (int i = 0; i < screens.Length; i++)
        {
            var s = screens[i];
            var it = new ToolStripMenuItem($"显示器 {i + 1}{(s.Primary ? "（主）" : "")}  {s.Bounds.Width}×{s.Bounds.Height}")
            {
                Checked = s.DeviceName == cur.DeviceName,
                Padding = new Padding(0, 3, 0, 3),
            };
            string dev = s.DeviceName;
            it.Click += (_, _) =>
            {
                Settings.WallpaperMonitor = dev;
                SaveNow();
                _wallpaper.OnDisplayChanged();
            };
            _miMonitor.DropDownItems.Add(it);
        }
    }

    private void ToggleFullscreenFromMenu()
    {
        if (_wallpaper.Active) ExitWallpaper();
        if (!_clock.Visible) ShowClockWindow();
        _clock.ToggleFullscreen();
    }

    // =====================================================================
    // 保存 / 退出
    // =====================================================================
    private void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveNow()
    {
        try
        {
            if (_clock != null && _clock.IsHandleCreated)
            {
                var b = _clock.NormalBounds;
                if (b.Width > 0 && b.Height > 0)
                {
                    Settings.WindowX = b.X; Settings.WindowY = b.Y;
                    Settings.WindowWidth = b.Width; Settings.WindowHeight = b.Height;
                }
            }
            _store.Save(Settings);
        }
        catch (Exception ex) { Log.Error("保存设置失败", ex); }
    }

    public void ExitApp()
    {
        if (IsExiting) return;
        IsExiting = true;
        Log.Info("退出程序");
        try { _settingsDialog?.CloseNow(); } catch { }
        // 先保存（保留“是否壁纸模式”，下次启动恢复），再卸载壁纸让桌面恢复原样
        SaveNow();
        _wallpaper.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        SystemEvents.TimeChanged -= OnTimeChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _watcher.Dispose();
        _fullscreen.Dispose();
        _tzTimer.Dispose();
        _clock.Close();
        _clock.Dispose();
        ExitThread();
    }

    /// <summary>程序异常退出前尽量恢复桌面</summary>
    public void EmergencyCleanup()
    {
        try { _wallpaper.Stop(); } catch { }
        try { _tray.Visible = false; } catch { }
    }

    /// <summary>第二次双击 exe 时，把已运行的程序调出来</summary>
    public void BringToFront()
    {
        if (_wallpaper.Active) OpenSettings(true);
        else ShowClockWindow();
    }
}

/// <summary>
/// 隐藏的顶层窗口，用来接收只发给顶层窗口的系统广播：
/// - TaskbarCreated：Explorer 重启后广播，用于重新挂载壁纸
/// - 屏幕开/关通知：屏幕关闭时暂停渲染
/// （注意：消息专用窗口 HWND_MESSAGE 收不到广播，所以这里必须是普通的隐藏顶层窗口）
/// </summary>
internal sealed class SystemWatcher : NativeWindow, IDisposable
{
    private readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private IntPtr _powerNotify;

    public event Action? ExplorerRestarted;
    public event Action<bool>? DisplayStateChanged;

    public SystemWatcher()
    {
        CreateHandle(new CreateParams { Caption = "ExamClock SystemWatcher", Style = 0, ExStyle = WS_EX_TOOLWINDOW });
        var g = GUID_CONSOLE_DISPLAY_STATE;
        _powerNotify = RegisterPowerSettingNotification(Handle, ref g, 0);
    }

    protected override void WndProc(ref Message m)
    {
        if (_taskbarCreated != 0 && m.Msg == (int)_taskbarCreated)
        {
            ExplorerRestarted?.Invoke();
        }
        else if (m.Msg == WM_POWERBROADCAST && (int)m.WParam == PBT_POWERSETTINGCHANGE && m.LParam != IntPtr.Zero)
        {
            var s = System.Runtime.InteropServices.Marshal.PtrToStructure<POWERBROADCAST_SETTING>(m.LParam);
            if (s.PowerSetting == GUID_CONSOLE_DISPLAY_STATE)
                DisplayStateChanged?.Invoke(s.Data != 0); // 0=关，1=开，2=变暗（变暗仍算开）
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (_powerNotify != IntPtr.Zero) { UnregisterPowerSettingNotification(_powerNotify); _powerNotify = IntPtr.Zero; }
        if (Handle != IntPtr.Zero) DestroyHandle();
    }
}
