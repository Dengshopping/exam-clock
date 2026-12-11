using ExamClock.Models;
using Xunit;

public class ExamRulesTests
{
    private static ExamSession E(string subj, string s, string e, string date = "2026-12-07") =>
        new() { Date = date, Subject = subj, Start = s, End = e };

    [Fact] public void Valid_exam_passes() =>
        Assert.Null(ExamRules.Validate(E("数学", "09:00", "11:00"), Array.Empty<ExamSession>()));

    [Fact] public void End_before_start_is_rejected()
    {
        var err = ExamRules.Validate(E("数学", "11:00", "09:00"), Array.Empty<ExamSession>());
        Assert.NotNull(err);
        Assert.Contains("早于开始时间", err);
    }

    [Fact] public void Same_start_end_rejected() =>
        Assert.Contains("不能相同", ExamRules.Validate(E("数学", "09:00", "09:00"), Array.Empty<ExamSession>()));

    [Fact] public void Too_short_rejected() =>
        Assert.Contains("5 分钟", ExamRules.Validate(E("数学", "09:00", "09:03"), Array.Empty<ExamSession>()));

    [Fact] public void Empty_subject_rejected() =>
        Assert.Contains("科目", ExamRules.Validate(E("  ", "09:00", "11:00"), Array.Empty<ExamSession>()));

    [Theory]
    [InlineData("10:00", "12:00")] // 后半段重叠
    [InlineData("08:00", "09:30")] // 前半段重叠
    [InlineData("09:30", "10:30")] // 被包含
    [InlineData("08:00", "12:00")] // 包含对方
    [InlineData("09:00", "11:00")] // 完全相同
    public void Overlap_rejected(string s, string e)
    {
        var err = ExamRules.Validate(E("英语", s, e), new[] { E("数学", "09:00", "11:00") });
        Assert.NotNull(err);
        Assert.Contains("时间重叠", err);
        Assert.Contains("数学 09:00–11:00", err);
    }

    [Fact] public void Back_to_back_allowed() =>
        Assert.Null(ExamRules.Validate(E("英语", "11:00", "12:00"), new[] { E("数学", "09:00", "11:00") }));

    [Fact] public void Other_day_does_not_conflict() =>
        Assert.Null(ExamRules.Validate(E("英语", "09:00", "11:00", "2026-12-08"), new[] { E("数学", "09:00", "11:00") }));

    [Theory]
    [InlineData("9:00", true)] [InlineData("09:00", true)] [InlineData("23:59", true)]
    [InlineData("24:00", false)] [InlineData("12:60", false)] [InlineData("12:5", false)]
    [InlineData("abc", false)] [InlineData("", false)] [InlineData("-1:00", false)]
    public void Time_parsing(string s, bool ok) => Assert.Equal(ok, ExamRules.TryParseTime(s, out _));

    [Fact] public void IsExamRunning_respects_boundaries()
    {
        var st = new AppSettings { Exams = { E("数学", "09:00", "11:00") } };
        Assert.False(ExamRules.IsExamRunning(st, new DateTime(2026, 12, 7, 8, 59, 59)));
        Assert.True(ExamRules.IsExamRunning(st, new DateTime(2026, 12, 7, 9, 0, 0)));
        Assert.True(ExamRules.IsExamRunning(st, new DateTime(2026, 12, 7, 10, 59, 59)));
        Assert.False(ExamRules.IsExamRunning(st, new DateTime(2026, 12, 7, 11, 0, 0)));
        Assert.False(ExamRules.IsExamRunning(st, new DateTime(2026, 12, 8, 10, 0, 0)));
        st.ExamEnabled = false;
        Assert.False(ExamRules.IsExamRunning(st, new DateTime(2026, 12, 7, 10, 0, 0)));
    }

    [Fact] public void ClearDate_only_removes_that_day()
    {
        var list = new List<ExamSession> { E("数学", "09:00", "11:00"), E("英语", "14:00", "16:00"), E("物理", "09:00", "11:00", "2026-12-08") };
        Assert.Equal(2, ExamRules.ClearDate(list, new DateOnly(2026, 12, 7)));
        Assert.Single(list);
        Assert.Equal("物理", list[0].Subject);
    }

    [Fact] public void RemoveExpired_removes_only_days_before_today()
    {
        var list = new List<ExamSession> {
            E("昨天", "09:00", "11:00", "2026-12-06"), E("今天已考完", "08:00", "09:00"), E("今天未考", "14:00", "16:00"),
            E("明天", "09:00", "11:00", "2026-12-08"), E("坏日期", "09:00", "11:00", "not-a-date") };
        Assert.Equal(1, ExamRules.RemoveExpired(list, new DateOnly(2026, 12, 7)));
        Assert.Equal(new[] { "今天已考完", "今天未考", "明天", "坏日期" }, list.Select(x => x.Subject));
        Assert.Equal(0, ExamRules.RemoveExpired(list, new DateOnly(2026, 12, 7))); // 再次执行没有变化
        Assert.Equal(2, ExamRules.RemoveExpired(list, new DateOnly(2026, 12, 8)));  // 日期推进到明天，今天的两场也过期
    }

    [Fact] public void New_options_default_and_roundtrip()
    {
        var d = new AppSettings();
        Assert.True(d.ShowUpcoming); Assert.False(d.AutoDeleteExpired);
        var dir = Path.Combine(Path.GetTempPath(), "examclock-test-" + Guid.NewGuid());
        var store = new SettingsStore(Path.Combine(dir, "settings.json"));
        store.Save(new AppSettings { ShowUpcoming = false, AutoDeleteExpired = true });
        var l = store.Load();
        Assert.False(l.ShowUpcoming); Assert.True(l.AutoDeleteExpired);
        Directory.Delete(dir, true);
    }

    [Fact] public void Sort_orders_by_date_then_start()
    {
        var list = new List<ExamSession> { E("B", "14:00", "16:00"), E("C", "08:00", "09:00", "2026-12-08"), E("A", "9:00", "11:00") };
        ExamRules.Sort(list);
        Assert.Equal(new[] { "A", "B", "C" }, list.Select(x => x.Subject));
    }
}

public class SettingsStoreTests
{
    [Fact] public void Roundtrip_preserves_chinese_and_exams()
    {
        var dir = Path.Combine(Path.GetTempPath(), "examclock-test-" + Guid.NewGuid());
        var store = new SettingsStore(Path.Combine(dir, "settings.json"));
        var s = new AppSettings { Theme = "light", ExamTitle = "2026年期末考试", RoomNo = "12", WallpaperMode = true, FontScale = 1.1 };
        s.Exams.Add(new ExamSession { Date = "2026-12-07", Subject = "道德与法治", Start = "09:00", End = "10:30" });
        store.Save(s);
        store.Save(s); // 第二次走 File.Replace 分支
        var text = File.ReadAllText(store.FilePath);
        Assert.Contains("道德与法治", text); // 中文不被转义
        var l = store.Load();
        Assert.Equal("light", l.Theme);
        Assert.True(l.WallpaperMode);
        Assert.Equal("2026年期末考试", l.ExamTitle);
        Assert.Single(l.Exams);
        Assert.Equal("10:30", l.Exams[0].End);
        Directory.Delete(dir, true);
    }

    [Fact] public void Corrupted_file_falls_back_to_defaults_and_keeps_backup()
    {
        var dir = Path.Combine(Path.GetTempPath(), "examclock-test-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, "{ this is not json");
        var l = new SettingsStore(path).Load();
        Assert.Equal("dark", l.Theme);
        Assert.True(File.Exists(path + ".bad"));
        Directory.Delete(dir, true);
    }

    [Fact] public void Normalize_clamps_bad_values()
    {
        var s = new AppSettings { Theme = "rainbow", FontScale = 9, Opacity = -3, WarnMinutes = -5, WindowWidth = 10, WindowHeight = 10 };
        s.Normalize();
        Assert.Equal("dark", s.Theme);
        Assert.Equal(1.3, s.FontScale);
        Assert.Equal(0.3, s.Opacity);
        Assert.Equal(0, s.WarnMinutes);
        Assert.Null(s.WindowWidth);
    }

    [Fact] public void Old_file_without_new_fields_loads_with_defaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), "examclock-test-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, "{\"Theme\":\"light\"}");
        var l = new SettingsStore(path).Load();
        Assert.Equal("light", l.Theme);
        Assert.Equal(15, l.WarnMinutes);
        Assert.True(l.ShowSeconds);
        Directory.Delete(dir, true);
    }

    [Fact] public void Effects_defaults_on_roundtrips_and_reaches_page()
    {
        Assert.True(new AppSettings().Effects);
        var dir = Path.Combine(Path.GetTempPath(), "examclock-test-" + Guid.NewGuid());
        var store = new SettingsStore(Path.Combine(dir, "settings.json"));
        store.Save(new AppSettings { Effects = false });
        Assert.False(store.Load().Effects);
        // 旧版设置文件里没有这一项：读出来应是默认开启
        File.WriteAllText(store.FilePath, "{\"Theme\":\"dark\"}");
        Assert.True(store.Load().Effects);
        var json = System.Text.Json.JsonSerializer.Serialize(new AppSettings { Effects = false }.ToWebConfig(false));
        Assert.Contains("\"effects\":false", json);
        Directory.Delete(dir, true);
    }
}
