package com.examclock;

import java.util.Collections;
import java.util.Comparator;
import java.util.Iterator;
import java.util.List;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** 考试场次的输入检查（与界面无关，可在电脑上直接做单元测试）。规则与 Windows 版一致。 */
public final class ExamRules {
    private ExamRules() {}

    /** 可选学科（下拉框内容），也允许手动输入其他名称 */
    public static final String[] SUBJECTS = {
        "语文", "数学", "英语", "物理", "化学", "生物",
        "政治", "历史", "地理", "跨学科", "道德与法治"
    };

    private static final Pattern TIME = Pattern.compile("^(\\d{1,2}):(\\d{2})$");
    private static final Pattern DATE = Pattern.compile("^(\\d{4})-(\\d{2})-(\\d{2})$");

    /** 解析 "H:mm"/"HH:mm"，返回当天的分钟数；格式不对返回 -1。 */
    public static int parseTime(String s) {
        if (s == null) return -1;
        Matcher m = TIME.matcher(s.trim());
        if (!m.matches()) return -1;
        int h = Integer.parseInt(m.group(1)), mi = Integer.parseInt(m.group(2));
        if (h > 23 || mi > 59) return -1;
        return h * 60 + mi;
    }

    /** 日期格式和真实性检查（例如 2026-02-30 不合法）。 */
    public static boolean isValidDate(String s) {
        if (s == null) return false;
        Matcher m = DATE.matcher(s);
        if (!m.matches()) return false;
        int y = Integer.parseInt(m.group(1)), mo = Integer.parseInt(m.group(2)), d = Integer.parseInt(m.group(3));
        if (mo < 1 || mo > 12 || d < 1) return false;
        int[] days = {31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31};
        boolean leap = (y % 4 == 0 && y % 100 != 0) || y % 400 == 0;
        int max = (mo == 2 && leap) ? 29 : days[mo - 1];
        return d <= max;
    }

    public static String describe(ExamSession e) {
        return e.date + " " + e.subject + " " + e.start + "–" + e.end;
    }

    /**
     * 检查一场考试是否合理，以及是否与其他场次冲突。
     * 返回 null 表示没问题，否则返回中文提示。
     * others：已有场次（修改时不要包含它自己）。
     */
    public static String validate(ExamSession c, List<ExamSession> others) {
        String subject = c.subject == null ? "" : c.subject.trim();
        if (subject.length() == 0) return "请选择或输入考试科目。";
        if (subject.length() > 20) return "科目名称太长了，请控制在 20 个字以内。";
        if (!isValidDate(c.date)) return "考试日期格式不正确。";
        int s = parseTime(c.start);
        if (s < 0) return "开始时间格式不正确，应为“时:分”，例如 09:00。";
        int e = parseTime(c.end);
        if (e < 0) return "结束时间格式不正确，应为“时:分”，例如 11:00。";
        if (e == s) return "开始时间和结束时间不能相同。";
        if (e < s) return "结束时间（" + c.end + "）早于开始时间（" + c.start + "），请检查。\n\n本软件不支持跨越午夜的考试。";
        if (e - s < 5) return "考试时长不能少于 5 分钟，请检查开始和结束时间。";

        for (ExamSession o : others) {
            if (!c.date.equals(o.date)) continue;
            int os = parseTime(o.start), oe = parseTime(o.end);
            if (os < 0 || oe < 0) continue;
            // 两个区间 [s,e) 与 [os,oe) 有交集即为重叠；首尾相接（11:00 结束、11:00 开始）允许
            if (s < oe && os < e)
                return "这场考试（" + c.start + "–" + c.end + "）与已有的“" + o.subject + " " + o.start + "–" + o.end + "”时间重叠，请调整时间。";
        }
        return null;
    }

    /** 删除指定日期（yyyy-MM-dd）的全部场次，返回删除数量。 */
    public static int clearDate(List<ExamSession> list, String dateKey) {
        int n = 0;
        for (Iterator<ExamSession> it = list.iterator(); it.hasNext(); ) {
            if (dateKey.equals(it.next().date)) { it.remove(); n++; }
        }
        return n;
    }

    /**
     * 删除日期早于 today（yyyy-MM-dd）的场次，返回删除数量。
     * 只按“日期”判断：今天已考完的场次不删，因为画面还要显示“考试结束”和后续提示。
     * 日期格式不合法的场次保留。
     */
    public static int removeExpired(List<ExamSession> list, String today) {
        int n = 0;
        for (Iterator<ExamSession> it = list.iterator(); it.hasNext(); ) {
            ExamSession e = it.next();
            if (isValidDate(e.date) && e.date.compareTo(today) < 0) { it.remove(); n++; }
        }
        return n;
    }

    /** 按日期、开始时间排序 */
    public static void sort(List<ExamSession> list) {
        Collections.sort(list, new Comparator<ExamSession>() {
            @Override public int compare(ExamSession a, ExamSession b) {
                int c = a.date.compareTo(b.date);
                if (c != 0) return c;
                return Integer.compare(parseTime(a.start), parseTime(b.start));
            }
        });
    }
}
