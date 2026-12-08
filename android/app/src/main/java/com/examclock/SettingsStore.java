package com.examclock;

import android.content.Context;
import android.content.SharedPreferences;

/** 设置的保存与读取（保存在本应用的私有存储里，下次打开自动恢复） */
final class SettingsStore {
    private SettingsStore() {}

    static final String PREFS = "examclock";
    static final String KEY = "settings";

    static SharedPreferences prefs(Context c) {
        return c.getApplicationContext().getSharedPreferences(PREFS, Context.MODE_PRIVATE);
    }

    static Settings load(Context c) {
        return Settings.fromJson(prefs(c).getString(KEY, null));
    }

    static void save(Context c, Settings s) {
        s.normalize();
        prefs(c).edit().putString(KEY, s.toJson()).apply();
    }

    /** “自动删除过期场次”：删除日期早于今天的场次。静默进行，不弹任何提示。返回是否有删除。 */
    static boolean purgeExpired(Context c) {
        Settings s = load(c);
        if (!s.autoDeleteExpired) return false;
        int n = ExamRules.removeExpired(s.exams, Snapshot.now().dateKey);
        if (n > 0) save(c, s);
        return n > 0;
    }
}
