/**
 * orders.js — 订单查询页：拉取 /api/orders 并渲染处方快照、镜片/价格明细。
 */
import { formatMoney } from './optics.js';

const container = document.getElementById('ordersContainer');
const countEl = document.getElementById('orderCount');

async function loadOrders() {
  container.innerHTML = `<div class="card empty-state">加载中…</div>`;
  try {
    const res = await fetch('/api/orders');
    if (!res.ok) throw new Error('HTTP ' + res.status);
    const orders = await res.json();
    countEl.textContent = orders.length ? `（共 ${orders.length} 单）` : '';
    if (!orders.length) {
      container.innerHTML = `
        <div class="card empty-state">
          <div class="big">👓</div>
          <p>还没有订单，去新建第一单配镜吧。</p>
          <p><a class="btn btn-primary" style="width:auto" href="index.html">前往配镜下单</a></p>
        </div>`;
      return;
    }
    container.innerHTML = orders.map(orderCard).join('');
  } catch (err) {
    container.innerHTML = `<div class="card error-box">订单加载失败：${escapeHtml(err.message)}</div>`;
  }
}

function orderCard(o) {
  const eyes = (o.eyes || []).map((e) => `
    <div class="eye-snapshot">
      <div class="es-head">
        <span class="es-tag ${e.eye}">${e.eye === 'OD' ? 'OD 右眼' : 'OS 左眼'}</span>
        <span>录入：${e.sphereEntered} / ${e.cylinderEntered} × ${e.axisEntered}°（${escapeHtml(e.notationUsed)}写法）</span>
      </div>
      <div class="es-line">负柱：${escapeHtml(e.canonicalMinusText)}</div>
      <div class="es-line">正柱：${escapeHtml(e.equivalentPlusText)}</div>
      <div class="es-meta">
        棱镜：${e.prismDiopters > 0 ? `${e.prismDiopters}Δ ${escapeHtml(e.prismBaseCode)}（${escapeHtml(e.prismBaseChinese)}）` : '无'}
        ｜ 单眼瞳距 ${e.monocularPdMm}mm ｜ 水平移心 ${e.horizontalDecentrationMm}mm
        ${e.fittingHeightMm != null ? `｜ 瞳高 ${e.fittingHeightMm}mm${e.verticalDecentrationMm ? `（垂直移心 ${e.verticalDecentrationMm}）` : ''}` : ''}
        ｜ 所需毛坯 Ø${e.requiredBlankDiameterMm}mm
      </div>
    </div>`).join('');

  return `
  <article class="card order-card" id="order-${escapeHtml(o.id)}">
    <div class="order-head">
      <span class="order-id">${escapeHtml(o.id)}</span>
      <span class="status-pill">${escapeHtml(o.status || '已下单')}</span>
      <span class="order-time">${formatTime(o.createdAt)}</span>
    </div>
    <div class="order-info-grid">
      <div><span class="k">门店</span>${escapeHtml(o.storeName)}</div>
      <div><span class="k">顾客</span>${escapeHtml(o.customerName)}${o.customerPhone ? ' · ' + escapeHtml(o.customerPhone) : ''}</div>
      <div><span class="k">验光师</span>${escapeHtml(o.optometrist || '—')}</div>
      <div><span class="k">备注</span>${escapeHtml(o.remark || '—')}</div>
    </div>
    ${eyes}
    <div class="order-info-grid" style="margin-top:10px">
      <div><span class="k">镜框</span>${escapeHtml(o.frameName)}<br><span class="hint">${escapeHtml(o.frameSpecText)}</span></div>
      <div><span class="k">镜片</span>${escapeHtml(o.lensName)}（${escapeHtml(o.lensCategory)}）<br><span class="hint">膜层：${escapeHtml(o.coatingName)}</span></div>
    </div>
    <div class="order-foot">
      <span>镜框 ${formatMoney(o.framePrice)}</span>
      <span>镜片 ${formatMoney(o.lensPrice)}</span>
      <span>膜层 ${o.coatingPrice > 0 ? formatMoney(o.coatingPrice) : '已含'}</span>
      <span class="total">合计 ${formatMoney(o.totalPrice)}</span>
    </div>
  </article>`;
}

function formatTime(iso) {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  const p = (n) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}:${p(d.getSeconds())}`;
}

function escapeHtml(s) {
  return String(s ?? '').replace(/[&<>"']/g, (ch) => ({
    '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;'
  }[ch]));
}

document.getElementById('refreshBtn').addEventListener('click', loadOrders);
loadOrders();
// 页面打开期间每 20 秒静默刷新（多工位场景）
setInterval(() => { if (!document.hidden) loadOrders(); }, 20000);
