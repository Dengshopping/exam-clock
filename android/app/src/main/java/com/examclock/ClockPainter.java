package com.examclock;

import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.RectF;
import android.graphics.Typeface;

/** 把 ClockLayout 算好的排版画到 Canvas 上，同时负责测量文字宽度。只在主线程使用。 */
final class ClockPainter implements TextMeasurer {
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.SUBPIXEL_TEXT_FLAG);
    static final int FADE_MS = 150;
    private final RectF rect = new RectF();
    // 数字和中文都用系统自带的现代无衬线字体（Roboto / Noto Sans CJK）
    private final Typeface regular = Typeface.create("sans-serif", Typeface.NORMAL);
    private final Typeface bold = Typeface.create("sans-serif-medium", Typeface.BOLD);

    @Override public float width(String text, float size, boolean isBold) {
        paint.setTypeface(isBold ? bold : regular);
        paint.setTextSize(size);
        return paint.measureText(text);
    }

    /** 读取当前系统时间并绘制，返回当前的考试状态（用于提示音判断） */
    ExamLogic.Info draw(Canvas c, int w, int h, Settings st) {
        Snapshot now = Snapshot.now(); // 每一帧都重新读取系统时间，绝不自己累加秒数
        ExamLogic.Info info = ExamLogic.compute(now, st);
        ClockLayout.Result r = ClockLayout.build(w, h, now, st, info, this);
        c.drawColor(r.background);
        long ms = System.currentTimeMillis() % 1000; // 秒数淡入：整秒后 150ms 内从 35% 渐变到 100%
        float fade = ms >= FADE_MS ? 1f : 0.35f + 0.65f * ms / FADE_MS;
        for (ClockLayout.Item it : r.items) {
            int color = it.color;
            if (it.fade && fade < 1f) color = (color & 0x00FFFFFF) | (Math.round(255 * fade) << 24);
            paint.setColor(color);
            if (it.kind == ClockLayout.RECT) {
                rect.set(it.x, it.y, it.x + it.w, it.y + it.h);
                if (it.radius > 0) c.drawRoundRect(rect, it.radius, it.radius, paint);
                else c.drawRect(rect, paint);
            } else {
                paint.setTypeface(it.bold ? bold : regular);
                paint.setTextSize(it.size);
                paint.setTextAlign(it.align == ClockLayout.CENTER ? Paint.Align.CENTER
                        : it.align == ClockLayout.RIGHT ? Paint.Align.RIGHT : Paint.Align.LEFT);
                if (it.glow != 0) {
                    int g = it.glow;
                    if (it.fade && fade < 1f) g = (g & 0x00FFFFFF) | (Math.round((g >>> 24) * fade) << 24);
                    paint.setShadowLayer(it.size * 0.28f, 0, 0, g);
                }
                c.drawText(it.text, it.x, it.y, paint);
                if (it.glow != 0) paint.clearShadowLayer();
            }
        }
        return info;
    }
}
