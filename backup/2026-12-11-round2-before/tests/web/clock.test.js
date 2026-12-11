// 时钟网页自动化测试（真实 Chromium + 可控时钟）。运行：node clock.test.js
// 覆盖：考试状态切换、提醒、提示音、跨分钟/跨日、系统时间被修改、时区变化、主题、12/24 小时制、
//       等宽数字、非法数据、只在文字变化时写 DOM。
const { chromium } = require('playwright');
const path = require('path');
const assert = require('assert');

const html = 'file://' + path.resolve(__dirname, '../../src/ExamClock/Web/index.html');
let passed = 0, failed = 0;

async function test(name, fn) {
  const browser = test.browser;
  const page = await browser.newPage({ viewport: { width: 1600, height: 900 } });
  try {
    await fn(page);
    passed++; console.log('  ✓ ' + name);
  } catch (e) {
    failed++; console.log('  ✗ ' + name + '\n      ' + (e.stack || e).toString().split('\n').slice(0, 3).join('\n      '));
  } finally { await page.close(); }
}

async function open(page, time, cfg) {
  await page.clock.install({ time: new Date(time) });
  await page.goto(html);
  if (cfg) await page.evaluate((c) => window.examClock.applyConfig(c), cfg);
}
const snap = (page) => page.evaluate(() => {
  const t = (id) => document.getElementById(id).textContent;
  const hidden = (id) => document.getElementById(id).hidden;
  const fr = document.getElementById('bar-fill').getBoundingClientRect(), tr0 = document.getElementById('bar-track').getBoundingClientRect();
  const fillP = (fr.right - tr0.left) / tr0.width;
  return {
    time: t('hh') + ':' + t('mm') + (hidden('secwrap') ? '' : ':' + t('ss')),
    ampm: hidden('ampm') ? '' : t('ampm'),
    date: t('date'),
    state: document.documentElement.dataset.state,
    examHidden: hidden('exam'),
    subject: t('subject'), range: t('range'), label: t('label'), value: t('value'),
    barHidden: hidden('bar'), barCls: document.getElementById('bar').className,
    glowOp: parseFloat(getComputedStyle(document.getElementById('bar-glow')).opacity),
    barTimes: t('bar-s') + '|' + t('bar-e'),
    bar: Math.min(1, Math.max(0, fillP)),
    next: hidden('next') ? '' : t('next'),
    header: hidden('header') ? '' : t('header'),
    valueColor: getComputedStyle(document.getElementById('value')).color,
    chimes: window.__chimeCount || 0,
  };
});
// 推进到“系统时间”的某个时刻（会触发页面的每秒定时器）
async function runTo(page, time) {
  const now = await page.evaluate(() => Date.now());
  const target = new Date(time).getTime();
  if (target > now) await page.clock.runFor(target - now + 30);
}

const D = '2026-12-07';
const twoExams = {
  warnMinutes: 5, nextLeadMinutes: 0, endHoldMinutes: 10, sound: true,
  examTitle: '期末考试', roomNo: '3',
  exams: [
    { date: D, subject: '数学', start: '10:00', end: '10:20' },
    { date: D, subject: '英语', start: '10:30', end: '10:40' },
  ],
};

(async () => {
  test.browser = await chromium.launch();
  console.log('考试状态切换');

  await test('完整流程：开考前 → 考试中 → 最后 N 分钟 → 结束 → 下一场 → 全部结束', async (p) => {
    await open(p, `${D}T09:55:00`, twoExams);
    let s = await snap(p);
    assert.equal(s.state, 'upcoming'); assert.equal(s.subject, '数学');
    assert.equal(s.label, '距开考'); assert.equal(s.value, '5分钟'); assert.equal(s.range, '10:00 – 10:20');
    assert.equal(s.barHidden, false); assert.equal(s.barCls, 'pre', '开考前：只显示灰色轨道'); assert.equal(s.glowOp, 0); assert.equal(s.bar, 0); assert.equal(s.barTimes, '10:00|10:20'); assert.equal(s.header, '期末考试·第 3 考场');

    await runTo(p, `${D}T09:59:30`);
    s = await snap(p); assert.equal(s.value, '1分钟', '不足 1 分钟按 1 分钟显示');

    await runTo(p, `${D}T10:00:00`);
    await p.waitForTimeout(800); // 头和光晕淡入约 600ms（真实时间）
    s = await snap(p);
    assert.equal(s.time, '10:00:00'); assert.equal(s.state, 'running');
    assert.equal(s.label, '剩余时间'); assert.equal(s.value, '0:20:00'); assert.equal(s.barHidden, false); assert.equal(s.barCls, 'run'); assert.ok(Math.abs(s.glowOp - 0.72) < 0.01, '光晕峰值 0.72');
    assert.ok(s.bar < 0.001);

    await runTo(p, `${D}T10:10:00`);
    s = await snap(p); assert.equal(s.value, '0:10:00'); assert.ok(Math.abs(s.bar - 0.5) < 0.001, 'bar=' + s.bar);

    await runTo(p, `${D}T10:14:59`);
    s = await snap(p); assert.equal(s.state, 'running'); assert.equal(s.value, '0:05:01'); assert.equal(s.chimes, 0);
    const normalColor = s.valueColor;

    await runTo(p, `${D}T10:15:00`);
    s = await snap(p);
    assert.equal(s.state, 'warning'); assert.equal(s.value, '0:05:00');
    assert.notEqual(s.valueColor, normalColor); assert.equal(s.valueColor, 'rgb(227, 166, 75)', '琥珀色'); assert.equal(s.barCls, 'warn');
    assert.equal(s.chimes, 1, '进入提醒时只响一次');

    await runTo(p, `${D}T10:19:59`);
    s = await snap(p); assert.equal(s.value, '0:00:01'); assert.equal(s.chimes, 1, '不会重复响');

    await runTo(p, `${D}T10:20:00`);
    s = await snap(p);
    assert.equal(s.state, 'ended'); assert.equal(s.value, '考试结束'); assert.equal(s.subject, '数学');
    assert.equal(s.next, '后续：英语 10:30–10:40'); assert.equal(s.barHidden, false); assert.equal(s.barCls, 'end'); assert.equal(s.bar, 1, '结束后是完整的一条线');

    await runTo(p, `${D}T10:29:59`);
    s = await snap(p); assert.equal(s.state, 'ended', 'nextLead=0：考试结束保持到下一场开始前');

    await runTo(p, `${D}T10:30:00`);
    s = await snap(p); assert.equal(s.state, 'running'); assert.equal(s.subject, '英语'); assert.equal(s.value, '0:10:00');
  });

  await test('第二场：剩余 > 5 分钟为 running，≤ 5 分钟为 warning，之后保留“考试结束” 10 分钟', async (p) => {
    await open(p, `${D}T10:30:01`, twoExams);
    let s = await snap(p); assert.equal(s.state, 'running'); assert.equal(s.value, '0:09:59');
    await runTo(p, `${D}T10:35:00`); s = await snap(p); assert.equal(s.state, 'warning');
    await runTo(p, `${D}T10:40:00`); s = await snap(p); assert.equal(s.state, 'ended'); assert.equal(s.next, '');
    await runTo(p, `${D}T10:49:59`); s = await snap(p); assert.equal(s.state, 'ended');
    await runTo(p, `${D}T10:50:00`); s = await snap(p);
    assert.equal(s.state, 'clock'); assert.equal(s.examHidden, true, '当天全部结束：只显示时钟');
  });

  await test('两场之间：距下一场不足 N 分钟时切换为“距开考”', async (p) => {
    await open(p, `${D}T10:20:00`, { ...twoExams, nextLeadMinutes: 5 });
    let s = await snap(p); assert.equal(s.state, 'ended');
    await runTo(p, `${D}T10:24:59`); s = await snap(p); assert.equal(s.state, 'ended');
    await runTo(p, `${D}T10:25:00`); s = await snap(p);
    assert.equal(s.state, 'upcoming'); assert.equal(s.subject, '英语'); assert.equal(s.value, '5分钟');
  });

  await test('开考前很久：显示 X 小时 Y 分钟', async (p) => {
    await open(p, `${D}T07:35:00`, { exams: [{ date: D, subject: '语文', start: '09:00', end: '11:30' }] });
    const s = await snap(p); assert.equal(s.value, '1小时 25分钟');
  });

  await test('后续场次：列出今天剩下的（不含当前这一场），随考试推进逐场减少', async (p) => {
    const three = { ...twoExams, warnMinutes: 5, exams: [
      { date: D, subject: '语文', start: '09:00', end: '10:00' },
      { date: D, subject: '数学', start: '10:20', end: '11:50' },
      { date: D, subject: '英语', start: '14:30', end: '16:30' },
      { date: '2026-12-08', subject: '明天的', start: '09:00', end: '10:00' }, // 不是今天，不应出现
    ] };
    await open(p, `${D}T08:30:00`, three);
    let s = await snap(p);
    assert.equal(s.state, 'upcoming'); assert.equal(s.subject, '语文');
    assert.equal(s.next, '后续：数学 10:20–11:50 · 英语 14:30–16:30');
    await runTo(p, `${D}T09:30:00`); s = await snap(p);
    assert.equal(s.state, 'running'); assert.equal(s.next, '后续：数学 10:20–11:50 · 英语 14:30–16:30');
    await runTo(p, `${D}T10:00:00`); s = await snap(p);
    assert.equal(s.state, 'ended'); assert.equal(s.next, '后续：数学 10:20–11:50 · 英语 14:30–16:30');
    await runTo(p, `${D}T10:20:00`); s = await snap(p);
    assert.equal(s.subject, '数学'); assert.equal(s.next, '后续：英语 14:30–16:30', '数学开考后，后续里不再有数学');
    await runTo(p, `${D}T14:30:00`); s = await snap(p);
    assert.equal(s.subject, '英语'); assert.equal(s.next, '', '最后一场：没有后续，这一行隐藏');
  });

  await test('后续场次太多时最多列 4 场，其余折叠成“另 N 场”', async (p) => {
    const many = []; for (let i = 0; i < 7; i++) many.push({ date: D, subject: '科' + i, start: `${10 + i}:00`, end: `${10 + i}:30` });
    await open(p, `${D}T08:00:00`, { exams: many });
    const s = await snap(p);
    assert.equal(s.next, '后续：科1 11:00–11:30 · 科2 12:00–12:30 · 科3 13:00–13:30 · 科4 14:00–14:30 · … 另 2 场');
  });

  await test('关闭“显示后续场次”：底部不再列出；“考试结束”时仍提示下一场（旧行为）', async (p) => {
    await open(p, `${D}T09:55:00`, { ...twoExams, showUpcoming: false });
    let s = await snap(p); assert.equal(s.next, '');
    await runTo(p, `${D}T10:20:00`); s = await snap(p);
    assert.equal(s.state, 'ended'); assert.equal(s.next, '下一场  英语  10:30 – 10:40');
  });

  await test('没有考试 / 关闭考试信息 / 其他日期的考试：只显示时钟', async (p) => {
    await open(p, `${D}T10:05:00`, { exams: [] });
    assert.equal((await snap(p)).examHidden, true);
    await p.evaluate(() => window.examClock.applyConfig({ exams: [{ date: '2026-12-08', subject: '数学', start: '10:00', end: '11:00' }] }));
    assert.equal((await snap(p)).examHidden, true);
    await p.evaluate(() => window.examClock.applyConfig({ examEnabled: false, examTitle: 'X', exams: [{ date: '2026-12-07', subject: '数学', start: '10:00', end: '11:00' }] }));
    const s = await snap(p); assert.equal(s.examHidden, true); assert.equal(s.header, '', '关闭考试信息时顶部标题也隐藏');
    await p.evaluate(() => window.examClock.applyConfig({ examEnabled: true }));
    assert.equal((await snap(p)).state, 'running');
  });

  await test('数字样式：时/分实心主色带静态高光和描边；秒用紫色加淡发光；冒号主色缓慢呼吸；浅色加深', async (p) => {
    await open(p, `${D}T10:05:00`, {});
    const css = () => p.evaluate(() => {
      const c = (el) => getComputedStyle(typeof el === 'string' ? document.getElementById(el) : el);
      const colons = [...document.querySelectorAll('#time .colon')].map(e => ({ color: c(e).color, anim: c(e).animationName, dur: c(e).animationDuration }));
      return { ss: c('ss').color, hh: c('hh').color, mm: c('mm').color, hhFill: c('hh').webkitTextFillColor, hhBg: c('hh').backgroundImage,
               hhStroke: c('hh').webkitTextStrokeWidth, colons, shadow: c('ss').textShadow, hhOpacity: c('hh').opacity, hhFilter: c('hh').filter };
    });
    let r = await css();
    assert.equal(r.ss, 'rgb(157, 107, 255)');
    assert.equal(r.hh, 'rgb(242, 242, 245)'); assert.equal(r.mm, 'rgb(242, 242, 245)');
    assert.ok(r.hhBg.includes('linear-gradient') && r.hhBg.includes('0.15'), '顶部高光：' + r.hhBg);
    assert.ok(parseFloat(r.hhStroke) > 0, '描边');
    assert.equal(r.hhOpacity, '1', '时分不透明'); assert.equal(r.hhFilter, 'none', '时分不模糊');
    assert.ok(r.colons.length === 2 && r.colons.every(x => x.color === 'rgb(242, 242, 245)' && x.anim === 'colonBreath' && x.dur === '4s'), '冒号：' + JSON.stringify(r.colons));
    const alpha = (sh) => parseFloat(/rgba\([^)]*,\s*([\d.]+)\)/.exec(sh)[1]);
    assert.ok(Math.abs(alpha(r.shadow) - 0.25) < 0.001, '秒数发光 = --accent-glow 0.25：' + r.shadow);
    await p.evaluate(() => window.examClock.applyConfig({ theme: 'light' })); r = await css();
    assert.equal(r.ss, 'rgb(124, 77, 255)', '浅色背景加深到 #7C4DFF'); assert.ok(alpha(r.shadow) <= 0.25);
    assert.equal(r.hh, 'rgb(18, 18, 22)');
  });

  await test('秒数滚动：只有变化的那一位动，约 200ms、非线性缓动；第一帧不动', async (p) => {
    await open(p, `${D}T10:05:00`, {});
    const cells = () => p.evaluate(() => [...document.querySelectorAll('#ss .d')].map((d, i) => {
      const cs = getComputedStyle(d), o = document.querySelectorAll('#ssold .d')[i];
      return { text: d.textContent, cls: d.className, old: o.className === d.className && d.className !== 'd' ? o.textContent : '', anim: cs.animationName, dur: cs.animationDuration, ease: cs.animationTimingFunction };
    }));
    let c = await cells();
    assert.deepEqual(c.map(x => x.cls), ['d', 'd'], '刚打开时不滚动');
    await p.clock.runFor(1000); c = await cells();
    assert.equal(c[0].text + c[1].text, '01');
    assert.equal(c[0].cls, 'd', '十位没变，不动'); assert.equal(c[0].anim, 'none');
    assert.ok(/^d r[ab]$/.test(c[1].cls), '个位滚动：' + c[1].cls); assert.equal(c[1].old, '0');
    assert.equal(c[1].dur, '0.2s'); assert.notEqual(c[1].ease, 'linear');
    const first = c[1].cls;
    await p.clock.runFor(1000); c = await cells();
    assert.notEqual(c[1].cls, first, '下一秒换动画名，重新播放'); assert.equal(c[1].old, '1');
    await p.clock.runFor(8000); c = await cells();
    assert.equal(c[0].text + c[1].text, '10'); assert.ok(/r[ab]/.test(c[0].cls), '进位时十位也滚动'); assert.equal(c[0].old, '0');
    assert.equal(await p.evaluate(() => document.getElementById('ss').textContent), '10', '秒数的文字内容只有当前秒数（旧数字在叠加层 #ssold 里）');
    // 旧数字叠加层与秒数逐格对齐
    const al = await p.evaluate(() => { const a = [...document.querySelectorAll('#ss .d')].map(e => e.getBoundingClientRect()), b = [...document.querySelectorAll('#ssold .d')].map(e => e.getBoundingClientRect());
      return a.map((r, i) => [Math.abs(r.left - b[i].left), Math.abs(r.top - b[i].top), Math.abs(r.width - b[i].width)]); });
    // 进位动画进行中，新数字可能还带着位移，只比较水平位置和宽度
    assert.ok(al.every(([dx, , dw]) => dx < 0.5 && dw < 0.5), '叠加层对齐：' + JSON.stringify(al));
  });

  await test('暂停：主程序通知暂停时停止刷新并暂停所有动画；恢复后立即按系统时间重画', async (p) => {
    await open(p, `${D}T10:05:00`, {});
    await p.evaluate(() => window.examClock.setActive(false));
    const st = await p.evaluate(() => ({ paused: document.body.classList.contains('paused'),
      colon: getComputedStyle(document.querySelector('#time .colon')).animationPlayState, bg: document.getElementById('bgdrift').style.transform }));
    assert.equal(st.paused, true); assert.equal(st.colon, 'paused');
    await p.clock.runFor(4000);
    assert.equal(await p.evaluate(() => document.getElementById('bgdrift').style.transform), st.bg, '暂停时背景也不动');
    await p.clock.setSystemTime(new Date(`${D}T10:05:00`));
    await p.clock.runFor(5000);
    assert.equal((await snap(p)).time, '10:05:00', '暂停时不刷新');
    await p.evaluate(() => window.examClock.setActive(true));
    assert.equal((await snap(p)).time, '10:05:05', '恢复后立即显示当前时间');
    assert.equal(await p.evaluate(() => document.body.classList.contains('paused')), false);
  });

  await test('背景漂移：由系统时间直接算出、每 2 秒更新一次、只用 transform；冒号呼吸分 12 级；关闭动态效果后全部静止', async (p) => {
    await open(p, `${D}T10:05:00`, {});
    const bg = () => p.evaluate(() => document.getElementById('bgdrift').style.transform);
    const a = await bg(); assert.ok(/^translate3d\(/.test(a), a);
    await p.clock.runFor(1000); assert.equal(await bg(), a, '奇数秒不更新');
    await p.clock.runFor(1000); const b = await bg(); assert.notEqual(b, a, '每 2 秒更新');
    const cs = await p.evaluate(() => { const c = getComputedStyle(document.getElementById('bgdrift')); return { anim: c.animationName, colonEase: getComputedStyle(document.querySelector('#time .colon')).animationTimingFunction }; });
    assert.equal(cs.anim, 'none', '背景没有连续动画'); assert.ok(/^steps\(12(, end)?\)$/.test(cs.colonEase), cs.colonEase);
    // 同一时刻位置相同（不累加）
    const p2 = await test.browser.newPage(); await p2.clock.install({ time: new Date(`${D}T10:05:02`) }); await p2.goto(html);
    const nums = (t) => t.match(/-?[\d.]+/g).map(Number);
    const b2 = await p2.evaluate(() => document.getElementById('bgdrift').style.transform); await p2.close();
    assert.ok(nums(b2).every((v, i) => Math.abs(v - nums(b)[i]) < 0.02), '同一时刻位置相同：' + b + ' / ' + b2);
    await p.evaluate(() => window.examClock.applyConfig({ effects: false }));
    const off = await p.evaluate(() => ({ bg: document.getElementById('bgdrift').style.transform, colon: getComputedStyle(document.querySelector('#time .colon')).animationName }));
    assert.deepEqual(off, { bg: '', colon: 'none' });
    await p.clock.runFor(1000);
    assert.deepEqual(await p.evaluate(() => [...document.querySelectorAll('#ss .d')].map(d => d.className)), ['d', 'd'], '关闭动态效果后秒数不滚动');
  });

  await test('对比度：深色/浅色下主文字、次要文字、秒数、提醒色都足够清晰（WCAG）', async (p) => {
    await open(p, `${D}T10:05:00`, {});
    for (const theme of ['dark', 'light']) {
      await p.evaluate((t) => window.examClock.applyConfig({ theme: t }), theme);
      const res = await p.evaluate(() => {
        const cs = getComputedStyle(document.body);
        const v = (n) => cs.getPropertyValue(n).trim();
        const probe = document.createElement('div'); document.body.appendChild(probe);
        const rgb = (col) => { probe.style.color = col; const m = getComputedStyle(probe).color.match(/[\d.]+/g).map(Number); return m; };
        const bg = rgb(v('--bg'));
        const over = (c) => c.length === 4 ? [0, 1, 2].map(i => c[i] * c[3] + bg[i] * (1 - c[3])) : c;
        const lum = (c) => { const f = (x) => { x /= 255; return x <= 0.03928 ? x / 12.92 : Math.pow((x + 0.055) / 1.055, 2.4); }; return 0.2126 * f(c[0]) + 0.7152 * f(c[1]) + 0.0722 * f(c[2]); };
        const ratio = (n) => { const a = lum(over(rgb(v(n)))), b = lum(bg); return (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05); };
        const r = {}; for (const n of ['--text-main', '--text-2', '--text-sub', '--accent', '--warn']) r[n] = +ratio(n).toFixed(2);
        probe.remove(); return r;
      });
      assert.ok(res['--text-main'] >= 15, theme + ' 主文字 ' + res['--text-main']);
      for (const n of ['--text-2', '--text-sub', '--warn']) assert.ok(res[n] >= 4.5, theme + ' ' + n + ' 对比度 ' + res[n] + ' < 4.5');
      // 强调色只用于大号秒数和进度线：按 WCAG 大字号标准（≥ 3:1）
      assert.ok(res['--accent'] >= 3, theme + ' --accent 对比度 ' + res['--accent']);
    }
  });

  await test('进度线：光晕和填充末端随进度平移（只改 transform）；最后 N 分钟整体换琥珀色；浅色光晕更弱；暂停时不做过渡', async (p) => {
    await open(p, `${D}T10:10:00`, twoExams);
    await p.waitForTimeout(800);
    const geo = () => p.evaluate(() => {
      const r = (id) => document.getElementById(id).getBoundingClientRect();
      const track = r('bar-track'), head = r('bar-fill');
      return { x: (head.right - track.x) / track.width, h: track.height,
        glowH: r('bar-glow').height, glowW: r('bar-glow').width,
        c: getComputedStyle(document.getElementById('bar')).getPropertyValue('--bar-c').trim(),
        fillW: document.getElementById('bar-fill').style.width, hasHead: !!document.getElementById('bar-head'),
        radius: getComputedStyle(document.getElementById('bar-fill')).borderTopRightRadius, tw: document.getElementById('bar-track').style.width,
        glowOp: parseFloat(getComputedStyle(document.getElementById('bar-glow')).opacity),
        vars: ['--bar-glow', '--bar-glow-length', '--bar-height'].map((v) => getComputedStyle(document.body).getPropertyValue(v).trim()) };
    });
    let g = await geo();
    assert.ok(Math.abs(g.x - 0.5) < 0.005, '填充末端在 50% 位置：' + g.x);
    assert.ok(g.h >= 6 && g.h <= 8, '线高 6～8px：' + g.h);
    assert.ok(g.glowH / g.h > 5.5 && g.glowH / g.h < 6.5, '光晕高度约 6 倍线高');
    assert.ok(g.glowW >= 100 && g.glowW <= 150, '光晕长度 100～150px：' + g.glowW);
    assert.equal(g.fillW, ''); assert.ok(g.hasHead === false, '没有白色圆头'); assert.ok(parseFloat(g.radius) >= g.h / 2, '填充末端是圆角：' + g.radius); assert.equal(g.tw, '', '不改 width');
    assert.ok(g.vars.every(Boolean), '三个新变量都已定义');
    const dark = g.glowOp;
    await runTo(p, `${D}T10:15:00`);
    await p.waitForTimeout(600); // 400ms 颜色过渡（真实时间）
    g = await geo();
    assert.ok(/#e3a64b|rgb\(227, 166, 75\)/i.test(g.c), '整体换成琥珀色：' + g.c);
    await p.evaluate(() => window.examClock.applyConfig({ theme: 'light' }));
    await p.waitForTimeout(100);
    g = await geo();
    assert.ok(g.glowOp < dark, '浅色主题光晕更弱：' + g.glowOp + ' < ' + dark);
    await p.evaluate(() => window.examClock.setActive && window.examClock.setActive(false));
    const tr = await p.evaluate(() => getComputedStyle(document.getElementById('bar-glow')).transitionDuration);
    assert.equal(tr, '0s', '暂停时没有过渡');
  });

  await test('倒计时：今天没有考试时显示“距 X 考试还有 N 天”，按日历天数算', async (p) => {
    const cd = (pg) => pg.evaluate(() => { const e = document.getElementById('countdown'); return e.hidden ? '' : e.textContent; });
    await open(p, `${D}T23:50:00`, { exams: [
      { date: '2027-01-12', subject: '英语', start: '08:40', end: '10:00' },
      { date: '2027-01-12', subject: '数学', start: '09:00', end: '11:00' },
      { date: '2027-02-01', subject: '物理', start: '09:00', end: '11:00' },
      { date: '2026-12-01', subject: '语文', start: '09:00', end: '11:00' }] });
    assert.equal(await cd(p), '距 英语 等 2 场 考试还有 36 天 · 1月12日');
    await runTo(p, '2026-12-08T00:00:10');
    assert.equal(await cd(p), '距 英语 等 2 场 考试还有 35 天 · 1月12日', '过午夜后少一天');
    await p.evaluate(() => window.examClock.applyConfig({ exams: [{ date: '2026-12-09', subject: '数学', start: '09:00', end: '11:00' }] }));
    assert.equal(await cd(p), '明天考试：数学 09:00–11:00');
    await p.evaluate(() => window.examClock.applyConfig({ showCountdown: false }));
    assert.equal(await cd(p), '', '开关关闭后隐藏');
    await p.evaluate(() => window.examClock.applyConfig({ showCountdown: true, examEnabled: false }));
    assert.equal(await cd(p), '', '关闭考试信息时也隐藏');
  });

  await test('倒计时：今天有考试信息时不显示；只有过去的考试时不显示', async (p) => {
    const cd = (pg) => pg.evaluate(() => document.getElementById('countdown').hidden);
    await open(p, `${D}T10:05:00`, { exams: [{ date: D, subject: '数学', start: '10:00', end: '11:00' }, { date: '2026-12-20', subject: '英语', start: '10:00', end: '11:00' }] });
    assert.equal(await cd(p), true);
    await p.evaluate(() => window.examClock.applyConfig({ exams: [{ date: '2026-12-01', subject: '数学', start: '10:00', end: '11:00' }] }));
    assert.equal(await cd(p), true);
  });

  await test('非法数据被忽略（结束早于开始、格式错误、空科目）', async (p) => {
    await open(p, `${D}T10:05:00`, { exams: [
      { date: D, subject: '坏1', start: '11:00', end: '10:00' },
      { date: D, subject: '坏2', start: '25:00', end: '26:00' },
      { date: D, subject: '  ', start: '10:00', end: '11:00' },
      null,
    ] });
    assert.equal((await snap(p)).examHidden, true);
  });

  await test('考试名称和考场号可选，不填就不显示；非纯数字考场号原样显示', async (p) => {
    await open(p, `${D}T10:05:00`, { examTitle: '', roomNo: '', exams: [] });
    assert.equal((await snap(p)).header, '');
    await p.evaluate(() => window.examClock.applyConfig({ roomNo: 'A楼203' }));
    assert.equal((await snap(p)).header, 'A楼203');
    await p.evaluate(() => window.examClock.applyConfig({ examTitle: '<b>x</b>' }));
    assert.equal((await snap(p)).header, '<b>x</b>·A楼203', 'HTML 被转义');
  });

  console.log('时间准确性');

  await test('每次刷新都读取系统时间，秒数与系统时间一致（逐秒检查 3 分钟）', async (p) => {
    await open(p, `${D}T08:59:58.300`, {});
    for (let i = 0; i < 180; i++) {
      await p.clock.runFor(1000);
      const r = await p.evaluate(() => {
        const n = new Date();
        const pad = (x) => String(x).padStart(2, '0');
        return { shown: document.getElementById('hh').textContent + ':' + document.getElementById('mm').textContent + ':' + document.getElementById('ss').textContent,
                 sys: pad(n.getHours()) + ':' + pad(n.getMinutes()) + ':' + pad(n.getSeconds()) };
      });
      assert.equal(r.shown, r.sys, `第 ${i} 秒`);
    }
  });

  await test('跨日：23:59:59 → 00:00:00，日期和星期同步变化', async (p) => {
    await open(p, `${D}T23:59:58.500`, {});
    await runTo(p, `${D}T23:59:59`);
    let s = await snap(p); assert.equal(s.time, '23:59:59'); assert.equal(s.date, '2026年12月7日 星期一');
    await runTo(p, '2026-12-08T00:00:00');
    s = await snap(p); assert.equal(s.time, '00:00:00'); assert.equal(s.date, '2026年12月8日 星期二');
  });

  await test('跨年：2026-12-31 23:59:59 → 2027年1月1日 星期五', async (p) => {
    await open(p, '2026-12-31T23:59:59.500', {});
    await runTo(p, '2027-01-01T00:00:00');
    const s = await snap(p); assert.equal(s.date, '2027年1月1日 星期五');
  });

  await test('系统时间被手动往回/往前修改：1 秒内显示新时间，倒计时同步；收到主程序 resync 时立即刷新', async (p) => {
    await open(p, `${D}T10:05:00`, twoExams);
    await p.clock.pauseAt(new Date(`${D}T10:05:00.500`));
    assert.equal((await snap(p)).value, '0:15:00');
    await p.clock.setSystemTime(new Date(`${D}T09:30:00.200`)); // 往回拨 35 分钟
    await p.clock.runFor(1000);                                  // 已排好的定时器在 1 秒内触发
    let s = await snap(p); assert.equal(s.time, '09:30:01'); assert.equal(s.state, 'upcoming'); assert.equal(s.value, '30分钟');
    await p.clock.runFor(1000);
    assert.equal((await snap(p)).time, '09:30:02', '之后继续按新时间的整秒刷新');
    await p.clock.setSystemTime(new Date(`${D}T10:18:00.300`)); // 往前拨
    await p.evaluate(() => window.examClock.render());           // 等同于主程序收到 WM_TIMECHANGE 后发来的 resync
    s = await snap(p); assert.equal(s.time, '10:18:00'); assert.equal(s.value, '0:02:00'); assert.equal(s.state, 'warning');
  });

  await test('时区变化：主程序通知新的时区偏移后，时间立即按新时区显示', async (p) => {
    // 测试进程运行在 Asia/Shanghai（UTC+8）
    await open(p, `${D}T10:05:00`, {});
    assert.equal((await snap(p)).time, '10:05:00');
    await p.evaluate(() => window.examClock.setTzOffset(9 * 60)); // 改为东京 UTC+9
    assert.equal((await snap(p)).time, '11:05:00');
    await p.evaluate(() => window.examClock.setTzOffset(-5 * 60)); // 纽约 UTC-5（日期也会变）
    const s = await snap(p); assert.equal(s.time, '21:05:00'); assert.equal(s.date, '2026年12月6日 星期日');
  });

  await test('刷新对齐系统整秒：整秒一到（+8ms 内）就更新，不提前也不拖后', async (p) => {
    await open(p, `${D}T09:59:59.000`, {});
    await p.clock.pauseAt(new Date(`${D}T10:00:00.700`));
    await p.clock.runFor(290);   // 10:00:00.990
    assert.equal((await snap(p)).time, '10:00:00');
    await p.clock.runFor(20);    // 10:00:01.010
    assert.equal((await snap(p)).time, '10:00:01');
    await p.clock.runFor(985);   // 10:00:01.995
    assert.equal((await snap(p)).time, '10:00:01');
    await p.clock.runFor(15);    // 10:00:02.010
    assert.equal((await snap(p)).time, '10:00:02');
  });

  console.log('显示选项');

  await test('12 小时制显示上午/下午；不显示秒', async (p) => {
    await open(p, `${D}T15:05:09`, { hour12: true });
    let s = await snap(p); assert.equal(s.time, '3:05:09'); assert.equal(s.ampm, '下午');
    await p.evaluate(() => window.examClock.applyConfig({ showSeconds: false }));
    s = await snap(p); assert.equal(s.time, '3:05');
    await p.clock.setSystemTime(new Date(`${D}T00:30:00`)); await p.clock.runFor(1000);
    s = await snap(p); assert.equal(s.time, '12:30'); assert.equal(s.ampm, '上午');
  });

  await test('深色/浅色主题切换', async (p) => {
    await open(p, `${D}T10:00:00`, {});
    const bg = () => p.evaluate(() => getComputedStyle(document.body).backgroundColor);
    assert.equal(await bg(), 'rgb(14, 14, 16)');
    await p.evaluate(() => window.examClock.applyConfig({ theme: 'light' }));
    assert.equal(await bg(), 'rgb(245, 245, 243)');
    await p.evaluate(() => window.examClock.applyConfig({ theme: 'dark' }));
    assert.equal(await bg(), 'rgb(14, 14, 16)');
  });

  await test('全屏时隐藏鼠标指针', async (p) => {
    await open(p, `${D}T10:00:00`, { fullscreen: true });
    assert.equal(await p.evaluate(() => getComputedStyle(document.getElementById('time')).cursor), 'none');
    await p.evaluate(() => window.examClock.applyConfig({ fullscreen: false }));
    assert.notEqual(await p.evaluate(() => getComputedStyle(document.getElementById('time')).cursor), 'none');
  });

  await test('等宽数字：任意数字组合宽度相同，秒数跳动不晃动', async (p) => {
    await open(p, `${D}T10:00:00`, {});
    const widths = await p.evaluate(() => ['00:00:00', '11:11:11', '18:48:58', '21:17:41'].map(t => {
      const [h, m, s] = t.split(':');
      document.getElementById('hh').textContent = h; document.getElementById('mm').textContent = m;
      const d = document.querySelectorAll('#ss .d'); d[0].textContent = s[0]; d[1].textContent = s[1];
      return document.getElementById('time').getBoundingClientRect().width;
    }));
    assert.ok(Math.max(...widths) - Math.min(...widths) < 0.5, JSON.stringify(widths));
  });

  await test('时间永远是画面最大的元素，且不超出窗口（多种窗口尺寸/字号，含“后续”行）', async (p) => {
    const six = []; for (let i = 0; i < 6; i++) six.push({ date: D, subject: '道德与法治', start: `${10 + i}:00`, end: `${10 + i}:50` });
    await open(p, `${D}T10:05:00`, { examTitle: '2026年期末考试', roomNo: '12', exams: six });
    assert.ok((await snap(p)).next.startsWith('后续：'));
    for (const [w, h] of [[1920, 1080], [1280, 1024], [3840, 2160], [800, 600], [400, 260], [1080, 1920]]) {
      for (const scale of [0.8, 1.0, 1.2]) {
        await p.setViewportSize({ width: w, height: h });
        await p.evaluate((s) => window.examClock.applyConfig({ fontScale: s }), scale);
        const r = await p.evaluate(() => {
          const box = (id) => document.getElementById(id).getBoundingClientRect();
          const fs = (id) => parseFloat(getComputedStyle(document.getElementById(id)).fontSize);
          const t = box('time');
          return { left: t.left, right: t.right, tFs: fs('time'), others: ['subject', 'value', 'date', 'range', 'label', 'header'].map(fs),
                   bottom: Math.max(box('exam').bottom, box('date').bottom), nextR: box('next').right, nextL: box('next').left, vw: innerWidth, vh: innerHeight };
        });
        assert.ok(r.left >= 0 && r.right <= r.vw + 1, `${w}x${h}@${scale} 时间超出窗口 ${r.left}-${r.right}`);
        assert.ok(r.others.every(x => x < r.tFs), `${w}x${h}@${scale} 有元素比时间大`);
        assert.ok(r.nextL >= -1 && r.nextR <= r.vw + 1, `${w}x${h}@${scale} 后续行超出窗口`);
        assert.ok(r.bottom <= r.vh + 1, `${w}x${h}@${scale} 内容超出底部 ${r.bottom}/${r.vh}`);
      }
    }
  });

  await test('性能：时间不变时不写 DOM（每秒只改变化的文字）', async (p) => {
    await open(p, `${D}T10:05:00`, twoExams);
    const n = await p.evaluate(() => new Promise((res) => {
      let count = 0;
      new MutationObserver((ms) => { count += ms.length; }).observe(document.body, { subtree: true, childList: true, characterData: true, attributes: true });
      window.__count = () => count;
      res(0);
    }));
    await p.clock.runFor(1000);
    const muts = await p.evaluate(() => window.__count());
    // 每秒：秒数个位（文字、旧数字、动画类各一次）、剩余时间、进度条 —— 少量变更
    assert.ok(muts <= 6, '每秒 DOM 变更次数 ' + muts);
  });

  await test('右键/拖动/双击向主程序发送消息（模拟 WebView2 通道）', async (p) => {
    await p.addInitScript(() => {
      window.__msgs = [];
      window.chrome = window.chrome || {};
      window.chrome.webview = { postMessage: (m) => window.__msgs.push(m), addEventListener: () => {} };
    });
    await open(p, `${D}T10:00:00`, {});
    await p.mouse.click(800, 450, { button: 'right' });
    await p.mouse.move(800, 450); await p.mouse.down(); await p.mouse.move(820, 460); await p.mouse.up();
    await p.mouse.dblclick(700, 400);
    await p.keyboard.press('F11'); await p.keyboard.press('Escape');
    const msgs = await p.evaluate(() => window.__msgs);
    assert.deepEqual(msgs, ['ready', 'menu', 'drag', 'dblclick', 'fullscreen', 'escape']);
  });

  await test.browser.close();
  console.log(`\n通过 ${passed}，失败 ${failed}`);
  process.exit(failed === 0 ? 0 : 1);
})();
