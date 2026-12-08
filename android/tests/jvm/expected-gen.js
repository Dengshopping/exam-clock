// 用 Windows 版网页里的 computeExam 生成“标准答案”，供 Android(Java) 版逐秒对照。
// 用法：node expected-gen.js expected.json
const { chromium } = require('playwright');
const path = require('path');
const fs = require('fs');
const html = 'file://' + path.resolve(__dirname, '../../../src/ExamClock/Web/index.html');
const D = '2026-12-07';
const base = [
  { date: D, subject: '语文', start: '08:00', end: '09:30' },
  { date: D, subject: '数学', start: '10:00', end: '11:30' },
  { date: D, subject: '英语', start: '11:30', end: '12:00' },   // 与数学首尾相接
  { date: D, subject: '物理', start: '14:30', end: '16:30' },
  { date: D, subject: '化学', start: '16:50', end: '18:20' },
  { date: D, subject: '生物', start: '19:00', end: '20:00' },
  { date: '2026-12-08', subject: '明天', start: '09:00', end: '10:00' },
  { date: D, subject: '坏数据', start: '12:00', end: '11:00' },    // 应被忽略
];
const configs = [
  { name: 'default', cfg: { warnMinutes: 15, nextLeadMinutes: 30, endHoldMinutes: 30, exams: base } },
  { name: 'lead0-hold0', cfg: { warnMinutes: 15, nextLeadMinutes: 0, endHoldMinutes: 0, exams: base } },
  { name: 'lead5-hold10-warn5', cfg: { warnMinutes: 5, nextLeadMinutes: 5, endHoldMinutes: 10, exams: base } },
  { name: 'warn0', cfg: { warnMinutes: 0, nextLeadMinutes: 600, endHoldMinutes: 600, exams: base } },
  { name: 'single', cfg: { warnMinutes: 15, nextLeadMinutes: 30, endHoldMinutes: 30, exams: [base[1]] } },
  { name: 'disabled', cfg: { examEnabled: false, exams: base } },
  { name: 'empty', cfg: { exams: [] } },
];
(async () => {
  const browser = await chromium.launch();
  const page = await browser.newPage();
  await page.goto(html);
  const out = [];
  for (const { name, cfg } of configs) {
    const rows = await page.evaluate(({ cfg, D }) => {
      const c = Object.assign({ examEnabled: true, warnMinutes: 15, nextLeadMinutes: 30, endHoldMinutes: 30 }, cfg);
      const rows = [];
      // 从 06:00 到 21:00，每 7 秒取样一次（再加上所有边界前后各 1 秒）
      const secs = new Set();
      for (let t = 6 * 3600; t <= 21 * 3600; t += 7) secs.add(t);
      for (const e of c.exams) for (const k of ['start', 'end']) {
        const m = /^(\d+):(\d+)$/.exec(e[k]); if (!m) continue;
        const b = (+m[1]) * 3600 + (+m[2]) * 60;
        for (let d = -2; d <= 2; d++) secs.add(b + d);
        for (const w of [5, 15, 30, 600]) for (let d = -1; d <= 1; d++) { secs.add(b - w * 60 + d); secs.add(b + w * 60 + d); }
      }
      for (const t of [...secs].filter(x => x >= 0 && x < 86400).sort((a, b) => a - b)) {
        const info = window.examClock.computeExam({ dateKey: D, secOfDay: t }, c);
        if (!info) { rows.push([t, 'none']); continue; }
        rows.push([t, info.state, info.exam.subject, info.exam.s, info.exam.e,
          info.state === 'upcoming' ? info.minutesToStart : (info.remain === undefined ? -1 : info.remain),
          info.progress === undefined ? -1 : Math.round(info.progress * 1e6) / 1e6,
          (info.later || []).map(x => x.subject).join(','), info.next ? info.next.subject : '']);
      }
      return rows;
    }, { cfg, D });
    out.push({ name, cfg: { examEnabled: cfg.examEnabled !== false, warnMinutes: cfg.warnMinutes ?? 15, nextLeadMinutes: cfg.nextLeadMinutes ?? 30, endHoldMinutes: cfg.endHoldMinutes ?? 30, exams: cfg.exams }, rows });
  }
  fs.writeFileSync(process.argv[2], JSON.stringify({ date: D, configs: out }));
  console.log('生成 ' + out.map(o => o.name + ':' + o.rows.length).join(' '));
  await browser.close();
})();
