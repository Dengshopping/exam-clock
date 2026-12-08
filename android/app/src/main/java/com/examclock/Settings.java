package com.examclock;

import java.util.ArrayList;
import java.util.List;
import org.json.JSONArray;
import org.json.JSONObject;

/** 全部设置，以 JSON 文本保存在本机。新增字段请给默认值，旧数据也能正常读取。 */
public final class Settings {
    // ---------- 外观 ----------
    public String theme = "dark";        // dark 深色 / light 浅色
    public boolean hour12 = false;       // true = 12 小时制
    public boolean showSeconds = true;
    public double fontScale = 1.0;       // 字号缩放 0.7 ~ 1.3
    public int verticalPos = 40;         // 内容的垂直位置：0 最靠上，100 最靠下（手机桌面图标会盖在壁纸上，可以挪开）

    // ---------- 考试 ----------
    public boolean examEnabled = true;
    public String examTitle = "";
    public String roomNo = "";
    public int warnMinutes = 15;         // 最后 N 分钟变琥珀色
    public boolean sound = false;        // 进入提醒时播放一次提示音（默认关闭）
    public int nextLeadMinutes = 30;     // 两场之间：距下一场开考不足 N 分钟时改显示“距开考”
    public int endHoldMinutes = 30;      // 当天最后一场结束后，“考试结束”继续显示 N 分钟
    public boolean showCountdown = true; // 今天没有考试时显示“距下一场考试还有 N 天”
    public boolean showUpcoming = true;  // 底部用小字列出今天后续的场次
    public boolean autoDeleteExpired = false; // 自动删除日期早于今天的场次
    public List<ExamSession> exams = new ArrayList<ExamSession>();

    public Settings copy() {
        Settings c = fromJson(toJson());
        return c;
    }

    /** 把不合理的数值拉回合理范围 */
    public void normalize() {
        theme = "light".equals(theme) ? "light" : "dark";
        if (Double.isNaN(fontScale) || Double.isInfinite(fontScale)) fontScale = 1.0;
        fontScale = Math.max(0.7, Math.min(1.3, fontScale));
        verticalPos = Math.max(0, Math.min(100, verticalPos));
        warnMinutes = Math.max(0, Math.min(120, warnMinutes));
        nextLeadMinutes = Math.max(0, Math.min(600, nextLeadMinutes));
        endHoldMinutes = Math.max(0, Math.min(600, endHoldMinutes));
        if (examTitle == null) examTitle = "";
        if (roomNo == null) roomNo = "";
        if (exams == null) exams = new ArrayList<ExamSession>();
        for (int i = exams.size() - 1; i >= 0; i--) {
            ExamSession e = exams.get(i);
            if (e == null) { exams.remove(i); continue; }
            if (e.date == null) e.date = "";
            e.subject = e.subject == null ? "" : e.subject.trim();
            if (e.start == null) e.start = "";
            if (e.end == null) e.end = "";
        }
    }

    public String toJson() {
        try {
            JSONObject o = new JSONObject();
            o.put("theme", theme);
            o.put("hour12", hour12);
            o.put("showSeconds", showSeconds);
            o.put("fontScale", fontScale);
            o.put("verticalPos", verticalPos);
            o.put("examEnabled", examEnabled);
            o.put("examTitle", examTitle);
            o.put("roomNo", roomNo);
            o.put("warnMinutes", warnMinutes);
            o.put("sound", sound);
            o.put("nextLeadMinutes", nextLeadMinutes);
            o.put("endHoldMinutes", endHoldMinutes);
            o.put("showUpcoming", showUpcoming);
            o.put("showCountdown", showCountdown);
            o.put("autoDeleteExpired", autoDeleteExpired);
            JSONArray arr = new JSONArray();
            for (ExamSession e : exams) {
                JSONObject j = new JSONObject();
                j.put("date", e.date); j.put("subject", e.subject); j.put("start", e.start); j.put("end", e.end);
                arr.put(j);
            }
            o.put("exams", arr);
            return o.toString();
        } catch (Exception ex) {
            throw new RuntimeException(ex);
        }
    }

    /** 解析失败（文件损坏）时返回默认设置，保证程序能启动。 */
    public static Settings fromJson(String json) {
        Settings s = new Settings();
        if (json != null && json.length() > 0) {
            try {
                JSONObject o = new JSONObject(json);
                s.theme = o.optString("theme", s.theme);
                s.hour12 = o.optBoolean("hour12", s.hour12);
                s.showSeconds = o.optBoolean("showSeconds", s.showSeconds);
                s.fontScale = o.optDouble("fontScale", s.fontScale);
                s.verticalPos = o.optInt("verticalPos", s.verticalPos);
                s.examEnabled = o.optBoolean("examEnabled", s.examEnabled);
                s.examTitle = o.optString("examTitle", s.examTitle);
                s.roomNo = o.optString("roomNo", s.roomNo);
                s.warnMinutes = o.optInt("warnMinutes", s.warnMinutes);
                s.sound = o.optBoolean("sound", s.sound);
                s.nextLeadMinutes = o.optInt("nextLeadMinutes", s.nextLeadMinutes);
                s.endHoldMinutes = o.optInt("endHoldMinutes", s.endHoldMinutes);
                s.showUpcoming = o.optBoolean("showUpcoming", s.showUpcoming);
                s.showCountdown = o.optBoolean("showCountdown", s.showCountdown);
                s.autoDeleteExpired = o.optBoolean("autoDeleteExpired", s.autoDeleteExpired);
                JSONArray arr = o.optJSONArray("exams");
                if (arr != null) {
                    for (int i = 0; i < arr.length(); i++) {
                        JSONObject j = arr.optJSONObject(i);
                        if (j == null) continue;
                        s.exams.add(new ExamSession(j.optString("date", ""), j.optString("subject", ""),
                                j.optString("start", ""), j.optString("end", "")));
                    }
                }
            } catch (Exception ex) {
                s = new Settings();
            }
        }
        s.normalize();
        return s;
    }
}
