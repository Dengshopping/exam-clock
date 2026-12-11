using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using ExamClock.Models;

namespace ExamClock.UI;

/// <summary>
/// 旧版（原生）设置窗口。第 2 轮起日常设置改用网页版 SettingsForm；
/// 阶段 A 期间只用它的“考试安排”页来添加/修改/删除考试场次（阶段 B 改为在网页卡片上直接编辑后，再决定删除还是保留）。
///  ① 考试安排：考试名称、考场号、考试场次的添加/修改/删除、提醒选项
///  ② 显示与壁纸：主题、制式、秒、字号、透明度、置顶、壁纸显示器、开机自启
/// 点“保存”后才生效；所有输入都会做合理性检查并给出中文提示。
/// </summary>
internal sealed class LegacySettingsForm : Form
{
    public AppSettings Result { get; }

    private readonly List<ExamSession> _exams;
    private readonly Panel _pageExam = new() { Dock = DockStyle.Fill };
    private readonly Panel _pageDisplay = new() { Dock = DockStyle.Fill };
    private readonly TabButton _tabExam = new("考试安排");
    private readonly TabButton _tabDisplay = new("显示与壁纸");

    // 考试页控件
    private readonly TextBox _title = new() { Width = 300 };
    private readonly TextBox _room = new() { Width = 90 };
    private readonly DateTimePicker _date = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", Width = 120 };
    private readonly ComboBox _subject = new() { DropDownStyle = ComboBoxStyle.DropDown, Width = 120, MaxLength = 20 };
    private readonly DateTimePicker _start = TimePicker();
    private readonly DateTimePicker _end = TimePicker();
    private readonly FlatButton _add = new("添加", primary: true);
    private readonly FlatButton _update = new("保存修改");
    private readonly FlatButton _delete = new("删除所选");
    private readonly FlatButton _clearToday = new("清空今日考试", danger: true);
    private readonly ListView _list = new()
    {
        View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false,
        HeaderStyle = ColumnHeaderStyle.Nonclickable, BorderStyle = BorderStyle.FixedSingle, Dock = DockStyle.Fill,
    };
    private readonly Label _count = MutedLabel("");
    // 提示：时钟只在考试“当天”显示考试信息，今天没有考试时只显示时间和日期
    private readonly Label _notice = new() { AutoSize = true, ForeColor = Theme.Accent, MaximumSize = new Size(760, 0), Margin = new Padding(0, 0, 0, 6), Visible = false };
    private readonly CheckBox _examEnabled = Check("在时钟上显示考试信息");
    private readonly NumericUpDown _warn = Num(0, 120, 50);
    private readonly CheckBox _sound = Check("进入提醒时播放一次轻柔提示音（默认关闭）");
    private readonly CheckBox _showUpcoming = Check("在画面底部用小字列出今天后续的场次");
    private readonly CheckBox _showCountdown = Check("今天没有考试时，显示“距下一场考试还有 N 天”");
    private readonly CheckBox _autoDelete = Check("自动删除过期场次（日期早于今天的；今天已考完的不删）");
    private readonly NumericUpDown _lead = Num(0, 600, 56);
    private readonly NumericUpDown _hold = Num(0, 600, 56);

    // 显示页控件
    private readonly ComboBox _theme = Combo(new[] { "深色（适合投影）", "浅色（适合明亮教室）" }, 180);
    private readonly ComboBox _hour = Combo(new[] { "24 小时制", "12 小时制" }, 180);
    private readonly CheckBox _seconds = Check("显示秒");
    private readonly NumericUpDown _font = Num(70, 130, 60);
    private readonly NumericUpDown _opacity = Num(30, 100, 60);
    private readonly CheckBox _topMost = Check("窗口置顶（总在其他窗口上方，仅窗口模式）");
    private readonly ComboBox _monitor = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 320 };
    private readonly CheckBox _autoStart = Check("开机自动启动（自动恢复上次的窗口模式或壁纸模式）");
    private readonly List<string> _monitorKeys = new();

    public LegacySettingsForm(AppSettings current, bool examPage)
    {
        Result = current.Clone();
        _exams = Result.Exams.Select(e => e.Clone()).ToList();

        Text = "考场时钟 · 考试安排";
        Icon = AppIcon.Get();
        Font = Theme.UiFont(9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(820, 640);
        ShowInTaskbar = true;

        BuildLayout();
        BuildExamPage();
        BuildDisplayPage();
        LoadValues();
        SelectPage(examPage);
    }

    // =====================================================================
    // 布局
    // =====================================================================
    private void BuildLayout()
    {
        var header = new Panel { Dock = DockStyle.Top, Height = 56, BackColor = Theme.Window, Padding = new Padding(24, 14, 24, 0) };
        var tabs = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = Theme.Window, Margin = Padding.Empty };
        tabs.Controls.Add(_tabExam);
        tabs.Controls.Add(_tabDisplay);
        header.Controls.Add(tabs);
        _tabExam.Click += (_, _) => SelectPage(true);
        _tabDisplay.Click += (_, _) => SelectPage(false);

        var line = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Theme.Border };

        var footer = new Panel { Dock = DockStyle.Bottom, Height = 64, BackColor = Theme.Surface, Padding = new Padding(24, 14, 24, 14) };
        var footLine = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Theme.Border };
        var ok = new FlatButton("保存", primary: true) { Width = 96 };
        var cancel = new FlatButton("取消") { Width = 96 };
        var right = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Theme.Surface };
        right.Controls.Add(cancel);
        right.Controls.Add(ok);
        var hint = MutedLabel("设置会自动保存在本机，下次打开仍然有效");
        hint.Dock = DockStyle.Left;
        hint.TextAlign = ContentAlignment.MiddleLeft;
        hint.AutoSize = false;
        hint.Width = 380;
        footer.Controls.Add(right);
        footer.Controls.Add(hint);
        footer.Controls.Add(footLine);
        ok.Click += (_, _) => OnSave();
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        AcceptButton = null;
        CancelButton = cancel;

        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(24, 16, 24, 12), BackColor = Theme.Window };
        body.Controls.Add(_pageExam);
        body.Controls.Add(_pageDisplay);

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(line);
        Controls.Add(header);
    }

    private void SelectPage(bool exam)
    {
        _pageExam.Visible = exam;
        _pageDisplay.Visible = !exam;
        _tabExam.Selected = exam;
        _tabDisplay.Selected = !exam;
    }

    private void BuildExamPage()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, BackColor = Theme.Window };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 名称/考场
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 小标题
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // “今天没有考试”提示
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 编辑行
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // 列表
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 列表按钮
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 小标题
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 选项

        root.Controls.Add(Row(Label("考试名称"), _title, Spacer(16), Label("考场号"), _room,
            MutedLabel("（可不填，填写后显示在画面顶部）")));

        root.Controls.Add(Section("考试场次（按时间自动切换，无需手动操作）"));
        root.Controls.Add(_notice);

        _subject.Items.AddRange(ExamRules.Subjects);
        var editor = Row(Label("日期"), _date, Spacer(8), Label("学科"), _subject, Spacer(8),
            Label("开始"), _start, Label("–"), _end, Spacer(12), _add, _update);
        root.Controls.Add(editor);

        _list.Columns.Add("日期", 130);
        _list.Columns.Add("学科", 170);
        _list.Columns.Add("开始", 90);
        _list.Columns.Add("结束", 90);
        _list.Columns.Add("时长", 110);
        _list.Columns.Add("", 120);
        _list.SelectedIndexChanged += (_, _) => OnListSelect();
        _list.Margin = new Padding(0, 6, 0, 6);
        root.Controls.Add(_list);

        var listButtons = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, BackColor = Theme.Window, Margin = Padding.Empty };
        listButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        listButtons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        listButtons.Controls.Add(Row(_delete, _clearToday), 0, 0);
        _count.Anchor = AnchorStyles.Right;
        listButtons.Controls.Add(_count, 1, 0);
        root.Controls.Add(listButtons);

        root.Controls.Add(Section("提醒"));
        var opts = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, BackColor = Theme.Window, Margin = Padding.Empty };
        opts.Controls.Add(_examEnabled);
        opts.Controls.Add(Row(Label("最后"), _warn, Label("分钟提醒：剩余时间和进度条变为琥珀色（不弹窗）")));
        opts.Controls.Add(_sound);
        opts.Controls.Add(_showUpcoming);
        opts.Controls.Add(_showCountdown);
        opts.Controls.Add(_autoDelete);
        opts.Controls.Add(Row(Label("两场之间：距下一场开考"), _lead, Label("分钟内改为显示“距开考”；最后一场结束后“考试结束”保留"), _hold, Label("分钟")));
        root.Controls.Add(opts);

        _add.Click += (_, _) => OnAdd();
        _update.Click += (_, _) => OnUpdate();
        _delete.Click += (_, _) => OnDelete();
        _clearToday.Click += (_, _) => OnClearToday();
        _list.DoubleClick += (_, _) => _subject.Focus();
        _examEnabled.CheckedChanged += (_, _) => RefreshList(Selected); // 刷新“考试信息已关闭”的提示
        _showCountdown.CheckedChanged += (_, _) => RefreshList(Selected);

        _pageExam.Controls.Add(root);
    }

    private void BuildDisplayPage()
    {
        var p = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.Window };
        p.Controls.Add(Section("外观"));
        p.Controls.Add(Row(Label("主题", 80), _theme));
        p.Controls.Add(Row(Label("时间制式", 80), _hour, Spacer(16), _seconds));
        p.Controls.Add(Row(Label("字号", 80), _font, Label("%  （时间会自动铺满窗口，这里在此基础上放大或缩小）")));
        p.Controls.Add(Row(Label("透明度", 80), _opacity, Label("%  （仅窗口模式，全屏和壁纸模式始终不透明）")));
        p.Controls.Add(Row(Label("", 80), _topMost));

        p.Controls.Add(Section("动态桌面壁纸"));
        p.Controls.Add(Row(Label("显示在", 80), _monitor));
        p.Controls.Add(Row(Label("", 80), MutedLabel("壁纸模式下时钟位于桌面图标后方，不影响任何操作；请通过任务栏右下角的托盘图标控制。")));

        p.Controls.Add(Section("启动"));
        p.Controls.Add(Row(Label("", 80), _autoStart));

        p.Controls.Add(Section("文件位置"));
        var path = MutedLabel(Services.Log.Directory.Replace(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "%LocalAppData%") + "  （日志文件夹）");
        var open = new FlatButton("打开设置文件夹") { Width = 140 };
        open.Click += (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(SettingsStore.DefaultDirectory);
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{SettingsStore.DefaultDirectory}\"") { UseShellExecute = true });
            }
            catch { }
        };
        p.Controls.Add(Row(Label("", 80), open, Spacer(8), path));
        _pageDisplay.Controls.Add(p);
    }

    // =====================================================================
    // 数据读写
    // =====================================================================
    private void LoadValues()
    {
        _title.Text = Result.ExamTitle;
        _room.Text = Result.RoomNo;
        _date.Value = DateTime.Today;
        var nextHour = DateTime.Today.AddHours(DateTime.Now.Hour + 1);
        _start.Value = nextHour;
        _end.Value = nextHour.AddHours(2) > DateTime.Today.AddDays(1).AddMinutes(-1) ? DateTime.Today.AddHours(23).AddMinutes(59) : nextHour.AddHours(2);
        _subject.Text = "";
        _examEnabled.Checked = Result.ExamEnabled;
        _warn.Value = Result.WarnMinutes;
        _sound.Checked = Result.Sound;
        _showUpcoming.Checked = Result.ShowUpcoming;
        _showCountdown.Checked = Result.ShowCountdown;
        _autoDelete.Checked = Result.AutoDeleteExpired;
        _lead.Value = Result.NextLeadMinutes;
        _hold.Value = Result.EndHoldMinutes;

        _theme.SelectedIndex = Result.Theme == "light" ? 1 : 0;
        _hour.SelectedIndex = Result.Hour12 ? 1 : 0;
        _seconds.Checked = Result.ShowSeconds;
        _font.Value = (decimal)Math.Round(Result.FontScale * 100);
        _opacity.Value = (decimal)Math.Round(Result.Opacity * 100);
        _topMost.Checked = Result.TopMost;
        _autoStart.Checked = Result.AutoStart;

        _monitor.Items.Add("主显示器（默认）");
        _monitorKeys.Add("");
        var screens = Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            var s = screens[i];
            _monitor.Items.Add($"显示器 {i + 1}{(s.Primary ? "（主）" : "")}  {s.Bounds.Width}×{s.Bounds.Height}  {s.DeviceName.Replace(@"\\.\", "")}");
            _monitorKeys.Add(s.DeviceName);
        }
        int idx = _monitorKeys.IndexOf(Result.WallpaperMonitor);
        _monitor.SelectedIndex = idx < 0 ? 0 : idx;

        RefreshList(null);
    }

    private void RefreshList(ExamSession? select)
    {
        ExamRules.Sort(_exams);
        _list.BeginUpdate();
        _list.Items.Clear();
        string today = Today();
        foreach (var e in _exams)
        {
            ExamRules.TryParseTime(e.Start, out int s);
            ExamRules.TryParseTime(e.End, out int t);
            int dur = t - s;
            string durText = dur >= 60 ? $"{dur / 60} 小时{(dur % 60 > 0 ? $" {dur % 60} 分" : "")}" : $"{dur} 分钟";
            string tag = string.CompareOrdinal(e.Date, today) < 0 ? "已过期" : e.Date == today ? "今天" : "";
            var item = new ListViewItem(new[] { e.Date, e.Subject, e.Start, e.End, durText, tag }) { Tag = e };
            if (tag == "已过期") item.ForeColor = Theme.TextMuted;
            _list.Items.Add(item);
            if (ReferenceEquals(e, select)) { item.Selected = true; item.EnsureVisible(); }
        }
        _list.EndUpdate();
        int todayCount = _exams.Count(x => x.Date == today);
        _count.Text = $"共 {_exams.Count} 场，今天 {todayCount} 场";
        string notice = "";
        if (_exams.Count > 0 && todayCount == 0)
        {
            var nxt = _exams.FirstOrDefault(x => string.CompareOrdinal(x.Date, today) > 0); // 列表已按日期排序
            string shows = _showCountdown.Checked && _examEnabled.Checked ? "时钟显示时间、日期和距下一场考试的天数" : "时钟现在只显示时间和日期";
            notice = nxt != null
                ? $"今天（{today}）没有考试，所以{shows}。最近的一场在 {nxt.Date}：{nxt.Subject} {nxt.Start}–{nxt.End}，当天才会显示考试详情。"
                : $"今天（{today}）没有考试，所以时钟现在只显示时间和日期。";
        }
        else if (_exams.Count > 0 && !_examEnabled.Checked) notice = "“在时钟上显示考试信息”已关闭，时钟只显示时间和日期。";
        _notice.Text = notice;
        _notice.Visible = notice.Length > 0;
        OnListSelect();
    }

    private ExamSession? Selected => _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as ExamSession : null;

    private void OnListSelect()
    {
        var e = Selected;
        _update.Enabled = e != null;
        _delete.Enabled = e != null;
        if (e == null) return;
        if (ExamRules.TryParseDate(e.Date, out var d)) _date.Value = d.ToDateTime(TimeOnly.MinValue);
        _subject.Text = e.Subject;
        if (ExamRules.TryParseTime(e.Start, out int s)) _start.Value = DateTime.Today.AddMinutes(s);
        if (ExamRules.TryParseTime(e.End, out int t)) _end.Value = DateTime.Today.AddMinutes(t);
    }

    private ExamSession FromEditor() => new()
    {
        Date = _date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        Subject = _subject.Text.Trim(),
        Start = _start.Value.ToString("HH:mm", CultureInfo.InvariantCulture),
        End = _end.Value.ToString("HH:mm", CultureInfo.InvariantCulture),
    };

    private void OnAdd()
    {
        var c = FromEditor();
        var err = ExamRules.Validate(c, _exams);
        if (err != null) { Warn(err); return; }
        _exams.Add(c);
        RefreshList(c);
        if (c.Date != Today())
            Info($"这场考试的日期是 {c.Date}，到那天时钟才会显示它（今天只显示时间和日期）。");
        // 方便连续添加：下一场默认从这场结束后 30 分钟开始
        _subject.Text = "";
        _start.Value = _end.Value.AddMinutes(30) > DateTime.Today.AddHours(23) ? _start.Value : _end.Value.AddMinutes(30);
        _end.Value = _start.Value.AddHours(2) > DateTime.Today.AddHours(23).AddMinutes(59) ? DateTime.Today.AddHours(23).AddMinutes(59) : _start.Value.AddHours(2);
        _subject.Focus();
    }

    private void OnUpdate()
    {
        var sel = Selected;
        if (sel == null) return;
        var c = FromEditor();
        var err = ExamRules.Validate(c, _exams.Where(x => !ReferenceEquals(x, sel)));
        if (err != null) { Warn(err); return; }
        sel.Date = c.Date; sel.Subject = c.Subject; sel.Start = c.Start; sel.End = c.End;
        RefreshList(sel);
    }

    private void OnDelete()
    {
        var sel = Selected;
        if (sel == null) return;
        _exams.Remove(sel);
        RefreshList(null);
    }

    private void OnClearToday()
    {
        string today = Today();
        int n = _exams.Count(x => x.Date == today);
        if (n == 0) { Info("今天没有安排考试。"); return; }
        if (MessageBox.Show(this, $"确定清空今天（{DateTime.Today:M月d日}）的全部 {n} 场考试吗？\n\n点“保存”后生效。", "清空今日考试",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        ExamRules.ClearDate(_exams, DateOnly.FromDateTime(DateTime.Today));
        RefreshList(null);
    }

    private void OnSave()
    {
        // 如果编辑区填了科目但没点“添加”，提醒一下，避免以为已经加上了
        if (Selected == null && _subject.Text.Trim().Length > 0 &&
            !_exams.Any(x => x.Subject == _subject.Text.Trim() && x.Date == FromEditor().Date))
        {
            var r = MessageBox.Show(this, $"编辑区里的“{_subject.Text.Trim()}”还没有添加到考试列表。\n\n是否先把它添加进去再保存？",
                "还有未添加的考试", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return;
            if (r == DialogResult.Yes)
            {
                int before = _exams.Count;
                OnAdd();
                if (_exams.Count == before) return; // 校验没通过
            }
        }

        // 再整体检查一遍（防止设置文件被手动改出冲突）
        for (int i = 0; i < _exams.Count; i++)
        {
            var err = ExamRules.Validate(_exams[i], _exams.Where((_, j) => j != i));
            if (err != null) { Warn($"“{ExamRules.Describe(_exams[i])}”有问题：\n\n{err}"); return; }
        }

        Result.ExamTitle = _title.Text.Trim();
        Result.RoomNo = _room.Text.Trim();
        Result.ExamEnabled = _examEnabled.Checked;
        Result.WarnMinutes = (int)_warn.Value;
        Result.Sound = _sound.Checked;
        Result.ShowUpcoming = _showUpcoming.Checked;
        Result.ShowCountdown = _showCountdown.Checked;
        Result.AutoDeleteExpired = _autoDelete.Checked;
        Result.NextLeadMinutes = (int)_lead.Value;
        Result.EndHoldMinutes = (int)_hold.Value;
        Result.Exams = _exams;
        Result.Theme = _theme.SelectedIndex == 1 ? "light" : "dark";
        Result.Hour12 = _hour.SelectedIndex == 1;
        Result.ShowSeconds = _seconds.Checked;
        Result.FontScale = (double)_font.Value / 100.0;
        Result.Opacity = (double)_opacity.Value / 100.0;
        Result.TopMost = _topMost.Checked;
        Result.WallpaperMonitor = _monitorKeys[Math.Max(0, _monitor.SelectedIndex)];
        Result.AutoStart = _autoStart.Checked;
        Result.Normalize();
        DialogResult = DialogResult.OK;
        Close();
    }

    private static string Today() => DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private void Warn(string msg) => MessageBox.Show(this, msg, "请检查输入", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    private void Info(string msg) => MessageBox.Show(this, msg, "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);

    // =====================================================================
    // 小控件工厂
    // =====================================================================
    private static DateTimePicker TimePicker() => new()
    {
        Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true, Width = 80,
    };

    private static NumericUpDown Num(int min, int max, int width) => new()
    {
        Minimum = min, Maximum = max, Width = width, TextAlign = HorizontalAlignment.Right,
    };

    private static ComboBox Combo(string[] items, int width)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = width };
        c.Items.AddRange(items);
        return c;
    }

    private static CheckBox Check(string text) => new()
    {
        Text = text, AutoSize = true, Margin = new Padding(0, 6, 12, 6), ForeColor = Theme.Text,
    };

    private static Label Label(string text, int width = 0) => new()
    {
        Text = text, AutoSize = width == 0, Width = width == 0 ? 0 : width, ForeColor = Theme.Text,
        Margin = new Padding(0, 7, 6, 0), TextAlign = ContentAlignment.MiddleLeft,
    };

    private static Label MutedLabel(string text) => new()
    {
        Text = text, AutoSize = true, ForeColor = Theme.TextMuted, Margin = new Padding(0, 7, 6, 0),
    };

    private static Label Section(string text) => new()
    {
        Text = text, AutoSize = true, ForeColor = Theme.TextMuted, Font = Theme.UiFont(9f, FontStyle.Bold),
        Margin = new Padding(0, 14, 0, 4),
    };

    private static Control Spacer(int w) => new Panel { Width = w, Height = 1, Margin = Padding.Empty };

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var p = new FlowLayoutPanel
        {
            AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0, 2, 0, 2), BackColor = Theme.Window,
        };
        foreach (var c in controls)
        {
            if (c is TextBox or ComboBox or DateTimePicker or NumericUpDown) c.Margin = new Padding(0, 3, 8, 3);
            p.Controls.Add(c);
        }
        return p;
    }
}

/// <summary>扁平按钮：主按钮用强调色，其他为白底灰边</summary>
internal sealed class FlatButton : Button
{
    public FlatButton(string text, bool primary = false, bool danger = false)
    {
        Text = text;
        FlatStyle = FlatStyle.Flat;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowOnly;
        MinimumSize = new Size(84, 32);
        Height = 32;
        Padding = new Padding(10, 0, 10, 0);
        Margin = new Padding(0, 2, 8, 2);
        Cursor = Cursors.Hand;
        UseVisualStyleBackColor = false;
        FlatAppearance.BorderSize = 1;
        if (primary)
        {
            BackColor = Theme.Accent;
            ForeColor = Color.White;
            FlatAppearance.BorderColor = Theme.Accent;
            FlatAppearance.MouseOverBackColor = Theme.AccentHover;
            FlatAppearance.MouseDownBackColor = Theme.AccentHover;
        }
        else
        {
            BackColor = Theme.Window;
            ForeColor = danger ? Theme.Danger : Theme.Text;
            FlatAppearance.BorderColor = Theme.Border;
            FlatAppearance.MouseOverBackColor = Theme.Hover;
            FlatAppearance.MouseDownBackColor = Theme.Border;
        }
    }
}

/// <summary>顶部页签：选中时文字加深并显示强调色下划线</summary>
internal sealed class TabButton : Label
{
    private bool _selected;
    public TabButton(string text)
    {
        Text = text;
        AutoSize = false;
        Size = new Size(120, 40);
        TextAlign = ContentAlignment.MiddleLeft;
        Font = Theme.UiFont(11f);
        Cursor = Cursors.Hand;
        Margin = new Padding(0, 0, 16, 0);
    }

    public bool Selected
    {
        get => _selected;
        set { _selected = value; ForeColor = value ? Theme.Text : Theme.TextMuted; Font = Theme.UiFont(11f, value ? FontStyle.Bold : FontStyle.Regular); Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_selected)
        {
            int w = TextRenderer.MeasureText(Text, Font).Width;
            using var b = new SolidBrush(Theme.Accent);
            e.Graphics.FillRectangle(b, 0, Height - 3, Math.Min(w, Width), 3);
        }
    }
}
