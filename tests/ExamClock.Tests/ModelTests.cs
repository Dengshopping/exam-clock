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

/// <summary>第 2 轮：设置窗口（网页）逐项修改、完整性、主题变量共用</summary>
public class SettingsWindowTests
{
    private static System.Text.Json.JsonElement J(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement.Clone();

    private static string RepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, relative))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, relative));
    }

    [Fact] public void Every_setting_is_in_settings_window_or_explicitly_excluded() =>
        Assert.Empty(SettingsPatch.UncoveredProperties());

    [Fact] public void Every_key_maps_to_a_real_property()
    {
        foreach (var k in SettingsPatch.Keys)
            Assert.NotNull(typeof(AppSettings).GetProperty(SettingsPatch.PropertyOf(k)));
    }

    [Fact] public void State_contains_every_key_and_exams()
    {
        var st = SettingsPatch.ToState(new AppSettings());
        foreach (var k in SettingsPatch.Keys) Assert.True(st.ContainsKey(k), k);
        Assert.True(st.ContainsKey("exams"));
    }

    [Fact] public void Settings_page_has_a_control_for_every_key()
    {
        string html = RepoFile(Path.Combine("src", "ExamClock", "Web", "settings.html"));
        foreach (var k in SettingsPatch.Keys)
            Assert.True(html.Contains($"key: \"{k}\"") || html.Contains($"set(\"{k}\""), "settings.html 缺少设置项 " + k); // 普通行或自定义块（显示器选择）
    }

    [Fact] public void Glass_effect_defaults_on_and_old_files_still_load()
    {
        Assert.True(new AppSettings().GlassEffect);
        var old = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"Theme\":\"light\"}", SettingsStore.JsonOptions)!;
        Assert.True(old.GlassEffect);
        Assert.Null(old.SettingsX);
    }

    [Theory]
    [InlineData("theme", "\"light\"")]
    [InlineData("hour12", "true")]
    [InlineData("glassEffect", "false")]
    [InlineData("fontScale", "1.15")]
    [InlineData("opacity", "0.3")]
    [InlineData("warnMinutes", "0")]
    [InlineData("nextLeadMinutes", "600")]
    [InlineData("examTitle", "\"  期末考试  \"")]
    [InlineData("roomNo", "\"\"")]
    [InlineData("wallpaperMonitor", "\"\\\\\\\\.\\\\DISPLAY2\"")]
    public void Valid_changes_are_applied(string key, string json)
    {
        var s = new AppSettings();
        Assert.Null(SettingsPatch.Apply(s, key, J(json)));
    }

    [Fact] public void Applied_values_land_in_the_right_fields()
    {
        var s = new AppSettings();
        SettingsPatch.Apply(s, "theme", J("\"light\""));
        SettingsPatch.Apply(s, "fontScale", J("1.15"));
        SettingsPatch.Apply(s, "examTitle", J("\"  期末考试  \""));
        SettingsPatch.Apply(s, "warnMinutes", J("10"));
        SettingsPatch.Apply(s, "glassEffect", J("false"));
        Assert.Equal("light", s.Theme);
        Assert.Equal(1.15, s.FontScale, 3);
        Assert.Equal("期末考试", s.ExamTitle);
        Assert.Equal(10, s.WarnMinutes);
        Assert.False(s.GlassEffect);
    }

    [Theory]
    [InlineData("theme", "\"blue\"", "主题")]
    [InlineData("fontScale", "2", "70%")]
    [InlineData("opacity", "0.1", "30%")]
    [InlineData("warnMinutes", "121", "0 ～ 120")]
    [InlineData("warnMinutes", "2.5", "整数")]
    [InlineData("hour12", "\"yes\"", "开")]
    [InlineData("fontScale", "\"big\"", "数字")]
    [InlineData("nosuch", "1", "未知")]
    public void Invalid_changes_are_rejected_with_chinese_reason(string key, string json, string expect)
    {
        var s = new AppSettings();
        var before = System.Text.Json.JsonSerializer.Serialize(s);
        var err = SettingsPatch.Apply(s, key, J(json));
        Assert.NotNull(err);
        Assert.Contains(expect, err);
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(s)); // 失败时设置不变
    }

    [Fact] public void Too_long_title_rejected() =>
        Assert.Contains("50", SettingsPatch.Apply(new AppSettings(), "examTitle", J("\"" + new string('考', 51) + "\"")));

    [Fact] public void Theme_vars_are_taken_from_the_clock_page()
    {
        string index = RepoFile(Path.Combine("src", "ExamClock", "Web", "index.html"));
        string settings = RepoFile(Path.Combine("src", "ExamClock", "Web", "settings.html"));
        var vars = WebAssets.ExtractThemeVars(index);
        Assert.NotNull(vars);
        Assert.StartsWith(":root, body.theme-dark {", vars);
        Assert.Contains("body.theme-light {", vars);
        Assert.Contains("--glass-blur", vars);
        Assert.Contains("--blob-blur", vars);
        Assert.EndsWith("}", vars!.TrimEnd());
        Assert.Contains(WebAssets.ThemePlaceholder, settings);
        string built = WebAssets.BuildSettingsHtml(settings, index);
        Assert.DoesNotContain(WebAssets.ThemePlaceholder, built);
        Assert.Contains(vars, built);
    }

    [Fact] public void Missing_theme_vars_fall_back_without_error() =>
        Assert.Equal("<x>" + WebAssets.ThemePlaceholder, WebAssets.BuildSettingsHtml("<x>" + WebAssets.ThemePlaceholder, "<html></html>"));
}

/// <summary>第 2 轮阶段 B：设置窗口里考试卡片的添加、修改、删除、撤销（Models/ExamEditor.cs）</summary>
public class ExamEditorTests
{
    private static System.Text.Json.JsonElement J(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement.Clone();
    private static ExamSession E(string date, string subj, string s, string e) => new() { Date = date, Subject = subj, Start = s, End = e };
    private const string D = "2026-12-11";
    private static List<ExamSession> Day() => new() { E(D, "语文", "08:30", "11:00"), E(D, "数学", "14:30", "16:30"), E(D, "英语", "17:00", "18:00") };
    private static string Subjects(List<ExamSession> l) => string.Join(",", l.Select(x => x.Subject));

    [Theory]
    [InlineData("9:00", "09:00")] [InlineData("900", "09:00")] [InlineData("0930", "09:30")] [InlineData("1430", "14:30")]
    [InlineData("9：05", "09:05")] [InlineData("14.30", "14:30")] [InlineData("8", "08:00")] [InlineData(" 23:59 ", "23:59")]
    [InlineData("24:00", "24:00")] [InlineData("12:60", "12:60")] [InlineData("abc", "abc")] [InlineData("", "")]
    public void Time_is_normalized(string input, string expected) => Assert.Equal(expected, ExamEditor.NormalizeTime(input));

    [Fact] public void Add_validates_normalizes_and_keeps_order()
    {
        var l = Day();
        var r = ExamEditor.Add(l, E(D, " 物理 ", "1130", "1300"));
        Assert.Null(r.Error);
        Assert.True(r.Changed);
        Assert.Equal("物理|11:30|13:00", $"{r.Exam!.Subject}|{r.Exam.Start}|{r.Exam.End}");
        Assert.Equal("语文,物理,数学,英语", Subjects(l)); // 按时间排在正确位置
    }

    [Theory]
    [InlineData("", "09:00", "10:00", "subject", "请选择或输入考试科目。")]
    [InlineData("物理", "9:7", "10:00", "time", "开始时间格式不正确")]
    [InlineData("物理", "12:00", "11:00", "time", "早于开始时间")]
    [InlineData("物理", "12:00", "12:00", "time", "不能相同")]
    [InlineData("物理", "12:00", "12:03", "time", "不能少于 5 分钟")]
    [InlineData("物理", "10:00", "12:00", "time", "与已有的“语文 08:30–11:00”时间重叠")]
    public void Add_rejects_with_chinese_reason_and_field(string subj, string s, string e, string field, string part)
    {
        var l = Day();
        var r = ExamEditor.Add(l, E(D, subj, s, e));
        Assert.Contains(part, r.Error);
        Assert.DoesNotContain("\n", r.Error);
        Assert.Equal(field, r.Field);
        Assert.False(r.Changed);
        Assert.Equal(3, l.Count);
    }

    [Fact] public void Back_to_back_exams_are_allowed() => Assert.Null(ExamEditor.Add(Day(), E(D, "物理", "11:00", "14:30")).Error);

    [Fact] public void Update_ignores_itself_when_checking_overlap()
    {
        var l = Day();
        var r = ExamEditor.Update(l, E(D, "数学", "14:30", "16:30"), E(D, "数学", "14:00", "16:45"));
        Assert.Null(r.Error);
        Assert.Equal("14:00", l[1].Start);
        Assert.Equal("16:45", l[1].End);
    }

    [Fact] public void Update_moves_card_when_time_changes_and_reports_conflicts()
    {
        var l = Day();
        Assert.Null(ExamEditor.Update(l, E(D, "语文", "08:30", "11:00"), E(D, "语文", "18:00", "19:00")).Error);
        Assert.Equal("数学,英语,语文", Subjects(l));
        var bad = ExamEditor.Update(l, E(D, "语文", "18:00", "19:00"), E(D, "语文", "17:30", "19:00"));
        Assert.Contains("英语 17:00–18:00", bad.Error);
        Assert.Equal("time", bad.Field);
        Assert.Equal("18:00", l[2].Start); // 没改
    }

    [Fact] public void Update_of_missing_exam_and_unchanged_exam()
    {
        var l = Day();
        var r = ExamEditor.Update(l, E(D, "化学", "08:00", "09:00"), E(D, "化学", "08:00", "09:30"));
        Assert.Contains("找不到", r.Error);
        var same = ExamEditor.Update(l, E(D, "数学", "14:30", "16:30"), E(D, "数学", "1430", "16:30"));
        Assert.Null(same.Error);
        Assert.False(same.Changed); // 只是写法不同，不算修改
    }

    [Fact] public void Delete_then_restore_puts_exams_back_in_place()
    {
        var l = Day();
        var r = ExamEditor.Delete(l, new[] { E(D, "数学", "14:30", "16:30"), E(D, "不存在", "01:00", "02:00") });
        Assert.Equal(1, r.Count);
        Assert.Equal("语文,英语", Subjects(l));
        var back = ExamEditor.Restore(l, r.Removed);
        Assert.Null(back.Error);
        Assert.Equal(1, back.Count);
        Assert.Equal("语文,数学,英语", Subjects(l));
        Assert.Equal(0, ExamEditor.Restore(l, r.Removed).Count); // 已经在了：不会重复
    }

    [Fact] public void Batch_delete_and_restore_of_a_whole_day()
    {
        var l = Day();
        l.Add(E("2026-12-12", "物理", "09:00", "10:30"));
        var r = ExamEditor.Delete(l, Day());
        Assert.Equal(3, r.Count);
        Assert.Equal("物理", Subjects(l));
        Assert.Equal(3, ExamEditor.Restore(l, r.Removed).Count);
        Assert.Equal("语文,数学,英语,物理", Subjects(l));
    }

    [Fact] public void Restore_skips_exams_that_now_overlap()
    {
        var l = Day();
        var r = ExamEditor.Delete(l, new[] { E(D, "数学", "14:30", "16:30") });
        Assert.Null(ExamEditor.Add(l, E(D, "物理", "14:00", "15:00")).Error);
        var back = ExamEditor.Restore(l, r.Removed);
        Assert.Equal(0, back.Count);
        Assert.Contains("没能恢复", back.Error);
        Assert.Contains("物理 14:00–15:00", back.Error);
    }

    [Fact] public void Apply_reads_page_messages()
    {
        var l = Day();
        Assert.Null(ExamEditor.Apply(l, J("""{"type":"exam","op":"add","exam":{"date":"2026-12-12","subject":"化学","start":"900","end":"1000"}}""")).Error);
        Assert.Equal("09:00", l[3].Start);
        Assert.Null(ExamEditor.Apply(l, J("""{"op":"update","orig":{"date":"2026-12-12","subject":"化学","start":"09:00","end":"10:00"},"exam":{"date":"2026-12-12","subject":"生物","start":"09:00","end":"10:00"}}""")).Error);
        Assert.Equal("生物", l[3].Subject);
        var del = ExamEditor.Apply(l, J("""{"op":"delete","exams":[{"date":"2026-12-11","subject":"语文","start":"08:30","end":"11:00"}]}"""));
        Assert.Equal(1, del.Count);
        Assert.Equal(1, ExamEditor.Apply(l, J("""{"op":"restore","exams":[{"date":"2026-12-11","subject":"语文","start":"08:30","end":"11:00"}]}""")).Count);
        Assert.Contains("未知", ExamEditor.Apply(l, J("""{"op":"x"}""")).Error);
        Assert.Contains("请选择", ExamEditor.Apply(l, J("""{"op":"add","exam":{"date":5}}""")).Error); // 类型不对也不崩
    }

    [Fact] public void Settings_page_uses_same_subject_list_and_no_legacy_editor()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "ExamClock", "Web", "settings.html"))) dir = dir.Parent;
        string root = dir!.FullName;
        string html = File.ReadAllText(Path.Combine(root, "src", "ExamClock", "Web", "settings.html"));
        Assert.Contains("const SUBJECTS = [" + string.Join(", ", ExamRules.Subjects.Select(x => "\"" + x + "\"")) + "]", html);
        Assert.DoesNotContain("editExams", html);
        Assert.False(File.Exists(Path.Combine(root, "src", "ExamClock", "UI", "LegacySettingsForm.cs")));
    }
}

public class AppInfoTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "ExamClock", "ExamClock.csproj"))) dir = dir.Parent;
        return dir!.FullName;
    }

    [Fact] public void About_texts_are_set_in_one_place()
    {
        Assert.Equal("桌面时钟", AppInfo.Name);
        Assert.Equal("考试倒计时桌面时钟", AppInfo.Tagline);
        Assert.Equal("DeepClaude", AppInfo.Author);
        Assert.Equal("使用 Claude Code 辅助开发", AppInfo.Credit);
        Assert.Equal("https://github.com/DeepClaude-sys/exam-clock", AppInfo.RepoUrl);
        Assert.True(AppInfo.IsSafeUrl(AppInfo.RepoUrl));
    }

    [Fact] public void Version_comes_from_assembly_without_commit_suffix()
    {
        Assert.Equal("1.0.0", AppInfo.CleanVersion("1.0.0+0656cf52a877"));
        Assert.Equal("1.2.3", AppInfo.CleanVersion(" 1.2.3 "));
        Assert.Equal("", AppInfo.CleanVersion(null));
        Assert.Equal("", AppInfo.CleanVersion(""));
        Assert.DoesNotContain("+", AppInfo.Version);
        Assert.False(string.IsNullOrEmpty(AppInfo.Version));
    }

    [Fact] public void Version_is_written_only_in_csproj()
    {
        string root = Root();
        string csproj = File.ReadAllText(Path.Combine(root, "src", "ExamClock", "ExamClock.csproj"));
        Assert.Contains("<Version>1.0.0</Version>", csproj);
        string cs = File.ReadAllText(Path.Combine(root, "src", "ExamClock", "Models", "AppInfo.cs"));
        string html = File.ReadAllText(Path.Combine(root, "src", "ExamClock", "Web", "settings.html"));
        Assert.DoesNotContain("\"1.0.0\"", cs);
        Assert.DoesNotContain("1.0.0", html);
        // 作者、网址、简介只在 AppInfo.cs 里，页面不写死
        foreach (var s in new[] { AppInfo.Author, AppInfo.RepoUrl, AppInfo.Tagline, AppInfo.Credit }) Assert.DoesNotContain(s, html);
    }

    [Fact] public void Only_https_urls_are_opened()
    {
        Assert.False(AppInfo.IsSafeUrl("file:///C:/Windows/System32/calc.exe"));
        Assert.False(AppInfo.IsSafeUrl("http://example.com"));
        Assert.False(AppInfo.IsSafeUrl("C:\\Windows\\notepad.exe"));
        Assert.False(AppInfo.IsSafeUrl(""));
        Assert.False(AppInfo.IsSafeUrl(null));
        Assert.True(AppInfo.IsSafeUrl("https://github.com/x/y"));
    }

    [Fact] public void No_update_check_or_telemetry_code()
    {
        string root = Root();
        foreach (var f in Directory.GetFiles(Path.Combine(root, "src", "ExamClock"), "*.*", SearchOption.AllDirectories))
        {
            if (f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") || f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")) continue;
            if (!(f.EndsWith(".cs") || f.EndsWith(".html"))) continue;
            string t = File.ReadAllText(f);
            foreach (var s in new[] { "HttpClient", "WebClient", "HttpWebRequest", "fetch(", "XMLHttpRequest", "sendBeacon", "WebSocket", "telemetry", "analytics" })
                Assert.False(t.Contains(s, StringComparison.OrdinalIgnoreCase), $"{Path.GetFileName(f)} 里有 {s}");
        }
    }
}

public class AppNameTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "ExamClock", "ExamClock.csproj"))) dir = dir.Parent;
        return dir!.FullName;
    }
    private static IEnumerable<string> SourceFiles(string root) =>
        Directory.GetFiles(Path.Combine(root, "src", "ExamClock"), "*.*", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => f.EndsWith(".cs") || f.EndsWith(".html") || f.EndsWith(".csproj") || f.EndsWith(".manifest"));

    [Fact] public void Name_is_desktop_clock_and_written_only_in_AppInfo()
    {
        Assert.Equal("桌面时钟", AppInfo.Name);
        string root = Root();
        foreach (var f in SourceFiles(root))
        {
            string t = File.ReadAllText(f);
            Assert.False(t.Contains("考场时钟"), Path.GetFileName(f) + " 里还有旧名字");
            if (Path.GetFileName(f) is "AppInfo.cs") continue;
            // 页面逻辑注释里的说明文字除外：显示用的名字只能来自 AppInfo.Name
            var lines = t.Split('\n').Where(l => l.Contains(AppInfo.Name) && !l.TrimStart().StartsWith("//") && !l.TrimStart().StartsWith("<!--") && !l.TrimStart().StartsWith("*") && !l.Contains("页面逻辑"));
            Assert.True(!lines.Any(), Path.GetFileName(f) + " 里写死了软件名：" + string.Join(" | ", lines));
        }
    }

    [Fact] public void Exe_properties_take_name_from_AppInfo()
    {
        string csproj = File.ReadAllText(Path.Combine(Root(), "src", "ExamClock", "ExamClock.csproj"));
        Assert.Contains(@"Models\AppInfo.cs", csproj);
        Assert.Contains("<Product>$(AppDisplayName)</Product>", csproj);
        Assert.Contains("<AssemblyTitle>$(AppDisplayName)</AssemblyTitle>", csproj);
        // 与 csproj 里相同的读取规则
        var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(Path.Combine(Root(), "src", "ExamClock", "Models", "AppInfo.cs")), "const string Name = \"([^\"]+)\"");
        Assert.Equal(AppInfo.Name, m.Groups[1].Value);
    }

    [Fact] public void Internal_names_and_paths_unchanged()
    {
        string root = Root();
        string csproj = File.ReadAllText(Path.Combine(root, "src", "ExamClock", "ExamClock.csproj"));
        Assert.Contains("<AssemblyName>ExamClock</AssemblyName>", csproj);
        Assert.Contains("<RootNamespace>ExamClock</RootNamespace>", csproj);
        Assert.EndsWith(Path.DirectorySeparatorChar + "ExamClock", SettingsStore.DefaultDirectory);
        string log = File.ReadAllText(Path.Combine(root, "src", "ExamClock", "Services", "Log.cs"));
        Assert.Contains("LocalApplicationData), \"ExamClock\")", log);
        string auto = File.ReadAllText(Path.Combine(root, "src", "ExamClock", "Services", "AutoStart.cs"));
        Assert.Contains("ValueName = \"ExamClock\"", auto);
        string prog = File.ReadAllText(Path.Combine(root, "src", "ExamClock", "Program.cs"));
        Assert.Contains(@"Local\ExamClock.SingleInstance.7F3A", prog);
    }

    [Fact] public void Page_titles_use_placeholder()
    {
        string web = Path.Combine(Root(), "src", "ExamClock", "Web");
        Assert.Contains("<title>@APP_NAME@</title>", File.ReadAllText(Path.Combine(web, "index.html")));
        Assert.Contains("<title>@APP_NAME@ · 设置</title>", File.ReadAllText(Path.Combine(web, "settings.html")));
        Assert.Equal("<title>桌面时钟 · 设置</title>", WebAssets.ApplyAppName("<title>@APP_NAME@ · 设置</title>", AppInfo.Name));
        Assert.Equal("<title>a&lt;b&gt;</title>", WebAssets.ApplyAppName("<title>@APP_NAME@</title>", "a<b>"));
    }
}

public class AboutArtTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "ExamClock", "ExamClock.csproj"))) dir = dir.Parent;
        return dir!.FullName;
    }

    [Fact] public void Illustration_is_embedded_small_webp_and_original_kept()
    {
        string root = Root();
        string webp = Path.Combine(root, "src", "ExamClock", "Web", "img", "about.webp");
        var bytes = File.ReadAllBytes(webp);
        Assert.True(bytes.Length <= 300 * 1024, "插图 " + bytes.Length + " 字节");
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal("WEBP", System.Text.Encoding.ASCII.GetString(bytes, 8, 4));
        // VP8 有损格式：宽高在第 26～29 字节（各 14 位）
        Assert.Equal("VP8 ", System.Text.Encoding.ASCII.GetString(bytes, 12, 4));
        int w = (bytes[26] | bytes[27] << 8) & 0x3FFF, h = (bytes[28] | bytes[29] << 8) & 0x3FFF;
        Assert.Equal((480, 720), (w, h));
        Assert.True(File.Exists(Path.Combine(root, "assets", "26500.png")), "原图保存在 assets/26500.png");
        string csproj = File.ReadAllText(Path.Combine(root, "src", "ExamClock", "ExamClock.csproj"));
        Assert.Contains(@"<EmbeddedResource Include=""Web\img\about.webp"" LogicalName=""ExamClock.Web.img.about.webp"" />", csproj);
        string form = File.ReadAllText(Path.Combine(root, "src", "ExamClock", "UI", "SettingsForm.cs"));
        Assert.Contains("\"/img/about.webp\"", form);
        Assert.Contains("ExamClock.Web.img.about.webp", form);
    }

    [Fact] public void About_page_texts_still_come_from_AppInfo()
    {
        string html = File.ReadAllText(Path.Combine(Root(), "src", "ExamClock", "Web", "settings.html"));
        foreach (var s in new[] { AppInfo.Name, AppInfo.Author, AppInfo.RepoUrl, AppInfo.Tagline, AppInfo.Credit }) Assert.DoesNotContain(s, html);
        Assert.Contains("alt: \"应用插图\"", html);
        Assert.Contains("prefers-reduced-motion", html);
    }
}
