package com.examclock;

/** 时间文字格式化（与网页版一致） */
public final class Fmt {
    private Fmt() {}

    public static String pad(int n) { return n < 10 ? "0" + n : String.valueOf(n); }

    /** 09:00 */
    public static String hm(int sec) { return pad(sec / 3600) + ":" + pad(sec % 3600 / 60); }

    /** 1:18:33 （小时不补零） */
    public static String hms(int sec) {
        sec = Math.max(0, sec);
        return (sec / 3600) + ":" + pad(sec % 3600 / 60) + ":" + pad(sec % 60);
    }

    /** 距开考：返回 {数字, 单位, 数字, 单位…} 交替的片段，如 {"1","小时","25","分钟"} */
    public static String[] minutesParts(int min) {
        if (min < 60) return new String[] {String.valueOf(min), "分钟"};
        int h = min / 60, m = min % 60;
        if (m == 0) return new String[] {String.valueOf(h), "小时"};
        return new String[] {String.valueOf(h), "小时", String.valueOf(m), "分钟"};
    }

    /** 顶部标题：考试名称 · 第 N 考场（都不填返回空串） */
    public static String header(Settings st) {
        String title = st.examTitle.trim(), room = st.roomNo.trim();
        String roomText = room.length() == 0 ? "" : (room.matches("\\d+") ? "第 " + room + " 考场" : room);
        if (title.length() > 0 && roomText.length() > 0) return title + "  ·  " + roomText;
        return title.length() > 0 ? title : roomText;
    }

    /** 倒计时一行文字；没有则返回空串 */
    public static String countdownLine(ExamLogic.Countdown cd) {
        if (cd == null) return "";
        String subj = cd.first.subject + (cd.count > 1 ? " 等 " + cd.count + " 场" : "");
        if (cd.days == 1) return "明天考试：" + subj + " " + hm(cd.first.s) + "–" + hm(cd.first.e);
        return "距 " + subj + " 考试还有 " + cd.days + " 天 · " + cd.mo + "月" + cd.da + "日";
    }

    /** 底部小字：后续场次（最多列 4 场）；关闭选项时只在“考试结束”提示下一场 */
    public static String nextLine(Settings st, ExamLogic.Info info) {
        if (st.showUpcoming) {
            if (info.later.isEmpty()) return "";
            final int MAX = 4;
            StringBuilder sb = new StringBuilder("后续：");
            for (int i = 0; i < info.later.size() && i < MAX; i++) {
                ExamLogic.Entry x = info.later.get(i);
                if (i > 0) sb.append(" · ");
                sb.append(x.subject).append(' ').append(hm(x.s)).append('–').append(hm(x.e));
            }
            if (info.later.size() > MAX) sb.append(" · … 另 ").append(info.later.size() - MAX).append(" 场");
            return sb.toString();
        }
        if (ExamLogic.ENDED.equals(info.state) && info.next != null) {
            ExamLogic.Entry x = info.next;
            return "下一场  " + x.subject + "  " + hm(x.s) + " – " + hm(x.e);
        }
        return "";
    }
}
