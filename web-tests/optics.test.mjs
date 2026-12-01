import { test } from 'node:test';
import assert from 'node:assert/strict';
import {
  normalizeAxis, displayAxis, circularAxisDistance, formatAxis,
  toCanonical, toPlus, formatRx, maxMeridianPowerDifference,
  areEquivalentWritten, computeEye, computeBoth
} from '../src/OpticalShop.Api/wwwroot/optics.js';

test('教科书用例：负柱 -3.00/-1.50×10 ≡ 正柱 -4.50/+1.50×100', () => {
  const m = toCanonical({ sphere: -3, cylinder: -1.5, axis: 10, notation: 'minus' });
  assert.deepEqual(m, { sphere: -3, cylinder: -1.5, axis: 10 });
  const p = toPlus(m);
  assert.deepEqual(p, { sphere: -4.5, cylinder: 1.5, axis: 100 });
  const back = toCanonical({ sphere: -4.5, cylinder: 1.5, axis: 100, notation: 'plus' });
  assert.deepEqual(back, m);
  assert.equal(formatRx(m, 'minus'), '-3.00 / -1.50 × 10');
  assert.equal(formatRx(m, 'plus'), '-4.50 / +1.50 × 100');
});

test('轴位 0/180 接缝：180 与 0 等价，换算不错位', () => {
  assert.equal(normalizeAxis(180), 0);
  assert.equal(normalizeAxis(0), 0);
  assert.equal(normalizeAxis(190), 10);
  assert.equal(normalizeAxis(-90), 90);
  assert.equal(displayAxis(0), 180);
  assert.equal(circularAxisDistance(179, 1), 2);
  assert.equal(circularAxisDistance(180, 0), 0);
  assert.equal(formatAxis(displayAxis(0)), '180');

  // 0.00 / -2.00 × 180 ≡ -2.00 / +2.00 × 90
  const m180 = toCanonical({ sphere: 0, cylinder: -2, axis: 180, notation: 'minus' });
  const p180 = toPlus(m180);
  assert.equal(p180.axis, 90);
  assert.equal(p180.sphere, -2);
  assert.equal(p180.cylinder, 2);
  const back = toCanonical({ sphere: -2, cylinder: 2, axis: 90, notation: 'plus' });
  assert.equal(back.axis, 0);
  assert.equal(displayAxis(back.axis), 180);

  assert.equal(toPlus(toCanonical({ sphere: -1, cylinder: -1, axis: 179, notation: 'minus' })).axis, 89);
  assert.equal(toPlus(toCanonical({ sphere: -1, cylinder: -1, axis: 1, notation: 'minus' })).axis, 91);
});

test('全网格 630 组 + 随机往返：两种写法完全等价（子午线功率预言机）', () => {
  const axes = [0, 1, 2, 89, 90, 91, 100, 178, 179, 180];
  const spheres = [-8, -4.5, -3.25, -3, -1.5, 0, 1.25, 2.75, 5];
  const cylMags = [0, 0.25, 0.5, 1.5, 2, 3.25, 6];
  let count = 0;
  for (const s of spheres) for (const c of cylMags) for (const a of axes) {
    const minusCanon = toCanonical({ sphere: s, cylinder: -c, axis: a, notation: 'minus' });
    const plusLiteral = toPlus(minusCanon);
    const re = toCanonical({ ...plusLiteral, notation: 'plus' });
    assert.ok(areEquivalentWritten(
      { sphere: s, cylinder: -c, axis: a, notation: 'minus' },
      { ...plusLiteral, notation: 'plus' }), `eq failed s=${s} c=${c} a=${a}`);
    assert.ok(maxMeridianPowerDifference(minusCanon, re) < 1e-8,
      `meridian diff s=${s} c=${c} a=${a}: ${maxMeridianPowerDifference(minusCanon, re)}`);
    count++;
  }
  assert.equal(count, 630);

  let seed = 20261202;
  const rnd = () => { seed = (seed * 1664525 + 1013904223) >>> 0; return seed / 4294967296; };
  for (let i = 0; i < 300; i++) {
    const s = Math.round((rnd() * 160 - 80) * 4) / 4;
    const c = Math.round(rnd() * 24) / 4;
    const a = Math.floor(rnd() * 181);
    const mc = toCanonical({ sphere: s, cylinder: -c, axis: a, notation: 'minus' });
    const pl = toPlus(mc);
    const rc = toCanonical({ ...pl, notation: 'plus' });
    assert.ok(maxMeridianPowerDifference(mc, rc) < 1e-8);
  }
});

test('移心与毛坯直径公式与 C# 用例一致', () => {
  const f1 = { a: 52, bridge: 18, b: 38, ed: 58 };
  const g = computeEye('OD', f1, 32, null);
  assert.equal(g.frameCenterHalfDistanceMm, 35);
  assert.equal(g.horizontalDecentrationMm, 3);
  assert.equal(g.requiredBlankDiameterMm, 64);

  const gBig = computeEye('OD', { a: 56, bridge: 16, b: 42, ed: 66 }, 29, null);
  assert.equal(gBig.horizontalDecentrationMm, 7);
  assert.equal(gBig.requiredBlankDiameterMm, 80);

  const gKid = computeEye('OD', { a: 46, bridge: 15, b: 32, ed: 52 }, 24, null);
  assert.equal(gKid.requiredBlankDiameterMm, 65);

  const gPh = computeEye('OD', f1, 32, 20);
  assert.equal(gPh.verticalDecentrationMm, 1);
  assert.ok(Math.abs(gPh.requiredBlankDiameterMm - 64.32) < 0.01);

  const both = computeBoth({ totalMm: 64, rightMm: 30, leftMm: 34 }, f1);
  assert.equal(both[0].requiredBlankDiameterMm, 68);
  assert.equal(both[1].requiredBlankDiameterMm, 60);

  const symmetric = computeBoth({ totalMm: 64 }, f1);
  assert.equal(symmetric[0].monocularPdMm, 32);
  assert.equal(symmetric[1].monocularPdMm, 32);
});
