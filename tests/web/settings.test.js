// 设置窗口（Web/settings.html）自动化测试：真实 Chromium + 模拟的主程序消息通道。
// 运行：NODE_PATH=/opt/node-tools/node_modules TZ=Asia/Shanghai node settings.test.js
// 覆盖：分类和设置项归属、开关/加减/分段/输入框的自动保存、错误提示、关闭（按钮/Esc/程序要求）、拖动、键盘操作、
//       主题、玻璃质感开关、壁纸模式关折射、不支持时降级、帧率低自动降级、折射 ≤ 30fps、暂停、预览时钟、考试列表、对比度、布局不溢出。
const { chromium } = require('playwright');
const assert = require('assert');
const { openSettings, DEFAULT_STATE } = require('./settings-host');

let passed = 0, failed = 0;
async function test(name, fn) {
  if (process.env.ONLY && !name.includes(process.env.ONLY)) return;
  try { await fn(); passed++; console.log('  ✓ ' + name); }
  catch (e) { failed++; console.log('  ✗ ' + name + '\n      ' + (e.stack || e).toString().split('\n').filter(l => !/^\s*at /.test(l)).slice(0, 40).join('\n      ')); }
}
const sent = (p, type) => p.evaluate((t) => window.__sent.filter(m => !t || m.type === t), type);
const clearSent = (p) => p.evaluate(() => { window.__sent.length = 0; });
const hostPost = (p, m) => p.evaluate((m) => window.__hostPost(m), m);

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
  await page.addStyleTag({ content: '*{color:transparent!important;-webkit-text-fill-color:transparent!important;transition:none!important;text-shadow:none!important}' });
  await page.waitForTimeout(80);
  const png = await page.screenshot();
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
    const tabs = await p.$$eval('.nav-item', (b) => b.map(x => [x.dataset.page, x.textContent.trim()]));
    assert.deepStrictEqual(tabs, [['exam', '考试'], ['appearance', '外观'], ['remind', '提醒'], ['wallpaper', '壁纸'], ['general', '通用']]);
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
    assert.equal(await p.$$eval('button', (b) => b.filter(x => /^(保存|取消)$/.test(x.textContent.trim())).length), 0);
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

  console.log('预览、考试列表、其他');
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

  await test('考试列表：只显示科目、起止时间和状态（未开始“几点开考”/进行中高亮/已结束变暗），按时间排序，可切换日期', async () => {
    const p = await openSettings(browser, { state: { exams: EXAMS }, time: `${D}T15:12:30` });
    const cards = () => p.$$eval('.card', (c) => c.map(x => [x.querySelector('.subj').textContent, x.querySelector('.time').textContent, x.querySelector('.tag').textContent, x.classList[1]]));
    assert.deepStrictEqual(await cards(), [
      ['语文', '08:30 – 11:00', '已结束', 'ended'], ['数学', '14:30 – 16:30', '进行中', 'running'], ['英语', '17:00 – 18:00', '17:00 开考', 'upcoming']]);
    assert.ok(!(await p.textContent('#cards')).includes('考场'), '卡片里不重复显示考场号');
    assert.equal(await p.textContent('#date-label'), '12月11日 星期五 · 今天');
    await p.click('#date-next');
    assert.deepStrictEqual(await cards(), [['物理', '09:00 – 10:30', '09:00 开考', 'upcoming']]);
    assert.equal(await p.textContent('#date-label'), '12月12日 星期六 · 明天');
    await p.click('#date-today');
    assert.equal((await cards()).length, 3);
    await clearSent(p);
    await p.click('.card.running');
    await p.click('#add-exam');
    assert.equal((await sent(p, 'editExams')).length, 2, '阶段 A：编辑和添加打开旧版考试窗口');
    assert.match(await p.textContent('#exam-summary'), /共 4 场，今天 3 场/);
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
    assert.match(await p.textContent('#about'), /考场时钟\s*版本 1\.0\.0/);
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
