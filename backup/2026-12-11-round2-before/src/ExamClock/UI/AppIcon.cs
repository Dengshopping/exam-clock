using System.Drawing;
using System.Reflection;

namespace ExamClock.UI;

/// <summary>读取嵌入的程序图标</summary>
internal static class AppIcon
{
    private static Icon? _icon;

    public static Icon Get()
    {
        if (_icon != null) return _icon;
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ExamClock.Assets.app.ico");
        _icon = s != null ? new Icon(s) : SystemIcons.Application;
        return _icon;
    }

    /// <summary>托盘用小图标（按当前 DPI 选择合适尺寸）</summary>
    public static Icon Small()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ExamClock.Assets.app.ico");
        return s != null ? new Icon(s, SystemInformation.SmallIconSize) : SystemIcons.Application;
    }
}
