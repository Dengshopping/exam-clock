using System.Reflection;

namespace ExamClock.Models;

/// <summary>
/// “关于”页面显示的信息，集中放在这里，以后改作者、网址、简介只改这一个文件。
/// 版本号不写在这里：它来自 ExamClock.csproj 里的 &lt;Version&gt;（编译进程序集），只改那一处。
/// 本程序不联网检查更新、不统计、不上报任何信息；项目地址只在用户点击时交给系统默认浏览器打开。
/// </summary>
public static class AppInfo
{
    /// <summary>软件名</summary>
    public const string Name = "桌面时钟";

    /// <summary>一句简介</summary>
    public const string Tagline = "考试倒计时桌面时钟";

    /// <summary>作者</summary>
    public const string Author = "DeepClaude";

    /// <summary>开发说明（小字）</summary>
    public const string Credit = "使用 Claude Code 辅助开发";

    /// <summary>项目地址（点击后用系统默认浏览器打开）</summary>
    public const string RepoUrl = "https://github.com/DeepClaude-sys/exam-clock";

    /// <summary>程序版本号，例如 1.0.0（来自程序集信息，去掉编译器附加的 +提交号）</summary>
    public static string Version => CleanVersion(
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(AppInfo).Assembly.GetName().Version?.ToString(3));

    /// <summary>“1.0.0+abc123” → “1.0.0”；空值 → “”</summary>
    public static string CleanVersion(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return "";
        v = v.Trim();
        int plus = v.IndexOf('+');
        return plus > 0 ? v[..plus] : v;
    }

    /// <summary>只允许 https 网址（防止误把本地程序或文件当成网址打开）</summary>
    public static bool IsSafeUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && !string.IsNullOrEmpty(u.Host);

    /// <summary>发给设置页面的数据</summary>
    public static object ToJson() => new
    {
        name = Name,
        version = Version,
        tagline = Tagline,
        author = Author,
        credit = Credit,
        repoUrl = RepoUrl,
    };
}
