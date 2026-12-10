using System.Drawing;

namespace ExamClock.UI;

/// <summary>
/// 程序界面（设置窗口、菜单）用到的颜色和字体，集中在这里，风格统一。
/// 时钟画面本身的颜色在 Web\index.html 顶部的 CSS 变量里修改。
/// </summary>
internal static class Theme
{
    // 时钟背景色（需与 index.html 中 --bg 保持一致，用于网页加载前的底色，避免闪白）
    public static Color ClockBackground(string theme) =>
        theme == "light" ? Color.FromArgb(0xF5, 0xF5, 0xF3) : Color.FromArgb(0x0E, 0x0E, 0x10);

    // 设置窗口 / 菜单配色：黑白灰 + 一个低饱和强调色
    public static readonly Color Window = Color.FromArgb(0xFF, 0xFF, 0xFF);
    public static readonly Color Surface = Color.FromArgb(0xF7, 0xF7, 0xF8);
    public static readonly Color Text = Color.FromArgb(0x1F, 0x23, 0x28);
    public static readonly Color TextMuted = Color.FromArgb(0x6B, 0x71, 0x78);
    public static readonly Color Border = Color.FromArgb(0xE2, 0xE4, 0xE7);
    public static readonly Color Hover = Color.FromArgb(0xF0, 0xF1, 0xF3);
    public static readonly Color Accent = Color.FromArgb(0x4E, 0x6A, 0x8F);
    public static readonly Color AccentHover = Color.FromArgb(0x43, 0x5C, 0x7D);
    public static readonly Color Danger = Color.FromArgb(0xA3, 0x3B, 0x2F);

    public static Font UiFont(float size = 9.5f, FontStyle style = FontStyle.Regular) =>
        new("Microsoft YaHei UI", size, style, GraphicsUnit.Point);
}

/// <summary>扁平风格菜单：无渐变、无阴影堆叠，与设置窗口统一</summary>
internal sealed class FlatMenuRenderer : ToolStripProfessionalRenderer
{
    public FlatMenuRenderer() : base(new FlatColors()) { RoundedEdges = false; }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? Theme.Text : Color.FromArgb(0xB0, 0xB4, 0xBA);
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Theme.TextMuted;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        // 简洁的对勾
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var r = e.ImageRectangle;
        using var pen = new Pen(Theme.Accent, Math.Max(1.6f, r.Height / 9f));
        float x = r.Left + r.Width * 0.18f, y = r.Top + r.Height * 0.52f;
        g.DrawLines(pen, new[]
        {
            new PointF(x, y),
            new PointF(r.Left + r.Width * 0.42f, r.Top + r.Height * 0.74f),
            new PointF(r.Left + r.Width * 0.84f, r.Top + r.Height * 0.28f),
        });
    }

    private sealed class FlatColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Theme.Window;
        public override Color ImageMarginGradientBegin => Theme.Window;
        public override Color ImageMarginGradientMiddle => Theme.Window;
        public override Color ImageMarginGradientEnd => Theme.Window;
        public override Color MenuBorder => Theme.Border;
        public override Color MenuItemBorder => Theme.Hover;
        public override Color MenuItemSelected => Theme.Hover;
        public override Color MenuItemSelectedGradientBegin => Theme.Hover;
        public override Color MenuItemSelectedGradientEnd => Theme.Hover;
        public override Color MenuItemPressedGradientBegin => Theme.Hover;
        public override Color MenuItemPressedGradientEnd => Theme.Hover;
        public override Color SeparatorDark => Theme.Border;
        public override Color SeparatorLight => Theme.Window;
        public override Color CheckBackground => Color.Transparent;
        public override Color CheckSelectedBackground => Color.Transparent;
        public override Color CheckPressedBackground => Color.Transparent;
    }
}
