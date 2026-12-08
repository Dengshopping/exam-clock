package com.examclock;

/** 一场考试。日期 yyyy-MM-dd，时间 HH:mm（24 小时制）。 */
public final class ExamSession {
    public String date = "";
    public String subject = "";
    public String start = "";
    public String end = "";

    public ExamSession() {}

    public ExamSession(String date, String subject, String start, String end) {
        this.date = date; this.subject = subject; this.start = start; this.end = end;
    }

    public ExamSession copy() { return new ExamSession(date, subject, start, end); }
}
