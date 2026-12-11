using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExamClock.Models;

/// <summary>一场考试。日期用 yyyy-MM-dd，时间用 HH:mm（24 小时制）。</summary>
public sealed class ExamSession
{
    public string Date { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Start { get; set; } = "";
    public string End { get; set; } = "";

    public ExamSession Clone() => (ExamSession)MemberwiseClone();
}

/// <summary>
/// 程序的全部设置。会以 JSON 保存到 %AppData%\ExamClock\settings.json，
/// 下次打开自动恢复。新增字段请给出默认值，旧的设置文件也能正常读取。
/// </summary>
public sealed class AppSettings
{
    // ---------- 外观 ----------
    public string Theme { get; set; } = "dark";      // dark 深色 / light 浅色
    public bool Hour12 { get; set; } = false;        // true = 12 小时制
    public bool ShowSeconds { get; set; } = true;
    public double FontScale { get; set; } = 1.0;     // 字号缩放 0.7 ~ 1.3
    public double Opacity { get; set; } = 1.0;       // 窗口透明度 0.3 ~ 1.0（壁纸模式下不生效）
    public bool TopMost { get; set; } = false;

    // ---------- 窗口 ----------
    public int? WindowX { get; set; }
    public int? WindowY { get; set; }
    public int? WindowWidth { get; set; }
    public int? WindowHeight { get; set; }
    public bool Fullscreen { get; set; } = false;
    /// <summary>全屏时所在显示器的设备名，下次启动回到同一块屏幕</summary>
    public string FullscreenMonitor { get; set; } = "";

    // ---------- 壁纸模式 ----------
    public bool WallpaperMode { get; set; } = false;
    /// <summary>壁纸显示在哪个显示器（设备名，如 \\.\DISPLAY1），为空表示主显示器</summary>
    public string WallpaperMonitor { get; set; } = "";

    // ---------- 开机自启 ----------
    public bool AutoStart { get; set; } = false;

    // ---------- 考试 ----------
    public bool ExamEnabled { get; set; } = true;
    public string ExamTitle { get; set; } = "";
    public string RoomNo { get; set; } = "";
    public int WarnMinutes { get; set; } = 15;
    public bool Sound { get; set; } = false;
    /// <summary>两场考试之间：距下一场开考不足 N 分钟时，改为显示下一场的“距开考”</summary>
    public int NextLeadMinutes { get; set; } = 30;
    /// <summary>当天最后一场考试结束后，“考试结束”继续显示 N 分钟</summary>
    public int EndHoldMinutes { get; set; } = 30;
    /// <summary>在时钟底部用小字列出今天后续的场次</summary>
    public bool ShowUpcoming { get; set; } = true;
    public bool ShowCountdown { get; set; } = true;
    /// <summary>动态效果：背景漂移、冒号呼吸、秒数滚动。关闭后最省资源（适合很旧的电脑）</summary>
    public bool Effects { get; set; } = true;
    /// <summary>自动删除日期早于今天的考试场次（默认关闭）</summary>
    public bool AutoDeleteExpired { get; set; } = false;

    // ---------- 设置窗口 ----------
    /// <summary>设置窗口的“玻璃质感”（边缘折射、漂移色块、毛玻璃）。关闭后是普通半透明卡片，最省资源</summary>
    public bool GlassEffect { get; set; } = true;
    /// <summary>设置窗口上次的位置（左上角，屏幕像素），为空表示居中</summary>
    public int? SettingsX { get; set; }
    public int? SettingsY { get; set; }
    public List<ExamSession> Exams { get; set; } = new();

    public AppSettings Clone()
    {
        var c = (AppSettings)MemberwiseClone();
        c.Exams = Exams.Select(e => e.Clone()).ToList();
        return c;
    }

    /// <summary>把不合理的数值拉回合理范围（防止手动改坏 json）</summary>
    public void Normalize()
    {
        Theme = Theme == "light" ? "light" : "dark";
        FontScale = Math.Clamp(double.IsFinite(FontScale) ? FontScale : 1.0, 0.7, 1.3);
        Opacity = Math.Clamp(double.IsFinite(Opacity) ? Opacity : 1.0, 0.3, 1.0);
        WarnMinutes = Math.Clamp(WarnMinutes, 0, 120);
        NextLeadMinutes = Math.Clamp(NextLeadMinutes, 0, 600);
        EndHoldMinutes = Math.Clamp(EndHoldMinutes, 0, 600);
        ExamTitle ??= "";
        RoomNo ??= "";
        WallpaperMonitor ??= "";
        FullscreenMonitor ??= "";
        Exams ??= new();
        Exams.RemoveAll(e => e == null);
        foreach (var e in Exams)
        {
            e.Date ??= ""; e.Subject = (e.Subject ?? "").Trim(); e.Start ??= ""; e.End ??= "";
        }
        if (WindowWidth is < 160 || WindowHeight is < 100) { WindowWidth = null; WindowHeight = null; }
    }

    /// <summary>发给网页的配置（字段名与 index.html 中 cfg 对象一致）</summary>
    public object ToWebConfig(bool fullscreen) => new
    {
        theme = Theme,
        hour12 = Hour12,
        showSeconds = ShowSeconds,
        fontScale = FontScale,
        examEnabled = ExamEnabled,
        examTitle = ExamTitle,
        roomNo = RoomNo,
        warnMinutes = WarnMinutes,
        sound = Sound,
        nextLeadMinutes = NextLeadMinutes,
        endHoldMinutes = EndHoldMinutes,
        showUpcoming = ShowUpcoming,
        showCountdown = ShowCountdown,
        effects = Effects,
        fullscreen,
        exams = Exams.Select(e => new { date = e.Date, subject = e.Subject, start = e.Start, end = e.End }).ToArray()
    };
}

/// <summary>负责读写 settings.json。写入时先写临时文件再替换，避免断电导致文件损坏。</summary>
public sealed class SettingsStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        // 让 json 里的中文保持可读，而不是 \uXXXX
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public string FilePath { get; }

    public SettingsStore(string filePath) => FilePath = filePath;

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ExamClock");

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions);
                if (s != null) { s.Normalize(); return s; }
            }
        }
        catch (Exception)
        {
            // 文件损坏：备份一份，使用默认设置，保证程序能启动
            try { File.Copy(FilePath, FilePath + ".bad", true); } catch { }
        }
        var d = new AppSettings();
        d.Normalize();
        return d;
    }

    public void Save(AppSettings s)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(s, JsonOptions));
        if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
        else File.Move(tmp, FilePath);
    }
}
