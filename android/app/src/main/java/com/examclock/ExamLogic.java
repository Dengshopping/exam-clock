package com.examclock;

import java.util.ArrayList;
import java.util.Collections;
import java.util.Comparator;
import java.util.List;

/**
 * 根据“当前系统时间 + 考试场次”直接算出应显示的考试状态（纯函数）。
 * 与 Windows 版网页里的 computeExam 逻辑逐条对应，并有对照测试保证两者结果一致。
 */
public final class ExamLogic {
    private ExamLogic() {}

    public static final String UPCOMING = "upcoming"; // 开考前
    public static final String RUNNING = "running";   // 考试中
    public static final String WARNING = "warning";   // 最后 N 分钟
    public static final String ENDED = "ended";       // 考试结束

    /** 一场有效的考试（时间单位：当天的秒） */
    public static final class Entry {
        public final String subject; public final int s, e;
        Entry(String subject, int s, int e) { this.subject = subject; this.s = s; this.e = e; }
    }

    public static final class Info {
        public String state;
        public Entry exam;
        public int remain;          // 剩余秒数（running / warning）
        public double progress;     // 已进行比例 0~1（running / warning）
        public int minutesToStart;  // 距开考分钟数，向上取整（upcoming）
        public Entry next;          // 下一场（ended）
        public List<Entry> later = new ArrayList<Entry>(); // 今天后续场次（不含当前这一场）

        /** 用于判断“是否刚进入最后 N 分钟” */
        public String key() { return state + "|" + exam.subject + "|" + exam.s; }
    }

    /** 返回 null 表示只显示时钟 */
    public static Info compute(Snapshot now, Settings c) {
        if (!c.examEnabled) return null;
        List<Entry> list = new ArrayList<Entry>();
        for (ExamSession x : c.exams) {
            if (x == null || !now.dateKey.equals(x.date)) continue;
            String subject = x.subject == null ? "" : x.subject.trim();
            int s = ExamRules.parseTime(x.start), e = ExamRules.parseTime(x.end);
            if (subject.length() == 0 || s < 0 || e < 0 || e <= s) continue;
            list.add(new Entry(subject, s * 60, e * 60));
        }
        if (list.isEmpty()) return null;
        Collections.sort(list, new Comparator<Entry>() {
            @Override public int compare(Entry a, Entry b) { return Integer.compare(a.s, b.s); }
        });

        int t = now.secOfDay;
        Entry running = null, next = null, prev = null;
        for (Entry x : list) if (running == null && x.s <= t && t < x.e) running = x;
        if (running != null) {
            Info i = new Info();
            i.exam = running;
            i.remain = running.e - t;
            boolean warn = i.remain <= Math.max(0, c.warnMinutes) * 60;
            i.state = warn ? WARNING : RUNNING;
            i.progress = (double) (t - running.s) / (running.e - running.s);
            i.later = laterOf(list, running);
            return i;
        }
        for (Entry x : list) if (next == null && x.s > t) next = x;
        for (Entry x : list) if (x.e <= t) prev = x;

        if (next != null && (prev == null || next.s - t <= Math.max(0, c.nextLeadMinutes) * 60)) {
            Info i = new Info();
            i.state = UPCOMING; i.exam = next;
            i.minutesToStart = (int) Math.ceil((next.s - t) / 60.0);
            i.later = laterOf(list, next);
            return i;
        }
        if (prev != null && (next != null || t - prev.e < Math.max(0, c.endHoldMinutes) * 60)) {
            Info i = new Info();
            i.state = ENDED; i.exam = prev; i.next = next;
            i.later = laterOf(list, prev);
            return i;
        }
        return null;
    }

    /** 倒计时：今天之后最近一天的考试（只看日期，按日历天数算） */
    public static final class Countdown {
        public int days, mo, da, count;
        public Entry first;
    }

    /** 今天没有要显示的考试时，返回“距下一场考试还有几天”；没有则返回 null（与网页版 computeCountdown 一致） */
    public static Countdown countdown(Snapshot now, Settings c) {
        if (!c.examEnabled || !c.showCountdown) return null;
        String best = null;
        for (ExamSession x : c.exams) {
            if (!validFuture(now, x)) continue;
            if (best == null || x.date.compareTo(best) < 0) best = x.date;
        }
        if (best == null) return null;
        Countdown r = new Countdown();
        for (ExamSession x : c.exams) {
            if (!validFuture(now, x) || !best.equals(x.date)) continue;
            int s = ExamRules.parseTime(x.start) * 60, e = ExamRules.parseTime(x.end) * 60;
            r.count++;
            if (r.first == null || s < r.first.s) r.first = new Entry(x.subject.trim(), s, e);
        }
        r.mo = Integer.parseInt(best.substring(5, 7)); r.da = Integer.parseInt(best.substring(8, 10));
        r.days = (int) Math.round((utcDay(best) - utcDay(now.dateKey)) / 86400000.0);
        return r;
    }

    private static boolean validFuture(Snapshot now, ExamSession x) {
        if (x == null || x.date == null || x.date.compareTo(now.dateKey) <= 0 || !ExamRules.isValidDate(x.date)) return false;
        String subject = x.subject == null ? "" : x.subject.trim();
        int s = ExamRules.parseTime(x.start), e = ExamRules.parseTime(x.end);
        return subject.length() > 0 && s >= 0 && e >= 0 && e > s;
    }

    private static long utcDay(String key) {
        java.util.Calendar c = java.util.Calendar.getInstance(java.util.TimeZone.getTimeZone("UTC"));
        c.clear();
        c.set(Integer.parseInt(key.substring(0, 4)), Integer.parseInt(key.substring(5, 7)) - 1, Integer.parseInt(key.substring(8, 10)));
        return c.getTimeInMillis();
    }

    private static List<Entry> laterOf(List<Entry> list, Entry x) {
        List<Entry> r = new ArrayList<Entry>();
        for (Entry y : list) if (y.s >= x.e) r.add(y);
        return r;
    }

    /**
     * 提示音开关：只在“同一场考试从 running 进入 warning”的那一刻返回 true，每场只响一次。
     */
    public static final class ChimeGate {
        private String last = "";
        public boolean shouldChime(Info info, boolean soundEnabled) {
            String key = info == null ? "" : info.key();
            boolean fire = info != null && soundEnabled && WARNING.equals(info.state)
                    && last.equals(RUNNING + "|" + info.exam.subject + "|" + info.exam.s);
            last = key;
            return fire;
        }
    }
}
