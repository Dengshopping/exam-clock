package com.examclock;

import android.content.Context;
import android.graphics.Canvas;
import android.view.View;

/** 时钟画面控件：设置页的预览和“全屏时钟”都用它。每秒对齐系统整秒刷新一次，不可见时停止。 */
final class ClockView extends View {
    private final ClockPainter painter = new ClockPainter();
    private final ExamLogic.ChimeGate gate = new ExamLogic.ChimeGate();
    private Settings settings;
    private boolean playChime;
    private boolean ticking;

    private final Runnable tick = new Runnable() {
        @Override public void run() {
            if (!ticking) return;
            invalidate();
            postDelayed(fadeFrame, 50); postDelayed(fadeFrame, 100); postDelayed(fadeFrame, 155); // 秒数淡入的中间帧
            schedule();
        }
    };
    private final Runnable fadeFrame = new Runnable() { @Override public void run() { if (ticking) invalidate(); } };

    ClockView(Context c) {
        super(c);
        settings = SettingsStore.load(c);
    }

    void setPlayChime(boolean v) { playChime = v; }

    void setSettings(Settings s) { settings = s; invalidate(); }

    void reload() { settings = SettingsStore.load(getContext()); invalidate(); }

    @Override protected void onDraw(Canvas canvas) {
        ExamLogic.Info info = painter.draw(canvas, getWidth(), getHeight(), settings);
        if (playChime && gate.shouldChime(info, settings.sound)) ChimePlayer.play();
    }

    private void schedule() {
        long ms = System.currentTimeMillis() % 1000;
        postDelayed(tick, 1000 - ms + 8); // 对齐到系统整秒（+8ms 余量）
    }

    private void start() {
        if (ticking) return;
        ticking = true;
        invalidate();
        schedule();
    }

    private void stop() {
        ticking = false;
        removeCallbacks(tick); removeCallbacks(fadeFrame);
    }

    @Override protected void onAttachedToWindow() { super.onAttachedToWindow(); if (getWindowVisibility() == VISIBLE) start(); }
    @Override protected void onDetachedFromWindow() { stop(); super.onDetachedFromWindow(); }
    @Override protected void onWindowVisibilityChanged(int v) { super.onWindowVisibilityChanged(v); if (v == VISIBLE) start(); else stop(); }
}
