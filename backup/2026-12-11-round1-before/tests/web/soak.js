// 连续运行测试（真实时间，不模拟时钟）：node soak.js <分钟数>
// 在页面内监听每一次秒数变化，检查：①显示的时间 = 变化那一刻的系统时间；②剩余时间 = 结束时间 - 显示时间；
// ③每次更新相对系统整秒的延迟；④没有跳秒或重复。
// 另外每分钟记录一次 CPU 和内存（只能在 Linux 上记录：读取 /proc 下浏览器各进程的数据）：
//   CPU = 浏览器全部进程（主进程 + 页面进程 + 绘图进程）在这一分钟里用掉的 CPU 时间，按“占整台电脑的百分比”和“占一个核心的百分比”两种算法给出
//   内存 = 这些进程的物理内存合计（RSS）+ 页面 JS 堆 + DOM 节点数
// 注意：这台测试机没有显卡，浏览器用 CPU 软件模拟显卡来画动画，所以这里的 CPU 数字会比有显卡的 Windows 电脑偏高。
const { chromium } = require('playwright');
const path = require('path');
const fs = require('fs');
const os = require('os');
const minutes = Number(process.argv[2] || 30);

/** 本进程的全部子孙进程（浏览器各进程） */
function descendants(root) {
  const kids = new Map();
  for (const d of fs.readdirSync('/proc')) {
    if (!/^\d+$/.test(d)) continue;
    try {
      const st = fs.readFileSync('/proc/' + d + '/stat', 'utf8');
      const ppid = +st.slice(st.lastIndexOf(')') + 2).split(' ')[1];
      if (!kids.has(ppid)) kids.set(ppid, []);
      kids.get(ppid).push(+d);
    } catch { }
  }
  const out = [], stack = [root];
  while (stack.length) { const p = stack.pop(); for (const k of kids.get(p) || []) { out.push(k); stack.push(k); } }
  return out;
}
const HZ = 100; // Linux 的时钟节拍
function usage() {
  let ticks = 0, rss = 0;
  for (const pid of descendants(process.pid)) {
    try {
      const f = fs.readFileSync('/proc/' + pid + '/stat', 'utf8').slice(0).split(') ')[1].split(' ');
      ticks += (+f[11]) + (+f[12]);                 // utime + stime
      rss += (+f[21]) * 4096;                        // 页数 × 4KB
    } catch { }
  }
  return { cpuSec: ticks / HZ, rssMB: rss / 1048576, t: Date.now() };
}
(async () => {
  const browser = await chromium.launch();
  const page = await browser.newPage({ viewport: { width: 1920, height: 1080 } });
  await page.goto('file://' + path.resolve(__dirname, '../../src/ExamClock/Web/index.html'));
  const pad = (n) => String(n).padStart(2, '0');
  const now = new Date();
  const end = new Date(now.getTime() + (minutes + 5) * 60000);
  const start = new Date(now.getTime() - 5 * 60000);
  const ymd = `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}`;
  const crossesMidnight = end.getDate() !== now.getDate();
  await page.evaluate((c) => window.examClock.applyConfig(c), {
    warnMinutes: 15, exams: crossesMidnight ? [] : [{ date: ymd, subject: '测试', start: `${pad(start.getHours())}:${pad(start.getMinutes())}`, end: `${pad(end.getHours())}:${pad(end.getMinutes())}` }],
  });
  await page.evaluate(() => {
    window.__log = { n: 0, bad: [], lat: [], skips: 0, remainBad: 0 };
    let prev = null;
    const ss = document.getElementById('ss');
    new MutationObserver(() => {
      const t = Date.now(); const d = new Date(t);
      const L = window.__log; L.n++;
      L.lat.push(t % 1000);
      const shown = document.getElementById('hh').textContent + ':' + document.getElementById('mm').textContent + ':' + ss.textContent;
      const p2 = (x) => String(x).padStart(2, '0');
      const sys = p2(d.getHours()) + ':' + p2(d.getMinutes()) + ':' + p2(d.getSeconds());
      if (shown !== sys) L.bad.push(shown + ' vs ' + sys);
      const secs = d.getHours() * 3600 + d.getMinutes() * 60 + d.getSeconds();
      if (prev !== null && secs - prev !== 1 && secs !== 0) L.skips++;
      prev = secs;
      const v = document.getElementById('value').textContent;
      const m = /^(\d+):(\d\d):(\d\d)$/.exec(v);
      if (m && window.__endSec !== undefined) {
        const remain = (+m[1]) * 3600 + (+m[2]) * 60 + (+m[3]);
        if (remain + secs !== window.__endSec) L.remainBad++;
      }
    }).observe(ss, { childList: true, characterData: true, subtree: true });
  });
  await page.evaluate((e) => { window.__endSec = e; }, end.getHours() * 3600 + end.getMinutes() * 60);
  const cdp = await page.context().newCDPSession(page);
  await cdp.send('Performance.enable');
  const metrics = async () => { const m = {}; for (const x of (await cdp.send('Performance.getMetrics')).metrics) m[x.name] = x.value; return m; };
  const cores = os.cpus().length;
  const samples = [];
  await new Promise((r) => setTimeout(r, 5000)); // 先等页面稳定
  let last = usage();
  const t0 = Date.now();
  while (Date.now() - t0 < minutes * 60000) {
    await new Promise((r) => setTimeout(r, 60000));
    const u = usage(), m = await metrics();
    const coreP = (u.cpuSec - last.cpuSec) / ((u.t - last.t) / 1000) * 100;
    last = u;
    const smp = { min: +((Date.now() - t0) / 60000).toFixed(1), cpuCorePct: +coreP.toFixed(2), cpuMachinePct: +(coreP / cores).toFixed(2),
                  rssMB: +u.rssMB.toFixed(1), jsHeapMB: +(m.JSHeapUsedSize / 1048576).toFixed(2), domNodes: m.Nodes };
    samples.push(smp);
    const L = await page.evaluate(() => ({ n: window.__log.n, bad: window.__log.bad.length, skips: window.__log.skips, remainBad: window.__log.remainBad }));
    console.log(`${new Date().toLocaleTimeString('zh-CN')} 已运行 ${smp.min} 分钟：更新 ${L.n} 次，时间不一致 ${L.bad}，跳秒/重复 ${L.skips}，倒计时不一致 ${L.remainBad}｜` +
                `CPU ${smp.cpuMachinePct}%（整机 ${cores} 核）= 单核 ${smp.cpuCorePct}%｜内存 ${smp.rssMB}MB，JS 堆 ${smp.jsHeapMB}MB，DOM 节点 ${smp.domNodes}`);
  }
  const L = await page.evaluate(() => window.__log);
  L.lat.sort((a, b) => a - b);
  const q = (f) => L.lat[Math.floor(f * (L.lat.length - 1))];
  const result = { minutes, updates: L.n, expected: Math.round(minutes * 60), mismatches: L.bad.length, sample: L.bad.slice(0, 5), skips: L.skips, remainMismatches: L.remainBad,
                   latencyMs: { min: L.lat[0], p50: q(0.5), p99: q(0.99), max: L.lat[L.lat.length - 1] }, cores, samples };
  console.log('RESULT ' + JSON.stringify(result));
  await browser.close();
  process.exit(result.mismatches === 0 && result.skips === 0 && result.remainMismatches === 0 ? 0 : 1);
})();
