// 设置窗口（Web/settings.html）自动化测试：真实 Chromium + 模拟的主程序消息通道。
// 运行：NODE_PATH=/opt/node-tools/node_modules TZ=Asia/Shanghai node settings.test.js
// 覆盖：分类和设置项归属、开关/加减/分段/输入框的自动保存、错误提示、关闭（按钮/Esc/程序要求）、拖动、键盘操作、
//       主题、玻璃质感开关、壁纸模式关折射、不支持时降级、帧率低自动降级、折射 ≤ 30fps、暂停、预览时钟、考试列表、对比度、布局不溢出。
const { chromium } = require('playwright');
const assert = require('assert');
const { openSettings, DEFAULT_STATE, ABOUT, ORIGIN } = require('./settings-host');
const fs = require('fs'), path = require('path');

let passed = 0, failed = 0;
async function test(name, fn) {
  if (process.env.ONLY && !name.includes(process.env.ONLY)) return;
  try { await fn(); passed++; console.log('  ✓ ' + name); }
  catch (e) { failed++; console.log('  ✗ ' + name + '\n      ' + (e.stack || e).toString().split('\n').filter(l => !/^\s*at /.test(l)).slice(0, 40).join('\n      ')); }
}
const sent = (p, type) => p.evaluate((t) => window.__sent.filter(m => !t || m.type === t), type);
const clearSent = (p) => p.evaluate(() => { window.__sent.length = 0; });
const hostPost = (p, m) => p.evaluate((m) => window.__hostPost(m), m);
const cards = (p) => p.$$eval('#cards .card:not(.editing)', (c) => c.map(x => [x.querySelector('.subj').textContent, x.querySelector('.time').textContent, x.querySelector('.tag').textContent, x.classList[1]]));

// PROGRESS.md 3.5（已确认）：每个分类里应有的设置项
const EXPECTED = {
  exam: ['examTitle', 'roomNo', 'examEnabled'],
  appearance: ['theme', 'hour12', 'showSeconds', 'fontScale', 'opacity', 'topMost', 'effects', 'glassEffect'],
  remind: ['warnMinutes', 'sound', 'nextLeadMinutes', 'endHoldMinutes', 'showUpcoming', 'showCountdown', 'autoDeleteExpired'],
  wallpaper: ['wallpaperMode'],
  general: ['autoStart'],
};

const D = '2026-12-11';
const EXAMS = [
  { date: D, subject: '数学', start: '14:30', end: '16:30' },
  { date: D, subject: '语文', start: '08:30', end: '11:00' },
  { date: D, subject: '英语', start: '17:00', end: '18:00' },
  { date: '2026-12-12', subject: '物理', start: '09:00', end: '10:30' },
];

// 对比度按 WCAG 公式计算：文字颜色取 CSS 实际值（含半透明），背景取“隐藏文字后”的实际渲染像素
// （玻璃、色块都算进去）。每个区域取最差的 5% 像素，色块飘到哪里都要够清楚。
async function contrasts(browser, page, items) {
  const hide = await page.addStyleTag({ content: '*{color:transparent!important;-webkit-text-fill-color:transparent!important;transition:none!important;text-shadow:none!important}' });
  await page.waitForTimeout(80);
  const png = await page.screenshot();
  await hide.evaluate((n) => n.remove());
  const dec = await browser.newPage();
  const r = await dec.evaluate(async ({ b64, items }) => {
    const img = new Image(); img.src = 'data:image/png;base64,' + b64; await img.decode();
    const c = document.createElement('canvas'); c.width = img.width; c.height = img.height;
    const g = c.getContext('2d'); g.drawImage(img, 0, 0);
    const lin = (v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); };
    const L = (r, g, b) => 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b);
    return items.map(({ box, rgba }) => {
      const [fr, fg, fb, fa] = rgba;
      const d = g.getImageData(Math.round(box.x), Math.round(box.y), Math.max(1, Math.round(box.width)), Math.max(1, Math.round(box.height))).data;
      const cr = [];
      for (let i = 0; i < d.length; i += 4) {
        const lt = L(fa * fr + (1 - fa) * d[i], fa * fg + (1 - fa) * d[i + 1], fa * fb + (1 - fa) * d[i + 2]);
        const lb = L(d[i], d[i + 1], d[i + 2]);
        cr.push((Math.max(lt, lb) + 0.05) / (Math.min(lt, lb) + 0.05));
      }
      cr.sort((a, b) => a - b);
      return cr[Math.floor(cr.length * 0.05)];
    });
  }, { b64: png.toString('base64'), items });
  await dec.close();
  return r;
}

(async () => {
  const browser = await chromium.launch();

  console.log('布局和设置项');
  await test('5 个分类按顺序排列，各分类里的设置项与 PROGRESS.md 3.5 一致，没有遗漏或放错', async () => {
    const p = await openSettings(browser);
    const tabs = await p.$$eval('#tabs .nav-item', (b) => b.map(x => [x.dataset.page, x.textContent.trim()]));
    assert.deepStrictEqual(tabs, [['exam', '考试'], ['appearance', '外观'], ['remind', '提醒'], ['wallpaper', '壁纸'], ['general', '通用']]);
    // “关于”单独在导航最下方，不在 5 个分类里
    assert.deepStrictEqual(await p.$$eval('#tabs-bottom .nav-item', (b) => b.map(x => [x.dataset.page, x.textContent.trim()])), [['about', '关于']]);
    for (const [pg, keys] of Object.entries(EXPECTED)) {
      const got = await p.$$eval(`#page-${pg} .row[data-key]`, (r) => r.map(x => x.dataset.key));
      assert.deepStrictEqual(got.sort(), keys.slice().sort(), pg);
    }
    // 壁纸：显示器选择；通用：关于 + 两个并排按钮；考试：考试列表 + 添加按钮
    assert.equal(await p.$$eval('#monitors .opt', (x) => x.length), 3);
    const b1 = await p.$('#open-settings-dir'), b2 = await p.$('#open-log-dir');
    await p.evaluate(() => window.settingsUI.showPage('general'));
    const r1 = await b1.boundingBox(), r2 = await b2.boundingBox();
    assert.ok(Math.abs(r1.y - r2.y) < 1 && r2.x > r1.x + r1.width, '两个按钮并排');
    assert.ok(await p.$('#page-exam #add-exam'));
    // 每一行都有名称和灰色说明
    const rows = await p.$$eval('.row[data-key]', (r) => r.map(x => [x.querySelector('.name').textContent, x.querySelector('.desc').textContent]));
    assert.ok(rows.every(([n, d]) => n.length > 0 && d.length > 4));
    await p.close();
  });

  await test('窗口 760×520：左侧导航约 180px，带实时预览时钟；所有分类都不横向溢出、控件不重叠', async () => {
    const p = await openSettings(browser, { state: { exams: EXAMS }, time: `${D}T15:12:30` });
    const nav = await p.$eval('#nav', (n) => n.getBoundingClientRect().width);
    assert.equal(nav, 180);
    for (const pg of Object.keys(EXPECTED)) {
      await p.evaluate((pg) => window.settingsUI.showPage(pg), pg);
      const bad = await p.evaluate(() => {
        const out = [];
        const pages = document.getElementById('pages');
        if (pages.scrollWidth > pages.clientWidth + 1) out.push('横向溢出');
        for (const row of document.querySelectorAll('.page.show .row')) {
          const l = row.querySelector('.lbl').getBoundingClientRect(), c = row.querySelector('.ctl').getBoundingClientRect();
          if (l.right > c.left + 1) out.push('重叠 ' + row.dataset.key);
          if (c.right > row.getBoundingClientRect().right + 1) out.push('超出 ' + row.dataset.key);
        }
        return out;
      });
      assert.deepStrictEqual(bad, [], pg);
    }
    await p.close();
  });

  console.log('自动保存');
  await test('开关：点击立即切换并发给主程序保存，右下角显示“已保存”；没有保存/取消按钮', async () => {
    const p = await openSettings(browser, { page: 'appearance' });
    assert.equal(await p.$$eval('button', (b) => b.filter(x => !x.closest('#modal') && /^(保存|取消)$/.test(x.textContent.trim())).length), 0, '没有保存/取消按钮（删除确认框里的“取消”除外）');
    await clearSent(p);
    const t = '.row[data-key="topMost"] .toggle';
    assert.equal(await p.getAttribute(t, 'aria-checked'), 'false');
    await p.click(t);
    assert.equal(await p.getAttribute(t, 'aria-checked'), 'true');
    assert.deepStrictEqual(await sent(p, 'set'), [{ type: 'set', key: 'topMost', value: true }]);
    await p.waitForSelector('#toast.show');
    assert.equal(await p.textContent('#toast-text'), '已保存');
    await p.waitForTimeout(1700);
    assert.equal(await p.$eval('#toast', (e) => e.classList.contains('show')), false, '提示会自动消失');
    await p.close();
  });

  await test('加减按钮：连续点击只保存最后的值；到达上下限后按钮变灰', async () => {
    const p = await openSettings(browser, { page: 'appearance' });
    await clearSent(p);
    const plus = '.row[data-key="fontScale"] .stepper button:last-child';
    for (let i = 0; i < 3; i++) await p.click(plus);
    assert.equal(await p.textContent('.row[data-key="fontScale"] .val'), '115%');
    await p.waitForTimeout(500);
    assert.deepStrictEqual(await sent(p, 'set'), [{ type: 'set', key: 'fontScale', value: 1.15 }]);
    assert.equal(await p.$eval('.row[data-key="opacity"] .stepper button:last-child', (b) => b.disabled), true, '透明度已是 100%');
    for (let i = 0; i < 7; i++) await p.click('.row[data-key="opacity"] .stepper button:first-child');
    assert.equal(await p.textContent('.row[data-key="opacity"] .val'), '30%');
    assert.equal(await p.$eval('.row[data-key="opacity"] .stepper button:first-child', (b) => b.disabled), true);
    await p.close();
  });

  await test('输入框：回车保存（去掉首尾空格），停止输入 0.8 秒也自动保存；不会每个字都保存', async () => {
    const p = await openSettings(browser);
    await clearSent(p);
    const inp = '.row[data-key="examTitle"] input';
    await p.fill(inp, '');
    await p.type(inp, '  期中考试 ');
    await p.keyboard.press('Enter');
    let s = await sent(p, 'set');
    assert.deepStrictEqual(s, [{ type: 'set', key: 'examTitle', value: '期中考试' }]);
    await clearSent(p);
    await p.fill('.row[data-key="roomNo"] input', '7');
    await p.waitForTimeout(400);
    assert.equal((await sent(p, 'set')).length, 0);
    await p.waitForTimeout(600);
    assert.deepStrictEqual(await sent(p, 'set'), [{ type: 'set', key: 'roomNo', value: '7' }]);
    await p.close();
  });

  await test('主程序拒绝时：对应行下方显示中文原因，右下角提示“没有保存”', async () => {
    const p = await openSettings(browser, { autoReply: false });
    await hostPost(p, { type: 'init', state: DEFAULT_STATE, info: {} });
    await p.fill('.row[data-key="examTitle"] input', '某某');
    await p.keyboard.press('Enter');
    await hostPost(p, { type: 'saved', key: 'examTitle', error: '考试名称太长了，请控制在 50 个字以内。' });
    assert.equal(await p.$eval('.row[data-key="examTitle"]', (r) => r.classList.contains('has-err')), true);
    assert.equal(await p.textContent('#e-examTitle'), '考试名称太长了，请控制在 50 个字以内。');
    assert.ok(await p.isVisible('#e-examTitle'));
    assert.ok((await p.textContent('#toast-text')).startsWith('没有保存'));
    await p.close();
  });

  await test('别处（右键菜单等）改了设置：界面同步；还没发出去的修改不会被覆盖', async () => {
    const p = await openSettings(browser, { page: 'appearance' });
    await p.click('.row[data-key="fontScale"] .stepper button:last-child'); // 正在等待保存（350ms）
    await hostPost(p, { type: 'state', state: Object.assign({}, DEFAULT_STATE, { theme: 'light', topMost: true, fontScale: 1 }) });
    assert.equal(await p.$eval('body', (b) => b.classList.contains('theme-light')), true);
    assert.equal(await p.getAttribute('.row[data-key="topMost"] .toggle', 'aria-checked'), 'true');
    assert.equal(await p.textContent('.row[data-key="fontScale"] .val'), '105%');
    await p.waitForTimeout(500);
    assert.deepStrictEqual((await sent(p, 'set')).pop(), { type: 'set', key: 'fontScale', value: 1.05 });
    await p.close();
  });

  console.log('窗口操作');
  await test('关闭按钮、Esc、程序要求关闭：都先播放关闭动画，保存正在输入的内容，再通知程序关闭', async () => {
    for (const how of ['button', 'esc', 'host']) {
      const p = await openSettings(browser);
      await clearSent(p);
      await p.fill('.row[data-key="roomNo"] input', '9'); // 还没到 0.8 秒
      if (how === 'button') await p.click('#close');
      else if (how === 'esc') await p.keyboard.press('Escape');
      else await hostPost(p, { type: 'close' });
      assert.equal(await p.$eval('body', (b) => b.classList.contains('closing')), true, how);
      let s = await sent(p);
      assert.ok(s.some(m => m.type === 'set' && m.key === 'roomNo' && m.value === '9'), how + '：先保存');
      assert.ok(!s.some(m => m.type === 'closeReady'), how + '：动画播完前不关');
      await p.waitForTimeout(260);
      s = await sent(p);
      assert.ok(s.some(m => m.type === 'closeReady'), how);
      await p.close();
    }
  });

  await test('拖动：按住顶部区域或预览区通知程序拖动窗口；按在按钮、输入框上不会拖动', async () => {
    const p = await openSettings(browser);
    await clearSent(p);
    await p.mouse.move(300, 20); await p.mouse.down(); await p.mouse.up();
    await p.mouse.move(80, 50); await p.mouse.down(); await p.mouse.up();
    assert.equal((await sent(p, 'drag')).length, 2);
    await clearSent(p);
    const c = await p.$('#close'); const cb = await c.boundingBox();
    await p.mouse.move(cb.x + 5, cb.y + 5); await p.mouse.down(); await p.mouse.up();
    const ib = await (await p.$('.row[data-key="examTitle"] input')).boundingBox();
    await p.mouse.move(ib.x + 5, ib.y + 5); await p.mouse.down(); await p.mouse.up();
    assert.equal((await sent(p, 'drag')).length, 0);
    await p.close();
  });

  await test('键盘：Tab 能走到导航和每个控件，焦点有清晰的紫色描边；上下方向键切换分类；回车/空格切换开关', async () => {
    const p = await openSettings(browser);
    const seen = [];
    for (let i = 0; i < 14; i++) {
      await p.keyboard.press('Tab');
      seen.push(await p.evaluate(() => {
        const a = document.activeElement, cs = getComputedStyle(a);
        return { id: a.id || a.className || a.tagName, outline: cs.outlineStyle !== 'none' && parseFloat(cs.outlineWidth) >= 2 };
      }));
    }
    assert.ok(seen.some(s => s.id === 'tab-exam'), '导航');
    assert.ok(seen.some(s => s.id === 'close'), '关闭按钮');
    assert.ok(seen.some(s => s.id === 'text'), '输入框');
    assert.ok(seen.some(s => s.id === 'toggle'), '开关');
    assert.ok(seen.every(s => s.outline), '每个焦点都有描边：' + JSON.stringify(seen.filter(s => !s.outline)));
    assert.ok(seen.filter(s => s.id === 'tab-exam').length >= 2, 'Tab 到最后一个控件后回到第一个，焦点不跑出窗口');
    await p.focus('#tab-exam');
    await p.keyboard.press('Shift+Tab');
    assert.equal(await p.evaluate(() => document.activeElement.id), 'add-exam', 'Shift+Tab 反向循环');
    await p.focus('#tab-exam');
    await p.keyboard.press('ArrowDown');
    assert.equal(await p.getAttribute('#tab-appearance', 'aria-selected'), 'true');
    assert.ok(await p.isVisible('#page-appearance'));
    assert.equal(await p.textContent('#page-title'), '外观');
    await p.focus('.row[data-key="showSeconds"] .toggle');
    await clearSent(p);
    await p.keyboard.press('Enter');
    await p.keyboard.press(' ');
    assert.deepStrictEqual((await sent(p, 'set')).map(m => m.value), [false, true]);
    await p.evaluate(() => window.settingsUI.showPage('remind'));
    await p.focus('.row[data-key="warnMinutes"] .val');
    await p.keyboard.press('ArrowUp');
    assert.equal(await p.textContent('.row[data-key="warnMinutes"] .val'), '16 分钟');
    await p.close();
  });

  await test('切换分类：内容区约 200ms 淡入并轻微上移；选中项是淡紫色背景', async () => {
    const p = await openSettings(browser);
    await p.click('#tab-remind');
    await p.waitForTimeout(250);
    const anim = await p.$eval('#page-remind', (e) => { const cs = getComputedStyle(e); return [cs.animationName, cs.animationDuration]; });
    assert.deepStrictEqual(anim, ['pageIn', '0.2s']);
    const bg = await p.$eval('#tab-remind', (e) => getComputedStyle(e).backgroundColor);
    assert.match(bg, /rgba\(157, 107, 255, 0\.2/);
    await p.close();
  });

  console.log('玻璃质感与性能');
  await test('颜色和玻璃参数直接取自时钟页面（index.html）的变量', async () => {
    const p = await openSettings(browser);
    const v = await p.evaluate(() => { const cs = getComputedStyle(document.body); return ['--accent', '--glass-blur', '--glass-tint', '--glass-radius', '--blob-blur'].map(k => cs.getPropertyValue(k).trim()); });
    assert.deepStrictEqual(v, ['#9D6BFF', '24px', '0.08', '18px', '45px']);
    assert.ok((await p.content()).includes('以下变量取自 index.html'));
    const bf = await p.$eval('#glass', (e) => getComputedStyle(e).backdropFilter);
    assert.equal(bf, 'blur(24px) saturate(1.6)');
    await p.close();
  });

  await test('边缘折射：只在四周窄带（中间清晰），动画限制在 15fps（要求 ≤ 30fps）', async () => {
    const p = await openSettings(browser);
    const edges = await p.$$eval('.edge', (e) => e.map(x => { const r = x.getBoundingClientRect(); return [Math.min(r.width, r.height), getComputedStyle(x).backdropFilter]; }));
    assert.equal(edges.length, 4);
    assert.ok(edges.every(([w, f]) => w <= 16 && /url/.test(f)), JSON.stringify(edges));
    const f0 = await p.evaluate(() => window.__refract.frames);
    await p.waitForTimeout(2000);
    const fps = (await p.evaluate(() => window.__refract.frames) - f0) / 2;
    assert.ok(fps <= 15.5 && fps >= 8, 'fps=' + fps);
    await p.close();
  });

  await test('关闭“玻璃质感”：退回普通半透明卡片，色块和折射全部停止；再打开恢复', async () => {
    const p = await openSettings(browser, { page: 'appearance' });
    await p.click('.row[data-key="glassEffect"] .toggle');
    const st = await p.evaluate(() => ({ cls: document.body.className, blobs: getComputedStyle(document.getElementById('blobs')).display,
      bf: getComputedStyle(document.getElementById('glass')).backdropFilter, edge: getComputedStyle(document.querySelector('.edge')).display, run: window.__refract.running }));
    assert.ok(st.cls.includes('no-glass'));
    assert.equal(st.blobs, 'none'); assert.equal(st.bf, 'none'); assert.equal(st.edge, 'none'); assert.equal(st.run, false);
    const f0 = await p.evaluate(() => window.__refract.frames);
    await p.waitForTimeout(500);
    assert.equal(await p.evaluate(() => window.__refract.frames), f0, '折射不再刷新');
    await p.click('.row[data-key="glassEffect"] .toggle');
    assert.equal(await p.evaluate(() => window.__refract.running), true);
    await p.close();
  });

  await test('动态壁纸模式下：自动关闭折射，只保留普通毛玻璃', async () => {
    const p = await openSettings(browser, { info: { wallpaperActive: true }, page: 'wallpaper' });
    const st = await p.evaluate(() => ({ cls: document.body.className, run: window.__refract.running, bf: getComputedStyle(document.getElementById('glass')).backdropFilter }));
    assert.ok(st.cls.includes('no-refract') && !st.cls.includes('no-glass'));
    assert.equal(st.run, false);
    assert.equal(st.bf, 'blur(24px) saturate(1.6)');
    assert.equal(await p.getAttribute('.row[data-key="wallpaperMode"] .toggle', 'aria-checked'), 'true', '开关显示实际状态');
    await p.close();
  });

  await test('系统不支持毛玻璃时：自动退回普通卡片，不报错', async () => {
    const errors = [];
    const ctx = await browser.newContext();
    await ctx.addInitScript(() => { const orig = CSS.supports.bind(CSS); CSS.supports = (a, b) => (/backdrop-filter/.test(a) ? false : orig(a, b)); });
    const p = await openSettings({ newPage: (o) => ctx.newPage(o) });
    p.on('pageerror', (e) => errors.push(e.message));
    const st = await p.evaluate(() => ({ cls: document.body.className, run: window.__refract.running }));
    assert.ok(st.cls.includes('no-glass')); assert.equal(st.run, false);
    assert.deepStrictEqual(errors, []);
    await ctx.close();
  });

  await test('帧率明显下降（电脑太忙）：3 秒内自动关闭折射，记录日志，不报错', async () => {
    const p = await openSettings(browser);
    await clearSent(p);
    // 让页面每 300ms 忙 280ms（只剩几帧/秒），模拟很卡的电脑
    await p.evaluate(() => { window.__busy = setInterval(() => { const t = performance.now(); while (performance.now() - t < 280) { } }, 300); });
    await p.waitForFunction(() => window.__refract.degraded, null, { timeout: 12000 });
    await p.evaluate(() => clearInterval(window.__busy));
    const st = await p.evaluate(() => ({ cls: document.body.className, run: window.__refract.running }));
    assert.ok(st.cls.includes('no-refract') && !st.cls.includes('no-glass'), '仍是普通毛玻璃');
    assert.equal(st.run, false);
    assert.ok((await sent(p, 'log')).some(m => /自动关闭边缘折射/.test(m.text)));
    await p.close();
  });

  await test('暂停（被挡住/不可见）：色块、折射、预览时钟都停下；恢复后继续', async () => {
    const p = await openSettings(browser);
    await hostPost(p, { type: 'active', value: false });
    const st = await p.evaluate(() => ({
      paused: document.body.classList.contains('paused'), run: window.__refract.running,
      blob: getComputedStyle(document.querySelector('.blob')).animationPlayState,
      preview: document.getElementById('preview-frame').contentDocument.body.classList.contains('paused'),
    }));
    assert.deepStrictEqual(st, { paused: true, run: false, blob: 'paused', preview: true });
    const f0 = await p.evaluate(() => window.__refract.frames);
    await p.waitForTimeout(400);
    assert.equal(await p.evaluate(() => window.__refract.frames), f0);
    await hostPost(p, { type: 'active', value: true });
    const st2 = await p.evaluate(() => ({ paused: document.body.classList.contains('paused'), run: window.__refract.running,
      preview: document.getElementById('preview-frame').contentDocument.body.classList.contains('paused') }));
    assert.deepStrictEqual(st2, { paused: false, run: true, preview: false });
    await p.close();
  });

  await test('色块漂移：3 团（紫/蓝/青），周期 7～10 秒，用 steps() 分级（省 CPU）', async () => {
    const p = await openSettings(browser);
    const b = await p.$$eval('.blob', (x) => x.map(e => { const cs = getComputedStyle(e); return [parseFloat(cs.animationDuration), cs.animationTimingFunction, cs.backgroundImage.match(/rgb\([^)]*\)/)[0]]; }));
    assert.equal(b.length, 3);
    assert.ok(b.every(([d, tf]) => d >= 7 && d <= 10 && /steps/.test(tf)), JSON.stringify(b));
    assert.deepStrictEqual(b.map(x => x[2]), ['rgb(124, 77, 255)', 'rgb(46, 123, 255)', 'rgb(34, 211, 197)']);
    await p.close();
  });

  await test('打开动画：弹性缩放 + 模糊淡入（约 0.56 秒），结束后去掉', async () => {
    const p = await openSettings(browser, { settle: 0 });
    const a = await p.$eval('#ui', (e) => [getComputedStyle(e).animationName, getComputedStyle(e).animationTimingFunction]);
    assert.equal(a[0], 'springIn');
    assert.match(a[1], /cubic-bezier\(0\.22, 1\.35/); // 超过 1 = 回弹
    await p.waitForTimeout(1000);
    assert.equal(await p.$eval('body', (b) => b.classList.contains('opening')), false);
    await p.close();
  });

  console.log('预览、其他');
  await test('预览时钟：嵌入真正的时钟页面，跟随主题、12/24 小时制、是否显示秒；预览自己的动态效果关闭（省 CPU）', async () => {
    const p = await openSettings(browser, { page: 'appearance', time: `${D}T15:12:30` });
    const fr = () => p.evaluate(() => { const d = document.getElementById('preview-frame').contentDocument;
      return { light: d.body.classList.contains('theme-light'), ampm: !d.getElementById('ampm').hidden, sec: !d.getElementById('secwrap').hidden, hh: d.getElementById('hh').textContent }; });
    assert.deepStrictEqual(await fr(), { light: false, ampm: false, sec: true, hh: '15' });
    await p.click('.row[data-key="theme"] .seg button:nth-child(2)');
    await p.click('.row[data-key="hour12"] .seg button:nth-child(2)');
    await p.click('.row[data-key="showSeconds"] .toggle');
    assert.deepStrictEqual(await fr(), { light: true, ampm: true, sec: false, hh: '3' });
    assert.equal(await p.evaluate(() => document.getElementById('preview-frame').contentDocument.body.classList.contains('no-effects')), true);
    await p.close();
  });

  console.log('考试卡片：编辑、删除、撤销、批量清理');
  await test('考试卡片：科目、起止时间、状态（未开始“几点开考”/进行中高亮带细进度线/已结束变暗），按时间排序，可切换日期；每张卡片有垃圾桶', async () => {
    const p = await openSettings(browser, { state: { exams: EXAMS }, time: `${D}T15:12:30` });
    assert.deepStrictEqual(await cards(p), [
      ['语文', '08:30 – 11:00', '已结束', 'ended'], ['数学', '14:30 – 16:30', '进行中', 'running'], ['英语', '17:00 – 18:00', '17:00 开考', 'upcoming']]);
    assert.ok(!(await p.textContent('#cards')).includes('考场'), '卡片里不重复显示考场号');
    assert.equal(await p.$$eval('.card .trash', (t) => t.length), 3);
    // 进行中：细进度线在 (15:12:30 − 14:30) / 120 分钟 ≈ 35.4% 处；其他卡片没有
    const bar = await p.$eval('.card.running', (c) => ({ p: +c.style.getPropertyValue('--p'), shown: getComputedStyle(c.querySelector('.pbar')).display, h: c.querySelector('.pbar').getBoundingClientRect().height }));
    assert.ok(Math.abs(bar.p - 0.354) < 0.01 && bar.shown === 'block' && bar.h <= 4, JSON.stringify(bar));
    assert.equal(await p.$eval('.card.upcoming .pbar', (x) => getComputedStyle(x).display), 'none');
    assert.equal(await p.$eval('.card.ended .card-main', (x) => getComputedStyle(x).opacity), '0.55');
    // 垃圾桶：鼠标移上去变红
    const c0 = await p.$eval('.card.upcoming .trash', (x) => getComputedStyle(x).color);
    await p.hover('.card.upcoming .trash'); await p.waitForTimeout(250);
    const c1 = await p.$eval('.card.upcoming .trash', (x) => getComputedStyle(x).color);
    assert.notEqual(c0, c1); assert.equal(c1, 'rgb(255, 122, 122)');
    assert.equal(await p.textContent('#date-label'), '12月11日 星期五 · 今天');
    await p.click('#date-next');
    assert.deepStrictEqual(await cards(p), [['物理', '09:00 – 10:30', '09:00 开考', 'upcoming']]);
    assert.equal(await p.textContent('#date-label'), '12月12日 星期六 · 明天');
    await p.click('#date-today');
    assert.equal((await cards(p)).length, 3);
    assert.match(await p.textContent('#exam-summary'), /共 4 场，今天 3 场/);
    assert.equal((await sent(p, 'editExams')).length, 0, '不再打开旧的考试安排窗口');
    await p.close();
  });

  await test('最后 N 分钟：进行中卡片的细进度线变琥珀色（与时钟一致）', async () => {
    const p = await openSettings(browser, { state: { exams: EXAMS, warnMinutes: 15 }, time: `${D}T16:20:00` });
    assert.equal(await p.$eval('.card.running', (c) => c.classList.contains('warn')), true);
    const p2 = await openSettings(browser, { state: { exams: EXAMS, warnMinutes: 15 }, time: `${D}T16:10:00` });
    assert.equal(await p2.$eval('.card.running', (c) => c.classList.contains('warn')), false);
    await p.close(); await p2.close();
  });

  await test('原地编辑：点卡片展开（科目/开始/结束），改完回车或离开输入框自动保存；时钟数据立即更新；焦点不丢', async () => {
    const p = await openSettings(browser, { state: { exams: EXAMS }, time: `${D}T15:12:30` });
    await p.click('.card.upcoming .card-main');
    assert.ok(await p.isVisible('.card.editing'));
    assert.equal(await p.textContent('.ed-title'), '修改考试 · 12月11日');
    assert.deepStrictEqual(await p.evaluate(() => ['ed-subj', 'ed-start', 'ed-end'].map(i => document.getElementById(i).value)), ['英语', '17:00', '18:00']);
    assert.equal(await p.evaluate(() => document.activeElement.id), 'ed-subj');
    // 科目可从列表选（datalist，与 C# 的 ExamRules.Subjects 相同）
    assert.deepStrictEqual(await p.$$eval('#subject-list option', (o) => o.map(x => x.value)), ['语文', '数学', '英语', '物理', '化学', '生物', '政治', '历史', '地理', '跨学科', '道德与法治']);
    await clearSent(p);
    await p.fill('#ed-end', '1830');           // 只打数字也行
    await p.keyboard.press('Enter');
    await p.waitForTimeout(100);
    assert.deepStrictEqual((await sent(p, 'exam')).map(m => [m.op, m.orig.end, m.exam.end]), [['update', '18:00', '18:30']]);
    assert.equal(await p.inputValue('#ed-end'), '18:30', '规范成 HH:MM');
    assert.deepStrictEqual((await p.evaluate(() => window.__hostState.exams)).find(e => e.subject === '英语').end, '18:30');
    assert.equal(await p.evaluate(() => document.activeElement.id), 'ed-end', '保存后焦点还在原来的输入框');
    assert.equal(await p.textContent('.ed-status'), '已保存');
    assert.equal(await p.textContent('#toast-text'), '已保存');
    // 改科目后按 Tab 离开：自动保存
    await p.fill('#ed-subj', '物理');
    await p.keyboard.press('Tab');
    await p.waitForTimeout(100);
    assert.equal((await sent(p, 'exam')).pop().exam.subject, '物理');
    assert.ok(await p.isVisible('.card.editing'), '仍在编辑');
    // 没有改动时不发送
    await clearSent(p);
    await p.focus('#ed-start'); await p.keyboard.press('Enter');
    assert.equal((await sent(p, 'exam')).length, 0);
    // 收起：Esc 先收起编辑框（不关窗口），焦点回到这张卡片
    await p.keyboard.press('Escape');
    assert.equal(await p.$('.card.editing'), null);
    assert.equal(await p.evaluate(() => document.body.classList.contains('closing')), false);
    assert.deepStrictEqual(await cards(p), [['语文', '08:30 – 11:00', '已结束', 'ended'], ['数学', '14:30 – 16:30', '进行中', 'running'], ['物理', '17:00 – 18:30', '17:00 开考', 'upcoming']]);
    assert.equal(await p.evaluate(() => document.activeElement.closest('.card').querySelector('.subj').textContent), '物理');
    await p.close();
  });

  await test('编辑校验：时间重叠、结束早于开始、格式不对、科目为空 → 在对应输入框下方显示 C# 规则的中文提示，不保存；改对后提示消失', async () => {
    const p = await openSettings(browser, { state: { exams: EXAMS }, time: `${D}T15:12:30` });
    await p.click('.card.upcoming .card-main');
    await p.fill('#ed-start', '16:00'); await p.keyboard.press('Enter'); await p.waitForTimeout(80);
    assert.equal(await p.textContent('#ed-err-t'), '这场考试（16:00–18:00）与已有的“数学 14:30–16:30”时间重叠，请调整时间。');
    assert.deepStrictEqual(await p.evaluate(() => ['ed-subj', 'ed-start', 'ed-end'].map(i => document.getElementById(i).classList.contains('bad'))), [false, true, true]);
    assert.equal(await p.textContent('.ed-status'), '没有保存');
    assert.equal((await p.evaluate(() => window.__hostState.exams)).find(e => e.subject === '英语').start, '17:00', '没有保存');
    await p.fill('#ed-start', '19:00'); await p.keyboard.press('Enter'); await p.waitForTimeout(80);
    assert.match(await p.textContent('#ed-err-t'), /^结束时间（18:00）早于开始时间（19:00）/);
    await p.fill('#ed-start', '17:6'); await p.keyboard.press('Enter'); await p.waitForTimeout(80);
    assert.equal(await p.textContent('#ed-err-t'), '开始时间格式不正确，应为“时:分”，例如 09:00。');
    await p.fill('#ed-start', '17:00'); await p.fill('#ed-subj', ''); await p.keyboard.press('Enter'); await p.waitForTimeout(80);
    assert.equal(await p.textContent('#ed-err-s'), '请选择或输入考试科目。');
    assert.equal(await p.textContent('#ed-err-t'), '');
    await p.fill('#ed-subj', '英语'); await p.keyboard.press('Enter'); await p.waitForTimeout(80);
    assert.equal(await p.textContent('#ed-err-s'), '');
    assert.equal(await p.$$eval('.ed-grid .bad', (b) => b.length), 0);
    // 有错误时收起：提示没有保存，数据不变
    await p.fill('#ed-end', '16:00'); await p.keyboard.press('Enter'); await p.waitForTimeout(80);
    await p.click('.ed-collapse');
    assert.equal(await p.textContent('#toast-text'), '有错误的修改没有保存');
    assert.equal((await p.evaluate(() => window.__hostState.exams)).find(e => e.subject === '英语').end, '18:00');
    await p.close();
  });

  await test('添加考试：点“＋ 添加考试”出现空白卡片（默认接在当天最后一场后面、2 小时），填好科目即保存；不完整就收起则放弃；其他日期有提示', async () => {
    const p = await openSettings(browser, { state: { exams: EXAMS }, time: `${D}T15:12:30` });
    await p.click('#add-exam');
    assert.equal(await p.textContent('.ed-title'), '添加考试 · 12月11日');
    assert.deepStrictEqual(await p.evaluate(() => ['ed-subj', 'ed-start', 'ed-end'].map(i => document.getElementById(i).value)), ['', '18:00', '20:00']);
    assert.equal(await p.isHidden('.ed-del'), true, '还没保存时没有删除按钮');
    assert.equal(await p.evaluate(() => document.activeElement.id), 'ed-subj');
    await clearSent(p);
    await p.keyboard.press('Enter');
    assert.equal((await sent(p, 'exam')).length, 0, '没填科目不保存');
    await p.fill('#ed-subj', '化学'); await p.keyboard.press('Enter'); await p.waitForTimeout(100);
    assert.deepStrictEqual((await sent(p, 'exam')).map(m => [m.op, m.exam.subject, m.exam.start, m.exam.end]), [['add', '化学', '18:00', '20:00']]);
    assert.equal(await p.textContent('.ed-title'), '修改考试 · 12月11日', '保存后变成普通的修改');
    assert.equal(await p.isVisible('.ed-del'), true);
    await p.fill('#ed-end', '19:30'); await p.keyboard.press('Enter'); await p.waitForTimeout(100);
    assert.deepStrictEqual((await sent(p, 'exam')).pop().op, 'update');
    await p.keyboard.press('Escape');
    assert.deepStrictEqual((await cards(p)).map(c => c[0]), ['语文', '数学', '英语', '化学']);
    // 放弃：不完整的新卡片收起后直接消失，不发送
    await clearSent(p);
    await p.click('#add-exam'); await p.keyboard.press('Escape');
    assert.equal(await p.$('.card.editing'), null);
    assert.equal((await sent(p, 'exam')).length, 0);
    // 添加到明天：提示到那天才显示
    await p.click('#date-next'); await p.click('#add-exam');
    assert.deepStrictEqual(await p.evaluate(() => [document.getElementById('ed-start').value, document.getElementById('ed-end').value]), ['10:30', '12:30']);
    await p.fill('#ed-subj', '生物'); await p.keyboard.press('Enter'); await p.waitForTimeout(100);
    assert.equal(await p.textContent('#toast-text'), '已保存。这场在 12月12日，到那天时钟才会显示');
    await p.close();
  });

  await test('删除：点垃圾桶直接删除（不弹框），时钟数据立即更新；底部“已删除「英语」 撤销”6 秒；点撤销放回原位置', async () => {
    const p = await openSettings(browser, { state: { exams: EXAMS }, time: `${D}T15:12:30` });
    await clearSent(p);
    await p.click('.card.upcoming .trash');
    await p.waitForTimeout(80);
    assert.equal(await p.isHidden('#modal'), true, '不弹确认框');
    assert.deepStrictEqual((await sent(p, 'exam')).map(m => [m.op, m.exams.map(e => e.subject)]), [['delete', ['英语']]]);
    assert.deepStrictEqual((await p.evaluate(() => window.__hostState.exams)).map(e => e.subject), ['语文', '数学', '物理'], '已写入');
    assert.deepStrictEqual((await cards(p)).map(c => c[0]), ['语文', '数学']);
    assert.ok(await p.$eval('#undo', (u) => u.classList.contains('show')));
    assert.equal(await p.textContent('#undo-text'), '已删除「英语」');
    await p.click('#undo-btn'); await p.waitForTimeout(80);
    assert.deepStrictEqual((await sent(p, 'exam')).pop().op, 'restore');
    assert.deepStrictEqual((await cards(p)).map(c => c[0]), ['语文', '数学', '英语'], '回到原位置');
    assert.equal(await p.textContent('#toast-text'), '已恢复');
    assert.equal(await p.$eval('#undo', (u) => u.classList.contains('show')), false);
    // 6 秒后撤销条自动消失，删除保持
    await p.click('.card.ended .trash'); await p.waitForTimeout(80);
    await p.clock.fastForward(5500);
    assert.ok(await p.$eval('#undo', (u) => u.classList.contains('show')), '5.5 秒时还在');
    await p.clock.fastForward(700);
    assert.equal(await p.$eval('#undo', (u) => u.classList.contains('show')), false, '6 秒后消失');
    assert.deepStrictEqual((await cards(p)).map(c => c[0]), ['数学', '英语']);
    await p.close();
  });

  await test('连续删除两场：撤销条以最后一次为准（之前那次直接生效）；Ctrl+Z 也能撤销', async () => {
    const p = await openSettings(browser, { state: { exams: EXAMS }, time: `${D}T15:12:30` });
    await p.click('.card.ended .trash'); await p.waitForTimeout(80);
    await p.click('.card.upcoming .trash'); await p.waitForTimeout(80);
    assert.equal(await p.textContent('#undo-text'), '已删除「英语」');
    await p.keyboard.press('Control+z'); await p.waitForTimeout(80);
    assert.deepStrictEqual((await cards(p)).map(c => c[0]), ['数学', '英语']);
    await p.close();
  });

  await test('删除进行中的考试先确认：“这场考试正在进行，确定删除吗？”，默认焦点在“取消”；取消不删，确认才删', async () => {
    const p = await openSettings(browser, { state: { exams: EXAMS }, time: `${D}T15:12:30` });
    await clearSent(p);
    await p.click('.card.running .trash');
    assert.ok(await p.isVisible('#modal'));
    assert.equal(await p.textContent('#modal-msg'), '这场考试正在进行，确定删除吗？');
    assert.equal(await p.evaluate(() => document.activeElement.id), 'modal-cancel');
    // 焦点被限制在确认框里
    for (let i = 0; i < 3; i++) await p.keyboard.press('Tab');
    assert.ok(['modal-cancel', 'modal-ok'].includes(await p.evaluate(() => document.activeElement.id)));
    await p.keyboard.press('Escape');                 // Esc = 取消，不关窗口
    assert.equal(await p.isHidden('#modal'), true);
    assert.equal(await p.evaluate(() => document.body.classList.contains('closing')), false);
    assert.equal((await sent(p, 'exam')).length, 0);
    await p.click('.card.running .card-main'); await p.click('.ed-del');   // 展开后右下角的“删除”按钮同样要确认
    assert.ok(await p.isVisible('#modal'));
    await p.click('#modal-ok'); await p.waitForTimeout(80);
    assert.deepStrictEqual((await cards(p)).map(c => c[0]), ['语文', '英语']);
    assert.equal(await p.$('.card.editing'), null);
    assert.equal(await p.textContent('#undo-text'), '已删除「数学」');
    await p.close();
  });

  await test('键盘：选中卡片按 Delete 删除，焦点移到下一张卡片；回车展开编辑', async () => {
    const p = await openSettings(browser, { state: { exams: EXAMS }, time: `${D}T15:12:30` });
    await p.focus('.card.ended .card-main');
    await p.keyboard.press('Delete'); await p.waitForTimeout(100);
    assert.deepStrictEqual((await cards(p)).map(c => c[0]), ['数学', '英语']);
    assert.equal(await p.evaluate(() => document.activeElement.closest('.card').querySelector('.subj').textContent), '数学');
    await p.keyboard.press('Enter');
    assert.ok(await p.isVisible('.card.editing'));
    assert.equal(await p.evaluate(() => document.activeElement.id), 'ed-subj');
    await p.close();
  });

  await test('“更多”菜单：删除已结束的考试（含以前日期，不用确认）；清空今天（确认里写场数），批量删除同样可撤销', async () => {
    const exams = EXAMS.concat([{ date: '2026-12-10', subject: '历史', start: '09:00', end: '10:00' }]);
    const p = await openSettings(browser, { state: { exams }, time: `${D}T15:12:30` });
    await p.click('#exam-more');
    assert.equal(await p.getAttribute('#exam-more', 'aria-expanded'), 'true');
    assert.deepStrictEqual(await p.$$eval('#exam-menu button', (b) => b.map(x => x.textContent)), ['删除已结束的考试', '清空今天所有考试']);
    assert.equal(await p.evaluate(() => document.activeElement.id), 'menu-del-ended');
    await p.keyboard.press('ArrowDown');
    assert.equal(await p.evaluate(() => document.activeElement.id), 'menu-clear-today');
    await p.keyboard.press('Escape');
    assert.equal(await p.isHidden('#exam-menu'), true);
    assert.equal(await p.evaluate(() => document.activeElement.id), 'exam-more');
    // 删除已结束：语文（今天）+ 历史（昨天）
    await p.click('#exam-more'); await p.click('#menu-del-ended'); await p.waitForTimeout(80);
    assert.equal(await p.isHidden('#modal'), true);
    assert.equal(await p.textContent('#undo-text'), '已删除 2 场已结束的考试');
    assert.deepStrictEqual((await p.evaluate(() => window.__hostState.exams)).map(e => e.subject), ['数学', '英语', '物理']);
    await p.click('#undo-btn'); await p.waitForTimeout(80);
    assert.deepStrictEqual((await p.evaluate(() => window.__hostState.exams)).map(e => e.subject), ['历史', '语文', '数学', '英语', '物理']);
    // 清空今天：确认框写明场数；取消不删
    await p.click('#exam-more'); await p.click('#menu-clear-today');
    assert.equal(await p.textContent('#modal-msg'), '将删除今天（12月11日）的 3 场考试，确定吗？');
    assert.match(await p.textContent('#modal-sub'), /其中有一场正在进行/);
    assert.equal(await p.textContent('#modal-ok'), '删除 3 场');
    await p.click('#modal-cancel');
    assert.equal((await cards(p)).length, 3);
    await p.click('#exam-more'); await p.click('#menu-clear-today'); await p.click('#modal-ok'); await p.waitForTimeout(80);
    assert.equal(await p.textContent('#undo-text'), '已清空今天的 3 场考试');
    assert.equal(await p.textContent('#cards'), '今天没有安排考试');
    await p.click('#undo-btn'); await p.waitForTimeout(80);
    assert.deepStrictEqual((await cards(p)).map(c => c[0]), ['语文', '数学', '英语']);
    assert.equal(await p.textContent('#toast-text'), '已恢复 3 场考试');
    // 没有可删的
    const p2 = await openSettings(browser, { state: { exams: [] }, time: `${D}T15:12:30` });
    await p2.click('#exam-more'); await p2.click('#menu-del-ended');
    assert.equal(await p2.textContent('#toast-text'), '没有已结束的考试');
    await p2.click('#exam-more'); await p2.click('#menu-clear-today');
    assert.equal(await p2.textContent('#toast-text'), '今天没有考试');
    await p.close(); await p2.close();
  });

  await test('撤销时如果原时间段已被新考试占用：不放回，并用中文说明原因', async () => {
    const p = await openSettings(browser, { state: { exams: EXAMS }, time: `${D}T15:12:30` });
    await p.click('.card.upcoming .trash'); await p.waitForTimeout(80);
    await p.click('#add-exam'); await p.fill('#ed-subj', '化学'); await p.fill('#ed-start', '17:30'); await p.fill('#ed-end', '18:30');
    await p.keyboard.press('Enter'); await p.waitForTimeout(80);
    await p.click('#undo-btn'); await p.waitForTimeout(80);
    assert.match(await p.textContent('#toast-text'), /有 1 场没能恢复：“英语 17:00–18:00”：这场考试（17:00–18:00）与已有的“化学 17:30–18:30”时间重叠/);
    await p.close();
  });

  await test('Esc 的顺序：先关确认框 → 再关菜单 → 再收起编辑框 → 最后才关闭窗口；关闭窗口前先保存编辑框里的内容', async () => {
    const p = await openSettings(browser, { state: { exams: EXAMS }, time: `${D}T15:12:30` });
    await p.click('.card.upcoming .card-main');
    await p.fill('#ed-subj', '生物');            // 还没离开输入框
    await clearSent(p);
    await p.click('#close');
    await p.waitForTimeout(260);
    const s = await sent(p);
    const iExam = s.findIndex(m => m.type === 'exam'), iClose = s.findIndex(m => m.type === 'closeReady');
    assert.ok(iExam >= 0 && iClose > iExam, '先保存再关闭：' + JSON.stringify(s.map(m => m.type)));
    assert.equal(s[iExam].exam.subject, '生物');
    await p.close();
  });

  await test('别处删除了正在编辑的考试：编辑框自动收起并提示；状态刷新不打断正在输入的内容', async () => {
    const p = await openSettings(browser, { state: { exams: EXAMS }, time: `${D}T15:12:30` });
    await p.click('.card.upcoming .card-main');
    await p.focus('#ed-subj'); await p.keyboard.press('End'); await p.keyboard.type('x');
    await p.evaluate(() => window.settingsUI.renderExams());          // 每 15 秒的刷新
    await hostPost(p, { type: 'state', state: { exams: [{ date: '2026-12-11', subject: '英语', start: '17:00', end: '18:00' }] } });
    assert.equal(await p.evaluate(() => document.activeElement.id), 'ed-subj');
    assert.equal(await p.inputValue('#ed-subj'), '英语x', '正在输入的内容不被覆盖');
    await hostPost(p, { type: 'state', state: { exams: [] } });
    assert.equal(await p.$('.card.editing'), null);
    assert.equal(await p.textContent('#toast-text'), '这场考试已在别处被修改或删除');
    await p.close();
  });

  await test('壁纸显示器选择、打开文件夹按钮、关于（版本号）', async () => {
    const p = await openSettings(browser, { page: 'wallpaper' });
    await clearSent(p);
    await p.click('#monitors .opt:nth-child(3)');
    assert.equal(await p.getAttribute('#monitors .opt:nth-child(3)', 'aria-checked'), 'true');
    await p.focus('#monitors .opt:nth-child(3)');
    await p.keyboard.press('ArrowUp');
    assert.deepStrictEqual((await sent(p, 'set')).map(m => m.value), ['\\\\.\\DISPLAY2', '\\\\.\\DISPLAY1']);
    await p.click('#tab-general');
    await clearSent(p);
    await p.click('#open-settings-dir'); await p.click('#open-log-dir');
    assert.deepStrictEqual((await sent(p, 'openFolder')).map(m => m.which), ['settings', 'logs']);
    assert.match(await p.textContent('#about'), /设置文件：.*日志文件夹：/);
    await p.close();
  });

  await test('对比度：深色和浅色下，设置名称、说明、导航、数值、考试卡片文字都 ≥ 4.5:1（按实际渲染像素算）', async () => {
    const bad = [];
    for (const theme of ['dark', 'light']) {
      for (const pg of ['exam', 'appearance', 'remind', 'wallpaper', 'general']) {
        const p = await openSettings(browser, { state: { theme, exams: EXAMS }, page: pg, time: `${D}T15:12:30`, settle: 900 });
        const sel = ['.page.show .name', '.page.show .desc', '.nav-item', '.page.show .stepper .val', '.page.show .stepper button', '.page.show .group-title',
          '.page.show .card.running .time', '.page.show .card.running .tag', '.page.show .card.upcoming .subj', '.page.show .card.upcoming .tag',
          '.page.show .seg button', '#page-title', '.page.show .datesw .d', '.page.show .today-btn', '.page.show .add-exam', '.page.show .note', '.page.show .opt .name', '.page.show .about', '.page.show .btn'];
        const items = await p.evaluate((sel) => {
          const out = [];
          for (const s of sel) for (const e of document.querySelectorAll(s)) {
            const r = e.getBoundingClientRect();
            if (r.width < 4 || r.bottom > innerHeight - 2 || r.top < 0 || e.disabled) continue; // 变灰的按钮按 WCAG 不算
            // 自带底色的胶囊（标签、分段按钮）只取中间部分，圆角外面不是它的背景
            const cs = getComputedStyle(e), hasBg = !/rgba\(0, 0, 0, 0\)|transparent/.test(cs.backgroundColor);
            const ix = hasBg ? Math.min(parseFloat(cs.borderTopLeftRadius) || 0, r.height / 2) : 0, iy = hasBg ? 2 : 0;
            let op = 1; for (let a = e; a; a = a.parentElement) op *= +getComputedStyle(a).opacity;
            const m = getComputedStyle(e).color.match(/[\d.]+/g).map(Number);
            out.push({ s, text: e.textContent.trim().slice(0, 12), rgba: [m[0], m[1], m[2], (m[3] ?? 1) * op],
              box: { x: r.x + ix, y: r.y + iy, width: Math.min(r.width - 2 * ix, 160), height: r.height - 2 * iy } });
          }
          return out;
        }, sel);
        const crs = await contrasts(browser, p, items);
        items.forEach((b, i) => { if (!(crs[i] >= 4.5)) bad.push(`${theme}/${pg} ${b.s}「${b.text}」${crs[i].toFixed(2)}`); });
        await p.close();
      }
    }
    assert.ok(bad.length === 0, "\n        " + bad.join("\n        "));
  });

  await test('对比度（阶段 B 新增部分）：编辑框、错误提示、“更多”菜单、确认框、撤销条，深浅两色都 ≥ 4.5:1', async () => {
    const bad = [];
    const collect = (p, sel) => p.evaluate((sel) => {
      const out = [];
      for (const s of sel) for (const e of document.querySelectorAll(s)) {
        const r = e.getBoundingClientRect();
        if (r.width < 4 || r.height < 4 || e.disabled || getComputedStyle(e).visibility === 'hidden' || !(e.textContent.trim() || e.value)) continue;
        const cs = getComputedStyle(e), hasBg = !/rgba\(0, 0, 0, 0\)|transparent/.test(cs.backgroundColor);
        const ix = hasBg ? Math.min(parseFloat(cs.borderTopLeftRadius) || 0, r.height / 2) : 0, iy = hasBg ? 2 : 0;
        let op = 1; for (let a = e; a; a = a.parentElement) op *= +getComputedStyle(a).opacity;
        const m = cs.color.match(/[\d.]+/g).map(Number);
        out.push({ s, text: e.textContent.trim().slice(0, 12), rgba: [m[0], m[1], m[2], (m[3] ?? 1) * op],
          box: { x: r.x + ix, y: r.y + iy, width: Math.min(r.width - 2 * ix, 160), height: Math.min(r.height - 2 * iy, 60) } });
      }
      return out;
    }, sel);
    const check = async (p, label, sel) => {
      const items = await collect(p, sel);
      if (!items.length) bad.push(label + '：没有找到元素');
      const crs = await contrasts(browser, p, items);
      items.forEach((b, i) => { if (!(crs[i] >= 4.5)) bad.push(`${label} ${b.s}「${b.text}」${crs[i].toFixed(2)}`); });
    };
    for (const theme of ['dark', 'light']) {
      let p = await openSettings(browser, { state: { theme, exams: EXAMS }, time: `${D}T15:12:30`, settle: 900 });
      await p.click('.card.upcoming .card-main');
      await p.fill('#ed-start', '16:00'); await p.keyboard.press('Enter'); await p.waitForTimeout(400);
      await p.evaluate(() => { document.querySelector('.card.editing').scrollIntoView({ block: 'end' }); document.getElementById('toast').classList.remove('show'); });
      await p.waitForTimeout(250);
      await check(p, theme + '/编辑框', ['.ed-title', '.ed-collapse', '.ed-grid label', '#ed-subj', '.ed-err', '.ed-hint', '.ed-status', '.ed-del']);
      await p.close();
      p = await openSettings(browser, { state: { theme, exams: EXAMS }, time: `${D}T15:12:30`, settle: 900 });
      await p.click('#exam-more'); await p.waitForTimeout(250);
      await check(p, theme + '/菜单', ['#exam-menu button', '#exam-more']);
      await p.keyboard.press('Escape');
      await p.click('.card.running .trash'); await p.waitForTimeout(400);
      await check(p, theme + '/确认框', ['#modal-msg', '#modal-sub', '#modal-cancel', '#modal-ok']);
      await p.click('#modal-ok'); await p.waitForTimeout(500);
      await check(p, theme + '/撤销条', ['#undo-text', '#undo-btn']);
      await p.close();
    }
    assert.ok(bad.length === 0, "\n        " + bad.join("\n        "));
  });

  console.log('关于');
  await test('“关于”在导航最下方（预览时钟和 5 个分类之下、版本号之上）；左栏插图、右栏信息 + 终端卡片，不出滚动条', async () => {
    const p = await openSettings(browser, { page: 'about' });
    const box = async (s) => p.$eval(s, (e) => { const r = e.getBoundingClientRect(); return { x: r.x, y: r.y, w: r.width, h: r.height, b: r.bottom }; });
    const last = await box('#tab-general'), about = await box('#tab-about'), ver = await box('#nav-ver'), nav = await box('#nav');
    assert.ok(about.y > last.b + 40, '和 5 个分类之间留出空白（在最下方）');
    assert.ok(about.b <= ver.y + 1 && ver.b <= nav.b, '在版本号之上、导航之内');
    assert.equal(await p.textContent('#page-title'), '关于');
    assert.equal(await p.getAttribute('#tab-about', 'aria-selected'), 'true');
    assert.equal(await p.textContent('#about-name'), ABOUT.name);
    assert.equal(await p.textContent('#about-ver'), '版本 v' + ABOUT.version);
    assert.equal(await p.textContent('#about-tagline'), ABOUT.tagline);
    assert.equal(await p.textContent('#about-author'), '作者' + ABOUT.author);
    assert.equal(await p.textContent('#about-credit'), ABOUT.credit);
    assert.equal((await p.textContent('#about-repo')).trim(), ABOUT.repoUrl.replace('https://', ''), '显示时省掉 https://');
    assert.ok((await p.getAttribute('#about-repo', 'aria-label')).includes(ABOUT.repoUrl));
    assert.deepStrictEqual([ABOUT.name, ABOUT.version, ABOUT.tagline, ABOUT.author, ABOUT.credit, ABOUT.repoUrl],
      ['桌面时钟', '1.0.0', '考试倒计时桌面时钟', 'DeepClaude', '使用 Claude Code 辅助开发', 'https://github.com/DeepClaude-sys/exam-clock']);
    // 布局：插图约 200px 宽在左；信息在右上；终端在右下；整个面板不出滚动条
    const img = await box('#about-img'), info = await box('.about-info'), t = await box('#about-term'), panel = await box('#app-about');
    assert.ok(Math.abs(img.w - 200) <= 2 && img.h > 380, '插图约 200px 宽：' + JSON.stringify(img));
    assert.ok(info.x > img.x + img.w && t.x > img.x + img.w && t.y >= info.b, '信息和终端在右栏，终端在下');
    assert.ok(t.b <= panel.b && img.b <= panel.b);
    assert.ok(await p.$eval('#pages', (e) => e.scrollWidth <= e.clientWidth && e.scrollHeight <= e.clientHeight), '不出滚动条');
    // 终端里的每一行都完整显示（不被挤压、不被裁掉）
    await p.emulateMedia({ reducedMotion: 'reduce' }); await p.evaluate(() => window.settingsUI.replayTerm()); // 停在最终画面
    const clipped = await p.$$eval('#term-body .tx', (xs) => { const b = document.getElementById('term-body').getBoundingClientRect();
      return xs.filter(x => { const r = x.getBoundingClientRect(); return r.right > b.right - 4 || r.bottom > b.bottom; }).map(x => x.textContent); });
    assert.deepStrictEqual(clipped, []);
    await p.close();
  });

  await test('软件名统一为“桌面时钟”：设置页面标题、预览时钟页面标题都来自 AppInfo（页面里只有占位符）', async () => {
    const p = await openSettings(browser, { page: 'about' });
    assert.equal(await p.title(), '桌面时钟 · 设置');
    const f = p.frame({ url: /index\.html/ });
    assert.ok(f, '找到预览时钟');
    assert.equal(await f.title(), '桌面时钟');
    assert.equal(await p.textContent('#about-name'), '桌面时钟');
    const html = await p.content();
    assert.ok(!html.includes('考场时钟') && !html.includes('@APP_NAME@'));
    await p.close();
  });

  await test('项目地址：点击只发 openRepo 给主程序（由主程序用系统默认浏览器打开），页面本身不跳转、不开新窗口、不联网', async () => {
    const p = await openSettings(browser, { page: 'about' });
    const reqs = [];
    p.on('request', (r) => reqs.push(r.url()));
    const popups = []; p.on('popup', (x) => popups.push(x));
    await clearSent(p);
    await p.click('#about-repo');
    await p.waitForTimeout(400);
    assert.deepStrictEqual(await sent(p), [{ type: 'openRepo' }], '只发 openRepo，不带网址（网址由主程序决定）');
    assert.equal(p.url(), ORIGIN + '/settings.html', '页面没有跳转');
    assert.equal(popups.length, 0, '没有新窗口');
    assert.ok(reqs.every(u => u.startsWith(ORIGIN + '/')), '没有对外请求：' + reqs.join(', '));
    // 页面里没有写死作者、网址；也没有联网、统计的代码
    const html = fs.readFileSync(path.resolve(__dirname, '../../src/ExamClock/Web/settings.html'), 'utf8');
    for (const s of [ABOUT.author, ABOUT.repoUrl, 'github.com', ABOUT.tagline]) assert.ok(!html.includes(s), '页面里写死了：' + s);
    for (const s of ['fetch(', 'XMLHttpRequest', 'sendBeacon', 'WebSocket', 'window.open', '<a ']) assert.ok(!html.includes(s), '页面里有：' + s);
    await p.close();
  });

  await test('键盘：Tab 能进入“关于”；在“通用”按 ↓ 到“关于”，在“关于”按 ↑ 回“通用”、↓ 回“考试”；回车/空格打开项目地址', async () => {
    const p = await openSettings(browser, { page: 'general' });
    await p.focus('#tab-general');
    await p.keyboard.press('ArrowDown');
    assert.equal(await p.evaluate(() => document.activeElement.id), 'tab-about');
    assert.equal(await p.textContent('#page-title'), '关于');
    await p.keyboard.press('ArrowUp');
    assert.equal(await p.evaluate(() => document.activeElement.id), 'tab-general');
    await p.keyboard.press('End');
    assert.equal(await p.evaluate(() => document.activeElement.id), 'tab-about');
    await p.keyboard.press('ArrowDown');
    assert.equal(await p.evaluate(() => document.activeElement.id), 'tab-exam');
    // Tab 顺序：当前分类 → “关于”（不在“关于”页时也能用 Tab 进入）
    await p.keyboard.press('Tab');
    assert.equal(await p.evaluate(() => document.activeElement.id), 'tab-about');
    await p.keyboard.press('Enter');
    assert.equal(await p.textContent('#page-title'), '关于');
    // 在“关于”页：Shift+Tab 回到上面的分类，Tab 依次到项目地址
    await p.keyboard.press('Shift+Tab');
    assert.equal(await p.evaluate(() => document.activeElement.dataset.page), 'exam');
    await p.focus('#tab-about');
    await clearSent(p);
    let guard = 0;
    while (guard++ < 10 && await p.evaluate(() => document.activeElement.id) !== 'about-repo') await p.keyboard.press('Tab');
    assert.equal(await p.evaluate(() => document.activeElement.id), 'about-repo', 'Tab 能到项目地址');
    await p.keyboard.press('Enter'); await p.keyboard.press('Space');
    assert.equal((await sent(p, 'openRepo')).length, 2);
    await p.close();
  });

  await test('对比度（关于）：深色和浅色下，所有文字 ≥ 4.5:1；没有主程序信息时不报错', async () => {
    const bad = [];
    for (const theme of ['dark', 'light']) {
      const p = await openSettings(browser, { state: { theme }, page: 'about', settle: 900 });
      await p.emulateMedia({ reducedMotion: 'reduce' }); await p.evaluate(() => window.settingsUI.replayTerm()); // 终端停在最终画面再量
      const items = await p.evaluate(() => {
        const out = [];
        for (const e of document.querySelectorAll('#app-about h2, #app-about .ver, #app-about .tagline, #app-about .author, #app-about .author b, #about-repo span, #app-about .credit, #tab-about, #page-title, #term-body .ln, .term-head b')) {
          const r = e.getBoundingClientRect(); if (r.width < 4) continue;
          const cs = getComputedStyle(e), m = cs.color.match(/[\d.]+/g).map(Number);
          out.push({ s: e.id || e.className || e.tagName, text: e.textContent.trim().slice(0, 12), rgba: [m[0], m[1], m[2], m[3] ?? 1], box: { x: r.x, y: r.y, width: Math.min(r.width, 160), height: r.height } });
        }
        return out;
      });
      assert.ok(items.length >= 20, '找到的文字太少：' + items.length);
      const crs = await contrasts(browser, p, items);
      items.forEach((b, i) => { if (!(crs[i] >= 4.5)) bad.push(`${theme} ${b.s}「${b.text}」${crs[i].toFixed(2)}`); });
      await p.close();
    }
    assert.ok(bad.length === 0, "\n        " + bad.join("\n        "));
    const errors = [];
    const p = await openSettings(browser, { info: { about: null }, page: 'about' });
    p.on('pageerror', (e) => errors.push(e.message));
    await p.evaluate(() => window.settingsUI.renderAll && window.settingsUI.renderAll());
    assert.ok(await p.$eval('#about-repo', (e) => e.hidden), '没有网址时不显示按钮');
    assert.deepStrictEqual(errors, []);
    await p.close();
  });

  console.log('关于页改版：浅色、插图、终端动画');
  const lum = (p, x, y) => p.evaluate(async ({ x, y }) => 0, { x, y });
  async function pixel(browser, p, x, y) {
    const png = await p.screenshot({ clip: { x, y, width: 1, height: 1 } });
    const dec = await browser.newPage();
    const c = await dec.evaluate(async (b64) => { const i = new Image(); i.src = 'data:image/png;base64,' + b64; await i.decode();
      const cv = document.createElement('canvas'); cv.width = cv.height = 1; const g = cv.getContext('2d'); g.drawImage(i, 0, 0); return [...g.getImageData(0, 0, 1, 1).data]; }, png.toString('base64'));
    await dec.close();
    const l = (v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); };
    return 0.2126 * l(c[0]) + 0.7152 * l(c[1]) + 0.0722 * l(c[2]);
  }
  await test('“关于”页在深色、浅色主题下都是浅色（奶白暖色玻璃）；左侧导航、关闭按钮仍跟随全局主题；终端是深色块', async () => {
    for (const theme of ['dark', 'light']) {
      const p = await openSettings(browser, { state: { theme }, page: 'about', settle: 700 });
      await p.evaluate(() => window.settingsUI.setActive(false));
      const panel = await p.$eval('#app-about', (e) => { const r = e.getBoundingClientRect(); return { x: r.x, y: r.y, w: r.width, h: r.height }; });
      const t = await p.$eval('#term-body', (e) => { const r = e.getBoundingClientRect(); return { x: r.right - 6, y: r.bottom - 4 }; });
      const bg = await pixel(browser, p, panel.x + panel.w - 10, panel.y + 10);
      const nav = await pixel(browser, p, 30, 420);
      const term = await pixel(browser, p, t.x, t.y);
      assert.ok(bg > 0.8, theme + ' 关于页背景应为浅色：' + bg.toFixed(3));
      assert.ok(term < 0.01, theme + ' 终端应为深色：' + term.toFixed(4));
      if (theme === 'dark') assert.ok(nav < 0.15, '深色主题下导航仍是深色：' + nav.toFixed(3));
      else assert.ok(nav > 0.6, '浅色主题下导航是浅色：' + nav.toFixed(3));
      assert.equal(await p.evaluate(() => document.body.classList.contains('theme-dark')), theme === 'dark', '全局主题没被“关于”页改掉');
      // 浅色颜色来自中央变量
      const v = await p.evaluate(() => ['--about-bg', '--about-text', '--about-text-sub', '--about-link', '--term-bg'].map(k => getComputedStyle(document.documentElement).getPropertyValue(k).trim()));
      assert.ok(v.every(Boolean), JSON.stringify(v));
      assert.equal(await p.$eval('#about-name', (e) => getComputedStyle(e).color), 'rgb(42, 42, 48)');
      await p.close();
    }
    const html = fs.readFileSync(path.resolve(__dirname, '../../src/ExamClock/Web/settings.html'), 'utf8');
    const css = html.slice(html.indexOf('.about-panel {'), html.indexOf('/* ---------- 终端卡片'));
    assert.ok(!/#[0-9a-f]{3,6}\b/i.test(css.replace(/\/\*[\s\S]*?\*\//g, '')), '关于页的颜色不写死，都用变量');
  });

  await test('插图：打包在程序里（不联网），只在打开“关于”页时加载、离开后释放；圆角卡片、alt“应用插图”；480×720、≤ 300KB', async () => {
    const f = path.resolve(__dirname, '../../src/ExamClock/Web/img/about.webp');
    assert.ok(fs.statSync(f).size <= 300 * 1024, '大小 ' + fs.statSync(f).size);
    assert.ok(fs.existsSync(path.resolve(__dirname, '../../assets/26500.png')), '原图保存在 assets/');
    const p = await openSettings(browser, { page: 'exam' });
    const reqs = []; p.on('request', (r) => reqs.push(new URL(r.url()).pathname));
    await p.waitForTimeout(300);
    assert.equal(await p.getAttribute('#about-img', 'src'), null, '没打开“关于”时不加载');
    assert.ok(!reqs.includes('/img/about.webp'));
    await p.click('#tab-about');
    await p.waitForFunction(() => document.getElementById('about-img').complete && document.getElementById('about-img').naturalWidth > 0);
    assert.deepStrictEqual(await p.$eval('#about-img', (i) => [i.naturalWidth, i.naturalHeight, i.alt]), [480, 720, '应用插图']);
    assert.ok(reqs.includes('/img/about.webp'));
    assert.ok(reqs.every(u => !/^https?:\/\/(?!examclock\.local)/.test(u)));
    const art = await p.$eval('.about-art', (e) => { const c = getComputedStyle(e); return [c.borderTopLeftRadius, c.boxShadow !== 'none', c.borderTopWidth]; });
    assert.deepStrictEqual(art, ['16px', true, '1px']);
    assert.deepStrictEqual(await p.$eval('#about-img', (i) => i.getAnimations().length), 0, '图片没有动画');
    await p.click('#tab-general');
    assert.equal(await p.getAttribute('#about-img', 'src'), null, '离开后释放');
    await p.close();
  });

  await test('终端动画：提示“给桌面时钟加一个功能” → 思考中 → 本项目真实代码 → ✓ 构建成功 → ✓ 测试通过 → “由 DeepClaude 与 Claude Code 共同制作”', async () => {
    const p = await openSettings(browser, { page: 'about' });
    const lines = await p.$$eval('#term-body .ln', (l) => l.map(x => x.textContent.replace(/\s+$/, '')));
    assert.equal(lines[0], '❯ 给' + ABOUT.name + '加一个功能');
    assert.match(lines[1], /思考中/);
    assert.equal(lines.at(-3), '✓ 构建成功'); assert.equal(lines.at(-2), '✓ 测试通过');
    assert.equal(lines.at(-1), '由 ' + ABOUT.author + ' 与 Claude Code 共同制作 ♥');
    const index = fs.readFileSync(path.resolve(__dirname, '../../src/ExamClock/Web/index.html'), 'utf8');
    const code = lines.slice(2, -3);
    assert.ok(code.length >= 6);
    for (const c of code) assert.ok(index.includes(c.trim()), '不是本项目的代码：' + c);
    assert.equal(await p.$eval('.term-head b', (b) => b.textContent), 'claude-code');
    assert.equal(await p.$$eval('.term-head i', (x) => x.length), 3);
    // 关键字用强调色
    const accent = await p.evaluate(() => getComputedStyle(document.documentElement).getPropertyValue('--accent').trim());
    assert.ok(await p.$eval('#term-body .k', (k) => getComputedStyle(k).color) !== 'rgb(228, 228, 234)', '关键字有颜色');
    assert.ok(accent);
    // 时间线：开始时只有第一行；约 10 秒内全部出现
    const vis = () => p.$$eval('#term-body .ln', (l) => l.map(x => +getComputedStyle(x).opacity > 0.5));
    await p.waitForTimeout(150);
    assert.deepStrictEqual((await vis()).filter(Boolean).length <= 1, true);
    await p.waitForTimeout(9800);
    assert.ok((await vis()).every(Boolean), '约 10 秒内全部出现');
    await p.close();
  });

  await test('终端动画只在“关于”页可见时运行：切到别的分类 / 窗口被挡住 / 关闭时，计时器全部停止、画面回到开头；回来后从头开始；点击立即重播；播完停 3 秒淡出后循环', async () => {
    const p = await openSettings(browser, { page: 'about', time: '2026-12-11T15:12:30' });
    const st = () => p.evaluate(() => ({ running: window.__about.running, timer: !!window.__about.timer, loops: window.__about.loops,
      anims: document.getElementById('about-term').getAnimations({ subtree: true }).length,
      shown: [...document.querySelectorAll('#term-body .ln')].filter(x => getComputedStyle(x).opacity !== '0').length }));
    let s = await st();
    assert.ok(s.running && s.timer && s.shown >= 1, JSON.stringify(s));
    const l0 = s.loops;
    await p.clock.runFor(5000);
    assert.ok((await st()).shown >= 3, '在播放');
    await p.click('#tab-remind');
    s = await st(); assert.ok(!s.running && !s.timer && s.anims === 0 && s.shown === 0, '切走后全部停止、回到开头 ' + JSON.stringify(s));
    await p.clock.runFor(20000);
    assert.equal((await st()).loops, l0, '切走后不再计时');
    await p.click('#tab-about');
    s = await st(); assert.ok(s.running && s.loops === l0 + 1 && s.shown === 1, '回来后从头开始 ' + JSON.stringify(s));
    await p.evaluate(() => window.settingsUI.setActive(false));
    s = await st(); assert.ok(!s.running && !s.timer && s.shown === 0, '被挡住时停止');
    await p.evaluate(() => window.settingsUI.setActive(true));
    s = await st(); assert.ok(s.running && s.loops === l0 + 2, '恢复后从头开始');
    await p.clock.runFor(3000);
    await p.click('#about-term');
    s = await st(); assert.ok(s.running && s.loops === l0 + 3 && s.shown === 1, '点击立即重播');
    await p.focus('#about-term'); await p.keyboard.press('Enter');
    s = await st(); assert.equal(s.loops, l0 + 4, '回车也能重播');
    // 一轮约 10 秒，播完停 3 秒，淡出后自动重播
    const { endMs, HOLD, FADE } = await p.evaluate(() => ({ endMs: window.__about.endMs, HOLD: window.__about.HOLD, FADE: window.__about.FADE }));
    assert.ok(endMs > 8500 && endMs < 10500, '一轮约 10 秒：' + endMs);
    await p.clock.runFor(endMs + HOLD - 150);
    s = await st(); assert.equal(s.loops, l0 + 4, '停 3 秒期间不重播');
    assert.equal(await p.$eval('.term-shell', (e) => getComputedStyle(e).opacity), '1');
    await p.clock.runFor(150 + FADE / 2);
    assert.ok(+(await p.$eval('.term-shell', (e) => getComputedStyle(e).opacity)) < 1, '淡出中');
    await p.clock.runFor(FADE);
    s = await st(); assert.equal(s.loops, l0 + 5, '淡出后循环');
    await p.evaluate(() => window.settingsUI.close());
    s = await st(); assert.ok(!s.running && !s.timer, '关闭时停止');
    await p.close();
  });

  await test('系统“减少动画”：直接显示最终画面，不循环、没有计时器', async () => {
    const p = await openSettings(browser, { page: 'exam' });
    await p.emulateMedia({ reducedMotion: 'reduce' });
    await p.click('#tab-about');
    const s = await p.evaluate(() => ({ running: window.__about.running, timer: !!window.__about.timer, final: window.__about.final,
      anims: document.getElementById('about-term').getAnimations({ subtree: true }).length,
      vis: [...document.querySelectorAll('#term-body .ln')].every(x => getComputedStyle(x).opacity === '1') }));
    assert.deepStrictEqual(s, { running: false, timer: false, final: true, anims: 0, vis: true });
    await p.close();
  });

  await test('关于页的动画只改 transform 和 opacity；动起来时最多约 16 次/秒、其余时间不刷新；没有 CSS 无限动画、没有声音、不联网', async () => {
    const p = await openSettings(browser, { page: 'exam' });
    await p.evaluate(() => {
      window.__mut = { props: new Set(), times: [] };
      new MutationObserver((ms) => { window.__mut.times.push(performance.now());
        for (const m of ms) { const st = m.target.style; for (let i = 0; i < st.length; i++) window.__mut.props.add(st[i]); } })
        .observe(document.getElementById('about-term'), { subtree: true, attributes: true, attributeFilter: ['style'] });
    });
    await p.click('#tab-about');
    await p.waitForTimeout(10500);
    const r = await p.evaluate(() => ({ props: [...window.__mut.props], times: window.__mut.times,
      anims: document.getAnimations().filter(a => a.effect && a.effect.target && a.effect.target.closest && a.effect.target.closest('#app-about')).length }));
    assert.ok(r.props.length > 0 && r.props.every(x => x === 'opacity' || x === 'transform'), '只改了：' + r.props);
    let maxPerSec = 0;
    for (const t of r.times) maxPerSec = Math.max(maxPerSec, r.times.filter(x => x >= t && x < t + 1000).length);
    assert.ok(maxPerSec <= 20, '每秒最多刷新 ' + maxPerSec + ' 次');
    // 播完到重播之间（停 3 秒）完全不刷新
    const last = r.times.at(-1);
    await p.waitForTimeout(1500);
    assert.equal(await p.evaluate((l) => window.__mut.times.filter(x => x > l).length, last), 0, '停住时不刷新');
    assert.equal(r.anims, 0, '没有 CSS 动画在跑');
    const html = fs.readFileSync(path.resolve(__dirname, '../../src/ExamClock/Web/settings.html'), 'utf8');
    const m = html.match(/@keyframes aboutIn \{([^@]*?)\}\s*\n/);
    assert.ok(m && [...m[1].matchAll(/([a-z-]+)\s*:/g)].every(x => x[1] === 'opacity' || x[1] === 'transform'), '切换到“关于”页的过渡也只用 opacity/transform');
    for (const s of ['new Audio', 'AudioContext', '<audio', 'fetch(', 'XMLHttpRequest']) assert.ok(!html.includes(s), s);
    await p.close();
  });

  await test('非法 / 缺失数据不报错（没有主程序、空的考试列表、未知的显示器）', async () => {
    const errors = [];
    const p = await openSettings(browser, { state: { exams: [{ date: 'x', subject: '<b>', start: '', end: '' }], wallpaperMonitor: '\\\\.\\GONE' } });
    p.on('pageerror', (e) => errors.push(e.message));
    await p.evaluate(() => window.settingsUI.renderExams());
    assert.ok(!(await p.innerHTML('#cards')).includes('<b>'), '文字已转义');
    await p.evaluate(() => window.settingsUI.showPage('wallpaper'));
    assert.equal(await p.getAttribute('#monitors .opt:first-child', 'aria-checked'), 'true', '找不到的显示器 → 主显示器');
    assert.deepStrictEqual(errors, []);
    await p.close();
  });

  await browser.close();
  console.log(`\n通过 ${passed}，失败 ${failed}`);
  process.exit(failed ? 1 : 0);
})();
