using System.Globalization;

namespace ExamClock.Models;

/// <summary>考试场次的输入检查和状态判断（不依赖界面，便于单元测试）。</summary>
public static class ExamRules
{
    /// <summary>可选学科（下拉框内容），也允许手动输入其他名称</summary>
    public static readonly string[] Subjects =
    {
        "语文", "数学", "英语", "物理", "化学", "生物",
        "政治", "历史", "地理", "跨学科", "道德与法治"
    };

    public static bool TryParseTime(string? s, out int minutes)
    {
        minutes = 0;
        if (string.IsNullOrWhiteSpace(s)) return false;
        var parts = s.Trim().Split(':');
        if (parts.Length != 2) return false;
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int h)) return false;
        if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int m)) return false;
        if (h < 0 || h > 23 || m < 0 || m > 59 || parts[1].Length != 2) return false;
        minutes = h * 60 + m;
        return true;
    }

    public static bool TryParseDate(string? s, out DateOnly date) =>
        DateOnly.TryParseExact(s ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    public static string Describe(ExamSession e) => $"{e.Date} {e.Subject} {e.Start}–{e.End}";

    /// <summary>
    /// 检查一场考试是否合理，以及是否与其他场次冲突。
    /// 返回 null 表示没问题，否则返回中文提示。
    /// </summary>
    /// <param name="candidate">要添加或修改的场次</param>
    /// <param name="others">已有场次（修改时不要包含它自己）</param>
    public static string? Validate(ExamSession candidate, IEnumerable<ExamSession> others)
    {
        string subject = (candidate.Subject ?? "").Trim();
        if (subject.Length == 0) return "请选择或输入考试科目。";
        if (subject.Length > 20) return "科目名称太长了，请控制在 20 个字以内。";
        if (!TryParseDate(candidate.Date, out _)) return "考试日期格式不正确。";
        if (!TryParseTime(candidate.Start, out int s)) return "开始时间格式不正确，应为“时:分”，例如 09:00。";
        if (!TryParseTime(candidate.End, out int e)) return "结束时间格式不正确，应为“时:分”，例如 11:00。";
        if (e == s) return "开始时间和结束时间不能相同。";
        if (e < s) return $"结束时间（{candidate.End}）早于开始时间（{candidate.Start}），请检查。\n\n本软件不支持跨越午夜的考试。";
        if (e - s < 5) return "考试时长不能少于 5 分钟，请检查开始和结束时间。";

        foreach (var o in others)
        {
            if (o.Date != candidate.Date) continue;
            if (!TryParseTime(o.Start, out int os) || !TryParseTime(o.End, out int oe)) continue;
            // 两个区间 [s,e) 与 [os,oe) 有交集即为重叠；首尾相接（如 11:00 结束、11:00 开始）允许
            if (s < oe && os < e)
                return $"这场考试（{candidate.Start}–{candidate.End}）与已有的“{o.Subject} {o.Start}–{o.End}”时间重叠，请调整时间。";
        }
        return null;
    }

    /// <summary>当前时刻是否有考试正在进行（用于考试期间禁止弹窗/通知）</summary>
    public static bool IsExamRunning(AppSettings s, DateTime nowLocal)
    {
        if (!s.ExamEnabled) return false;
        string today = nowLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        int t = nowLocal.Hour * 60 + nowLocal.Minute;
        foreach (var e in s.Exams)
        {
            if (e.Date != today) continue;
            if (TryParseTime(e.Start, out int a) && TryParseTime(e.End, out int b) && a <= t && t < b) return true;
        }
        return false;
    }

    /// <summary>删除指定日期的全部场次，返回删除数量</summary>
    public static int ClearDate(List<ExamSession> list, DateOnly date)
    {
        string key = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return list.RemoveAll(e => e.Date == key);
    }

    /// <summary>
    /// 删除日期早于 today 的场次，返回删除数量。
    /// 只按“日期”判断：今天已经考完的场次不删，因为画面还要显示“考试结束”和后续提示。
    /// 日期格式不合法的场次保留，交给设置窗口的检查去提示。
    /// </summary>
    public static int RemoveExpired(List<ExamSession> list, DateOnly today) =>
        list.RemoveAll(e => TryParseDate(e.Date, out var d) && d < today);

    /// <summary>按日期、开始时间排序</summary>
    public static void Sort(List<ExamSession> list) =>
        list.Sort((a, b) =>
        {
            int c = string.CompareOrdinal(a.Date, b.Date);
            if (c != 0) return c;
            TryParseTime(a.Start, out int x); TryParseTime(b.Start, out int y);
            return x.CompareTo(y);
        });
}
