/**
 * app.js — 配镜下单页控制器（原生 ES Module，无框架）。
 * 实时换算/几何用 optics.js（与 C# 同公式）；匹配、校验、计价、落库全部走 C# API。
 */
import {
  toCanonical, toPlus, formatRx, maxMeridianPowerDifference,
  displayAxis, round2, numOrNull, formatMoney
} from './optics.js';

const $ = (id) => document.getElementById(id);
const EYES = ['OD', 'OS'];

const EYE_UI = {
  OD: { sphere: 'od-sphere', cylinder: 'od-cylinder', axis: 'od-axis', prism: 'od-prism', base: 'od-base', pd: 'pd-r', ph: 'ph-r' },
  OS: { sphere: 'os-sphere', cylinder: 'os-cylinder', axis: 'os-axis', prism: 'os-prism', base: 'os-base', pd: 'pd-l', ph: 'ph-l' }
};

const state = {
  catalog: null,
  notation: 'minus',
  frameId: 'F-001',
  coatingId: 'C-STD',
  selectedLensId: null,
  quote: null,
  quoteTimer: null,
  submitting: false,
  idempotencyKey: null
};

// 报价请求代次：连续改单时只接受最新一次响应，防止旧响应乱序覆盖新状态
let quoteSeq = 0;

init().catch((err) => {
  console.error(err);
  showErrors(['初始化失败：' + err.message]);
});

async function init() {
  bindStaticEvents();
  const catalog = await fetchJson('/api/catalog');
  state.catalog = catalog;

  populateStores(catalog.stores);
  populateCoatings(catalog.coatings);
  renderFrames(catalog.frames);
  updateEqReadouts();
  scheduleQuote(0);
}

/* ---------------- 数据填充 ---------------- */

function populateStores(stores) {
  const sel = $('storeId');
  sel.innerHTML = stores.map((s) =>
    `<option value="${escapeHtml(s.id)}">${escapeHtml(s.name)}（${escapeHtml(s.address)}）</option>`).join('');
  sel.value = 'S001';
  sel.addEventListener('change', renderSummary);
}

function populateCoatings(coatings) {
  const sel = $('coatingId');
  sel.innerHTML = coatings.map((c) =>
    `<option value="${escapeHtml(c.id)}">${escapeHtml(c.name)}${c.extraPricePerPair > 0 ? `（+${formatMoney(c.extraPricePerPair)}/副）` : '（已含）'}</option>`).join('');
  sel.value = state.coatingId;
  sel.addEventListener('change', () => {
    state.coatingId = sel.value;
    renderSummary();
  });
}

function frameSvg(f) {
  // 装饰性镜框正视图，标注 A / DBL / B（比例为示意）
  return `
  <svg class="frame-svg" viewBox="0 0 250 124" role="img" aria-label="镜框尺寸示意 ${f.a} 方框 ${f.bridge} 鼻梁宽 B${f.b}">
    <g fill="none" stroke="currentColor" stroke-width="3.2" stroke-linecap="round">
      <rect x="26" y="32" width="78" height="58" rx="${Math.min(22, f.b * 0.45)}"/>
      <rect x="146" y="32" width="78" height="58" rx="${Math.min(22, f.b * 0.45)}"/>
      <path d="M104 60 Q125 46 146 60"/>
      <path d="M26 44 L8 36 M224 44 L242 36"/>
    </g>
    <g stroke="var(--brand)" stroke-width="1.3" fill="var(--brand)" font-size="10.5" font-family="ui-monospace, monospace">
      <line x1="26" y1="106" x2="104" y2="106"/>
      <line x1="26" y1="102" x2="26" y2="110"/><line x1="104" y1="102" x2="104" y2="110"/>
      <text x="65" y="119" text-anchor="middle">A=${f.a}</text>
      <line x1="104" y1="18" x2="146" y2="18"/>
      <line x1="104" y1="14" x2="104" y2="22"/><line x1="146" y1="14" x2="146" y2="22"/>
      <text x="125" y="12" text-anchor="middle">DBL=${f.bridge}</text>
      <line x1="232" y1="32" x2="232" y2="90"/>
      <line x1="228" y1="32" x2="236" y2="32"/><line x1="228" y1="90" x2="236" y2="90"/>
      <text x="240" y="64" text-anchor="middle" transform="rotate(90 240 64)">B=${f.b}</text>
    </g>
  </svg>`;
}

function renderFrames(frames) {
  const grid = $('frameGrid');
  grid.innerHTML = frames.map((f) => `
    <button type="button" class="frame-card ${f.id === state.frameId ? 'selected' : ''}"
            data-frame-id="${escapeHtml(f.id)}" aria-pressed="${f.id === state.frameId}">
      <span class="frame-check">✓</span>
      <span class="frame-svg-wrap">${frameSvg(f)}</span>
      <span class="frame-name">${escapeHtml(f.brand)} ${escapeHtml(f.model)}</span>
      <span class="frame-meta">${escapeHtml(f.shape)} · ${escapeHtml(f.color)}</span>
      <span class="frame-dims">
        <span class="chip">${f.a}□${f.bridge}</span>
        <span class="chip">B ${f.b}</span>
        <span class="chip">ED ${f.ed}</span>
      </span>
      <span class="frame-price">${formatMoney(f.price)}</span>
    </button>`).join('');

  grid.addEventListener('click', (e) => {
    const card = e.target.closest('.frame-card');
    if (!card) return;
    state.frameId = card.dataset.frameId;
    grid.querySelectorAll('.frame-card').forEach((c) => {
      const on = c.dataset.frameId === state.frameId;
      c.classList.toggle('selected', on);
      c.setAttribute('aria-pressed', String(on));
    });
    renderSummary();
    scheduleQuote(0);
  });
}

/* ---------------- 事件绑定 ---------------- */

function bindStaticEvents() {
  document.querySelectorAll('.seg-btn').forEach((btn) => {
    btn.addEventListener('click', () => switchNotation(btn.dataset.notation));
  });

  EYES.forEach((eye) => {
    const ui = EYE_UI[eye];
    [ui.sphere, ui.cylinder, ui.axis, ui.prism].forEach((id) => {
      $(id).addEventListener('input', () => {
        updateEqReadout(eye);
        scheduleQuote();
      });
    });
    $(ui.base).addEventListener('change', () => {
      updateEqReadout(eye);
      scheduleQuote();
    });
    [ui.pd, ui.ph].forEach((id) => $(id).addEventListener('input', () => scheduleQuote()));
  });

  ['pd-total'].forEach((id) => $(id).addEventListener('input', () => scheduleQuote()));
  ['customerName', 'customerPhone', 'optometrist'].forEach((id) =>
    $(id).addEventListener('input', renderSummary));

  $('submitOrder').addEventListener('click', submitOrder);
  $('continueNewOrder').addEventListener('click', () => location.reload());
  $('successModal').addEventListener('click', (e) => {
    if (e.target === $('successModal')) $('successModal').hidden = true;
  });
  // 镜片列表用事件委托，列表 innerHTML 随报价刷新也无需重新绑定
  $('lensList').addEventListener('click', onLensListClick);
}

function onLensListClick(e) {
  const card = e.target.closest('.lens-card');
  if (!card) return;
  const list = $('lensList');
  if (card.dataset.orderable !== 'true') {
    card.animate?.([{ transform: 'translateX(0)' }, { transform: 'translateX(-4px)' }, { transform: 'translateX(4px)' }, { transform: 'translateX(0)' }], { duration: 220 });
    return;
  }
  state.selectedLensId = card.dataset.lensId;
  list.querySelectorAll('.lens-card').forEach((c) => {
    const on = c.dataset.lensId === state.selectedLensId;
    c.classList.toggle('selected', on);
    c.setAttribute('aria-pressed', String(on));
  });
  renderSummary();
}

/* ---------------- 写法切换与实时等价显示 ---------------- */

function readEyeLiteral(eye) {
  const ui = EYE_UI[eye];
  return {
    sphere: parseFloat($(ui.sphere).value) || 0,
    cylinder: parseFloat($(ui.cylinder).value) || 0,
    axis: parseFloat($(ui.axis).value) || 0,
    prism: parseFloat($(ui.prism).value) || 0,
    base: $(ui.base).value
  };
}

function writeEyeLiteral(eye, lit) {
  const ui = EYE_UI[eye];
  $(ui.sphere).value = String(round2(lit.sphere));
  $(ui.cylinder).value = String(round2(lit.cylinder));
  $(ui.axis).value = String(round2(displayAxis(lit.axis)));
}

function switchNotation(next) {
  if (next === state.notation) return;
  EYES.forEach((eye) => {
    const lit = readEyeLiteral(eye);
    const canon = toCanonical({ ...lit, notation: state.notation });
    // 切换到目标写法的“字面录入值”：正柱用 toPlus；负柱用规范值并把轴位 0 显示为 180
    const target = next === 'plus' ? toPlus(canon) : { ...canon, axis: displayAxis(canon.axis) };
    writeEyeLiteral(eye, target);
  });
  state.notation = next;
  document.querySelectorAll('.seg-btn').forEach((b) => {
    const on = b.dataset.notation === next;
    b.classList.toggle('active', on);
    b.setAttribute('aria-selected', String(on));
  });
  $('notationHint').textContent = next === 'minus'
    ? '按验光单原文录入：负柱写法柱镜为负值（如 −1.50）。切换写法时，球镜、柱镜符号与轴位会按光学公式整体换算，两种写法完全等价。'
    : '正柱写法中柱镜为正值（如 +1.50），球镜相应为 S+C（例如负柱 -3.00/-1.50×10 对应正柱 -4.50/+1.50×100）。';
  EYES.forEach(updateEqReadout);
  scheduleQuote(0);
}

function updateEqReadouts() {
  EYES.forEach(updateEqReadout);
}

function updateEqReadout(eye) {
  const lit = readEyeLiteral(eye);
  const canon = toCanonical({ ...lit, notation: state.notation });
  const minusText = formatRx(canon, 'minus');
  const plusText = formatRx(canon, 'plus');

  // 独立交叉验证：换算到另一写法再换回，比较 180 条子午线功率
  const asPlus = toPlus(canon);
  const reCanon = toCanonical({ ...asPlus, notation: 'plus' });
  const diff = maxMeridianPowerDifference(canon, reCanon);
  const signMismatch =
    (state.notation === 'minus' && lit.cylinder > 0.001) ||
    (state.notation === 'plus' && lit.cylinder < -0.001);
  const axisOutOfRange = lit.axis < 0 || lit.axis > 180;
  const ok = diff < 1e-6 && !signMismatch && !axisOutOfRange;

  const box = $(`${eye.toLowerCase()}-eq`);
  box.innerHTML = `
    <div class="rx-row"><span class="rx-label">负柱写法</span><code>${escapeHtml(minusText)}</code></div>
    <div class="rx-row"><span class="rx-label">正柱写法</span><code>${escapeHtml(plusText)}</code></div>
    <div class="eq-check ${ok ? 'ok' : 'warn'}">${
      ok
        ? `✓ 两种写法完全等价（子午线功率最大差 ${diff.toFixed(8)} D）`
        : axisOutOfRange
          ? '⚠ 轴位须在 0–180° 之间'
          : '⚠ 柱镜符号与当前写法不一致，请切换写法或核对符号'
    }</div>`;

  const badge = $(`${eye.toLowerCase()}-eq-badge`);
  badge.className = 'eq-badge ' + (ok ? 'ok' : 'warn');
  badge.textContent = ok ? '≡ 等价' : '需核对';
}

/* ---------------- 请求构造与报价 ---------------- */

function buildDraft() {
  const eyeBody = (eye) => {
    const lit = readEyeLiteral(eye);
    const ui = EYE_UI[eye];
    return {
      eye,
      sphere: lit.sphere,
      cylinder: lit.cylinder,
      axis: lit.axis,
      prismDiopters: lit.prism,
      prismBase: lit.base,
      fittingHeightMm: numOrNull($(ui.ph).value)
    };
  };
  return {
    customerName: $('customerName').value.trim(),
    customerPhone: $('customerPhone').value.trim(),
    storeId: $('storeId').value || null,
    optometrist: $('optometrist').value.trim(),
    notation: state.notation,
    pd: {
      totalMm: parseFloat($('pd-total').value) || 0,
      rightMm: numOrNull($('pd-r').value),
      leftMm: numOrNull($('pd-l').value),
      rightFittingHeightMm: numOrNull($('ph-r').value),
      leftFittingHeightMm: numOrNull($('ph-l').value)
    },
    rightEye: eyeBody('OD'),
    leftEye: eyeBody('OS'),
    frameId: state.frameId,
    lensId: state.selectedLensId,
    coatingId: state.coatingId,
    remark: $('remark')?.value.trim() || null,
    idempotencyKey: state.idempotencyKey
  };
}

function scheduleQuote(delay = 200) {
  clearTimeout(state.quoteTimer);
  state.quoteTimer = setTimeout(fetchQuote, delay);
}

async function fetchQuote() {
  const seq = ++quoteSeq;
  try {
    const quote = await postJson('/api/quote', buildDraft());
    if (seq !== quoteSeq) return; // 已有更新的报价请求，丢弃过期响应
    state.quote = quote;
    ensureSelection(quote);
    renderRouting(quote);
    renderCalcTable(quote);
    renderWarnings(quote.warnings || []);
    renderLenses(quote);
    renderErrors(quote.errors || []);
    renderSummary();
  } catch (err) {
    if (seq !== quoteSeq) return;
    console.error(err);
    showErrors(['报价请求失败：' + err.message]);
  }
}

/* ---------------- 渲染：测算 ---------------- */

function renderRouting(quote) {
  const banner = $('routingBanner');
  if (!quote.frame) {
    banner.className = 'banner neutral';
    banner.innerHTML = `<span class="banner-icon">!</span><span>请先选择镜框<small>选择镜框后自动计算移心量与所需毛坯直径</small></span>`;
    return;
  }
  const custom = quote.routing === 'custom';
  banner.className = 'banner ' + (custom ? 'custom' : 'stock');
  const icon = custom ? '!' : '✓';
  banner.innerHTML = `<span class="banner-icon">${icon}</span><span>${escapeHtml(quote.routingMessage)}
    <small>双眼所需毛坯最大值 <strong>Ø${quote.requiredBlankMax.toFixed(2)}mm</strong>；库存片最大毛坯规格 <strong>Ø${quote.maxStockBlank.toFixed(0)}mm</strong></small></span>`;
}

function renderCalcTable(quote) {
  const body = $('calcBody');
  if (!quote.geometry || quote.geometry.length !== 2) {
    body.innerHTML = `<tr><td colspan="7" class="hint" style="text-align:center">选择镜框后自动计算</td></tr>`;
    return;
  }
  const maxReq = Math.max(...quote.geometry.map((g) => g.requiredBlankDiameterMm));
  const maxStock = quote.maxStockBlank;
  body.innerHTML = quote.geometry.map((g) => {
    const overflow = g.requiredBlankDiameterMm > maxStock + 1e-6;
    return `<tr>
      <td><span class="eye-pill"><span class="eye-dot ${g.eye}"></span>${g.eye === 'OD' ? '右眼 OD' : '左眼 OS'}</span></td>
      <td class="num">${g.monocularPdMm.toFixed(1)}</td>
      <td class="num">${g.frameCenterHalfDistanceMm.toFixed(1)}</td>
      <td class="num">${g.horizontalDecentrationMm > 0 ? '+' : ''}${g.horizontalDecentrationMm.toFixed(2)}</td>
      <td class="num">${g.verticalDecentrationMm > 0 ? '+' : ''}${g.verticalDecentrationMm.toFixed(2)}</td>
      <td class="num">${g.decentrationMagnitudeMm.toFixed(2)}</td>
      <td class="num req-cell ${overflow ? 'overflow' : ''}">Ø${g.requiredBlankDiameterMm.toFixed(2)}${overflow ? '（超库存最大）' : ''}</td>
    </tr>`;
  }).join('');
  // 保留 maxReq 引用以便将来扩展
  void maxReq;
}

function renderWarnings(warnings) {
  const ul = $('quoteWarnings');
  if (!warnings.length) { ul.hidden = true; ul.innerHTML = ''; return; }
  ul.hidden = false;
  ul.innerHTML = warnings.map((w) => `<li>${escapeHtml(w)}</li>`).join('');
}

/* ---------------- 渲染：镜片列表 ---------------- */

function ensureSelection(quote) {
  const matches = quote.matches || [];
  const current = matches.find((m) => m.lens.id === state.selectedLensId);
  if (current && current.orderable) return;
  const firstOk = matches.find((m) => m.orderable);
  state.selectedLensId = firstOk ? firstOk.lens.id : null;
}

function lensCardHtml(m) {
  const l = m.lens;
  const isStock = l.category === 'stock';
  const selected = state.selectedLensId === l.id;
  const chips = [
    `毛坯 Ø${l.blankDiameterMm}mm`,
    `度数 ${l.powerMinD}..${l.powerMaxD > 0 ? '+' : ''}${l.powerMaxD}D`,
    `柱镜 ≤${l.cylinderMaxAbsD}D`,
    `棱镜 ≤${l.prismMaxD}Δ`
  ].map((c) => `<span class="chip">${escapeHtml(c)}</span>`).join('');

  const reasons = m.orderable ? '' : `
    <ul class="reject-list">${m.rejectReasons.map((r) => `<li>${escapeHtml(r)}</li>`).join('')}</ul>`;

  return `
  <button type="button" class="lens-card ${m.orderable ? '' : 'disabled'} ${selected ? 'selected' : ''}"
          data-lens-id="${escapeHtml(l.id)}" data-orderable="${m.orderable ? 'true' : 'false'}"
          aria-pressed="${selected}">
    <span class="lens-pick">✓</span>
    <span class="lens-top">
      <span class="lens-name">${escapeHtml(l.name)}</span>
      <span class="cat-badge ${isStock ? 'stock' : 'custom'}">${isStock ? '库存片' : '定制片'}</span>
    </span>
    <span class="lens-sub">${escapeHtml(l.brand)} · ${l.index} 折射率 · ${escapeHtml(l.material)} · ${escapeHtml(l.design)}</span>
    <span class="lens-chips">${chips}</span>
    ${reasons}
    <span class="lens-price-row">
      <span class="lens-price">${formatMoney(l.pricePerPair)} <small>/ 副</small></span>
      <span class="lens-lead">${isStock ? (l.stockQty > 0 ? `库存 ${l.stockQty} 副 · ${l.leadTimeDays === 0 ? '当日可取' : l.leadTimeDays + ' 天'}` : '库存为 0') : `车房定制 · ${l.leadTimeDays} 个工作日`}</span>
    </span>
    ${l.note ? `<span class="lens-note">${escapeHtml(l.note)}</span>` : ''}
  </button>`;
}

function renderLenses(quote) {
  const list = $('lensList');
  if (!quote.frame) {
    list.innerHTML = `<p class="hint">请先选择镜框。</p>`;
    return;
  }
  if (!quote.matches.length) {
    list.innerHTML = `<p class="hint">暂无镜片规格。</p>`;
    return;
  }
  list.innerHTML = quote.matches.map(lensCardHtml).join('');
}

/* ---------------- 渲染：摘要与错误 ---------------- */

function renderErrors(errors) {
  const box = $('formErrors');
  if (!errors || !errors.length) { box.hidden = true; box.innerHTML = ''; return; }
  box.hidden = false;
  box.innerHTML = `<strong>处方/数据校验提示：</strong><ul>${errors.map((e) => `<li>${escapeHtml(e)}</li>`).join('')}</ul>`;
}

function showErrors(errors) {
  const box = $('formErrors');
  box.hidden = false;
  box.innerHTML = `<strong>无法提交：</strong><ul>${errors.map((e) => `<li>${escapeHtml(e)}</li>`).join('')}</ul>`;
  box.scrollIntoView({ behavior: 'smooth', block: 'center' });
}

function renderSummary() {
  const cat = state.catalog;
  const storeId = $('storeId')?.value;
  const store = cat?.stores.find((s) => s.id === storeId);
  $('sumStore').textContent = store ? store.name : ($('storeId')?.selectedOptions[0]?.textContent || '—');
  const name = $('customerName').value.trim();
  $('sumCustomer').textContent = name || '未填写';

  const frame = cat?.frames.find((f) => f.id === state.frameId);
  if (frame) {
    $('sumFrame').textContent = `${frame.brand} ${frame.model}（${frame.a}□${frame.bridge}）`;
    $('sumFramePrice').textContent = formatMoney(frame.price);
  } else {
    $('sumFrame').textContent = '请选择';
    $('sumFramePrice').textContent = '—';
  }

  const match = state.quote?.matches?.find((m) => m.lens.id === state.selectedLensId);
  const lens = match?.lens || cat?.lenses.find((l) => l.id === state.selectedLensId);
  if (lens) {
    $('sumLens').textContent = lens.name;
    $('sumLensPrice').textContent = formatMoney(lens.pricePerPair);
  } else {
    $('sumLens').textContent = '请选择镜片';
    $('sumLensPrice').textContent = '—';
  }

  const coating = cat?.coatings.find((c) => c.id === state.coatingId);
  $('sumCoatingPrice').textContent = coating ? (coating.extraPricePerPair > 0 ? '+' + formatMoney(coating.extraPricePerPair) : '已含') : '—';

  const total = (frame?.price || 0) + (lens?.pricePerPair || 0) + (coating?.extraPricePerPair || 0);
  $('sumTotal').textContent = formatMoney(total);
}

/* ---------------- 提交订单 ---------------- */

async function submitOrder() {
  if (state.submitting) return;

  if (state.quote?.errors?.length) {
    showErrors(state.quote.errors);
    return;
  }
  if (!state.selectedLensId) {
    showErrors(['请先在第 5 步选择一款“可下单”的镜片（当前处方可能需要调整或等待定制方案）。']);
    return;
  }
  if (!$('customerName').value.trim()) {
    showErrors(['请填写顾客姓名（散客可填“散客”）。']);
    $('customerName').focus();
    return;
  }

  state.submitting = true;
  const btn = $('submitOrder');
  btn.disabled = true;
  btn.textContent = '提交中…';
  try {
    const draft = buildDraft();
    draft.lensId = state.selectedLensId;
    draft.coatingId = state.coatingId;
    // 同一下单意图复用幂等键：响应丢失后重试不会产生重复订单（服务端按键去重）
    if (!draft.idempotencyKey) {
      state.idempotencyKey = (globalThis.crypto?.randomUUID?.()
        || `k-${Date.now()}-${Math.random().toString(36).slice(2)}`);
      draft.idempotencyKey = state.idempotencyKey;
    }
    const res = await fetch('/api/orders', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(draft)
    });
    const data = await res.json();
    if (!res.ok) {
      showErrors(data.errors || ['下单失败，请稍后重试']);
      return;
    }
    showSuccess(data);
  } catch (err) {
    showErrors(['网络错误，订单未提交：' + err.message]);
  } finally {
    state.submitting = false;
    btn.disabled = false;
    btn.textContent = '提交配镜订单';
  }
}

function showSuccess(order) {
  $('successOrderId').textContent = order.id;
  const eyeLines = order.eyes.map((e) => `
    <div class="sum-row">
      <span class="k">${e.eye === 'OD' ? '右眼 OD' : '左眼 OS'}</span>
      <span class="v">${escapeHtml(e.canonicalMinusText)}<br><span style="color:var(--muted);font-weight:500">≡ ${escapeHtml(e.equivalentPlusText)} · ${escapeHtml(e.prismBaseChinese)}${e.prismDiopters > 0 ? ' ' + e.prismDiopters + 'Δ' : ''}</span></span>
    </div>`).join('');
  $('successDetails').innerHTML = `
    <div class="sum-row"><span class="k">门店 / 顾客</span><span class="v">${escapeHtml(order.storeName)} · ${escapeHtml(order.customerName)}</span></div>
    <div class="sum-row"><span class="k">镜框</span><span class="v">${escapeHtml(order.frameName)}<br><span style="color:var(--muted);font-weight:500">${escapeHtml(order.frameSpecText)}</span></span></div>
    <div class="sum-row"><span class="k">镜片</span><span class="v">${escapeHtml(order.lensName)}（${escapeHtml(order.lensCategory)}）<br><span style="color:var(--muted);font-weight:500">${escapeHtml(order.coatingName)}</span></span></div>
    ${eyeLines}
    <div class="sum-row"><span class="k">合计</span><span class="v" style="color:var(--brand-dark);font-family:var(--mono);font-size:16px">${formatMoney(order.totalPrice)}</span></div>`;
  $('successModal').hidden = false;
}

/* ---------------- 工具 ---------------- */

async function fetchJson(url) {
  const res = await fetch(url);
  if (!res.ok) throw new Error(`${url} → HTTP ${res.status}`);
  return res.json();
}

async function postJson(url, body) {
  const res = await fetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body)
  });
  const data = await res.json().catch(() => ({}));
  if (!res.ok) {
    // quote 接口正常不会 400；这里兜底
    throw new Error((data.errors || []).join('；') || `HTTP ${res.status}`);
  }
  return data;
}

function escapeHtml(s) {
  return String(s ?? '').replace(/[&<>"']/g, (ch) => ({
    '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;'
  }[ch]));
}
