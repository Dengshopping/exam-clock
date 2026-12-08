package com.examclock;

/** 文字宽度测量。手机上用 Paint 实现，电脑上的测试用 Java2D 实现。 */
public interface TextMeasurer {
    float width(String text, float size, boolean bold);
}
