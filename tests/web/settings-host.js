// 设置窗口测试用的“假主程序”：用 Playwright 拦截 https://examclock.local/ 的请求，
// 和 C# 的 SettingsForm 一样返回 settings.html（替换主题变量占位符）和 index.html，
// 并模拟 WebView2 的 chrome.webview 消息通道。
const fs = require('fs');
const path = require('path');
const WEB = path.resolve(__dirname, '../../src/ExamClock/Web');
const ORIGIN = 'https://examclock.local';

// 与 Models/WebAssets.cs 的 ExtractThemeVars / BuildSettingsHtml 相同的规则
function extractThemeVars(indexHtml) {
  const a = indexHtml.indexOf(':root, body.theme-dark {'); if (a < 0) return null;
  const b = indexHtml.indexOf('body.theme-light {', a); if (b < 0) return null;
  const c = indexHtml.indexOf('\n}', b); if (c < 0) return null;
  return indexHtml.substring(a, c + 2);
}
function buildSettingsHtml() {
  const s = fs.readFileSync(path.join(WEB, 'settings.html'), 'utf8');
  const v = extractThemeVars(fs.readFileSync(path.join(WEB, 'index.html'), 'utf8'));
  const r = v ? s.replace('/*@THEME_VARS@*/', '/* 以下变量取自 index.html */\n' + v) : s;
  return applyAppName(r);
}

const DEFAULT_STATE = {
  examTitle: '2026年期末考试', roomNo: '12', examEnabled: true,
  theme: 'dark', hour12: false, showSeconds: true, fontScale: 1, opacity: 1, topMost: false, effects: true, glassEffect: true,
  warnMinutes: 15, sound: false, showUpcoming: true, showCountdown: true, autoDeleteExpired: false, nextLeadMinutes: 30, endHoldMinutes: 30,
  wallpaperMode: false, wallpaperMonitor: '', autoStart: false, exams: [],
};
// “关于”页面的文字：和 C# 一样直接取自 Models/AppInfo.cs，版本号取自 ExamClock.csproj 的 <Version>（不在测试里另写一份）
const SRC = path.resolve(__dirname, '../../src/ExamClock');
function readAbout() {
  const cs = fs.readFileSync(path.join(SRC, 'Models/AppInfo.cs'), 'utf8');
  const c = (n) => { const m = cs.match(new RegExp('const string ' + n + ' = "([^"]*)"')); if (!m) throw new Error('AppInfo.cs 缺少 ' + n); return m[1]; };
  const ver = fs.readFileSync(path.join(SRC, 'ExamClock.csproj'), 'utf8').match(/<Version>([^<]+)<\/Version>/)[1];
  return { name: c('Name'), version: ver, tagline: c('Tagline'), author: c('Author'), credit: c('Credit'), repoUrl: c('RepoUrl') };
}
const ABOUT = readAbout();
// 与 WebAssets.ApplyAppName 相同：页面标题里的 @APP_NAME@ 换成 AppInfo.Name
function applyAppName(html) { return html.split('@APP_NAME@').join(ABOUT.name); }
const DEFAULT_INFO = {
  about: ABOUT,
  version: ABOUT.version, settingsPath: '%AppData%\\ExamClock\\settings.json', logPath: 'D:\\桌面时钟\\logs',
  monitors: [{ key: '', name: '主显示器（默认）' }, { key: '\\\\.\\DISPLAY1', name: '显示器 1（主）  1920×1080' }, { key: '\\\\.\\DISPLAY2', name: '显示器 2  1280×1024' }],
  wallpaperActive: false, winRadius: 8,
};

/** 打开设置页面。opts: {state, info, page, autoReply(默认 true), viewport} */
async function openSettings(browser, opts = {}) {
  const page = await browser.newPage({ viewport: opts.viewport || { width: 760, height: 520 }, deviceScaleFactor: opts.dpr || 1 });
  if (opts.time) await page.clock.install({ time: new Date(opts.time) });
  await page.route(ORIGIN + '/**', (route) => {
    const p = new URL(route.request().url()).pathname;
    if (p === '/settings.html') return route.fulfill({ contentType: 'text/html; charset=utf-8', body: buildSettingsHtml() });
    if (p === '/img/about.webp') return route.fulfill({ contentType: 'image/webp', body: fs.readFileSync(path.join(WEB, 'img/about.webp')) });
    if (p === '/index.html') return route.fulfill({ contentType: 'text/html; charset=utf-8', body: applyAppName(fs.readFileSync(path.join(WEB, 'index.html'), 'utf8')) });
    return route.fulfill({ status: 404, body: '' });
  });
  const state = Object.assign({}, DEFAULT_STATE, opts.state || {});
  const info = Object.assign({}, DEFAULT_INFO, opts.info || {});
  await page.exposeFunction('__hostReceive', () => {});
  await page.addInitScript(({ state, info, startPage, autoReply }) => {
    if (window.top !== window) return; // 只模拟主框架（和 WebView2 一样，iframe 里没有 chrome.webview）
    // ---- 与 Models/ExamEditor.cs、Models/ExamRules.cs 相同的规则（C# 那边有单元测试；这里只为页面测试提供同样的回答）----
    const pad = (n) => (n < 10 ? '0' : '') + n;
    const parseT = (s) => { const m = /^(\d+):(\d{2})$/.exec(String(s || '').trim()); if (!m) return null; const h = +m[1], mi = +m[2]; return h <= 23 && mi <= 59 ? h * 60 + mi : null; };
    const normT = (v) => { const raw = String(v || '').trim(); let t = raw.replace(/：/g, ':').replace(/\./g, ':');
      if (/^\d{3,4}$/.test(t)) t = t.slice(0, -2) + ':' + t.slice(-2); else if (/^\d{1,2}$/.test(t)) t += ':00';
      const m = parseT(t); return m === null ? raw : pad(Math.floor(m / 60)) + ':' + pad(m % 60); };
    const norm = (e) => ({ date: String(e.date || '').trim(), subject: String(e.subject || '').trim(), start: normT(e.start), end: normT(e.end) });
    const same = (a, b) => { const x = norm(a), y = norm(b); return x.date === y.date && x.subject === y.subject && x.start === y.start && x.end === y.end; };
    function validate(c, others) {
      if (!c.subject) return ['请选择或输入考试科目。', 'subject'];
      if (c.subject.length > 20) return ['科目名称太长了，请控制在 20 个字以内。', 'subject'];
      if (!/^\d{4}-\d{2}-\d{2}$/.test(c.date)) return ['考试日期格式不正确。', 'date'];
      const s = parseT(c.start), e = parseT(c.end);
      if (s === null) return ['开始时间格式不正确，应为“时:分”，例如 09:00。', 'time'];
      if (e === null) return ['结束时间格式不正确，应为“时:分”，例如 11:00。', 'time'];
      if (e === s) return ['开始时间和结束时间不能相同。', 'time'];
      if (e < s) return [`结束时间（${c.end}）早于开始时间（${c.start}），请检查。本软件不支持跨越午夜的考试。`, 'time'];
      if (e - s < 5) return ['考试时长不能少于 5 分钟，请检查开始和结束时间。', 'time'];
      for (const o of others) {
        if (o.date !== c.date) continue;
        const os = parseT(o.start), oe = parseT(o.end);
        if (os === null || oe === null) continue;
        if (s < oe && os < e) return [`这场考试（${c.start}–${c.end}）与已有的“${o.subject} ${o.start}–${o.end}”时间重叠，请调整时间。`, 'time'];
      }
      return null;
    }
    const sort = (l) => l.sort((a, b) => a.date < b.date ? -1 : a.date > b.date ? 1 : (parseT(a.start) || 0) - (parseT(b.start) || 0));
    function examApply(list, m) {
      window.__examOps = (window.__examOps || 0) + 1;
      if (m.op === 'add') { const e = norm(m.exam); const v = validate(e, list); if (v) return { error: v[0], field: v[1] };
        list.push(e); sort(list); return { exam: e, count: 1, changed: true, removed: [] }; }
      if (m.op === 'update') { const i = list.findIndex(x => same(x, m.orig));
        if (i < 0) return { error: '找不到这场考试（可能刚被删除或在别处修改过），请重新打开它。', field: 'other' };
        const e = norm(m.exam); if (same(list[i], e)) return { exam: list[i], removed: [] };
        const v = validate(e, list.filter((_, k) => k !== i)); if (v) return { error: v[0], field: v[1] };
        list[i] = e; sort(list); return { exam: e, count: 1, changed: true, removed: [] }; }
      if (m.op === 'delete') { const removed = []; for (const it of m.exams || []) { const i = list.findIndex(x => same(x, it)); if (i >= 0) removed.push(...list.splice(i, 1)); }
        return { removed, count: removed.length, changed: removed.length > 0 }; }
      if (m.op === 'restore') { let n = 0; const failed = [];
        for (const it of m.exams || []) { const e = norm(it); if (list.some(x => same(x, e))) continue; const v = validate(e, list);
          if (v && v[0].includes('重叠')) { failed.push(`“${e.subject} ${e.start}–${e.end}”：${v[0]}`); continue; } list.push(e); n++; }
        if (n) sort(list);
        return { count: n, changed: n > 0, removed: [], error: failed.length ? '有 ' + failed.length + ' 场没能恢复：' + failed.join('；') : null, field: failed.length ? 'other' : null }; }
      return { error: '未知的考试操作：' + m.op, field: 'other' };
    }
    state.exams = sort((state.exams || []).map(e => Object.assign({}, e))); // 设置文件里本来就是按时间排好的
    window.__hostState = state;
    const listeners = [];
    window.__sent = [];
    window.__hostPost = (m) => listeners.forEach(f => f({ data: m }));
    window.chrome = window.chrome || {};
    window.chrome.webview = {
      postMessage: (m) => {
        window.__sent.push(m);
        if (!autoReply) return;
        setTimeout(() => {
          if (m.type === 'ready') window.__hostPost({ type: 'init', state, info, page: startPage });
          else if (m.type === 'set') { state[m.key] = m.value; window.__hostPost({ type: 'saved', key: m.key }); }
          else if (m.type === 'exam') {
            // 和 C# 一样：先回结果，有变化再推新列表
            const r = examApply(state.exams, m);
            window.__hostPost(Object.assign({ type: 'examResult', id: m.id, op: m.op }, r));
            if (r.changed) window.__hostPost({ type: 'state', state: Object.assign({}, state, { exams: state.exams.map(e => Object.assign({}, e)) }) });
          }
        }, window.__hostDelay ?? 5);
      },
      addEventListener: (t, f) => { if (t === 'message') listeners.push(f); },
    };
  }, { state, info, startPage: opts.page || 'exam', autoReply: opts.autoReply !== false });
  await page.goto(ORIGIN + '/settings.html');
  await page.waitForFunction(() => window.settingsUI && window.__sent.some(m => m.type === 'ready'));
  await page.waitForTimeout(opts.settle ?? 700); // 打开动画 + 预览加载
  return page;
}
module.exports = { ABOUT, openSettings, buildSettingsHtml, extractThemeVars, ORIGIN, DEFAULT_STATE, DEFAULT_INFO };
