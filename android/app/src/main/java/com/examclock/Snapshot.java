package com.examclock;

import java.util.Calendar;
import java.util.TimeZone;

/**
 * 某一时刻的“本地墙上时间”。每次刷新都重新读取系统时间生成一个，绝不自己累加秒数。
 */
public final class Snapshot {
    public int y, mo, d, h, mi, s, wd; // wd: 0=星期日 … 6=星期六
    public String dateKey;             // yyyy-MM-dd
    public int secOfDay;               // 当天已过的秒数

    public static Snapshot at(long millis, TimeZone tz) {
        Calendar c = Calendar.getInstance(tz);
        c.setTimeInMillis(millis);
        Snapshot n = new Snapshot();
        n.y = c.get(Calendar.YEAR); n.mo = c.get(Calendar.MONTH) + 1; n.d = c.get(Calendar.DAY_OF_MONTH);
        n.h = c.get(Calendar.HOUR_OF_DAY); n.mi = c.get(Calendar.MINUTE); n.s = c.get(Calendar.SECOND);
        n.wd = c.get(Calendar.DAY_OF_WEEK) - 1;
        n.fill();
        return n;
    }

    /** 以当前系统时间生成（使用系统当前时区） */
    public static Snapshot now() {
        return at(System.currentTimeMillis(), TimeZone.getDefault());
    }

    /** 测试用：直接指定日期和当天秒数 */
    public static Snapshot of(String dateKey, int secOfDay) {
        Snapshot n = new Snapshot();
        n.y = Integer.parseInt(dateKey.substring(0, 4));
        n.mo = Integer.parseInt(dateKey.substring(5, 7));
        n.d = Integer.parseInt(dateKey.substring(8, 10));
        n.h = secOfDay / 3600; n.mi = secOfDay % 3600 / 60; n.s = secOfDay % 60;
        Calendar c = Calendar.getInstance(TimeZone.getTimeZone("UTC"));
        c.clear(); c.set(n.y, n.mo - 1, n.d);
        n.wd = c.get(Calendar.DAY_OF_WEEK) - 1;
        n.fill();
        return n;
    }

    private void fill() {
        dateKey = String.format("%04d-%02d-%02d", y, mo, d);
        secOfDay = h * 3600 + mi * 60 + s;
    }

    private static final String[] WEEK = {"星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六"};

    /** 如 2026年12月7日 星期一 */
    public String dateText() {
        return y + "年" + mo + "月" + d + "日 " + WEEK[wd];
    }
}
