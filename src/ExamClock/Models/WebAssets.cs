namespace ExamClock.Models;

/// <summary>
/// 网页资源的小工具（不依赖界面，便于单元测试）。
/// 设置窗口要和时钟页面用同一套颜色/玻璃变量：变量只写在 index.html 开头一处，
/// 打开设置窗口时把那两段（深色、浅色）原样放进 settings.html 的占位符里。
/// </summary>
public static class WebAssets
{
    public const string ThemePlaceholder = "/*@THEME_VARS@*/";
    /// <summary>页面里软件名的占位符（index.html、settings.html 的 &lt;title&gt;），由程序换成 AppInfo.Name</summary>
    public const string AppNamePlaceholder = "@APP_NAME@";

    /// <summary>把页面里的软件名占位符换成真正的软件名（软件名只在 AppInfo.cs 写一次）</summary>
    public static string ApplyAppName(string html, string name) =>
        html.Replace(AppNamePlaceholder, System.Net.WebUtility.HtmlEncode(name));

    /// <summary>从 index.html 里取出 “:root, body.theme-dark { … }” 和 “body.theme-light { … }” 两段 CSS；找不到返回 null</summary>
    public static string? ExtractThemeVars(string indexHtml)
    {
        int a = indexHtml.IndexOf(":root, body.theme-dark {", StringComparison.Ordinal);
        if (a < 0) return null;
        int b = indexHtml.IndexOf("body.theme-light {", a, StringComparison.Ordinal);
        if (b < 0) return null;
        int c = indexHtml.IndexOf("\n}", b, StringComparison.Ordinal);
        if (c < 0) return null;
        return indexHtml.Substring(a, c + 2 - a);
    }

    /// <summary>生成最终的 settings.html：把占位符替换成时钟页面的主题变量（取不到时保留页面自带的后备值）</summary>
    public static string BuildSettingsHtml(string settingsHtml, string indexHtml)
    {
        var vars = ExtractThemeVars(indexHtml);
        return vars == null ? settingsHtml : settingsHtml.Replace(ThemePlaceholder, "/* 以下变量取自 index.html */\n" + vars);
    }
}
