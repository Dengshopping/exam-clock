using ExamClock.Native;
using ExamClock.Services;
using static ExamClock.Native.NativeMethods;

namespace ExamClock.Desktop;

/// <summary>检测到的桌面窗口层级类型</summary>
internal enum DesktopLayout
{
    /// <summary>
    /// 传统结构（Windows 10、Windows 11 23H2 及更早）：
    /// 顶层窗口 [WorkerW(含 SHELLDLL_DefView 桌面图标)] → [WorkerW(壁纸层)] → [Progman]。
    /// 把时钟挂到“壁纸层 WorkerW”里。
    /// </summary>
    ClassicWorkerW,

    /// <summary>
    /// Windows 11 24H2 起的新结构：WorkerW 和 SHELLDLL_DefView 都变成 Progman 的子窗口，
    /// Progman 内部 Z 顺序为 [SHELLDLL_DefView(图标)] → [WorkerW(壁纸)]。
    /// 把时钟作为 Progman 的子窗口，插在图标层和壁纸层之间。
    /// </summary>
    RaisedProgman,

    /// <summary>
    /// 兜底：没有独立的壁纸 WorkerW，但图标层在 Progman 里。挂到 Progman 里并放在图标层下方。
    /// </summary>
    ProgmanBehindIcons,
}

/// <summary>挂载目标：父窗口 + Z 顺序插入位置</summary>
internal sealed class DesktopTarget
{
    public DesktopLayout Layout { get; init; }
    public IntPtr Progman { get; init; }
    /// <summary>时钟窗口的父窗口</summary>
    public IntPtr Parent { get; init; }
    /// <summary>时钟窗口放在这个窗口的下方（HWND_TOP 表示父窗口内最上层）</summary>
    public IntPtr InsertAfter { get; init; }
    /// <summary>桌面图标窗口 SHELLDLL_DefView</summary>
    public IntPtr DefView { get; init; }
    /// <summary>壁纸 WorkerW（可能为 0）</summary>
    public IntPtr WorkerW { get; init; }

    public override string ToString() =>
        $"{Layout} progman=0x{Progman:X} parent=0x{Parent:X}({ClassNameOf(Parent)}) " +
        $"insertAfter=0x{InsertAfter:X} defView=0x{DefView:X} workerW=0x{WorkerW:X}";
}

/// <summary>
/// 桌面层检测：向 Progman 发送 0x052C 让资源管理器创建 WorkerW，
/// 然后“实际检测”当前系统的窗口结构，而不是按版本号假设。
/// 整个过程不会终止 Explorer、不会修改任何系统设置。
/// </summary>
internal static class DesktopLayer
{
    private const uint SpawnWorkerW = 0x052C;

    /// <summary>
    /// 查找可挂载的桌面层。失败返回 null，并通过 error 给出中文原因。
    /// 会短暂等待（最多约 1.5 秒）WorkerW 出现。
    /// </summary>
    public static async Task<DesktopTarget?> FindAsync()
    {
        IntPtr progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero)
        {
            LastError = "没有找到 Windows 桌面窗口（Progman）。资源管理器可能尚未启动或正在重启。";
            return null;
        }

        // 第一次：0xD/0x1 参数（较新系统使用），之后再用 0/0 参数（Windows 10 经典做法）
        SendMessageTimeout(progman, SpawnWorkerW, new IntPtr(0xD), new IntPtr(0x1), SMTO_NORMAL, 1000, out _);
        for (int i = 0; i < 15; i++)
        {
            var t = Detect(progman);
            if (t != null && t.Layout != DesktopLayout.ProgmanBehindIcons) return t;
            if (i == 4) SendMessageTimeout(progman, SpawnWorkerW, IntPtr.Zero, IntPtr.Zero, SMTO_NORMAL, 1000, out _);
            await Task.Delay(100);
        }
        var fallback = Detect(progman);
        if (fallback == null)
            LastError = "没有找到桌面图标层（SHELLDLL_DefView）和壁纸层（WorkerW），当前系统的桌面结构不受支持。";
        return fallback;
    }

    /// <summary>最近一次失败原因（中文）</summary>
    public static string LastError { get; private set; } = "";

    /// <summary>根据当前实际的窗口结构判断挂载方式</summary>
    public static DesktopTarget? Detect(IntPtr progman)
    {
        if (progman == IntPtr.Zero || !IsWindow(progman)) return null;

        IntPtr defInProgman = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        IntPtr workerInProgman = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);

        // ① Windows 11 24H2+：WorkerW 和图标层都是 Progman 的子窗口
        if (workerInProgman != IntPtr.Zero && defInProgman != IntPtr.Zero)
        {
            return new DesktopTarget
            {
                Layout = DesktopLayout.RaisedProgman,
                Progman = progman,
                Parent = progman,
                InsertAfter = defInProgman,   // 放在图标层正下方 → 位于壁纸 WorkerW 之上
                DefView = defInProgman,
                WorkerW = workerInProgman,
            };
        }

        // ② 传统结构：找到“含有图标层的顶层窗口”，它后面的那个顶层 WorkerW 就是壁纸层
        IntPtr defHost = IntPtr.Zero, defView = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            IntPtr dv = FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (dv != IntPtr.Zero) { defHost = hwnd; defView = dv; return false; }
            return true;
        }, IntPtr.Zero);

        if (defHost != IntPtr.Zero)
        {
            IntPtr worker = FindWindowEx(IntPtr.Zero, defHost, "WorkerW", null);
            if (worker != IntPtr.Zero && IsWindowVisible(worker))
            {
                return new DesktopTarget
                {
                    Layout = DesktopLayout.ClassicWorkerW,
                    Progman = progman,
                    Parent = worker,
                    InsertAfter = HWND_TOP,
                    DefView = defView,
                    WorkerW = worker,
                };
            }
        }

        // ③ 兜底：图标层直接在 Progman 里，没有独立壁纸层
        if (defInProgman != IntPtr.Zero)
        {
            return new DesktopTarget
            {
                Layout = DesktopLayout.ProgmanBehindIcons,
                Progman = progman,
                Parent = progman,
                InsertAfter = defInProgman,
                DefView = defInProgman,
                WorkerW = IntPtr.Zero,
            };
        }
        return null;
    }

    /// <summary>把屏幕坐标（物理像素）换算为父窗口内的客户区坐标</summary>
    public static RECT ScreenToParent(IntPtr parent, System.Drawing.Rectangle screen)
    {
        var r = new RECT(screen.Left, screen.Top, screen.Right, screen.Bottom);
        MapWindowPoints(IntPtr.Zero, parent, ref r, 2);
        return r;
    }

    /// <summary>记录当前桌面窗口结构，便于排查兼容性问题</summary>
    public static void LogStructure(string reason)
    {
        try
        {
            var v = RealOsVersion();
            IntPtr progman = FindWindow("Progman", null);
            long ex = progman == IntPtr.Zero ? 0 : GetWindowLongPtr(progman, GWL_EXSTYLE).ToInt64();
            var lines = new List<string> { $"桌面结构（{reason}） Windows {v} progman=0x{progman:X} exStyle=0x{ex:X}" };
            EnumWindows((hwnd, _) =>
            {
                string cls = ClassNameOf(hwnd);
                if (cls is "Progman" or "WorkerW")
                {
                    var kids = new List<string>();
                    for (IntPtr c = GetWindow(hwnd, 5 /*GW_CHILD*/); c != IntPtr.Zero; c = GetWindow(c, GW_HWNDNEXT))
                        kids.Add($"{ClassNameOf(c)}(0x{c:X},{(IsWindowVisible(c) ? "可见" : "隐藏")})");
                    lines.Add($"  {cls} 0x{hwnd:X} {(IsWindowVisible(hwnd) ? "可见" : "隐藏")} 子窗口: {string.Join(", ", kids)}");
                }
                return true;
            }, IntPtr.Zero);
            Log.Info(string.Join(Environment.NewLine, lines));
        }
        catch (Exception e) { Log.Warn("记录桌面结构失败：" + e.Message); }
    }
}
