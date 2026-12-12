using System.Text.Json;

namespace ExamClock.Models;

/// <summary>
/// 设置窗口里考试卡片的操作：添加、修改、删除、撤销删除（恢复）。
/// 不依赖界面，便于单元测试。校验一律用 <see cref="ExamRules.Validate"/>。
/// 场次没有编号，用“日期 + 科目 + 开始 + 结束”四项找到原来那一场（校验保证同一天不会有两场时间重叠，所以不会重复）。
/// </summary>
public static class ExamEditor
{
    /// <summary>操作结果。Error 为 null 表示成功；Field 说明错误该显示在哪里：subject（科目）/ time（时间）/ date / other</summary>
    public sealed class Result
    {
        public string? Error { get; init; }
        public string? Field { get; init; }
        public ExamSession? Exam { get; init; }                 // 添加/修改后保存的那一场（已规范化）
        public List<ExamSession> Removed { get; init; } = new(); // 删除掉的场次（撤销时原样发回来）
        public int Count { get; init; }                          // 删除或恢复的场数
        public bool Changed { get; init; }                       // 考试列表是否有变化（有变化才保存）
    }

    /// <summary>时间写法规范化：“9:00”“900”“0900”“9：00”都变成“09:00”；看不懂的原样返回，交给校验提示。</summary>
    public static string NormalizeTime(string? s)
    {
        string t = (s ?? "").Trim().Replace('：', ':').Replace('.', ':');
        if (t.Length is 3 or 4 && t.All(char.IsAsciiDigit)) t = t[..^2] + ":" + t[^2..];
        else if (t.Length is 1 or 2 && t.All(char.IsAsciiDigit)) t += ":00";
        if (ExamRules.TryParseTime(t, out int m)) return $"{m / 60:00}:{m % 60:00}";
        return (s ?? "").Trim();
    }

    public static ExamSession Normalize(ExamSession e) => new()
    {
        Date = (e.Date ?? "").Trim(),
        Subject = (e.Subject ?? "").Trim(),
        Start = NormalizeTime(e.Start),
        End = NormalizeTime(e.End),
    };

    /// <summary>错误提示该放在哪个输入框下面（按 ExamRules.Validate 的检查顺序判断）</summary>
    public static string FieldOf(ExamSession e)
    {
        string subject = (e.Subject ?? "").Trim();
        if (subject.Length == 0 || subject.Length > 20) return "subject";
        if (!ExamRules.TryParseDate(e.Date, out _)) return "date";
        return "time";
    }

    public static bool Same(ExamSession a, ExamSession b) =>
        a.Date == b.Date && a.Subject.Trim() == b.Subject.Trim() && NormalizeTime(a.Start) == NormalizeTime(b.Start) && NormalizeTime(a.End) == NormalizeTime(b.End);

    public static int Find(List<ExamSession> list, ExamSession e) => list.FindIndex(x => Same(x, e));

    public static Result Add(List<ExamSession> list, ExamSession candidate)
    {
        var e = Normalize(candidate);
        string? err = ExamRules.Validate(e, list);
        if (err != null) return new Result { Error = Clean(err), Field = FieldOf(e) };
        list.Add(e);
        ExamRules.Sort(list);
        return new Result { Exam = e, Count = 1, Changed = true };
    }

    public static Result Update(List<ExamSession> list, ExamSession orig, ExamSession candidate)
    {
        int i = Find(list, orig);
        if (i < 0) return new Result { Error = "找不到这场考试（可能刚被删除或在别处修改过），请重新打开它。", Field = "other" };
        var e = Normalize(candidate);
        if (Same(list[i], e)) return new Result { Exam = list[i] };
        string? err = ExamRules.Validate(e, list.Where((_, k) => k != i));
        if (err != null) return new Result { Error = Clean(err), Field = FieldOf(e) };
        list[i] = e;
        ExamRules.Sort(list);
        return new Result { Exam = e, Count = 1, Changed = true };
    }

    public static Result Delete(List<ExamSession> list, IEnumerable<ExamSession> items)
    {
        var removed = new List<ExamSession>();
        foreach (var it in items)
        {
            int i = Find(list, it);
            if (i < 0) continue;
            removed.Add(list[i]);
            list.RemoveAt(i);
        }
        return new Result { Removed = removed, Count = removed.Count, Changed = removed.Count > 0 };
    }

    /// <summary>撤销删除：放回去（列表按时间排序，所以会回到原来的位置）。已经在的跳过；和别的场次冲突的不放回并说明原因。</summary>
    public static Result Restore(List<ExamSession> list, IEnumerable<ExamSession> items)
    {
        int n = 0;
        var failed = new List<string>();
        foreach (var it in items)
        {
            var e = Normalize(it);
            if (Find(list, e) >= 0) continue;
            string? err = ExamRules.Validate(e, list);
            // 旧设置文件里可能有本来就不合规的场次，撤销时只拦“时间重叠”，其他照原样放回
            if (err != null && err.Contains("重叠")) { failed.Add($"“{e.Subject} {e.Start}–{e.End}”：{Clean(err)}"); continue; }
            list.Add(e);
            n++;
        }
        if (n > 0) ExamRules.Sort(list);
        return new Result
        {
            Count = n,
            Changed = n > 0,
            Error = failed.Count == 0 ? null : "有 " + failed.Count + " 场没能恢复：" + string.Join("；", failed),
            Field = failed.Count == 0 ? null : "other",
        };
    }

    /// <summary>网页里一行显示：去掉原来对话框用的换行</summary>
    private static string Clean(string err) => err.Replace("\n\n", "").Replace("\n", "");

    // ---------- 和网页之间的 JSON ----------
    public static ExamSession FromJson(JsonElement j) => new()
    {
        Date = Str(j, "date"), Subject = Str(j, "subject"), Start = Str(j, "start"), End = Str(j, "end"),
    };
    public static List<ExamSession> ListFromJson(JsonElement j) =>
        j.ValueKind == JsonValueKind.Array ? j.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).Select(FromJson).ToList() : new();
    public static object ToJson(ExamSession e) => new { date = e.Date, subject = e.Subject, start = e.Start, end = e.End };

    private static string Str(JsonElement j, string name) =>
        j.ValueKind == JsonValueKind.Object && j.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    /// <summary>处理网页发来的一条考试操作消息（op = add / update / delete / restore）</summary>
    public static Result Apply(List<ExamSession> list, JsonElement msg)
    {
        string op = Str(msg, "op");
        JsonElement Get(string n) => msg.TryGetProperty(n, out var v) ? v : default;
        return op switch
        {
            "add" => Add(list, FromJson(Get("exam"))),
            "update" => Update(list, FromJson(Get("orig")), FromJson(Get("exam"))),
            "delete" => Delete(list, ListFromJson(Get("exams"))),
            "restore" => Restore(list, ListFromJson(Get("exams"))),
            _ => new Result { Error = "未知的考试操作：" + op, Field = "other" },
        };
    }
}
