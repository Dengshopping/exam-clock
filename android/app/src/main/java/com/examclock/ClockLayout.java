package com.examclock;

import java.util.ArrayList;
import java.util.List;

/**
 * 时钟画面的排版：根据屏幕大小、设置和当前时间，算出每一段文字/色块应该画在哪里。
 * 这个类不依赖 Android，所以可以在电脑上直接测试，并输出预览图。
 * 版式层级与 Windows 版一致：时间 > 考试科目与剩余时间 > 日期、考试时间段、后续场次。
 */
public final class ClockLayout {
    private ClockLayout() {}

    // =====================================================================
    // 配色（想改颜色就改这里）：格式 0xAARRGGBB
    //   bg 背景  fg 时间数字  fg2 次要文字  fg3 更次要的文字  line 分隔线
    //   track 进度条底色  bar 进度条颜色  accent 强调色（只用于“秒”的数字，电光紫）  glow 秒数的发光色（透明度 ≤ 0.25）
    //   warn 最后几分钟的琥珀色
    // =====================================================================
    public static final class Palette {
        public int bg, fg, fg2, fg3, line, track, bar, accent, glow, warn;
        public static Palette of(String theme) {
            Palette p = new Palette();
            if ("light".equals(theme)) {
                p.bg = 0xFFF6F6F4; p.fg = 0xFF111214; p.fg2 = 0xFF4A4F55; p.fg3 = 0xFF80858C;
                p.line = 0xFFE1E1DD; p.track = 0xFFE3E3DF; p.bar = 0xFF4E6A8F; p.accent = 0xFF7C4DFF; p.glow = 0x2E7C4DFF; p.warn = 0xFFB26F12; // 浅色背景：强调色加深，保证对比度
            } else {
                p.bg = 0xFF0E0F11; p.fg = 0xFFF2F3F5; p.fg2 = 0xFFB4B9C0; p.fg3 = 0xFF7D838B;
                p.line = 0xFF24272B; p.track = 0xFF24272B; p.bar = 0xFF8FA6C4; p.accent = 0xFF9D6BFF; p.glow = 0x389D6BFF; p.warn = 0xFFE3A64B;
            }
            return p;
        }
    }

    public static final int TEXT = 0, RECT = 1;
    public static final int LEFT = 0, CENTER = 1, RIGHT = 2;

    /** 一个绘制元素：文字（x 为对齐点，y 为基线）或矩形（x,y 为左上角） */
    public static final class Item {
        public int kind;
        public String text;
        public float x, y, w, h, size, radius;
        public int color, align;
        public boolean bold;
        public int glow;       // 发光色（ARGB，0 表示没有）
        public boolean fade;   // 数字变化时轻微淡入（秒数）
    }

    public static final class Result {
        public int background;
        public float timeSize;      // 时间数字的字号（像素）
        public float contentTop, contentBottom;
        public final List<Item> items = new ArrayList<Item>();
    }

    // ---- 各部分字号相对“时间字号 t”的比例（想调整比例改这里） ----
    static final float R_HEADER = 0.095f, R_DATE = 0.135f, R_SUBJECT = 0.30f, R_VALUE = 0.30f,
            R_LABEL = 0.095f, R_RANGE = 0.125f, R_NEXT = 0.125f, R_AMPM = 0.16f;

    public static Result build(int W, int H, Snapshot now, Settings st, ExamLogic.Info info, TextMeasurer m) {
        Palette pal = Palette.of(st.theme);
        Result res = new Result();
        res.background = pal.bg;
        float minDim = Math.min(W, H);

        // 等宽数字：每个数字占同样宽的格子，秒数跳动时不左右晃动
        float dig = 0;
        for (char c = '0'; c <= '9'; c++) dig = Math.max(dig, m.width(String.valueOf(c), 100, false));
        dig /= 100f;
        float colon = m.width(":", 100, false) / 100f;
        String ampm = now.h < 12 ? "上午" : "下午";
        float ampmUnit = st.hour12 ? (m.width("下午", 100, false) / 100f) * R_AMPM + 0.5f * R_AMPM : 0;
        float rowUnits = ampmUnit + 4 * dig + colon + (st.showSeconds ? 2 * dig + colon : 0);

        String header = info != null ? Fmt.header(st) : "";
        boolean hasHeader = header.length() > 0;

        // 先按宽度定字号，再按高度检查，放不下就缩小
        float t = (0.88f * W / rowUnits) * (float) st.fontScale;
        t = Math.min(t, 0.96f * W / rowUnits);
        float limit = H * (hasHeader ? 0.70f : 0.82f);
        float total = 0;
        for (int i = 0; i < 12; i++) {
            res.items.clear();
            total = place(res, W, H, t, minDim, dig, colon, ampm, ampmUnit, now, st, info, pal, m, header);
            if (total <= limit || t <= 16) break;
            t = Math.max(16, t * limit / total * 0.99f);
        }
        res.timeSize = t;

        // 垂直位置由设置决定（0 最靠上 … 100 最靠下，默认 40 略偏上）；有顶部标题时让开标题下方，且不超出屏幕底部
        float top = (H - total) * st.verticalPos / 100f;
        float headerSize = Math.max(R_HEADER * t, 0.032f * minDim);
        if (hasHeader) top = Math.max(top, 0.075f * H + headerSize * 2.6f);
        top = Math.max(0, Math.min(top, 0.96f * H - total));
        res.contentTop = top;
        for (Item it : res.items) it.y += top;
        res.contentBottom = top + total;

        if (hasHeader) {
            float avail = 0.92f * W;
            String h = fit(m, header, headerSize, false, avail);
            res.items.add(text(h, W / 2f, 0.075f * H + headerSize, headerSize, pal.fg3, false, CENTER));
        }
        return res;
    }

    /** 排版并返回内容总高度（y 从 0 开始，稍后整体平移） */
    private static float place(Result res, int W, int H, float t, float minDim, float dig, float colon,
                               String ampm, float ampmUnit, Snapshot now, Settings st, ExamLogic.Info info,
                               Palette pal, TextMeasurer m, String header) {
        List<Item> out = res.items;
        float y = 0;

        // ---------- 时间 ----------
        String hh = st.hour12 ? String.valueOf(now.h % 12 == 0 ? 12 : now.h % 12) : Fmt.pad(now.h);
        String mm = Fmt.pad(now.mi), ss = Fmt.pad(now.s);
        float ampmW = st.hour12 ? ampmUnit * t : 0;
        float hhW = hh.length() * dig * t;
        float rowW = ampmW + hhW + colon * t + 2 * dig * t + (st.showSeconds ? colon * t + 2 * dig * t : 0);
        float x = (W - rowW) / 2f;
        float base = y + 0.76f * t;
        if (st.hour12) {
            float as = R_AMPM * t;
            out.add(text(ampm, x, base, as, pal.fg3, false, LEFT));
            x += ampmW;
        }
        x = cells(out, hh, x, base, t, dig, colon, pal.fg);
        x = colonAt(out, x, base, t, colon, pal.fg);
        x = cells(out, mm, x, base, t, dig, colon, pal.fg);
        if (st.showSeconds) {
            x = colonAt(out, x, base, t, colon, pal.fg);
            int from = out.size();
            cells(out, ss, x, base, t, dig, colon, pal.accent); // 冒号保持主色，只有秒的数字用强调色
            for (int i = from; i < out.size(); i++) { out.get(i).glow = pal.glow; out.get(i).fade = true; }
        }
        y = base + 0.06f * t;

        // ---------- 日期 ----------
        float dateSize = Math.max(R_DATE * t, 0.042f * minDim);
        y += 0.22f * t;
        out.add(text(now.dateText(), W / 2f, y + dateSize * 0.95f, dateSize, pal.fg3, false, CENTER));
        y += dateSize * 1.2f;

        if (info == null) {
            // 没有考试信息：有未来的考试就在日期下面显示倒计时
            String cd = Fmt.countdownLine(ExamLogic.countdown(now, st));
            if (cd.length() > 0) {
                float cs = Math.max(R_NEXT * t, 0.038f * minDim);
                y += 0.20f * t;
                out.add(text(fit(m, cd, cs, false, 0.92f * W), W / 2f, y + cs * 0.98f, cs, pal.fg2, false, CENTER));
                y += cs * 1.2f;
            }
            return y;
        }

        // ---------- 考试信息 ----------
        float bw = Math.min(0.92f * W, 4.4f * t);
        float x0 = (W - bw) / 2f, x1 = x0 + bw;
        y += 0.22f * t;
        float lineH = Math.max(1f, 0.006f * t);
        out.add(rect(x0, y, bw, lineH, pal.line, 0));
        y += lineH + 0.17f * t;
        float rowTop = y;

        float subSize = R_SUBJECT * t, valSize = R_VALUE * t;
        float rangeSize = Math.max(R_RANGE * t, 0.04f * minDim);
        float labelSize = Math.max(R_LABEL * t, 0.032f * minDim);
        boolean warn = ExamLogic.WARNING.equals(info.state);

        // 右侧：标签 + 剩余时间 / 距开考 / 考试结束
        String label; int valColor = pal.fg;
        if (ExamLogic.UPCOMING.equals(info.state)) { label = "距开考"; valColor = pal.fg2; }
        else if (ExamLogic.ENDED.equals(info.state)) { label = ""; valColor = pal.fg2; }
        else { label = "剩余时间"; valColor = warn ? pal.warn : pal.fg; }

        float valW;
        List<Seg> segs = new ArrayList<Seg>();
        if (ExamLogic.UPCOMING.equals(info.state)) {
            String[] p = Fmt.minutesParts(info.minutesToStart);
            for (int i = 0; i < p.length; i++) {
                boolean unit = i % 2 == 1;
                segs.add(new Seg(p[i], unit ? valSize * 0.5f : valSize, unit ? pal.fg3 : valColor, false));
                if (unit && i < p.length - 1) segs.add(new Seg(" ", valSize * 0.35f, pal.fg3, false));
            }
        } else if (ExamLogic.ENDED.equals(info.state)) {
            segs.add(new Seg("考试结束", valSize, valColor, false));
        } else {
            segs.add(new Seg(Fmt.hms(info.remain), valSize, valColor, true));
        }
        valW = 0;
        for (Seg g : segs) valW += segWidth(m, g.text, g.size, g.tabular, dig, colon);

        // 左侧：科目 + 时间段（宽度不够时先缩小字号，再省略）
        float leftMax = Math.max(0.2f * bw, bw - valW - 0.2f * t);
        float s2 = subSize;
        String subject = info.exam.subject;
        while (s2 > subSize * 0.6f && m.width(subject, s2, true) > leftMax) s2 *= 0.94f;
        subject = fit(m, subject, s2, true, leftMax);
        String range = Fmt.hm(info.exam.s) + " – " + Fmt.hm(info.exam.e);

        float leftH = subSize * 1.1f + 0.05f * t + rangeSize * 1.2f;
        float rightH = (label.length() > 0 ? labelSize * 1.15f + 0.03f * t : 0) + valSize * 1.1f;
        float rowH = Math.max(leftH, rightH);

        out.add(text(subject, x0, rowTop + (subSize * 1.1f) * 0.86f, s2, pal.fg, true, LEFT));
        float rangeTop = rowTop + subSize * 1.1f + 0.05f * t;
        out.add(text(range, x0, rangeTop + rangeSize * 0.98f, rangeSize, pal.fg3, false, LEFT));

        float rTop = rowTop + rowH - rightH;
        if (label.length() > 0) {
            out.add(text(label, x1, rTop + labelSize * 0.95f, labelSize, warn ? pal.warn : pal.fg3, false, RIGHT));
            rTop += labelSize * 1.15f + 0.03f * t;
        }
        float vx = x1 - valW;
        float vBase = rTop + valSize * 0.95f;
        for (Seg g : segs) {
            if (g.tabular) vx = cells(out, g.text, vx, vBase, g.size, dig, colon, g.color);
            else { out.add(text(g.text, vx, vBase, g.size, g.color, false, LEFT)); vx += m.width(g.text, g.size, false); }
        }
        y = rowTop + rowH;

        // 进度条（考试中 / 最后 N 分钟）
        if (ExamLogic.RUNNING.equals(info.state) || warn) {
            y += 0.12f * t;
            float bh = Math.max(3f, 0.018f * t);
            out.add(rect(x0, y, bw, bh, pal.track, bh / 2));
            float fw = (float) (bw * Math.max(0, Math.min(1, info.progress)));
            if (fw >= 1) out.add(rect(x0, y, fw, bh, warn ? pal.warn : pal.bar, bh / 2));
            y += bh;
        }

        // 底部小字：后续场次
        String next = Fmt.nextLine(st, info);
        if (next.length() > 0) {
            float ns = Math.max(R_NEXT * t, 0.036f * minDim);
            y += 0.09f * t;
            out.add(text(fit(m, next, ns, false, bw), x0, y + ns * 0.98f, ns, pal.fg3, false, LEFT));
            y += ns * 1.2f;
        }
        return y;
    }

    /** 右侧数值的一段文字（数字用大号，单位用小号） */
    private static final class Seg {
        final String text; final float size; final int color; final boolean tabular;
        Seg(String text, float size, int color, boolean tabular) { this.text = text; this.size = size; this.color = color; this.tabular = tabular; }
    }

    // ---------- 工具 ----------
    private static float segWidth(TextMeasurer m, String s, float size, boolean tab, float dig, float colon) {
        if (!tab) return m.width(s, size, false);
        float w = 0;
        for (int i = 0; i < s.length(); i++) w += s.charAt(i) == ':' ? colon * size : dig * size;
        return w;
    }

    /** 逐个数字放进等宽格子里（冒号用自己的宽度），返回结束位置。size 是这段文字的字号 */
    private static float cells(List<Item> out, String s, float x, float base, float size, float dig, float colon, int color) {
        for (int i = 0; i < s.length(); i++) {
            char c = s.charAt(i);
            if (c == ':') {
                out.add(text(":", x + colon * size / 2f, base - 0.04f * size, size, color, false, CENTER));
                x += colon * size;
            } else {
                out.add(text(String.valueOf(c), x + dig * size / 2f, base, size, color, false, CENTER));
                x += dig * size;
            }
        }
        return x;
    }

    private static float colonAt(List<Item> out, float x, float base, float t, float colon, int color) {
        out.add(text(":", x + colon * t / 2f, base - 0.06f * t, t, color, false, CENTER));
        return x + colon * t;
    }

    private static String fit(TextMeasurer m, String s, float size, boolean bold, float max) {
        if (m.width(s, size, bold) <= max) return s;
        while (s.length() > 1 && m.width(s + "…", size, bold) > max) s = s.substring(0, s.length() - 1);
        return s + "…";
    }

    private static Item text(String s, float x, float y, float size, int color, boolean bold, int align) {
        Item i = new Item();
        i.kind = TEXT; i.text = s; i.x = x; i.y = y; i.size = size; i.color = color; i.bold = bold; i.align = align;
        return i;
    }

    private static Item rect(float x, float y, float w, float h, int color, float radius) {
        Item i = new Item();
        i.kind = RECT; i.x = x; i.y = y; i.w = w; i.h = h; i.color = color; i.radius = radius;
        return i;
    }
}
