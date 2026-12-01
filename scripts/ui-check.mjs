/**
 * ui-check.mjs — 用 Chrome DevTools Protocol 驱动无头 Chrome，对下单页做真实交互验证。
 * 前置：API 已在 BASE（默认 http://127.0.0.1:5080）运行；本机有 Google Chrome。
 * 运行：node scripts/ui-check.mjs
 */
import { spawn } from 'node:child_process';
import { mkdirSync } from 'node:fs';
import { setTimeout as sleep } from 'node:timers/promises';

const BASE = process.env.BASE || 'http://127.0.0.1:5080';
const CHROME = process.env.CHROME_BIN || '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';
const DEBUG_PORT = 9223;
const USER_DIR = '/tmp/chrome-ui-check-profile';
mkdirSync(USER_DIR, { recursive: true });

let failures = 0;
const check = (name, cond, extra = '') => {
  console.log(`${cond ? '  ✓' : '  ✗'} ${name}${extra ? '  → ' + extra : ''}`);
  if (!cond) failures++;
};

const chrome = spawn(CHROME, [
  '--headless=new', '--disable-gpu', '--no-first-run', '--no-default-browser-check',
  `--remote-debugging-port=${DEBUG_PORT}`, `--user-data-dir=${USER_DIR}`,
  '--window-size=1440,1000', BASE + '/'
], { stdio: 'ignore' });

try {
  // 等待 DevTools 端点
  let targets = [];
  for (let i = 0; i < 40; i++) {
    await sleep(250);
    try {
      const r = await fetch(`http://127.0.0.1:${DEBUG_PORT}/json/list`);
      targets = await r.json();
      if (targets.some((t) => t.type === 'page' && t.webSocketDebuggerUrl)) break;
    } catch { /* 重试 */ }
  }
  const page = targets.find((t) => t.type === 'page' && t.webSocketDebuggerUrl);
  if (!page) throw new Error('找不到 Chrome page target');

  const ws = new WebSocket(page.webSocketDebuggerUrl);
  await new Promise((res, rej) => { ws.addEventListener('open', res, { once: true }); ws.addEventListener('error', rej, { once: true }); });

  let msgId = 0;
  const pending = new Map();
  const pageErrors = [];
  ws.addEventListener('message', (ev) => {
    const msg = JSON.parse(ev.data);
    if (msg.id && pending.has(msg.id)) {
      const { resolve, reject } = pending.get(msg.id);
      pending.delete(msg.id);
      if (msg.error) reject(new Error(JSON.stringify(msg.error)));
      else resolve(msg.result);
    } else if (msg.method === 'Runtime.exceptionThrown') {
      pageErrors.push(msg.params.exceptionDetails?.exception?.description || msg.params.exceptionDetails?.text || 'exception');
    }
  });

  const send = (method, params = {}) => new Promise((resolve, reject) => {
    const id = ++msgId;
    pending.set(id, { resolve, reject });
    ws.send(JSON.stringify({ id, method, params }));
  });
  const evalJs = async (expression) => {
    const r = await send('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true });
    if (r.exceptionDetails) throw new Error(r.exceptionDetails.text + ' ' + (r.exceptionDetails.exception?.description || ''));
    return r.result.value;
  };
  const waitFor = async (fnExpr, timeout = 8000, label = '') => {
    const t0 = Date.now();
    while (Date.now() - t0 < timeout) {
      const v = await evalJs(`(() => { try { return (${fnExpr})(); } catch (e) { return null; } })()`);
      if (v) return v;
      await sleep(200);
    }
    throw new Error('等待超时: ' + label);
  };

  await send('Runtime.enable');
  await send('Page.enable');

  // 等待首屏渲染：8 张镜框卡 + 12 张镜片卡
  await waitFor('() => document.querySelectorAll(".frame-card").length === 8 && document.querySelectorAll(".lens-card").length === 12', 10000, '首屏列表');

  // 1. 写法切换：默认负柱旗舰用例 → 点“正柱镜写法”，输入框应被换算回写
  await evalJs(`document.getElementById('notationPlus').click()`);
  await sleep(150);
  const plusVals = await evalJs(`({
    od: [document.getElementById('od-sphere').value, document.getElementById('od-cylinder').value, document.getElementById('od-axis').value].join('/'),
    os: [document.getElementById('os-sphere').value, document.getElementById('os-cylinder').value, document.getElementById('os-axis').value].join('/'),
    odLines: [...document.querySelectorAll('#od-eq .rx-row code')].map((c) => c.textContent),
    badge: document.getElementById('od-eq-badge').textContent
  })`);
  check('切换到正柱写法：OD 输入回写为 -4.5/1.5/100', plusVals.od === '-4.5/1.5/100', plusVals.od);
  check('切换到正柱写法：OS 回写为 -4/1.25/85（轴位 175+90 跨接缝取模）', plusVals.os === '-4/1.25/85', plusVals.os);
  check('正柱态等价徽标仍为“≡ 等价”', plusVals.badge.includes('等价'), plusVals.badge);
  check('正柱态实时同时显示负/正两种等价文本',
    plusVals.odLines?.[0] === '-3.00 / -1.50 × 10' && plusVals.odLines?.[1] === '-4.50 / +1.50 × 100',
    JSON.stringify(plusVals.odLines));

  // 2. 切回负柱，数值应还原
  await evalJs(`document.getElementById('notationMinus').click()`);
  await sleep(150);
  const minusVals = await evalJs(`[document.getElementById('od-sphere').value, document.getElementById('od-cylinder').value, document.getElementById('od-axis').value, document.getElementById('os-axis').value].join('/')`);
  check('切回负柱：OD 还原 -3/-1.5/10，OS 轴位还原 175', minusVals === '-3/-1.5/10/175', minusVals);

  // 3. 大框 + PD58 → 定制路由
  await evalJs(`document.querySelector('[data-frame-id="F-004"]').click()`);
  await evalJs(`const p=document.getElementById('pd-total'); p.value='58'; p.dispatchEvent(new Event('input',{bubbles:true}));`);
  await waitFor('() => document.getElementById("routingBanner").classList.contains("custom")', 8000, '定制路由横幅');
  const banner = await evalJs(`document.getElementById('routingBanner').textContent.replace(/\\s+/g,' ').trim()`);
  check('F-004+PD58 横幅切换为定制提示', banner.includes('转定制片') && banner.includes('80.00'), banner.slice(0, 120));
  const calcLast = await evalJs(`document.querySelector('#calcBody tr:first-child .req-cell')?.textContent`);
  check('测算表右眼所需毛坯显示 Ø80.00（超库存最大）', calcLast?.includes('80.00'), calcLast);
  const stockDisabled = await evalJs(`[...document.querySelectorAll('.lens-card')].filter(c=>c.dataset.orderable==='false').length`);
  const customEnabled = await evalJs(`[...document.querySelectorAll('.lens-card')].filter(c=>c.dataset.orderable==='true' && c.dataset.lensId.startsWith('L-C')).length`);
  check('镜片列表：库存片全部不可点，4 款定制片可点', stockDisabled === 8 && customEnabled === 4, `disabled=${stockDisabled} customOk=${customEnabled}`);

  // 4. 选定制片 + 防蓝光膜 + 填顾客 → 摘要计价 599+480+180=1259
  await evalJs(`document.querySelector('[data-lens-id="L-C156-80"]').click()`);
  await evalJs(`const c=document.getElementById('coatingId'); c.value='C-BLUE'; c.dispatchEvent(new Event('change',{bubbles:true}));`);
  await evalJs(`const n=document.getElementById('customerName'); n.value='UI自动化顾客'; n.dispatchEvent(new Event('input',{bubbles:true}));`);
  await sleep(200);
  const sum = await evalJs(`({lens: document.getElementById('sumLens').textContent, total: document.getElementById('sumTotal').textContent, selected: document.querySelector('.lens-card.selected')?.dataset.lensId})`);
  check('选中 L-C156-80 且摘要显示该镜片', sum.selected === 'L-C156-80' && sum.lens.includes('Ø80'), sum.selected + ' / ' + sum.lens);
  check('摘要合计 = ¥1,259.00', sum.total === '¥1,259.00', sum.total);

  // 5. 提交 → 成功弹窗 + 订单号
  await evalJs(`document.getElementById('submitOrder').click()`);
  await waitFor('() => !document.getElementById("successModal").hidden', 8000, '成功弹窗');
  const modal = await evalJs(`({id: document.getElementById('successOrderId').textContent, details: document.getElementById('successDetails').textContent.replace(/\\s+/g,' ')})`);
  check('成功弹窗显示订单号 OPTyyyyMMdd-####', /^OPT\d{8}-\d{4}$/.test(modal.id), modal.id);
  check('弹窗明细含合计 1259 与两种写法', modal.details.includes('1,259.00') && modal.details.includes('-4.50 / +1.50 × 100'), modal.details.slice(0, 200));

  // 6. 后端确实落库
  const orderCount = await evalJs(`fetch('/api/orders').then(r=>r.json()).then(a=>a.length)`);
  check('GET /api/orders 能读到新订单（总数 ≥ 3）', orderCount >= 3, `count=${orderCount}`);

  // 7. 页面无未捕获异常
  await sleep(300);
  check('页面运行期间无未捕获 JS 异常', pageErrors.length === 0, pageErrors.join(' | ').slice(0, 300));

  ws.close();
} finally {
  chrome.kill();
}

console.log(`\n${failures === 0 ? '✅ UI 交互检查全部通过' : `❌ UI 检查 ${failures} 项失败`}`);
process.exit(failures ? 1 : 0);
