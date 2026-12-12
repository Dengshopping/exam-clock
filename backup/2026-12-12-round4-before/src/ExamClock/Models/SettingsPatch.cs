using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace ExamClock.Models;

/// <summary>
/// 设置窗口（网页）和程序之间的“单项修改”：网页每改一项就发来 {key, value}，
/// 这里检查取值是否合理并写入 AppSettings。不依赖界面，便于单元测试。
/// </summary>
public static class SettingsPatch
{
    /// <summary>设置窗口里能改的全部项目（网页里的 data-key 与此一致）。wallpaperMode 由主程序单独处理（要挂载壁纸）。</summary>
    public static readonly string[] Keys =
    {
        // 考试
        "examTitle", "roomNo", "examEnabled",
        // 外观
        "theme", "hour12", "showSeconds", "fontScale", "opacity", "topMost", "effects", "glassEffect",
        // 提醒
        "warnMinutes", "sound", "showUpcoming", "showCountdown", "autoDeleteExpired", "nextLeadMinutes", "endHoldMinutes",
        // 壁纸
        "wallpaperMode", "wallpaperMonitor",
        // 通用
        "autoStart",
    };

    /// <summary>AppSettings 里不在设置窗口出现的字段（运行状态或自动记住的位置，已与用户确认）</summary>
    public static readonly string[] NotInSettingsWindow =
    {
        nameof(AppSettings.WindowX), nameof(AppSettings.WindowY), nameof(AppSettings.WindowWidth), nameof(AppSettings.WindowHeight),
        nameof(AppSettings.Fullscreen), nameof(AppSettings.FullscreenMonitor),
        nameof(AppSettings.SettingsX), nameof(AppSettings.SettingsY),
    };

    /// <summary>考试场次列表在“考试”分类里单独显示和编辑</summary>
    public const string ExamsProperty = nameof(AppSettings.Exams);

    /// <summary>网页里的 key → AppSettings 属性名（首字母大写即可）</summary>
    public static string PropertyOf(string key) => char.ToUpperInvariant(key[0]) + key[1..];

    /// <summary>
    /// 把一项修改写入设置。返回 null 表示成功；否则返回中文原因（设置保持不变）。
    /// wallpaperMode 不在这里处理（需要主程序去挂载/卸载壁纸）。
    /// </summary>
    public static string? Apply(AppSettings s, string key, JsonElement v)
    {
        try
        {
            switch (key)
            {
                case "theme":
                    var t = Str(v);
                    if (t != "dark" && t != "light") return "主题只能是深色或浅色。";
                    s.Theme = t; return null;
                case "hour12": s.Hour12 = Bool(v); return null;
                case "showSeconds": s.ShowSeconds = Bool(v); return null;
                case "topMost": s.TopMost = Bool(v); return null;
                case "effects": s.Effects = Bool(v); return null;
                case "glassEffect": s.GlassEffect = Bool(v); return null;
                case "examEnabled": s.ExamEnabled = Bool(v); return null;
                case "sound": s.Sound = Bool(v); return null;
                case "showUpcoming": s.ShowUpcoming = Bool(v); return null;
                case "showCountdown": s.ShowCountdown = Bool(v); return null;
                case "autoDeleteExpired": s.AutoDeleteExpired = Bool(v); return null;
                case "autoStart": s.AutoStart = Bool(v); return null;
                case "fontScale":
                    var f = Num(v);
                    if (f < 0.7 - 1e-9 || f > 1.3 + 1e-9) return "字号范围是 70% ～ 130%。";
                    s.FontScale = Math.Round(f, 2); return null;
                case "opacity":
                    var o = Num(v);
                    if (o < 0.3 - 1e-9 || o > 1.0 + 1e-9) return "窗口透明度范围是 30% ～ 100%。";
                    s.Opacity = Math.Round(o, 2); return null;
                case "warnMinutes": return Int(v, 0, 120, "提醒分钟数", x => s.WarnMinutes = x);
                case "nextLeadMinutes": return Int(v, 0, 600, "分钟数", x => s.NextLeadMinutes = x);
                case "endHoldMinutes": return Int(v, 0, 600, "分钟数", x => s.EndHoldMinutes = x);
                case "examTitle":
                    var title = Str(v).Trim();
                    if (title.Length > 50) return "考试名称太长了，请控制在 50 个字以内。";
                    s.ExamTitle = title; return null;
                case "roomNo":
                    var room = Str(v).Trim();
                    if (room.Length > 20) return "考场号太长了，请控制在 20 个字以内。";
                    s.RoomNo = room; return null;
                case "wallpaperMonitor": s.WallpaperMonitor = Str(v); return null;
                default: return "未知的设置项：" + key;
            }
        }
        catch (FormatException ex) { return ex.Message; }
    }

    /// <summary>发给设置窗口网页的当前设置（字段名与网页一致）</summary>
    public static Dictionary<string, object?> ToState(AppSettings s) => new()
    {
        ["examTitle"] = s.ExamTitle, ["roomNo"] = s.RoomNo, ["examEnabled"] = s.ExamEnabled,
        ["theme"] = s.Theme, ["hour12"] = s.Hour12, ["showSeconds"] = s.ShowSeconds,
        ["fontScale"] = s.FontScale, ["opacity"] = s.Opacity, ["topMost"] = s.TopMost,
        ["effects"] = s.Effects, ["glassEffect"] = s.GlassEffect,
        ["warnMinutes"] = s.WarnMinutes, ["sound"] = s.Sound, ["showUpcoming"] = s.ShowUpcoming,
        ["showCountdown"] = s.ShowCountdown, ["autoDeleteExpired"] = s.AutoDeleteExpired,
        ["nextLeadMinutes"] = s.NextLeadMinutes, ["endHoldMinutes"] = s.EndHoldMinutes,
        ["wallpaperMode"] = s.WallpaperMode, ["wallpaperMonitor"] = s.WallpaperMonitor,
        ["autoStart"] = s.AutoStart,
        ["exams"] = s.Exams.Select(e => new Dictionary<string, string> { ["date"] = e.Date, ["subject"] = e.Subject, ["start"] = e.Start, ["end"] = e.End }).ToArray(),
    };

    /// <summary>检查：AppSettings 的每个属性要么能在设置窗口里改，要么在“不进设置窗口”名单里（单元测试用）</summary>
    public static IEnumerable<string> UncoveredProperties()
    {
        var covered = Keys.Select(PropertyOf).Concat(NotInSettingsWindow).Append(ExamsProperty).ToHashSet();
        return typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name).Where(n => !covered.Contains(n));
    }

    private static bool Bool(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw new FormatException("这里只能是“开”或“关”。"),
    };

    private static double Num(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetDouble(out double d) || !double.IsFinite(d))
            throw new FormatException("请输入数字。");
        return d;
    }

    private static string Str(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => v.GetString() ?? "",
        JsonValueKind.Null => "",
        _ => throw new FormatException("这里应该是文字。"),
    };

    private static string? Int(JsonElement v, int min, int max, string what, Action<int> set)
    {
        double d = Num(v);
        if (Math.Abs(d - Math.Round(d)) > 1e-9) return what + "必须是整数。";
        if (d < min || d > max) return string.Create(CultureInfo.InvariantCulture, $"{what}范围是 {min} ～ {max}。");
        set((int)Math.Round(d));
        return null;
    }
}
