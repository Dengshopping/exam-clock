import com.examclock.*;
import java.awt.*;
import java.awt.font.FontRenderContext;
import java.awt.geom.RoundRectangle2D;
import java.awt.image.BufferedImage;
import java.io.File;
import java.util.*;
import javax.imageio.ImageIO;

/** 用 Java2D 把 ClockLayout 的排版结果画成 PNG，用来在电脑上检查手机画面的版式（字体与手机不同，仅供版式参考）。 */
public class Render {
    static final String FAMILY = pickFamily();
    static String pickFamily() {
        Set<String> names = new HashSet<String>(Arrays.asList(GraphicsEnvironment.getLocalGraphicsEnvironment().getAvailableFontFamilyNames()));
        for (String n : new String[] {"Noto Sans CJK SC", "WenQuanYi Zen Hei", "Dialog"}) if (names.contains(n)) return n;
        return "Dialog";
    }

    public static class M implements TextMeasurer {
        final FontRenderContext frc = new FontRenderContext(null, true, true);
        public float width(String s, float size, boolean bold) {
            Font f = new Font(FAMILY, bold ? Font.BOLD : Font.PLAIN, 1).deriveFont(size);
            return (float) f.getStringBounds(s, frc).getWidth();
        }
    }

    public static BufferedImage render(int W, int H, Snapshot now, Settings st) {
        ExamLogic.Info info = ExamLogic.compute(now, st);
        ClockLayout.Result r = ClockLayout.build(W, H, now, st, info, new M());
        BufferedImage img = new BufferedImage(W, H, BufferedImage.TYPE_INT_RGB);
        Graphics2D g = img.createGraphics();
        g.setRenderingHint(RenderingHints.KEY_ANTIALIASING, RenderingHints.VALUE_ANTIALIAS_ON);
        g.setRenderingHint(RenderingHints.KEY_TEXT_ANTIALIASING, RenderingHints.VALUE_TEXT_ANTIALIAS_ON);
        g.setRenderingHint(RenderingHints.KEY_FRACTIONALMETRICS, RenderingHints.VALUE_FRACTIONALMETRICS_ON);
        g.setColor(new Color(r.background)); g.fillRect(0, 0, W, H);
        for (ClockLayout.Item it : r.items) {
            g.setColor(new Color(it.color, true));
            if (it.kind == ClockLayout.RECT) {
                g.fill(new RoundRectangle2D.Float(it.x, it.y, it.w, it.h, it.radius * 2, it.radius * 2));
            } else {
                Font f = new Font(FAMILY, it.bold ? Font.BOLD : Font.PLAIN, 1).deriveFont(it.size);
                g.setFont(f);
                float w = (float) f.getStringBounds(it.text, g.getFontRenderContext()).getWidth();
                float x = it.align == ClockLayout.CENTER ? it.x - w / 2 : it.align == ClockLayout.RIGHT ? it.x - w : it.x;
                g.drawString(it.text, x, it.y);
            }
        }
        g.dispose();
        return img;
    }

    public static void main(String[] a) throws Exception {
        File out = new File(a[0]); out.mkdirs();
        String D = "2026-12-07";
        Settings st = new Settings();
        st.examTitle = "2026年期末考试"; st.roomNo = "12";
        st.exams.add(new ExamSession(D, "数学", "09:00", "11:00"));
        st.exams.add(new ExamSession(D, "英语", "14:30", "16:30"));
        st.exams.add(new ExamSession(D, "物理", "16:50", "18:20"));
        Object[][] cases = {
            {"upcoming", 8 * 3600 + 35 * 60 + 12}, {"running", 9 * 3600 + 41 * 60 + 27},
            {"warning", 10 * 3600 + 51 * 60 + 3}, {"ended", 11 * 3600 + 20 * 60}, {"clock", 7 * 3600},
        };
        for (Object[] c : cases) {
            Snapshot n = Snapshot.of(D, (Integer) c[1]);
            for (String theme : new String[] {"dark", "light"}) {
                if (theme.equals("light") && !c[0].equals("warning") && !c[0].equals("running")) continue;
                st.theme = theme; st.examEnabled = !c[0].equals("clock");
                ImageIO.write(render(1080, 2400, n, st), "png", new File(out, c[0] + "-" + theme + "-portrait.png"));
            }
            st.theme = "dark";
            if (c[0].equals("running") || c[0].equals("clock")) ImageIO.write(render(2400, 1080, n, st), "png", new File(out, c[0] + "-dark-landscape.png"));
        }
        // 12 小时制、不显示秒、长科目名
        st.examEnabled = true; st.hour12 = true; st.showSeconds = false; st.theme = "light";
        st.exams.set(0, new ExamSession(D, "道德与法治与跨学科综合", "09:00", "11:00"));
        ImageIO.write(render(1080, 2400, Snapshot.of(D, 15 * 3600 + 5 * 60 + 9), st), "png", new File(out, "12h-nosec-longname-light.png"));
        System.out.println("font=" + FAMILY);
    }
}
