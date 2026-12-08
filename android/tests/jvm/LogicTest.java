import com.examclock.*;
import java.io.File;
import java.nio.file.Files;
import java.util.*;
import org.json.*;

/** Android 版的核心逻辑测试（在电脑上运行，不需要手机）。运行方式见 ../run-tests.sh */
public class LogicTest {
    static int passed = 0, failed = 0;
    static String D = "2026-12-07";

    interface T { void run() throws Exception; }
    static void test(String name, T t) {
        try { t.run(); passed++; System.out.println("  ✓ " + name); }
        catch (Throwable e) { failed++; System.out.println("  ✗ " + name + "\n      " + e); StackTraceElement[] st = e.getStackTrace(); if (st.length > 0) System.out.println("      at " + st[0]); }
    }
    static void eq(Object a, Object b) { if (!Objects.equals(a, b)) throw new AssertionError("期望 <" + b + "> 实际 <" + a + ">"); }
    static void ok(boolean c, String msg) { if (!c) throw new AssertionError(msg); }
    static ExamSession E(String subj, String s, String e) { return new ExamSession(D, subj, s, e); }
    static ExamSession E2(String date, String subj, String s, String e) { return new ExamSession(date, subj, s, e); }
    static ExamSession E(String subj, String s, String e, String date) { return new ExamSession(date, subj, s, e); }
    static List<ExamSession> none() { return new ArrayList<ExamSession>(); }
    static List<ExamSession> L(ExamSession... a) { return new ArrayList<ExamSession>(Arrays.asList(a)); }

    public static void main(String[] args) throws Exception {
        System.out.println("考试规则（与 Windows 版的 C# 测试一一对应）");
        test("合法的考试通过", new T() { public void run() { eq(ExamRules.validate(E("数学", "09:00", "11:00"), none()), null); } });
        test("结束早于开始 → 中文提示", new T() { public void run() { ok(ExamRules.validate(E("数学", "11:00", "09:00"), none()).contains("早于开始时间"), "msg"); } });
        test("开始等于结束被拒绝", new T() { public void run() { ok(ExamRules.validate(E("数学", "09:00", "09:00"), none()).contains("不能相同"), "msg"); } });
        test("时长不足 5 分钟被拒绝", new T() { public void run() { ok(ExamRules.validate(E("数学", "09:00", "09:03"), none()).contains("5 分钟"), "msg"); } });
        test("科目为空被拒绝", new T() { public void run() { ok(ExamRules.validate(E("  ", "09:00", "11:00"), none()).contains("科目"), "msg"); } });
        test("科目名超过 20 字被拒绝", new T() { public void run() { ok(ExamRules.validate(E("一二三四五六七八九十一二三四五六七八九十一", "09:00", "11:00"), none()).contains("太长"), "msg"); } });
        test("5 种时间重叠都被发现", new T() { public void run() {
            String[][] cases = {{"10:00", "12:00"}, {"08:00", "09:30"}, {"09:30", "10:30"}, {"08:00", "12:00"}, {"09:00", "11:00"}};
            for (String[] c : cases) {
                String err = ExamRules.validate(E("英语", c[0], c[1]), L(E("数学", "09:00", "11:00")));
                ok(err != null && err.contains("时间重叠") && err.contains("数学 09:00–11:00"), c[0] + "-" + c[1] + " → " + err);
            }
        } });
        test("首尾相接允许；不同日期不冲突", new T() { public void run() {
            eq(ExamRules.validate(E("英语", "11:00", "12:00"), L(E("数学", "09:00", "11:00"))), null);
            eq(ExamRules.validate(E("英语", "09:00", "11:00", "2026-12-08"), L(E("数学", "09:00", "11:00"))), null);
        } });
        test("日期格式和真实性（含闰年）", new T() { public void run() {
            ok(ExamRules.isValidDate("2028-02-29"), "闰年"); ok(!ExamRules.isValidDate("2026-02-29"), "平年");
            ok(!ExamRules.isValidDate("2026-13-01"), "月"); ok(!ExamRules.isValidDate("2026-4-1"), "格式"); ok(!ExamRules.isValidDate(""), "空");
            ok(ExamRules.validate(new ExamSession("2026-02-30", "数学", "09:00", "11:00"), none()).contains("日期"), "msg");
        } });
        test("时间格式解析", new T() { public void run() {
            String[] good = {"9:00", "09:00", "23:59", "0:00"}, bad = {"24:00", "12:60", "12:5", "abc", "", "-1:00", "9:0", null};
            for (String s : good) ok(ExamRules.parseTime(s) >= 0, s);
            for (String s : bad) ok(ExamRules.parseTime(s) < 0, String.valueOf(s));
        } });
        test("清空今日考试只删今天的", new T() { public void run() {
            List<ExamSession> l = L(E("数学", "09:00", "11:00"), E("英语", "14:00", "16:00"), E("物理", "09:00", "11:00", "2026-12-08"));
            eq(ExamRules.clearDate(l, D), 2); eq(l.size(), 1); eq(l.get(0).subject, "物理");
        } });
        test("自动删除过期：只删日期早于今天的", new T() { public void run() {
            List<ExamSession> l = L(E("昨天", "09:00", "11:00", "2026-12-06"), E("今天已考完", "08:00", "09:00"), E("今天未考", "14:00", "16:00"),
                    E("明天", "09:00", "11:00", "2026-12-08"), E("坏日期", "09:00", "11:00", "not-a-date"));
            eq(ExamRules.removeExpired(l, D), 1);
            eq(l.size(), 4); eq(l.get(0).subject, "今天已考完");
            eq(ExamRules.removeExpired(l, D), 0);
            eq(ExamRules.removeExpired(l, "2026-12-08"), 2);
        } });
        test("按日期、开始时间排序", new T() { public void run() {
            List<ExamSession> l = L(E("B", "14:00", "16:00"), E("C", "08:00", "09:00", "2026-12-08"), E("A", "9:00", "11:00"));
            ExamRules.sort(l); eq(l.get(0).subject + l.get(1).subject + l.get(2).subject, "ABC");
        } });

        System.out.println("设置读写");
        test("往返保存：中文、考试列表", new T() { public void run() {
            Settings s = new Settings(); s.theme = "light"; s.examTitle = "2026年期末考试"; s.roomNo = "12"; s.fontScale = 1.1; s.showUpcoming = false; s.autoDeleteExpired = true;
            s.exams.add(E("道德与法治", "09:00", "10:30"));
            Settings l = Settings.fromJson(s.toJson());
            eq(l.theme, "light"); eq(l.examTitle, "2026年期末考试"); eq(l.exams.size(), 1); eq(l.exams.get(0).end, "10:30");
            ok(!l.showUpcoming && l.autoDeleteExpired && Math.abs(l.fontScale - 1.1) < 1e-9, "options");
            s.verticalPos = 75; eq(Settings.fromJson(s.toJson()).verticalPos, 75); eq(Settings.fromJson("{\"verticalPos\":999}").verticalPos, 100); eq(new Settings().verticalPos, 40);
        } });
        test("文件损坏 → 默认设置；旧数据缺字段 → 用默认值", new T() { public void run() {
            eq(Settings.fromJson("{ not json").theme, "dark"); eq(Settings.fromJson(null).warnMinutes, 15);
            Settings o = Settings.fromJson("{\"theme\":\"light\"}"); eq(o.theme, "light"); eq(o.warnMinutes, 15); ok(o.showSeconds && o.showUpcoming && !o.autoDeleteExpired, "defaults");
        } });
        test("异常数值被修正", new T() { public void run() {
            Settings s = Settings.fromJson("{\"theme\":\"rainbow\",\"fontScale\":9,\"warnMinutes\":-5,\"nextLeadMinutes\":99999}");
            eq(s.theme, "dark"); eq(s.fontScale, 1.3); eq(s.warnMinutes, 0); eq(s.nextLeadMinutes, 600);
        } });

        System.out.println("时间与格式");
        test("Snapshot：日期、星期、跨日、跨年", new T() { public void run() {
            Snapshot a = Snapshot.of("2026-12-07", 9 * 3600 + 41 * 60 + 27); eq(a.dateText(), "2026年12月7日 星期一"); eq(a.secOfDay, 34887);
            eq(Snapshot.of("2026-12-31", 86399).dateKey, "2026-12-31"); eq(Snapshot.of("2027-01-01", 0).dateText(), "2027年1月1日 星期五");
        } });
        test("Snapshot.at：同一时刻在不同时区得到不同的墙上时间（时区变化）", new T() { public void run() {
            long ms = Snapshot.of("2026-12-07", 0).secOfDay; // 占位，避免未使用警告
            Calendar c = Calendar.getInstance(TimeZone.getTimeZone("UTC")); c.clear(); c.set(2026, 11, 7, 2, 5, 9); long t = c.getTimeInMillis();
            Snapshot sh = Snapshot.at(t, TimeZone.getTimeZone("Asia/Shanghai")), ny = Snapshot.at(t, TimeZone.getTimeZone("America/New_York"));
            eq(sh.h, 10); eq(sh.dateKey, "2026-12-07"); eq(ny.h, 21); eq(ny.dateKey, "2026-12-06"); eq(ny.dateText(), "2026年12月6日 星期日");
        } });
        test("Snapshot.at：系统时间被改动后立刻得到新时间（无累加）", new T() { public void run() {
            TimeZone tz = TimeZone.getTimeZone("UTC");
            Calendar c = Calendar.getInstance(tz); c.clear(); c.set(2026, 11, 7, 10, 5, 0);
            eq(Snapshot.at(c.getTimeInMillis(), tz).h, 10);
            c.set(2026, 11, 7, 9, 30, 1); Snapshot back = Snapshot.at(c.getTimeInMillis(), tz); eq(back.h * 60 + back.mi, 570); eq(back.s, 1);
        } });
        test("Fmt：剩余时间、距开考、标题、后续场次", new T() { public void run() {
            eq(Fmt.hms(4713), "1:18:33"); eq(Fmt.hms(0), "0:00:00"); eq(Fmt.hms(-5), "0:00:00"); eq(Fmt.hm(9 * 3600), "09:00");
            eq(Arrays.toString(Fmt.minutesParts(5)), "[5, 分钟]"); eq(Arrays.toString(Fmt.minutesParts(85)), "[1, 小时, 25, 分钟]"); eq(Arrays.toString(Fmt.minutesParts(120)), "[2, 小时]");
            Settings s = new Settings(); eq(Fmt.header(s), "");
            s.examTitle = "期末考试"; s.roomNo = "3"; eq(Fmt.header(s), "期末考试  ·  第 3 考场");
            s.roomNo = "A楼203"; eq(Fmt.header(s), "期末考试  ·  A楼203"); s.examTitle = ""; eq(Fmt.header(s), "A楼203");
        } });
        test("后续场次文字：列表、4 场折叠、关闭选项、最后一场隐藏", new T() { public void run() {
            Settings s = new Settings();
            for (int i = 0; i < 7; i++) s.exams.add(E("科" + i, (10 + i) + ":00", (10 + i) + ":30"));
            ExamLogic.Info info = ExamLogic.compute(Snapshot.of(D, 8 * 3600), s);
            eq(Fmt.nextLine(s, info), "后续：科1 11:00–11:30 · 科2 12:00–12:30 · 科3 13:00–13:30 · 科4 14:00–14:30 · … 另 2 场");
            s.showUpcoming = false; eq(Fmt.nextLine(s, info), "");
            ExamLogic.Info last = ExamLogic.compute(Snapshot.of(D, 16 * 3600 + 10 * 60), s); s.showUpcoming = true; eq(Fmt.nextLine(s, last), "");
        } });

        test("倒计时：最近一天、同日多场、按日历天数、明天、开关、过去的不算", new T() { public void run() {
            Settings s = new Settings();
            s.exams.add(E2("2027-01-12", "英语", "08:40", "10:00")); s.exams.add(E2("2027-01-12", "数学", "09:00", "11:00"));
            s.exams.add(E2("2027-02-01", "物理", "09:00", "11:00")); s.exams.add(E2("2026-12-01", "语文", "09:00", "11:00"));
            eq(Fmt.countdownLine(ExamLogic.countdown(Snapshot.of("2026-12-07", 23 * 3600 + 50 * 60), s)), "距 英语 等 2 场 考试还有 36 天 · 1月12日");
            eq(Fmt.countdownLine(ExamLogic.countdown(Snapshot.of("2026-12-08", 10), s)), "距 英语 等 2 场 考试还有 35 天 · 1月12日");
            Settings one = new Settings(); one.exams.add(E2("2026-12-09", "数学", "09:00", "11:00"));
            eq(Fmt.countdownLine(ExamLogic.countdown(Snapshot.of("2026-12-08", 100), one)), "明天考试：数学 09:00–11:00");
            one.showCountdown = false; ok(ExamLogic.countdown(Snapshot.of("2026-12-08", 100), one) == null, "开关关闭");
            one.showCountdown = true; one.examEnabled = false; ok(ExamLogic.countdown(Snapshot.of("2026-12-08", 100), one) == null, "考试信息关闭");
            Settings past = new Settings(); past.exams.add(E2("2026-12-01", "数学", "09:00", "11:00"));
            ok(ExamLogic.countdown(Snapshot.of("2026-12-08", 100), past) == null, "只有过去的考试");
            Settings bad = new Settings(); bad.exams.add(E2("2027-01-12", "", "09:00", "11:00")); bad.exams.add(E2("2027-01-12", "数学", "11:00", "09:00")); bad.exams.add(E2("xx", "数学", "09:00", "11:00"));
            ok(ExamLogic.countdown(Snapshot.of("2026-12-08", 100), bad) == null, "非法数据被忽略");
            eq(Fmt.countdownLine(null), "");
            Settings dflt = new Settings(); ok(dflt.showCountdown && Settings.fromJson("{}").showCountdown, "默认开启");
            Settings rt = Settings.fromJson(dflt.toJson()); ok(rt.showCountdown, "读写保持"); dflt.showCountdown = false; ok(!Settings.fromJson(dflt.toJson()).showCountdown, "关闭后读写保持");
        } });

        System.out.println("考试状态切换");
        test("完整流程：开考前 → 考试中 → 最后 N 分钟 → 结束 → 下一场 → 全部结束", new T() { public void run() {
            Settings s = new Settings(); s.warnMinutes = 5; s.nextLeadMinutes = 0; s.endHoldMinutes = 10;
            s.exams.add(E("数学", "10:00", "10:20")); s.exams.add(E("英语", "10:30", "10:40"));
            ExamLogic.Info i = at(s, "09:55:00"); eq(i.state, "upcoming"); eq(i.exam.subject, "数学"); eq(i.minutesToStart, 5);
            eq(at(s, "09:59:30").minutesToStart, 1);
            i = at(s, "10:00:00"); eq(i.state, "running"); eq(i.remain, 1200); ok(i.progress < 0.001, "progress");
            i = at(s, "10:10:00"); eq(i.remain, 600); ok(Math.abs(i.progress - 0.5) < 1e-9, "50%");
            eq(at(s, "10:14:59").state, "running"); eq(at(s, "10:15:00").state, "warning"); eq(at(s, "10:19:59").remain, 1);
            i = at(s, "10:20:00"); eq(i.state, "ended"); eq(i.exam.subject, "数学"); eq(i.next.subject, "英语");
            eq(at(s, "10:29:59").state, "ended"); eq(at(s, "10:30:00").state, "running"); eq(at(s, "10:30:00").exam.subject, "英语");
            eq(at(s, "10:35:00").state, "warning"); eq(at(s, "10:40:00").state, "ended"); eq(at(s, "10:49:59").state, "ended"); eq(at(s, "10:50:00"), null);
        } });
        test("无考试 / 关闭 / 其他日期 / 非法数据 → 只显示时钟", new T() { public void run() {
            Settings s = new Settings(); eq(at(s, "10:05:00"), null);
            s.exams.add(E("数学", "10:00", "11:00", "2026-12-08")); eq(at(s, "10:05:00"), null);
            s.exams.clear(); s.exams.add(E("坏", "11:00", "10:00")); s.exams.add(E(" ", "10:00", "11:00")); s.exams.add(E("坏2", "25:00", "26:00")); eq(at(s, "10:05:00"), null);
            s.exams.add(E("数学", "10:00", "11:00")); eq(at(s, "10:05:00").state, "running"); s.examEnabled = false; eq(at(s, "10:05:00"), null);
        } });
        test("提示音：每场只在进入提醒的那一刻响一次；默认关闭时不响", new T() { public void run() {
            Settings s = new Settings(); s.warnMinutes = 5; s.exams.add(E("数学", "10:00", "10:20"));
            ExamLogic.ChimeGate g = new ExamLogic.ChimeGate(); int n = 0;
            for (int t = 9 * 3600 + 59 * 60; t <= 10 * 3600 + 21 * 60; t++) if (g.shouldChime(ExamLogic.compute(Snapshot.of(D, t), s), true)) n++;
            eq(n, 1);
            g = new ExamLogic.ChimeGate(); n = 0;
            for (int t = 9 * 3600 + 59 * 60; t <= 10 * 3600 + 21 * 60; t++) if (g.shouldChime(ExamLogic.compute(Snapshot.of(D, t), s), false)) n++;
            eq(n, 0);
            // 程序在最后 5 分钟内才启动（没有见到 running）→ 不补响
            g = new ExamLogic.ChimeGate(); eq(g.shouldChime(ExamLogic.compute(Snapshot.of(D, 10 * 3600 + 16 * 60), s), true), false);
        } });

        System.out.println("与 Windows 版网页逻辑逐秒对照");
        test("computeExam 对照（7 组设置，共数万个时间点）", new T() { public void run() throws Exception {
            String path = System.getProperty("expected");
            JSONObject root = new JSONObject(new String(Files.readAllBytes(new File(path).toPath()), "UTF-8"));
            int total = 0;
            JSONArray cfgs = root.getJSONArray("configs");
            for (int ci = 0; ci < cfgs.length(); ci++) {
                JSONObject co = cfgs.getJSONObject(ci), cj = co.getJSONObject("cfg");
                Settings s = new Settings();
                s.examEnabled = cj.getBoolean("examEnabled"); s.warnMinutes = cj.getInt("warnMinutes");
                s.nextLeadMinutes = cj.getInt("nextLeadMinutes"); s.endHoldMinutes = cj.getInt("endHoldMinutes");
                JSONArray ex = cj.getJSONArray("exams");
                for (int i = 0; i < ex.length(); i++) { JSONObject e = ex.getJSONObject(i); s.exams.add(new ExamSession(e.getString("date"), e.getString("subject"), e.getString("start"), e.getString("end"))); }
                JSONArray rows = co.getJSONArray("rows");
                for (int ri = 0; ri < rows.length(); ri++) {
                    JSONArray r = rows.getJSONArray(ri);
                    int t = r.getInt(0); String where = co.getString("name") + " @" + Fmt.hms(t);
                    ExamLogic.Info info = ExamLogic.compute(Snapshot.of(D, t), s);
                    String st = r.getString(1);
                    if (st.equals("none")) { ok(info == null, where + " 应只显示时钟，实际 " + (info == null ? "" : info.state)); total++; continue; }
                    ok(info != null, where + " 应为 " + st + "，实际只显示时钟");
                    eq(info.state, st);
                    eq(info.exam.subject, r.getString(2)); eq(info.exam.s, r.getInt(3)); eq(info.exam.e, r.getInt(4));
                    int num = r.getInt(5);
                    if (st.equals("upcoming")) eq(info.minutesToStart, num); else if (st.equals("running") || st.equals("warning")) eq(info.remain, num);
                    if (st.equals("running") || st.equals("warning")) ok(Math.abs(info.progress - r.getDouble(6)) < 1e-5, where + " progress");
                    StringBuilder later = new StringBuilder();
                    for (ExamLogic.Entry x : info.later) { if (later.length() > 0) later.append(','); later.append(x.subject); }
                    eq(later.toString(), r.getString(7));
                    eq(info.next == null ? "" : info.next.subject, r.getString(8));
                    total++;
                }
            }
            System.out.println("      共对照 " + total + " 个时间点，全部一致");
        } });

        LayoutTests.run();

        System.out.println("\n通过 " + passed + "，失败 " + failed);
        System.exit(failed == 0 ? 0 : 1);
    }

    static ExamLogic.Info at(Settings s, String hms) {
        String[] p = hms.split(":");
        return ExamLogic.compute(Snapshot.of(D, Integer.parseInt(p[0]) * 3600 + Integer.parseInt(p[1]) * 60 + Integer.parseInt(p[2])), s);
    }
}
