/**
 * optics.js — 配镜核心计算的浏览器端纯函数实现。
 * 公式与 C# 端 OpticalShop.Domain（CylinderNotationMath / AxisMath / OpticsCalc）严格一致，
 * 用于页面实时换算与自检；下单时服务端会用 C# 重新计算，前端结果仅作即时反馈。
 * 同时被 web-tests/optics.test.mjs 以 node:test 直接导入验证。
 */

export const TOL = 1e-6;

/** 四舍五入到 2 位小数（对负数按绝对值 AwayFromZero，与 C# Math.Round(..., AwayFromZero) 对齐）。 */
export function round2(v) {
  if (!Number.isFinite(v)) return 0;
  const r = Math.round(Math.abs(v) * 100) / 100;
  return v < 0 ? -r : r;
}

/** 轴位规范化到 [0,180)：180→0，190→10，-90→90。 */
export function normalizeAxis(degrees) {
  const m = ((degrees % 180) + 180) % 180;
  return m;
}

/** 行业书写显示值：规范值 0（水平子午线）显示为 180。 */
export function displayAxis(canonicalAxis) {
  const c = normalizeAxis(canonicalAxis);
  return c === 0 ? 180 : c;
}

/** 轴位在 180° 圆环上的最短夹角：179 与 1 相差 2°（跨过 0/180 接缝）。 */
export function circularAxisDistance(a, b) {
  const d = Math.abs(normalizeAxis(a) - normalizeAxis(b));
  return Math.min(d, 180 - d);
}

/** 轴位文本：整数度不带小数，非整数最多两位。 */
export function formatAxis(axisDisplayValue) {
  const x = Math.round(axisDisplayValue * 100) / 100;
  if (Number.isInteger(x)) return String(x);
  return x.toFixed(2).replace(/0+$/, '').replace(/\.$/, '');
}

/**
 * 把录入的一种写法转换为规范负柱镜表示 { sphere, cylinder(≤0), axis∈[0,180) }。
 * notation: 'minus'（负柱写法）| 'plus'（正柱写法）。
 * 正柱→负柱：S⁻ = S⁺ + C⁺；C⁻ = −C⁺；A⁻ = (A⁺ − 90) mod 180。
 */
export function toCanonical({ sphere, cylinder, axis, notation }) {
  const s = round2(Number(sphere) || 0);
  const c = round2(Number(cylinder) || 0);
  const a = normalizeAxis(Number(axis) || 0);
  if (notation === 'plus') {
    return {
      sphere: round2(s + c),
      cylinder: round2(-c),
      axis: normalizeAxis(a - 90)
    };
  }
  return { sphere: s, cylinder: c, axis: a };
}

/** 规范负柱镜 → 正柱写法字面量：S⁺ = S + C；C⁺ = −C；A⁺ = (A + 90) mod 180。 */
export function toPlus(minus) {
  return {
    sphere: round2(minus.sphere + minus.cylinder),
    cylinder: round2(-minus.cylinder),
    axis: normalizeAxis(minus.axis + 90)
  };
}

/** 带符号两位小数度数：-3.00 / +1.50 / 0.00。 */
export function formatSigned(diopters) {
  const v = round2(diopters);
  if (Math.abs(v) < 0.0005) return '0.00';
  return (v > 0 ? '+' : '-') + Math.abs(v).toFixed(2);
}

/** 格式化为验光单字符串。rx 为规范负柱对象；notation 指定输出哪种写法。 */
export function formatRx(rx, notation) {
  if (notation === 'plus') {
    const p = toPlus(rx);
    return `${formatSigned(p.sphere)} / ${formatSigned(p.cylinder)} × ${formatAxis(displayAxis(p.axis))}`;
  }
  return `${formatSigned(rx.sphere)} / ${formatSigned(rx.cylinder)} × ${formatAxis(displayAxis(rx.axis))}`;
}

/**
 * 子午线功率预言机：P(θ) = S + C·sin²(θ − A)。
 * 两种写法等价时，任意子午线 θ（0..179）功率必须相同。
 */
export function powerAtMeridian(p, thetaDegrees) {
  const rad = ((thetaDegrees - p.axis) * Math.PI) / 180;
  return p.sphere + p.cylinder * Math.sin(rad) ** 2;
}

/** 逐度比较两个规范处方，返回最大子午线功率差（D）。 */
export function maxMeridianPowerDifference(a, b) {
  let max = 0;
  for (let theta = 0; theta < 180; theta++) {
    max = Math.max(max, Math.abs(powerAtMeridian(a, theta) - powerAtMeridian(b, theta)));
  }
  return max;
}

/** 两个【写法录入】是否完全等价（各自规范化后比较 S/C/轴位圆环距离）。 */
export function areEquivalentWritten(a, b, tol = TOL) {
  const ca = toCanonical(a);
  const cb = toCanonical(b);
  return Math.abs(ca.sphere - cb.sphere) <= tol
    && Math.abs(ca.cylinder - cb.cylinder) <= tol
    && circularAxisDistance(ca.axis, cb.axis) <= tol;
}

/**
 * 单眼移心与所需毛坯直径（与 OpticsCalc.ComputeEye 一致）。
 * frame: { a, bridge, b, ed }（mm）；monoPd：该眼单眼瞳距（距面中线）；
 * fittingHeight：瞳高（自镜圈下缘，mm），null/空表示未录入。
 * D_req = ED + 2·sqrt(eH² + eV²)，其中 eH=(A+DBL)/2−PDmono，eV=PH−B/2。
 */
export function computeEye(eye, frame, monoPd, fittingHeight) {
  const fch = (frame.a + frame.bridge) / 2;
  const eH = fch - monoPd;
  const hasPh = fittingHeight !== null && fittingHeight !== undefined && fittingHeight !== '' && Number.isFinite(Number(fittingHeight));
  const eV = hasPh ? Number(fittingHeight) - frame.b / 2 : 0;
  const mag = Math.hypot(eH, eV);
  const required = frame.ed + 2 * mag;
  return {
    eye,
    monocularPdMm: round2(monoPd),
    fittingHeightMm: hasPh ? Number(fittingHeight) : null,
    frameCenterHalfDistanceMm: round2(fch),
    horizontalDecentrationMm: round2(eH),
    verticalDecentrationMm: round2(eV),
    decentrationMagnitudeMm: round2(mag),
    requiredBlankDiameterMm: round2(required)
  };
}

/** 双眼几何；单眼瞳距缺省时按总瞳距对半分配。pd: { totalMm, rightMm, leftMm, rightFittingHeightMm, leftFittingHeightMm } */
export function computeBoth(pd, frame) {
  const pdR = numOrNull(pd.rightMm) ?? pd.totalMm / 2;
  const pdL = numOrNull(pd.leftMm) ?? pd.totalMm / 2;
  return [
    computeEye('OD', frame, pdR, pd.rightFittingHeightMm ?? null),
    computeEye('OS', frame, pdL, pd.leftFittingHeightMm ?? null)
  ];
}

export function numOrNull(v) {
  if (v === null || v === undefined || v === '') return null;
  const n = Number(v);
  return Number.isFinite(n) ? n : null;
}

export function formatMoney(n) {
  return '¥' + Number(n || 0).toLocaleString('zh-CN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}
