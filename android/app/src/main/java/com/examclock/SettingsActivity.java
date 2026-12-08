package com.examclock;

import android.app.Activity;
import android.app.AlertDialog;
import android.app.DatePickerDialog;
import android.app.TimePickerDialog;
import android.app.WallpaperInfo;
import android.app.WallpaperManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.DialogInterface;
import android.content.Intent;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.os.Bundle;
import android.text.Editable;
import android.text.InputFilter;
import android.text.InputType;
import android.text.TextWatcher;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.ArrayAdapter;
import android.widget.AutoCompleteTextView;
import android.widget.Button;
import android.widget.CompoundButton;
import android.widget.DatePicker;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.RadioButton;
import android.widget.RadioGroup;
import android.widget.ScrollView;
import android.widget.SeekBar;
import android.widget.Switch;
import android.widget.TextView;
import android.widget.TimePicker;
import android.widget.Toast;
import java.util.ArrayList;
import java.util.Calendar;
import java.util.List;

/**
 * 主界面（点桌面上的“考场时钟”图标进入）：
 * 预览、设为动态壁纸 / 全屏时钟、考试安排、显示与提醒选项。所有改动立即自动保存。
 * 界面用代码搭建，风格与 Windows 版一致：白底、灰字、一个低饱和的灰蓝强调色。
 */
public class SettingsActivity extends Activity {
    // 界面配色（想改按钮/文字颜色改这里）
    static final int TEXT = 0xFF1F2328, MUTED = 0xFF6B7178, BORDER = 0xFFE2E4E7, SURFACE = 0xFFF7F7F8,
            ACCENT = 0xFF4E6A8F, DANGER = 0xFFA33B2F;

    private Settings settings;
    private ClockView preview;
    private LinearLayout examList;
    private TextView examCount, examNotice, wallpaperStatus;
    private Button exitWallpaperBtn;

    @Override protected void onCreate(Bundle b) {
        super.onCreate(b);
        SettingsStore.purgeExpired(this);
        settings = SettingsStore.load(this);
        buildUi();
    }

    @Override protected void onResume() {
        super.onResume();
        SettingsStore.purgeExpired(this);
        settings = SettingsStore.load(this);
        preview.setSettings(settings);
        refreshList();
        refreshWallpaperStatus();
    }

    private void commit() {
        SettingsStore.save(this, settings);
        preview.setSettings(settings);
    }

    // =====================================================================
    // 界面搭建
    // =====================================================================
    private void buildUi() {
        ScrollView scroll = new ScrollView(this);
        scroll.setBackgroundColor(Color.WHITE);
        scroll.setFillViewport(true);
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setPadding(dp(20), dp(20), dp(20), dp(32));
        scroll.addView(root, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));

        TextView title = text("考场时钟", 24, TEXT, true);
        root.addView(title);
        wallpaperStatus = text("", 13, MUTED, false);
        wallpaperStatus.setPadding(0, dp(2), 0, dp(14));
        root.addView(wallpaperStatus);

        // 预览：和壁纸、全屏时钟是同一套画法
        preview = new ClockView(this);
        LinearLayout.LayoutParams pl = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(300));
        root.addView(preview, pl);

        LinearLayout btns = new LinearLayout(this);
        btns.setPadding(0, dp(14), 0, 0);
        Button setWp = flatButton("设为动态壁纸", true);
        Button full = flatButton("全屏时钟", false);
        btns.addView(setWp, weight());
        btns.addView(space(dp(10), 1));
        btns.addView(full, weight());
        root.addView(btns);
        exitWallpaperBtn = flatButton("退出动态壁纸（恢复系统默认壁纸）", false);
        exitWallpaperBtn.setTextColor(DANGER);
        exitWallpaperBtn.setVisibility(View.GONE);
        LinearLayout.LayoutParams el = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(44));
        el.topMargin = dp(10);
        root.addView(exitWallpaperBtn, el);
        setWp.setOnClickListener(new View.OnClickListener() { @Override public void onClick(View v) { setAsWallpaper(); } });
        full.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) { startActivity(new Intent(SettingsActivity.this, FullscreenClockActivity.class)); }
        });
        exitWallpaperBtn.setOnClickListener(new View.OnClickListener() { @Override public void onClick(View v) { confirmExitWallpaper(); } });
        root.addView(hint("壁纸设置好后，要修改考试安排，随时点桌面上的“考场时钟”图标即可。全屏时钟：双击屏幕或按返回键退出。"));

        // ---------- 考试安排 ----------
        root.addView(section("考试安排（按时间自动切换，无需手动操作）"));
        root.addView(fieldLabel("考试名称（可不填，填写后显示在画面顶部）"));
        final EditText titleEt = edit(settings.examTitle, InputType.TYPE_CLASS_TEXT, 30);
        titleEt.setHint("例如：2026年期末考试");
        root.addView(titleEt);
        root.addView(fieldLabel("考场号（可不填；只填数字会显示为“第 N 考场”）"));
        final EditText roomEt = edit(settings.roomNo, InputType.TYPE_CLASS_TEXT, 12);
        roomEt.setHint("例如：12");
        root.addView(roomEt);
        titleEt.addTextChangedListener(new SimpleWatcher() { @Override void changed(String s) { settings.examTitle = s.trim(); commit(); } });
        roomEt.addTextChangedListener(new SimpleWatcher() { @Override void changed(String s) { settings.roomNo = s.trim(); commit(); } });

        examCount = text("", 13, MUTED, false);
        examCount.setPadding(0, dp(14), 0, dp(6));
        root.addView(examCount);
        examNotice = text("", 13, ACCENT, false);
        examNotice.setPadding(0, 0, 0, dp(8));
        root.addView(examNotice);
        examList = new LinearLayout(this);
        examList.setOrientation(LinearLayout.VERTICAL);
        examList.setBackground(border());
        root.addView(examList);

        LinearLayout row = new LinearLayout(this);
        row.setPadding(0, dp(10), 0, 0);
        Button add = flatButton("添加考试", true);
        Button clear = flatButton("清空今日考试", false);
        clear.setTextColor(DANGER);
        row.addView(add, weight());
        row.addView(space(dp(10), 1));
        row.addView(clear, weight());
        root.addView(row);
        add.setOnClickListener(new View.OnClickListener() { @Override public void onClick(View v) { showExamDialog(null); } });
        clear.setOnClickListener(new View.OnClickListener() { @Override public void onClick(View v) { confirmClearToday(); } });

        // ---------- 显示与提醒 ----------
        root.addView(section("显示与提醒"));
        root.addView(switchRow("在画面上显示考试信息", settings.examEnabled, new Check() { @Override void on(boolean c) { settings.examEnabled = c; commit(); } }));
        root.addView(switchRow("在画面底部用小字列出今天后续的场次", settings.showUpcoming, new Check() { @Override void on(boolean c) { settings.showUpcoming = c; commit(); } }));
        root.addView(switchRow("今天没有考试时，显示“距下一场考试还有 N 天”", settings.showCountdown, new Check() { @Override void on(boolean c) { settings.showCountdown = c; commit(); refreshList(); } }));
        root.addView(switchRow("进入最后阶段时播放一次轻柔提示音（默认关闭）", settings.sound, new Check() { @Override void on(boolean c) { settings.sound = c; commit(); } }));
        root.addView(hint("提示音使用“通知音量”，手机静音时不会响；只在时钟显示在屏幕上时才会响。考试期间没有任何弹窗或通知。"));
        root.addView(switchRow("自动删除过期场次（日期早于今天的；今天已考完的不删）", settings.autoDeleteExpired, new Check() { @Override void on(boolean c) { settings.autoDeleteExpired = c; SettingsStore.save(SettingsActivity.this, settings); SettingsStore.purgeExpired(SettingsActivity.this); settings = SettingsStore.load(SettingsActivity.this); preview.setSettings(settings); refreshList(); } }));
        root.addView(numberRow("最后", settings.warnMinutes, 0, 120, "分钟变为琥珀色提醒（不弹窗）", new IntSetter() { @Override void set(int v) { settings.warnMinutes = v; commit(); } }));
        root.addView(numberRow("两场之间，距下一场开考", settings.nextLeadMinutes, 0, 600, "分钟内改为显示“距开考”", new IntSetter() { @Override void set(int v) { settings.nextLeadMinutes = v; commit(); } }));
        root.addView(numberRow("最后一场结束后，“考试结束”保留", settings.endHoldMinutes, 0, 600, "分钟", new IntSetter() { @Override void set(int v) { settings.endHoldMinutes = v; commit(); } }));

        root.addView(section("外观"));
        RadioGroup theme = new RadioGroup(this);
        theme.setOrientation(LinearLayout.HORIZONTAL);
        RadioButton dark = radio("深色（适合夜间/投影）", 1), light = radio("浅色（适合明亮环境）", 2);
        theme.addView(dark); theme.addView(light);
        theme.check("light".equals(settings.theme) ? 2 : 1);
        theme.setOnCheckedChangeListener(new RadioGroup.OnCheckedChangeListener() {
            @Override public void onCheckedChanged(RadioGroup g, int id) { settings.theme = id == 2 ? "light" : "dark"; commit(); }
        });
        root.addView(theme);
        root.addView(switchRow("12 小时制（显示上午/下午）", settings.hour12, new Check() { @Override void on(boolean c) { settings.hour12 = c; commit(); } }));
        root.addView(switchRow("显示秒", settings.showSeconds, new Check() { @Override void on(boolean c) { settings.showSeconds = c; commit(); } }));
        final TextView fontLabel = text("", 14, TEXT, false);
        fontLabel.setPadding(0, dp(10), 0, 0);
        root.addView(fontLabel);
        SeekBar font = new SeekBar(this);
        font.setMax(60); // 70% ~ 130%
        font.setProgress((int) Math.round(settings.fontScale * 100) - 70);
        fontLabel.setText("字号  " + (font.getProgress() + 70) + "%");
        font.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar s, int p, boolean user) {
                fontLabel.setText("字号  " + (p + 70) + "%");
                if (user) { settings.fontScale = (p + 70) / 100.0; commit(); }
            }
            @Override public void onStartTrackingTouch(SeekBar s) { }
            @Override public void onStopTrackingTouch(SeekBar s) { }
        });
        root.addView(font);
        root.addView(hint("时间会自动铺满屏幕宽度，这里在此基础上放大或缩小。"));
        final TextView posLabel = text("", 14, TEXT, false);
        posLabel.setPadding(0, dp(12), 0, 0);
        root.addView(posLabel);
        SeekBar pos = new SeekBar(this);
        pos.setMax(100);
        pos.setProgress(settings.verticalPos);
        posLabel.setText("上下位置  " + posName(settings.verticalPos));
        pos.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar s, int p, boolean user) {
                posLabel.setText("上下位置  " + posName(p));
                if (user) { settings.verticalPos = p; commit(); }
            }
            @Override public void onStartTrackingTouch(SeekBar s) { }
            @Override public void onStopTrackingTouch(SeekBar s) { }
        });
        root.addView(pos);
        root.addView(hint("桌面图标会盖在壁纸上面：如果时钟被图标挡住，把它挪到图标少的位置（例如靠上，或最后一排图标下方）。锁屏界面自带的系统时钟在屏幕上方，也可以往下挪开。"));

        root.addView(section("说明"));
        root.addView(hint("• 时间以手机系统时间为准，每秒重新读取；修改系统时间或切换时区后立即同步。\n"
                + "• 动态壁纸由系统托管：关机重启后会自动恢复，不需要“开机自启”。\n"
                + "• 屏幕关闭或被其他应用遮住时，壁纸自动停止刷新，不耗电。\n"
                + "• 想换回别的壁纸：在系统的壁纸设置里选择即可，或点上面的“退出动态壁纸”（会恢复为系统默认壁纸）。"));
        setContentView(scroll);
    }

    // =====================================================================
    // 壁纸
    // =====================================================================
    private boolean isOurWallpaper() {
        try {
            WallpaperInfo info = WallpaperManager.getInstance(this).getWallpaperInfo();
            return info != null && getPackageName().equals(info.getPackageName())
                    && ClockWallpaperService.class.getName().equals(info.getServiceName());
        } catch (Exception e) {
            return false;
        }
    }

    private void refreshWallpaperStatus() {
        boolean mine = isOurWallpaper();
        wallpaperStatus.setText(mine ? "当前已设为动态壁纸" : "尚未设为壁纸：点下面的“设为动态壁纸”");
        wallpaperStatus.setTextColor(mine ? ACCENT : MUTED);
        exitWallpaperBtn.setVisibility(mine ? View.VISIBLE : View.GONE);
    }

    private void setAsWallpaper() {
        try {
            Intent i = new Intent(WallpaperManager.ACTION_CHANGE_LIVE_WALLPAPER);
            i.putExtra(WallpaperManager.EXTRA_LIVE_WALLPAPER_COMPONENT, new ComponentName(this, ClockWallpaperService.class));
            startActivity(i);
        } catch (Exception e) {
            try {
                // 个别手机没有直达预览页，退回到系统的“动态壁纸”列表，在里面找“考场时钟”
                startActivity(new Intent(WallpaperManager.ACTION_LIVE_WALLPAPER_CHOOSER));
            } catch (Exception e2) {
                message("无法打开系统的壁纸设置",
                        "请手动操作：长按桌面空白处 →“壁纸”→“动态壁纸”，选择“考场时钟”。");
            }
        }
    }

    private void confirmExitWallpaper() {
        new AlertDialog.Builder(this)
                .setTitle("退出动态壁纸")
                .setMessage("Android 不允许应用恢复你之前用的壁纸，所以会重置为系统默认壁纸。\n\n之后你可以在系统的壁纸设置里重新选自己喜欢的壁纸。确定退出吗？")
                .setNegativeButton("取消", null)
                .setPositiveButton("退出", new DialogInterface.OnClickListener() {
                    @Override public void onClick(DialogInterface d, int w) {
                        try {
                            WallpaperManager.getInstance(SettingsActivity.this).clear();
                        } catch (Exception e) {
                            message("无法自动退出", "请在系统的壁纸设置里选择其他壁纸。");
                        }
                        refreshWallpaperStatus();
                    }
                }).show();
    }

    // =====================================================================
    // 考试列表与编辑
    // =====================================================================
    private void refreshList() {
        ExamRules.sort(settings.exams);
        examList.removeAllViews();
        String today = Snapshot.now().dateKey;
        int todayCount = 0;
        for (int i = 0; i < settings.exams.size(); i++) {
            final ExamSession e = settings.exams.get(i);
            if (e.date.equals(today)) todayCount++;
            int s = ExamRules.parseTime(e.start), t = ExamRules.parseTime(e.end), dur = t - s;
            String durText = dur >= 60 ? (dur / 60) + " 小时" + (dur % 60 > 0 ? " " + (dur % 60) + " 分" : "") : dur + " 分钟";
            String tag = e.date.compareTo(today) < 0 ? "  已过期" : e.date.equals(today) ? "  今天" : "";
            LinearLayout item = new LinearLayout(this);
            item.setOrientation(LinearLayout.VERTICAL);
            item.setPadding(dp(14), dp(10), dp(14), dp(10));
            TextView l1 = text(e.subject, 16, tag.equals("  已过期") ? MUTED : TEXT, true);
            TextView l2 = text(e.date + tag + "    " + e.start + " – " + e.end + "    " + durText, 13, MUTED, false);
            item.addView(l1); item.addView(l2);
            item.setOnClickListener(new View.OnClickListener() { @Override public void onClick(View v) { showExamDialog(e); } });
            examList.addView(item);
            if (i < settings.exams.size() - 1) {
                View line = new View(this);
                line.setBackgroundColor(BORDER);
                examList.addView(line, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 1));
            }
        }
        if (settings.exams.isEmpty()) {
            TextView empty = text("还没有考试。点下面的“添加考试”。", 14, MUTED, false);
            empty.setPadding(dp(14), dp(16), dp(14), dp(16));
            examList.addView(empty);
        }
        // 提示：壁纸只在考试“当天”显示考试信息，今天没有考试时只显示时间和日期
        String notice = "";
        if (!settings.exams.isEmpty() && todayCount == 0) {
            ExamSession nxt = null;
            for (ExamSession e : settings.exams) if (e.date.compareTo(today) > 0) { nxt = e; break; } // 列表已按日期排序
            String shows = settings.showCountdown && settings.examEnabled ? "壁纸显示时间、日期和距下一场考试的天数" : "壁纸现在只显示时间和日期";
            notice = nxt != null
                    ? "今天（" + today + "）没有考试，所以" + shows + "。最近的一场在 " + nxt.date + "：" + nxt.subject + " " + nxt.start + "–" + nxt.end + "，当天才会显示考试详情。"
                    : "今天（" + today + "）没有考试，所以壁纸现在只显示时间和日期。";
        } else if (!settings.exams.isEmpty() && !settings.examEnabled) {
            notice = "“在画面上显示考试信息”已关闭，壁纸只显示时间和日期。";
        }
        examNotice.setText(notice);
        examNotice.setVisibility(notice.length() > 0 ? View.VISIBLE : View.GONE);
        examCount.setText("共 " + settings.exams.size() + " 场，今天 " + todayCount + " 场（点一场可修改或删除）");
    }

    private void showExamDialog(final ExamSession editing) {
        final ExamSession w = editing != null ? editing.copy() : newExamDefaults();
        if (!ExamRules.isValidDate(w.date)) w.date = Snapshot.now().dateKey;
        LinearLayout form = new LinearLayout(this);
        form.setOrientation(LinearLayout.VERTICAL);
        form.setPadding(dp(22), dp(8), dp(22), 0);

        form.addView(fieldLabel("日期"));
        final Button dateBtn = flatButton(w.date, false);
        form.addView(dateBtn, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(44)));
        form.addView(fieldLabel("学科（可从列表选，也可以直接输入）"));
        final AutoCompleteTextView subj = new AutoCompleteTextView(this);
        subj.setAdapter(new ArrayAdapter<String>(this, android.R.layout.simple_dropdown_item_1line, ExamRules.SUBJECTS));
        subj.setThreshold(0);
        subj.setSingleLine(true);
        subj.setFilters(new InputFilter[] {new InputFilter.LengthFilter(20)});
        subj.setText(w.subject);
        subj.setHint("例如：数学");
        subj.setOnClickListener(new View.OnClickListener() { @Override public void onClick(View v) { subj.showDropDown(); } });
        subj.setOnFocusChangeListener(new View.OnFocusChangeListener() { @Override public void onFocusChange(View v, boolean f) { if (f) subj.showDropDown(); } });
        form.addView(subj);
        LinearLayout times = new LinearLayout(this);
        final Button startBtn = flatButton(w.start, false), endBtn = flatButton(w.end, false);
        LinearLayout c1 = new LinearLayout(this), c2 = new LinearLayout(this);
        c1.setOrientation(LinearLayout.VERTICAL); c2.setOrientation(LinearLayout.VERTICAL);
        c1.addView(fieldLabel("开始时间")); c1.addView(startBtn, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(44)));
        c2.addView(fieldLabel("结束时间")); c2.addView(endBtn, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(44)));
        times.addView(c1, weight()); times.addView(space(dp(10), 1)); times.addView(c2, weight());
        form.addView(times);

        dateBtn.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                int y = Integer.parseInt(w.date.substring(0, 4)), m = Integer.parseInt(w.date.substring(5, 7)), d = Integer.parseInt(w.date.substring(8, 10));
                new DatePickerDialog(SettingsActivity.this, new DatePickerDialog.OnDateSetListener() {
                    @Override public void onDateSet(DatePicker p, int yy, int mm, int dd) {
                        w.date = String.format("%04d-%02d-%02d", yy, mm + 1, dd); dateBtn.setText(w.date);
                    }
                }, y, m - 1, d).show();
            }
        });
        startBtn.setOnClickListener(timePicker(w, true, startBtn));
        endBtn.setOnClickListener(timePicker(w, false, endBtn));

        AlertDialog.Builder b = new AlertDialog.Builder(this)
                .setTitle(editing == null ? "添加考试" : "修改考试")
                .setView(form)
                .setPositiveButton("保存", null)
                .setNegativeButton("取消", null);
        if (editing != null) b.setNeutralButton("删除", null);
        final AlertDialog dlg = b.create();
        dlg.show();
        // 校验不通过时要让对话框保持打开，所以接管按钮点击
        dlg.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                w.subject = subj.getText().toString().trim();
                List<ExamSession> others = new ArrayList<ExamSession>();
                for (ExamSession x : settings.exams) if (x != editing) others.add(x);
                String err = ExamRules.validate(w, others);
                if (err != null) { message("请检查输入", err); return; }
                if (editing != null) { editing.date = w.date; editing.subject = w.subject; editing.start = w.start; editing.end = w.end; }
                else settings.exams.add(w);
                commit();
                refreshList();
                dlg.dismiss();
                if (!w.date.equals(Snapshot.now().dateKey))
                    Toast.makeText(SettingsActivity.this, "这场考试的日期是 " + w.date + "，到那天壁纸才会显示它（今天只显示时间）", Toast.LENGTH_LONG).show();
            }
        });
        if (editing != null) {
            dlg.getButton(AlertDialog.BUTTON_NEUTRAL).setTextColor(DANGER);
            dlg.getButton(AlertDialog.BUTTON_NEUTRAL).setOnClickListener(new View.OnClickListener() {
                @Override public void onClick(View v) { settings.exams.remove(editing); commit(); refreshList(); dlg.dismiss(); }
            });
        }
    }

    private View.OnClickListener timePicker(final ExamSession w, final boolean isStart, final Button btn) {
        return new View.OnClickListener() {
            @Override public void onClick(View v) {
                int cur = ExamRules.parseTime(isStart ? w.start : w.end);
                new TimePickerDialog(SettingsActivity.this, new TimePickerDialog.OnTimeSetListener() {
                    @Override public void onTimeSet(TimePicker p, int h, int m) {
                        String s = Fmt.pad(h) + ":" + Fmt.pad(m);
                        if (isStart) w.start = s; else w.end = s;
                        btn.setText(s);
                    }
                }, Math.max(0, cur) / 60, Math.max(0, cur) % 60, true).show(); // 24 小时制
            }
        };
    }

    private ExamSession newExamDefaults() {
        Calendar c = Calendar.getInstance();
        int h = Math.min(21, c.get(Calendar.HOUR_OF_DAY) + 1);
        return new ExamSession(Snapshot.now().dateKey, "", Fmt.pad(h) + ":00", Fmt.pad(h + 2) + ":00");
    }

    private void confirmClearToday() {
        final String today = Snapshot.now().dateKey;
        int n = 0;
        for (ExamSession e : settings.exams) if (e.date.equals(today)) n++;
        if (n == 0) { message("提示", "今天没有安排考试。"); return; }
        final int count = n;
        new AlertDialog.Builder(this).setTitle("清空今日考试")
                .setMessage("确定删除今天的全部 " + count + " 场考试吗？")
                .setNegativeButton("取消", null)
                .setPositiveButton("清空", new DialogInterface.OnClickListener() {
                    @Override public void onClick(DialogInterface d, int w) { ExamRules.clearDate(settings.exams, today); commit(); refreshList(); }
                }).show();
    }

    private void message(String title, String msg) {
        new AlertDialog.Builder(this).setTitle(title).setMessage(msg).setPositiveButton("知道了", null).show();
    }

    // =====================================================================
    // 小控件
    // =====================================================================
    private static String posName(int p) { return p <= 15 ? "靠上" : p >= 85 ? "靠下" : p >= 40 && p <= 60 ? "居中" : p < 40 ? "偏上" : "偏下"; }

    private int dp(int v) { return Math.round(v * getResources().getDisplayMetrics().density); }

    private TextView text(String s, int sp, int color, boolean bold) {
        TextView t = new TextView(this);
        t.setText(s); t.setTextSize(sp); t.setTextColor(color);
        if (bold) t.setTypeface(Typeface.DEFAULT_BOLD);
        return t;
    }

    private TextView section(String s) {
        TextView t = text(s, 13, MUTED, true);
        t.setPadding(0, dp(26), 0, dp(6));
        return t;
    }

    private TextView fieldLabel(String s) {
        TextView t = text(s, 13, MUTED, false);
        t.setPadding(0, dp(12), 0, dp(4));
        return t;
    }

    private TextView hint(String s) {
        TextView t = text(s, 12, MUTED, false);
        t.setPadding(0, dp(8), 0, 0);
        t.setLineSpacing(0, 1.15f);
        return t;
    }

    private EditText edit(String value, int inputType, int maxLen) {
        EditText e = new EditText(this);
        e.setText(value); e.setInputType(inputType); e.setSingleLine(true);
        e.setTextSize(16); e.setTextColor(TEXT);
        e.setFilters(new InputFilter[] {new InputFilter.LengthFilter(maxLen)});
        return e;
    }

    private Button flatButton(String label, boolean primary) {
        Button b = new Button(this);
        b.setText(label); b.setAllCaps(false); b.setTextSize(15);
        b.setTextColor(primary ? Color.WHITE : TEXT);
        GradientDrawable g = new GradientDrawable();
        g.setCornerRadius(dp(8));
        g.setColor(primary ? ACCENT : Color.WHITE);
        g.setStroke(dp(1), primary ? ACCENT : BORDER);
        b.setBackground(g);
        b.setStateListAnimator(null);
        b.setMinHeight(0); b.setMinimumHeight(dp(44));
        return b;
    }

    private GradientDrawable border() {
        GradientDrawable g = new GradientDrawable();
        g.setCornerRadius(dp(8)); g.setColor(Color.WHITE); g.setStroke(dp(1), BORDER);
        return g;
    }

    private LinearLayout.LayoutParams weight() {
        return new LinearLayout.LayoutParams(0, dp(44), 1f);
    }

    private View space(int w, int h) { View v = new View(this); v.setLayoutParams(new LinearLayout.LayoutParams(w, h)); return v; }

    private RadioButton radio(String s, int id) {
        RadioButton r = new RadioButton(this);
        r.setText(s); r.setId(id); r.setTextSize(14); r.setTextColor(TEXT);
        r.setPadding(dp(4), dp(8), dp(14), dp(8));
        return r;
    }

    private abstract static class Check { abstract void on(boolean checked); }
    private abstract static class IntSetter { abstract void set(int v); }
    private abstract static class SimpleWatcher implements TextWatcher {
        abstract void changed(String s);
        @Override public void beforeTextChanged(CharSequence s, int a, int b, int c) { }
        @Override public void onTextChanged(CharSequence s, int a, int b, int c) { }
        @Override public void afterTextChanged(Editable e) { changed(e.toString()); }
    }

    private View switchRow(String label, boolean value, final Check cb) {
        Switch s = new Switch(this);
        s.setText(label); s.setTextSize(15); s.setTextColor(TEXT);
        s.setChecked(value);
        s.setPadding(0, dp(10), 0, dp(10));
        s.setOnCheckedChangeListener(new CompoundButton.OnCheckedChangeListener() {
            @Override public void onCheckedChanged(CompoundButton b, boolean c) { cb.on(c); }
        });
        return s;
    }

    /** “前缀 [数字] 后缀” 的一行：数字合法才保存 */
    private View numberRow(String prefix, int value, final int min, final int max, String suffix, final IntSetter setter) {
        LinearLayout row = new LinearLayout(this);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.setPadding(0, dp(4), 0, dp(4));
        row.addView(text(prefix, 14, TEXT, false));
        final EditText e = edit(String.valueOf(value), InputType.TYPE_CLASS_NUMBER, 3);
        e.setGravity(Gravity.CENTER);
        e.setMinWidth(dp(56));
        e.addTextChangedListener(new SimpleWatcher() {
            @Override void changed(String s) {
                try {
                    int v = Integer.parseInt(s.trim());
                    if (v >= min && v <= max) setter.set(v);
                } catch (NumberFormatException ignored) { }
            }
        });
        row.addView(e);
        TextView suf = text(suffix, 14, TEXT, false);
        suf.setSingleLine(false);
        row.addView(suf, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        return row;
    }
}
