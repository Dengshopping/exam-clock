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
  return v ? s.replace('/*@THEME_VARS@*/', '/* 以下变量取自 index.html */\n' + v) : s;
}

const DEFAULT_STATE = {
  examTitle: '2026年期末考试', roomNo: '12', examEnabled: true,
  theme: 'dark', hour12: false, showSeconds: true, fontScale: 1, opacity: 1, topMost: false, effects: true, glassEffect: true,
  warnMinutes: 15, sound: false, showUpcoming: true, showCountdown: true, autoDeleteExpired: false, nextLeadMinutes: 30, endHoldMinutes: 30,
  wallpaperMode: false, wallpaperMonitor: '', autoStart: false, exams: [],
};
const DEFAULT_INFO = {
  version: '1.0.0', settingsPath: '%AppData%\\ExamClock\\settings.json', logPath: 'D:\\考场时钟\\logs',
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
    if (p === '/index.html') return route.fulfill({ contentType: 'text/html; charset=utf-8', body: fs.readFileSync(path.join(WEB, 'index.html'), 'utf8') });
    return route.fulfill({ status: 404, body: '' });
  });
  const state = Object.assign({}, DEFAULT_STATE, opts.state || {});
  const info = Object.assign({}, DEFAULT_INFO, opts.info || {});
  await page.exposeFunction('__hostReceive', () => {});
  await page.addInitScript(({ state, info, startPage, autoReply }) => {
    if (window.top !== window) return; // 只模拟主框架（和 WebView2 一样，iframe 里没有 chrome.webview）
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
          else if (m.type === 'set') window.__hostPost({ type: 'saved', key: m.key });
        }, 5);
      },
      addEventListener: (t, f) => { if (t === 'message') listeners.push(f); },
    };
  }, { state, info, startPage: opts.page || 'exam', autoReply: opts.autoReply !== false });
  await page.goto(ORIGIN + '/settings.html');
  await page.waitForFunction(() => window.settingsUI && window.__sent.some(m => m.type === 'ready'));
  await page.waitForTimeout(opts.settle ?? 700); // 打开动画 + 预览加载
  return page;
}
module.exports = { openSettings, buildSettingsHtml, extractThemeVars, ORIGIN, DEFAULT_STATE, DEFAULT_INFO };
