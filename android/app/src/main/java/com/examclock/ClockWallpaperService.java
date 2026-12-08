package com.examclock;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.graphics.Canvas;
import android.os.Handler;
import android.os.Looper;
import android.service.wallpaper.WallpaperService;
import android.view.SurfaceHolder;
import java.util.TimeZone;

/**
 * 动态壁纸：把时钟（含考试信息）画在手机桌面和锁屏的背景上。
 *
 * - 壁纸由系统托管：不占通知栏、不出现在最近任务里，不影响桌面图标、桌面操作和任何应用。
 * - 只在壁纸可见时每秒刷新一次（对齐系统整秒）；屏幕关闭或被应用遮住时立即停止，不耗电。
 * - 每一帧都重新读取系统时间；系统时间/时区被修改、日期变化时立即刷新。
 */
public class ClockWallpaperService extends WallpaperService {

    @Override public Engine onCreateEngine() { return new ClockEngine(); }

    private final class ClockEngine extends Engine {
        private final Handler handler = new Handler(Looper.getMainLooper());
        private final ClockPainter painter = new ClockPainter();
        private final ExamLogic.ChimeGate gate = new ExamLogic.ChimeGate();
        private Settings settings;
        private boolean visible;
        private int width, height;

        private final Runnable ticker = new Runnable() {
            @Override public void run() {
                drawFrame();
                handler.postDelayed(fade, 50); handler.postDelayed(fade, 100); handler.postDelayed(fade, 155); // 秒数淡入的中间帧
                scheduleNext();
            }
        };
        private final Runnable fade = new Runnable() { @Override public void run() { if (visible) drawFrame(); } };

        // 保存设置后（设置页在同一个进程里）立即重新读取并重画
        private final SharedPreferences.OnSharedPreferenceChangeListener prefListener =
                new SharedPreferences.OnSharedPreferenceChangeListener() {
                    @Override public void onSharedPreferenceChanged(SharedPreferences p, String key) {
                        settings = SettingsStore.load(getApplicationContext());
                        if (visible) drawFrame();
                    }
                };

        // 系统时间 / 时区 / 日期变化
        private final BroadcastReceiver timeReceiver = new BroadcastReceiver() {
            @Override public void onReceive(Context c, Intent i) {
                String a = i.getAction();
                if (Intent.ACTION_TIMEZONE_CHANGED.equals(a)) TimeZone.setDefault(null); // 清除时区缓存
                if (Intent.ACTION_DATE_CHANGED.equals(a) || Intent.ACTION_TIME_CHANGED.equals(a)) {
                    if (SettingsStore.purgeExpired(getApplicationContext())) settings = SettingsStore.load(getApplicationContext());
                }
                if (visible) { drawFrame(); scheduleNext(); }
            }
        };

        @Override public void onCreate(SurfaceHolder holder) {
            super.onCreate(holder);
            setTouchEventsEnabled(false); // 触摸交给桌面，壁纸不处理
            settings = SettingsStore.load(getApplicationContext());
            SettingsStore.prefs(getApplicationContext()).registerOnSharedPreferenceChangeListener(prefListener);
            IntentFilter f = new IntentFilter();
            f.addAction(Intent.ACTION_TIME_CHANGED);
            f.addAction(Intent.ACTION_TIMEZONE_CHANGED);
            f.addAction(Intent.ACTION_DATE_CHANGED);
            registerReceiver(timeReceiver, f);
        }

        @Override public void onDestroy() {
            handler.removeCallbacks(ticker); handler.removeCallbacks(fade);
            SettingsStore.prefs(getApplicationContext()).unregisterOnSharedPreferenceChangeListener(prefListener);
            try { unregisterReceiver(timeReceiver); } catch (Exception ignored) { }
            super.onDestroy();
        }

        @Override public void onVisibilityChanged(boolean v) {
            visible = v;
            handler.removeCallbacks(ticker); handler.removeCallbacks(fade);
            if (v) {
                // 重新可见（亮屏、回到桌面）：先清理过期场次，再立即按当前系统时间重画
                SettingsStore.purgeExpired(getApplicationContext());
                settings = SettingsStore.load(getApplicationContext());
                drawFrame();
                scheduleNext();
            }
            // 不可见（屏幕关闭或被应用遮住）：停止刷新，不耗电
        }

        @Override public void onSurfaceChanged(SurfaceHolder holder, int format, int w, int h) {
            super.onSurfaceChanged(holder, format, w, h);
            width = w; height = h; // 分辨率变化、屏幕旋转都会走到这里
            if (visible) drawFrame();
        }

        @Override public void onSurfaceDestroyed(SurfaceHolder holder) {
            visible = false;
            handler.removeCallbacks(ticker); handler.removeCallbacks(fade);
            super.onSurfaceDestroyed(holder);
        }

        private void scheduleNext() {
            handler.removeCallbacks(ticker);
            if (!visible) return;
            long ms = System.currentTimeMillis() % 1000;
            handler.postDelayed(ticker, 1000 - ms + 8); // 对齐系统整秒
        }

        private void drawFrame() {
            if (width <= 0 || height <= 0) return;
            SurfaceHolder holder = getSurfaceHolder();
            Canvas c = null;
            try {
                c = holder.lockCanvas();
                if (c == null) return;
                ExamLogic.Info info = painter.draw(c, width, height, settings);
                if (gate.shouldChime(info, settings.sound)) ChimePlayer.play();
            } catch (Exception ignored) {
                // 画面绘制失败时保持上一帧，不崩溃
            } finally {
                if (c != null) {
                    try { holder.unlockCanvasAndPost(c); } catch (Exception ignored) { }
                }
            }
        }
    }
}
