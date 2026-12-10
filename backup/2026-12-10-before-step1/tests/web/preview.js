// 生成各状态预览截图：node preview.js <输出目录>
const { chromium } = require('playwright');
const path = require('path');
const out = process.argv[2] || 'shots';
const html = 'file://' + path.resolve(__dirname, '../../src/ExamClock/Web/index.html');
const exams = [
  { date: '2026-12-07', subject: '数学', start: '09:00', end: '11:00' },
  { date: '2026-12-07', subject: '英语', start: '14:30', end: '16:30' },
  { date: '2026-12-07', subject: '物理', start: '16:50', end: '18:20' },
];
const base = { examTitle: '2026年期末考试', roomNo: '12', exams };
const cases = [
  ['clock-dark', '2026-12-07T07:00:00', { examEnabled: false }],
  ['upcoming-dark', '2026-12-07T08:35:12', {}],
  ['running-dark', '2026-12-07T09:41:27', {}],
  ['warning-dark', '2026-12-07T10:51:03', {}],
  ['ended-dark', '2026-12-07T11:20:00', {}],
  ['running-light', '2026-12-07T09:41:27', { theme: 'light' }],
  ['warning-light', '2026-12-07T10:51:03', { theme: 'light' }],
  ['clock-light-12h', '2026-12-07T15:05:09', { theme: 'light', hour12: true, examEnabled: false }],
];
(async () => {
  const browser = await chromium.launch();
  for (const [vw, vh, tag] of [[1920, 1080, ''], [1280, 1024, '-4x3'], [520, 320, '-small']]) {
    for (const [name, t, c] of cases) {
      if (tag && !['running-dark', 'clock-dark', 'ended-dark'].includes(name)) continue;
      const page = await browser.newPage({ viewport: { width: vw, height: vh } });
      await page.clock.install({ time: new Date(t) });
      await page.goto(html);
      await page.evaluate((c) => window.examClock.applyConfig(c), { ...base, ...c });
      await page.screenshot({ path: `${out}/${name}${tag}.png` });
      await page.close();
    }
  }
  await browser.close();
})();
