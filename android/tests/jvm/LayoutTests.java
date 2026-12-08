import com.examclock.*;
import java.util.*;

/** 排版测试：任何屏幕尺寸、字号、设置下，文字都不超出屏幕、不重叠，时间始终是最大的元素。 */
class LayoutTests {
    static final Render.M M = new Render.M();
    static String D = "2026-12-07";

    static Settings base() {
        Settings s = new Settings(); s.examTitle = "2026年期末考试"; s.roomNo = "12";
        s.exams.add(new ExamSession(D, "数学", "09:00", "11:00"));
        s.exams.add(new ExamSession(D, "英语", "14:30", "16:30"));
        s.exams.add(new ExamSession(D, "物理", "16:50", "18:20"));
        return s;
    }

    static float[] extent(ClockLayout.Item it) {
        float w = M.width(it.text, it.size, it.bold);
        float l = it.align == ClockLayout.CENTER ? it.x - w / 2 : it.align == ClockLayout.RIGHT ? it.x - w : it.x;
        return new float[] {l, l + w};
    }

    static void run() {
        System.out.println("画面排版");
        LogicTest.test("各种屏幕 × 字号 × 状态：文字不超出屏幕，时间最大", new LogicTest.T() { public void run() {
            int[][] sizes = {{1080, 2400}, {720, 1560}, {1440, 3200}, {2400, 1080}, {1080, 1920}, {480, 800}, {1600, 2560}, {800, 1280}};
            int[] times = {7 * 3600, 8 * 3600 + 35 * 60 + 12, 9 * 3600 + 41 * 60 + 27, 10 * 3600 + 51 * 60 + 3, 11 * 3600 + 20 * 60, 18 * 3600 + 25 * 60};
            int checks = 0;
            for (int[] sz : sizes) for (double fs : new double[] {0.7, 1.0, 1.3}) for (int hr = 0; hr < 2; hr++) for (int sec = 0; sec < 2; sec++) for (int ti : times) for (String theme : new String[] {"dark", "light"}) for (int vp : new int[] {0, 40, 100}) {
                Settings s = base(); s.verticalPos = vp; s.fontScale = fs; s.hour12 = hr == 1; s.showSeconds = sec == 1; s.theme = theme;
                Snapshot n = Snapshot.of(D, ti);
                ExamLogic.Info info = ExamLogic.compute(n, s);
                ClockLayout.Result r = ClockLayout.build(sz[0], sz[1], n, s, info, M);
                String where = sz[0] + "x" + sz[1] + " vp=" + vp + " fs=" + fs + " 12h=" + s.hour12 + " sec=" + s.showSeconds + " t=" + Fmt.hms(ti);
                float maxTextSize = 0, timeSize = 0;
                for (ClockLayout.Item it : r.items) {
                    if (it.kind == ClockLayout.TEXT) {
                        float[] e = extent(it);
                        LogicTest.ok(e[0] >= -1 && e[1] <= sz[0] + 1, where + " 文字超出屏幕宽度: " + it.text + " " + e[0] + ".." + e[1]);
                        LogicTest.ok(it.y > 0 && it.y <= sz[1], where + " 文字超出屏幕高度: " + it.text + " y=" + it.y);
                        maxTextSize = Math.max(maxTextSize, it.size);
                    } else {
                        LogicTest.ok(it.x >= -1 && it.x + it.w <= sz[0] + 1 && it.y + it.h <= sz[1] + 1, where + " 色块超出屏幕");
                    }
                }
                LogicTest.ok(r.contentBottom <= sz[1] * 0.97f && r.contentTop >= 0, where + " 内容区域越界 " + r.contentTop + ".." + r.contentBottom);
                LogicTest.ok(Math.abs(maxTextSize - r.timeSize) < 0.01f, where + " 时间不是最大的元素: 最大 " + maxTextSize + " 时间 " + r.timeSize);
                checks++;
            }
            System.out.println("      共检查 " + checks + " 种组合");
        } });

        LogicTest.test("上下位置设置：越大内容越靠下，且始终在屏幕内", new LogicTest.T() { public void run() {
            Settings s = base(); Snapshot n = Snapshot.of(D, 9 * 3600 + 41 * 60 + 27); float prev = -1;
            for (int vp = 0; vp <= 100; vp += 10) {
                s.verticalPos = vp;
                ClockLayout.Result r = ClockLayout.build(1080, 2400, n, s, ExamLogic.compute(n, s), M);
                LogicTest.ok(r.contentTop >= prev - 0.01f, "位置没有随设置单调下移 vp=" + vp); prev = r.contentTop;
                LogicTest.ok(r.contentBottom <= 2400 * 0.961f, "超出底部 vp=" + vp);
            }
        } });

        LogicTest.test("等宽数字：任何时间数字都落在固定的格子位置（秒数跳动不晃动）", new LogicTest.T() { public void run() {
            Settings s = base(); s.examEnabled = false;
            List<float[]> ref = null;
            for (int sec : new int[] {0, 1 * 3600 + 11 * 60 + 11, 18 * 3600 + 48 * 60 + 58, 21 * 3600 + 17 * 60 + 41, 23 * 3600 + 59 * 60 + 59, 12 * 3600 + 8 * 60 + 8}) {
                ClockLayout.Result r = ClockLayout.build(1080, 2400, Snapshot.of(D, sec), s, null, M);
                List<float[]> xs = new ArrayList<float[]>();
                for (ClockLayout.Item it : r.items) if (it.kind == ClockLayout.TEXT && Math.abs(it.size - r.timeSize) < 0.01f) xs.add(new float[] {it.x, it.y});
                LogicTest.eq(xs.size(), 8);
                if (ref == null) ref = xs;
                else for (int i = 0; i < 8; i++) LogicTest.ok(Math.abs(xs.get(i)[0] - ref.get(i)[0]) < 0.01f && Math.abs(xs.get(i)[1] - ref.get(i)[1]) < 0.01f, "第 " + i + " 个字符位置变了");
            }
        } });

        LogicTest.test("很长的科目名：自动缩小/省略，不与右侧剩余时间重叠", new LogicTest.T() { public void run() {
            Settings s = base(); s.exams.set(0, new ExamSession(D, "道德与法治与跨学科综合实践能力测试", "09:00", "11:00"));
            for (int[] sz : new int[][] {{1080, 2400}, {480, 800}, {2400, 1080}}) {
                Snapshot n = Snapshot.of(D, 9 * 3600 + 41 * 60 + 27);
                ClockLayout.Result r = ClockLayout.build(sz[0], sz[1], n, s, ExamLogic.compute(n, s), M);
                float subjectRight = 0, valueLeft = 1e9f; boolean found = false;
                for (ClockLayout.Item it : r.items) {
                    if (it.kind != ClockLayout.TEXT) continue;
                    if (it.bold) { subjectRight = extent(it)[1]; found = true; }
                    if (it.align == ClockLayout.LEFT && it.text.length() == 1 && Character.isDigit(it.text.charAt(0)) == false) {}
                }
                // 右侧数值的最左边：取与科目同一行（y 相近）、不是科目的文字中最靠左的
                float subjectY = 0; for (ClockLayout.Item it : r.items) if (it.kind == ClockLayout.TEXT && it.bold) subjectY = it.y;
                for (ClockLayout.Item it : r.items) if (it.kind == ClockLayout.TEXT && !it.bold && it.size > r.timeSize * 0.25f && it.size < r.timeSize * 0.4f && it.y > subjectY - r.timeSize * 0.3f)
                    valueLeft = Math.min(valueLeft, extent(it)[0]);
                LogicTest.ok(found, "没有科目");
                LogicTest.ok(subjectRight < valueLeft, sz[0] + "x" + sz[1] + " 科目右端 " + subjectRight + " 超过数值左端 " + valueLeft);
            }
        } });

        LogicTest.test("最后 N 分钟：数值、标签、进度条使用琥珀色；平时不用", new LogicTest.T() { public void run() {
            Settings s = base(); ClockLayout.Palette p = ClockLayout.Palette.of("dark");
            for (int[] c : new int[][] {{9 * 3600 + 41 * 60, 0}, {10 * 3600 + 51 * 60, 1}}) {
                Snapshot n = Snapshot.of(D, c[0]);
                ClockLayout.Result r = ClockLayout.build(1080, 2400, n, s, ExamLogic.compute(n, s), M);
                int warn = 0; for (ClockLayout.Item it : r.items) if (it.color == p.warn) warn++;
                if (c[1] == 0) LogicTest.eq(warn, 0); else LogicTest.ok(warn >= 9, "琥珀色元素数量 " + warn); // 标签 + 剩余时间 7 个字符 + 进度条
            }
        } });

        LogicTest.test("倒计时：日期下面多一行，居中且不超出屏幕（多种尺寸/字号）", new LogicTest.T() { public void run() {
            int[][] sizes = {{1080, 2400}, {720, 1280}, {1440, 3120}, {1080, 1080}, {2400, 1080}};
            for (int[] sz : sizes) for (double fs : new double[] {0.8, 1.0, 1.2}) {
                Settings s = new Settings(); s.fontScale = fs;
                s.exams.add(new ExamSession("2027-01-12", "英语", "08:40", "10:00")); s.exams.add(new ExamSession("2027-01-12", "数学", "09:00", "11:00"));
                Snapshot n = Snapshot.of(D, 12 * 3600);
                ClockLayout.Result r = ClockLayout.build(sz[0], sz[1], n, s, ExamLogic.compute(n, s), M);
                boolean found = false;
                for (ClockLayout.Item it : r.items) if (it.kind == ClockLayout.TEXT && it.text.startsWith("距 英语 等 2 场 考试还有 ")) {
                    found = true; float[] ex = extent(it);
                    LogicTest.ok(ex[0] >= 0 && ex[1] <= sz[0], sz[0] + "x" + sz[1] + " 倒计时超出宽度 " + ex[0] + ".." + ex[1]);
                }
                LogicTest.ok(found, "没有倒计时文字 " + sz[0] + "x" + sz[1]);
                LogicTest.ok(r.contentBottom <= sz[1], "内容超出屏幕底部");
            }
        } });

        LogicTest.test("秒数强调色：只有秒的两个数字用电光紫并带淡淡发光；时/分/冒号保持主色；浅色加深", new LogicTest.T() { public void run() {
            for (String theme : new String[] {"dark", "light"}) {
                Settings s = base(); s.examEnabled = false; s.theme = theme;
                ClockLayout.Palette p = ClockLayout.Palette.of(theme);
                LogicTest.eq(p.accent, theme.equals("dark") ? 0xFF9D6BFF : 0xFF7C4DFF);
                LogicTest.ok((p.glow >>> 24) <= 0.25 * 255 && (p.glow >>> 24) > 0, "发光透明度");
                ClockLayout.Result r = ClockLayout.build(1080, 2400, Snapshot.of(D, 10 * 3600 + 5 * 60 + 9), s, null, M);
                int acc = 0, main = 0;
                for (ClockLayout.Item it : r.items) {
                    if (it.kind != ClockLayout.TEXT) continue;
                    if (it.color == p.accent) { acc++; LogicTest.ok(it.fade && it.glow == p.glow && (it.text.equals("0") || it.text.equals("9")), "强调色只给秒的数字：" + it.text); }
                    if (it.color == p.fg) { main++; LogicTest.ok(!it.fade && it.glow == 0, "主色元素不淡入不发光"); }
                }
                LogicTest.eq(acc, 2); LogicTest.ok(main >= 6, "时、分、两个冒号保持主色：" + main);
            }
        } });

        LogicTest.test("时间不显示秒 / 12 小时制：文字正确", new LogicTest.T() { public void run() {
            Settings s = base(); s.examEnabled = false; s.hour12 = true; s.showSeconds = false;
            ClockLayout.Result r = ClockLayout.build(1080, 2400, Snapshot.of(D, 15 * 3600 + 5 * 60 + 9), s, null, M);
            StringBuilder sb = new StringBuilder(); for (ClockLayout.Item it : r.items) if (it.kind == ClockLayout.TEXT) sb.append(it.text).append('|');
            LogicTest.ok(sb.toString().startsWith("下午|3|:|0|5|2026年12月7日 星期一"), sb.toString());
        } });
    }
}
