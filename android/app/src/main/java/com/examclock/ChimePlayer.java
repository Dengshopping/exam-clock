package com.examclock;

import android.media.AudioFormat;
import android.media.AudioManager;
import android.media.AudioTrack;
import android.os.Handler;
import android.os.Looper;

/** 轻柔提示音：两个正弦音（A5 → E5），约 1.6 秒，音量很小。只在用户开启“提示音”时才会播放。 */
final class ChimePlayer {
    private ChimePlayer() {}

    private static final int RATE = 22050;

    static void play() {
        try {
            int n = (int) (RATE * 1.7);
            short[] pcm = new short[n];
            addTone(pcm, 880.0, 0.0);
            addTone(pcm, 659.25, 0.35);
            // 用“通知音量”播放：手机静音时不会响
            final AudioTrack track = new AudioTrack(AudioManager.STREAM_NOTIFICATION, RATE,
                    AudioFormat.CHANNEL_OUT_MONO, AudioFormat.ENCODING_PCM_16BIT, n * 2, AudioTrack.MODE_STATIC);
            track.write(pcm, 0, n);
            track.play();
            new Handler(Looper.getMainLooper()).postDelayed(new Runnable() {
                @Override public void run() { try { track.release(); } catch (Exception ignored) { } }
            }, 2500);
        } catch (Exception ignored) {
            // 没有声音设备等情况下忽略
        }
    }

    private static void addTone(short[] pcm, double freq, double startSec) {
        int s0 = (int) (startSec * RATE);
        for (int i = 0; s0 + i < pcm.length; i++) {
            double t = (double) i / RATE;
            if (t > 1.3) break;
            // 0.04 秒淡入，之后按指数衰减到几乎无声
            double gain = t < 0.04 ? 0.18 * t / 0.04 : 0.18 * Math.pow(0.0001 / 0.18, (t - 0.04) / 1.16);
            double v = Math.sin(2 * Math.PI * freq * t) * gain;
            int sum = pcm[s0 + i] + (int) (v * 32767);
            pcm[s0 + i] = (short) Math.max(-32768, Math.min(32767, sum));
        }
    }
}
