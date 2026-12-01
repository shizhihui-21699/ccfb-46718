/**
 * smoke.mjs — 对运行中的 API 做端到端冒烟测试：
 *   node scripts/smoke.mjs            # 默认 http://127.0.0.1:5080
 *   BASE=http://localhost:5080 node scripts/smoke.mjs
 * 退出码非 0 表示有断言失败。
 */
const BASE = process.env.BASE || 'http://127.0.0.1:5080';

let failures = 0;
function check(name, cond, extra = '') {
  console.log(`${cond ? '  ✓' : '  ✗'} ${name}${extra ? '  → ' + extra : ''}`);
  if (!cond) failures++;
}

async function post(path, body) {
  const r = await fetch(BASE + path, {
    method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body)
  });
  const data = await r.json().catch(() => ({}));
  return { status: r.status, data };
}
async function get(path) {
  const r = await fetch(BASE + path);
  return { status: r.status, data: await r.json().catch(() => ({})) };
}

const pd = (over = {}) => ({
  totalMm: 64, rightMm: null, leftMm: null,
  rightFittingHeightMm: null, leftFittingHeightMm: null, ...over
});
const eye = (e, over = {}) => ({
  eye: e, sphere: -3, cylinder: -1.5, axis: 10,
  prismDiopters: 0, prismBase: 'None', fittingHeightMm: null, ...over
});

function draft(over = {}) {
  return {
    customerName: '冒烟顾客', customerPhone: '13800000000', storeId: 'S001', optometrist: '测试验光师',
    notation: 'minus',
    pd: pd(),
    rightEye: eye('OD'),
    leftEye: eye('OS', { sphere: -2.75, cylinder: -1.25, axis: 175 }),
    frameId: 'F-001', lensId: null, coatingId: 'C-STD', remark: null,
    ...over
  };
}

// 1. 健康与目录
const h = await get('/api/health');
check('GET /api/health 200', h.status === 200 && h.data.status === 'ok');
const cat = await get('/api/catalog');
check('规格表：8 镜框 / 12 镜片 / 库存最大毛坯 75',
  cat.data.frames?.length === 8 && cat.data.lenses?.length === 12 && cat.data.maxStockBlankDiameter === 75,
  `frames=${cat.data.frames?.length} lenses=${cat.data.lenses?.length} maxStock=${cat.data.maxStockBlankDiameter}`);

// 2. 换算接口（两种写法 + 轴位边界）
const c1 = await post('/api/convert', { sphere: -3, cylinder: -1.5, axis: 10, notation: 'minus' });
check('换算接口：负柱旗舰用例 → 正柱字符串', c1.data.plusNotation === '-4.50 / +1.50 × 100', c1.data.plusNotation);
const c2 = await post('/api/convert', { sphere: -4.5, cylinder: 1.5, axis: 100, notation: 'plus' });
check('换算接口：正柱回算 → 负柱字符串', c2.data.minusNotation === '-3.00 / -1.50 × 10', c2.data.minusNotation);
check('换算接口：equivalent=true 且子午线差为 0', c1.data.equivalent === true && c1.data.roundTripMeridianMaxDiffD === 0);
const c3 = await post('/api/convert', { sphere: 0, cylinder: -2, axis: 180, notation: 'minus' });
check('轴位 180 边界：正柱轴位 90', c3.data.plusNotation.includes('× 90'), c3.data.plusNotation);

// 3. 报价：同一处方两种写法 → 可下单集合一致
const q1 = await post('/api/quote', draft());
check('默认报价无校验错误', q1.status === 200 && q1.data.errors?.length === 0, JSON.stringify(q1.data.errors));
check('默认场景 Dmax=64 且路由 stock', q1.data.requiredBlankMax === 64 && q1.data.routing === 'stock',
  `D=${q1.data.requiredBlankMax} routing=${q1.data.routing}`);
const setA = q1.data.matches.filter((m) => m.orderable).map((m) => m.lens.id).sort();

const q2 = await post('/api/quote', draft({
  notation: 'plus',
  rightEye: eye('OD', { sphere: -4.5, cylinder: 1.5, axis: 100 }),
  leftEye: eye('OS', { sphere: -4.0, cylinder: 1.25, axis: 85 })
}));
const setB = q2.data.matches.filter((m) => m.orderable).map((m) => m.lens.id).sort();
check('API 端到端：两种柱镜写法可下单镜片集合完全相同', JSON.stringify(setA) === JSON.stringify(setB),
  `minus=[${setA}] plus=[${setB}]`);
check('报价枚举以字符串输出（stock/custom）',
  q1.data.matches.some((m) => m.lens.category === 'stock') && q1.data.matches.some((m) => m.lens.category === 'custom'));

// 4. 大框 + 小瞳距 → 80mm > 75 → 定制
const q3 = await post('/api/quote', draft({ frameId: 'F-004', pd: pd({ totalMm: 58 }) }));
check('F-004 + PD58：Dmax=80，路由 custom', q3.data.requiredBlankMax === 80 && q3.data.routing === 'custom',
  `D=${q3.data.requiredBlankMax} routing=${q3.data.routing}`);
check('该场景库存片全部毛坯不足、不可下单',
  q3.data.matches.filter((m) => m.lens.category === 'stock').every((m) => !m.orderable && !m.blankFitsRight));
check('定制 L-C156-80（Ø80）恰好覆盖且可下单',
  q3.data.matches.find((m) => m.lens.id === 'L-C156-80')?.orderable === true);

// 5. 正常下单 + 计价 + 快照
const o1 = await post('/api/orders', draft({ lensId: 'L-S156-65', coatingId: 'C-AR', customerName: '冒烟顾客甲' }));
check('POST /api/orders 成功 201', o1.status === 201, JSON.stringify(o1.data.errors || ''));
check('订单计价 399+260+120=779', o1.data.totalPrice === 779, `total=${o1.data.totalPrice}`);
check('订单号格式 OPTyyyyMMdd-####', /^OPT\d{8}-\d{4}$/.test(o1.data.id || ''), o1.data.id);
check('订单快照留存两种等价写法',
  o1.data.eyes?.[0]?.canonicalMinusText === '-3.00 / -1.50 × 10' &&
  o1.data.eyes?.[0]?.equivalentPlusText === '-4.50 / +1.50 × 100');

// 6. 超毛坯选库存片 → 服务端拦截
const oBad = await post('/api/orders', draft({
  frameId: 'F-004', pd: pd({ totalMm: 58 }), lensId: 'L-S156-65', coatingId: 'C-STD'
}));
check('超毛坯仍选 Ø65 库存片 → 400 且原因含“不能下单”',
  oBad.status === 400 && (oBad.data.errors || []).some((e) => e.includes('不能下单')),
  JSON.stringify(oBad.data.errors));

// 7. 符号与写法不一致
const qBad = await post('/api/quote', draft({ rightEye: eye('OD', { cylinder: 1.5 }) }));
check('负柱写法填正柱符号 → quote 报错提示切换写法',
  qBad.data.errors?.some((e) => e.includes('负柱镜写法')));
const oBadSign = await post('/api/orders', draft({
  lensId: 'L-S156-65', rightEye: eye('OD', { cylinder: 1.5 })
}));
check('符号不一致下单 → 400', oBadSign.status === 400);

// 8. 棱镜单 → 定制片
const oP = await post('/api/orders', draft({
  lensId: 'L-C156-80', coatingId: 'C-STD', customerName: '棱镜顾客',
  rightEye: eye('OD', { prismDiopters: 2, prismBase: 'In' }),
  leftEye: eye('OS', { sphere: -2.75, cylinder: -1.25, axis: 175, prismDiopters: 2, prismBase: 'In' })
}));
check('2Δ BI 棱镜 + L-C156-80 定制单成功，计价 399+480=879',
  oP.status === 201 && oP.data.totalPrice === 879, `${oP.status} total=${oP.data.totalPrice} ${JSON.stringify(oP.data.errors || '')}`);
check('棱镜基底快照为 BI', oP.data.eyes?.[0]?.prismBaseCode === 'BI');

// 9. 订单查询
const list = await get('/api/orders');
check('GET /api/orders 返回数组且包含刚下的单', Array.isArray(list.data) && list.data.length >= 2, `n=${list.data?.length}`);
const got = await get('/api/orders/' + o1.data.id);
check('GET /api/orders/{id} 命中', got.status === 200 && got.data.id === o1.data.id);
const missing = await get('/api/orders/OPT-NOT-EXIST');
check('不存在订单 → 404', missing.status === 404);

// 10. 未知镜框：下单必须 400 业务错误（而不是 500），报价也要标记 invalid
const ghost = await post('/api/orders', draft({ frameId: 'F-999', lensId: 'L-S156-65' }));
check('未知 frameId 下单 → 400 且错误含“镜框不存在”',
  ghost.status === 400 && (ghost.data.errors || []).some((e) => e.includes('镜框不存在')),
  JSON.stringify(ghost.data.errors));
const ghostQuote = await post('/api/quote', draft({ frameId: 'F-999' }));
check('未知 frameId 报价 → errors 含镜框不存在且 opticalValid=false',
  ghostQuote.data.errors?.some((e) => e.includes('镜框不存在')) && ghostQuote.data.opticalValid === false);

// 11. 幂等键：同一意图重复提交返回同一订单
const idemBody = draft({ customerName: '幂等顾客', lensId: 'L-S150-65', coatingId: 'C-STD', idempotencyKey: 'smoke-idem-key-0001' });
const id1 = await post('/api/orders', idemBody);
const id2 = await post('/api/orders', idemBody);
check('相同幂等键重复提交 → 均成功且订单号相同',
  id1.status === 201 && id2.status === 201 && id1.data.id === id2.data.id,
  `${id1.data.id} vs ${id2.data.id}`);

// 12. 并发 12 单：锁内取号保证订单号格式规范、唯一、无撞号后缀
const concurrency = 12;
const results = await Promise.all(Array.from({ length: concurrency }, (_, i) =>
  post('/api/orders', draft({
    customerName: `并发顾客${i}`, lensId: 'L-S150-65', coatingId: 'C-STD',
    idempotencyKey: `smoke-conc-${process.pid}-${Date.now()}-${i}`
  }))));
const ids = results.map((r) => r.data?.id);
check(`并发 ${concurrency} 单全部 201`, results.every((r) => r.status === 201),
  results.filter((r) => r.status !== 201).map((r) => JSON.stringify(r.data.errors)).join(';'));
check('并发订单号全部符合 OPTyyyyMMdd-####（无 -1 后缀）',
  ids.every((id) => /^OPT\d{8}-\d{4}$/.test(id || '')), ids.join(','));
check('并发订单号全部唯一', new Set(ids).size === concurrency, `unique=${new Set(ids).size}`);

console.log(`\n${failures === 0 ? '✅ 冒烟测试全部通过' : `❌ 冒烟测试 ${failures} 项失败`}（BASE=${BASE}）`);
process.exit(failures ? 1 : 0);
