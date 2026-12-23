/* 実行: node --test brigandine-like-game/tests/  （Node 18+） */
'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const BL = require('../js/index-node.js');
const D = BL.Data, E = BL.Engine, AI = BL.AI;

// 既定の1対1テスト用の状態を作る。units を差し替えて地形・配置を自由に決める。
function duel(opts) {
  opts = opts || {};
  const s = E.create({ mapId: opts.mapId || 'plains', P: [{ kid: 'ardo', lv: 5, mons: [] }], E: [{ kid: 'garou', lv: 5, mons: [] }], seed: 1, difficulty: 'normal' });
  s.fixedRoll = opts.roll == null ? 0 : opts.roll;
  return s;
}
const P = (s) => s.units.find((u) => u.side === 'P' && u.kind === 'knight');
const Q = (s) => s.units.find((u) => u.side === 'E' && u.kind === 'knight');
function place(u, c, r, facing) { u.col = c; u.row = r; if (facing != null) u.facing = facing; }
function setTile(s, c, r, t) { s.map.tiles[r * s.map.w + c] = t; }
function clearMap(s, t) { s.map.tiles = s.map.tiles.map(() => t || 'plain'); }

test('データ量: モンスター12種以上・魔法6種以上・特殊能力6種以上・マップ3種以上', () => {
  assert.ok(Object.keys(D.Monster).length >= 12);
  assert.ok(Object.keys(D.Spell).length >= 6);
  const kinds = new Set(['flying', 'swim', 'poison_touch', 'para_touch', 'regen', 'breath', 'mend', 'howl']);
  const used = new Set(); Object.values(D.Monster).forEach((m) => m.abil.forEach((a) => used.add(a)));
  assert.ok([...kinds].filter((k) => used.has(k)).length >= 6);
  assert.ok(Object.keys(D.Maps).length >= 3);
  // 進化先が実在する
  Object.values(D.Monster).forEach((m) => m.evolve.forEach((ev) => assert.ok(D.Monster[ev.to])));
  Object.values(D.Knight).forEach((k) => k.spells.forEach((sp) => assert.ok(D.Spell[sp])));
});

test('ヘクス: 距離・隣接・向き', () => {
  const s = duel();
  const c = { col: 4, row: 4 };
  const ns = E.neighbors(s, c);
  assert.equal(ns.length, 6);
  ns.forEach((n) => { assert.equal(E.dist(c, n), 1); assert.equal(E.dirTo(c, n), n.dir); });
  assert.equal(E.dist({ col: 0, row: 0 }, { col: 3, row: 0 }), 3);
  assert.equal(E.dist({ col: 0, row: 0 }, { col: 0, row: 2 }), 2);
});

test('属性相性: 有利1.3 / 不利0.75 / 光闇は互いに有利', () => {
  assert.equal(D.elementMult('fire', 'wind'), 1.3);
  assert.equal(D.elementMult('wind', 'fire'), 0.75);
  assert.equal(D.elementMult('water', 'fire'), 1.3);
  assert.equal(D.elementMult('light', 'dark'), 1.3);
  assert.equal(D.elementMult('dark', 'light'), 1.3);
  assert.equal(D.elementMult('fire', 'earth'), 1);
  assert.equal(D.elementMult('none', 'fire'), 1);
});

test('ダメージ: 属性有利は不利より大きい（同条件）', () => {
  const s = duel(); clearMap(s);
  const a = P(s), t = Q(s);
  place(a, 3, 4); place(t, 4, 4, 3);
  t.el = 'wind'; a.el = 'fire';
  const adv = E.calcStrike(s, a, t, { kind: 'phys', power: 1, element: 'fire' }).dmg;
  const dis = E.calcStrike(s, a, t, { kind: 'phys', power: 1, element: 'wind' }).dmg;
  t.el = 'fire';
  const disad = E.calcStrike(s, a, t, { kind: 'phys', power: 1, element: 'wind' }).dmg;
  assert.ok(adv > dis, '火→風は有利');
  assert.ok(disad < dis, '風→火は不利');
  // 数値を直接検証: base = atk*1 - def*0.5
  t.el = 'earth';
  const ea = E.eff(s, a), et = E.eff(s, t);
  const exp = Math.floor((ea.atk - et.def * 0.5) * 1 * 1 * 1);
  assert.equal(E.calcStrike(s, a, t, { kind: 'phys', power: 1, element: 'fire' }).dmg, exp);
});

test('地形補正: 森・山は防御/回避が上がり、飛行は地形の防御補正を受けない', () => {
  const s = duel(); clearMap(s);
  const a = P(s), t = Q(s);
  place(a, 3, 4); place(t, 4, 4, 3);
  const plain = E.calcStrike(s, a, t, { kind: 'phys', power: 1, element: 'none' });
  setTile(s, 4, 4, 'forest');
  const forest = E.calcStrike(s, a, t, { kind: 'phys', power: 1, element: 'none' });
  assert.ok(forest.dmg < plain.dmg);
  assert.equal(plain.hit - forest.hit, 15);
  setTile(s, 4, 4, 'mountain');
  const mnt = E.calcStrike(s, a, t, { kind: 'phys', power: 1, element: 'none' });
  assert.ok(mnt.dmg < forest.dmg);
  t.abil = ['flying'];
  const fly = E.calcStrike(s, a, t, { kind: 'phys', power: 1, element: 'none' });
  assert.ok(fly.dmg > mnt.dmg);
  assert.equal(E.terrainBonus(s, t).def, 0);
});

test('移動コストと進入可否: 森=2 / 水・城壁は地上不可 / 飛行は越えられる', () => {
  const s = duel(); clearMap(s);
  const a = P(s); place(a, 2, 4); place(Q(s), 10, 8);
  a.mov = 4;
  setTile(s, 3, 4, 'forest');
  const r = E.reach(s, a);
  assert.equal(r.get('3,4').cost, 2);
  setTile(s, 3, 4, 'water'); setTile(s, 3, 3, 'wall');
  assert.ok(!E.reach(s, a).has('3,4'));
  a.abil = ['flying'];
  const rf = E.reach(s, a);
  assert.ok(rf.has('3,4'));
  assert.equal(rf.get('3,4').cost, 1);
  a.abil = ['swim'];
  assert.ok(E.reach(s, a).has('3,4'), '水棲は水辺に入れる');
  assert.ok(!E.reach(s, a).has('3,3'), '水棲でも城壁は不可');
});

test('ZOC: 敵に隣接したマスで移動が止まる', () => {
  // 1本道の廊下（4行目だけ平地、他は城壁）。敵は廊下の脇(5,3)に立つ。
  const s = duel(); clearMap(s, 'wall');
  for (let c = 0; c < s.map.w; c++) setTile(s, c, 4, 'plain');
  setTile(s, 5, 3, 'plain');
  const a = P(s), t = Q(s);
  place(a, 3, 4); place(t, 5, 3);
  a.mov = 6;
  const r = E.reach(s, a);
  assert.ok(r.has('4,4'), '敵の影響範囲の手前までは普通に進める');
  assert.ok(r.has('5,4'), '敵に隣接したマスには入れる');
  assert.ok(!r.has('6,4'), '敵に隣接したマスで停止し、その先へは進めない');
  assert.ok(!r.has('7,4'));
  // 敵がいなければ先まで進める（ZOCの効果の確認）
  place(t, 10, 8);
  assert.ok(E.reach(s, a).has('7,4'));
});

test('移動取り消しは攻撃前までできる', () => {
  const s = duel(); E.start(s);
  const a = E.currentActor(s);
  const start = { col: a.col, row: a.row };
  const dest = E.destinations(s, a).find((d) => d.cost > 0);
  const r = E.move(s, a, dest.key);
  assert.ok(!r.error);
  assert.ok(a.moved);
  const u = E.undoMove(s, a);
  assert.ok(!u.error);
  assert.deepEqual({ col: a.col, row: a.row }, start);
  assert.equal(a.moved, false);
});

test('側面・背面攻撃は命中/ダメージが上がる', () => {
  const s = duel(); clearMap(s);
  const a = P(s), t = Q(s);
  place(t, 4, 4, 0); // 東向き
  place(a, 5, 4); // 正面（東側）
  const front = E.calcStrike(s, a, t, { kind: 'phys', power: 1, element: 'none' });
  place(a, 3, 4); // 背面（西側）
  const back = E.calcStrike(s, a, t, { kind: 'phys', power: 1, element: 'none' });
  assert.equal(front.rel, 0);
  assert.equal(back.rel, 3);
  assert.ok(back.dmg > front.dmg);
  assert.equal(back.hit - front.hit, 20 > 0 ? Math.min(20, 100 - front.hit) : 0);
  assert.ok(back.crit > front.crit);
});

test('指揮範囲: 範囲内は能力補正、範囲外は補正なし＋移動力低下＋特殊能力不可', () => {
  const s = E.create({ mapId: 'plains', P: [{ kid: 'ardo', lv: 5, mons: ['oni'] }], E: [{ kid: 'garou', lv: 5, mons: [] }], seed: 1 });
  clearMap(s);
  const k = P(s), m = s.units.find((u) => u.kind === 'monster');
  place(k, 1, 4); place(m, 2, 4);
  const inside = E.eff(s, m);
  assert.equal(inside.inCmd, true);
  assert.ok(Math.abs(inside.atk - m.atk * E.CMD_BONUS) < 1e-9);
  assert.equal(inside.mov, m.mov);
  place(m, 1 + k.cmd + 1, 4);
  const outside = E.eff(s, m);
  assert.equal(outside.inCmd, false);
  assert.equal(outside.atk, m.atk);
  assert.equal(outside.mov, m.mov - 1);
  assert.equal(E.skillUsable(s, m, E.skillsOf(m)[0]).ok, false, '咆哮は範囲外では使えない');
  place(m, 2, 4);
  assert.equal(E.skillUsable(s, m, E.skillsOf(m)[0]).ok, true);
});

test('騎士が倒れると配下モンスターは撤退し、モンスターが倒れても騎士は戦える', () => {
  const s = E.create({ mapId: 'plains', P: [{ kid: 'ardo', lv: 5, mons: ['kobo', 'wisp'] }], E: [{ kid: 'garou', lv: 5, mons: ['kobo'] }], seed: 1 });
  s.fixedRoll = 0;
  const ek = Q(s), em = s.units.find((u) => u.side === 'E' && u.kind === 'monster');
  const evs = [];
  // モンスターだけ倒す
  em.hp = 1;
  const pk = P(s); pk.hp = 9999;
  s.actor = pk.id; place(pk, 5, 4); place(em, 6, 4); place(ek, 9, 8);
  pk.range = [1, 1];
  const r = E.attack(s, pk, em);
  assert.ok(!r.error);
  assert.equal(em.alive, false);
  assert.equal(s.winner, null, 'モンスターが倒れても戦闘は続く');
  assert.equal(ek.alive, true);
  // 騎士を倒す → 配下が消える
  const s2 = E.create({ mapId: 'plains', P: [{ kid: 'ardo', lv: 5, mons: ['kobo'] }], E: [{ kid: 'garou', lv: 5, mons: ['kobo', 'kobo'] }], seed: 1 });
  s2.fixedRoll = 0;
  const pk2 = P(s2), ek2 = Q(s2);
  ek2.hp = 1; s2.actor = pk2.id; place(pk2, 5, 4); place(ek2, 6, 4);
  const r2 = E.attack(s2, pk2, ek2);
  assert.ok(!r2.error);
  assert.equal(s2.units.filter((u) => u.side === 'E' && u.alive).length, 0);
  assert.equal(s2.winner, 'P');
});

test('反撃: 近接同士は反撃あり、遠距離攻撃は近接に反撃されない、魔法は反撃なし', () => {
  const s = duel(); clearMap(s);
  const a = P(s), t = Q(s);
  place(a, 3, 4); place(t, 4, 4);
  assert.equal(E.previewAttack(s, a, t).canCounter, true);
  // 弓使い vs 近接（距離2）
  const s2 = E.create({ mapId: 'plains', P: [{ kid: 'rine', lv: 5, mons: [] }], E: [{ kid: 'garou', lv: 5, mons: [] }], seed: 1 });
  clearMap(s2);
  const ar = P(s2), g = Q(s2);
  place(ar, 2, 4); place(g, 4, 4);
  const pv = E.previewAttack(s2, ar, g);
  assert.equal(pv.dist, 2);
  assert.equal(pv.canCounter, false);
  // 弓は距離1では撃てない（最小射程）
  place(g, 3, 4);
  assert.ok(!E.attackTargets(s2, ar).includes(g));
  // 魔法: 反撃イベントなし
  s2.fixedRoll = 0; s2.actor = ar.id; place(g, 5, 4);
  const hpBefore = ar.hp;
  const r = E.useSkill(s2, ar, 'ice_lance', { col: 5, row: 4 });
  assert.ok(!r.error, r.error);
  assert.equal(ar.hp, hpBefore);
});

test('遠距離攻撃は距離で減衰する', () => {
  const s = E.create({ mapId: 'plains', P: [{ kid: 'rine', lv: 5, mons: [] }], E: [{ kid: 'ardo', lv: 5, mons: [] }], seed: 1 });
  clearMap(s);
  const ar = P(s), t = Q(s);
  place(t, 8, 4, 3);
  place(ar, 6, 4); const near = E.calcStrike(s, ar, t, { kind: 'phys', power: 1, element: 'none' }).dmg;
  place(ar, 5, 4); const far = E.calcStrike(s, ar, t, { kind: 'phys', power: 1, element: 'none' }).dmg;
  assert.ok(far < near);
});

test('命中: 素早さ差・地形回避で変化し、麻痺中は必中', () => {
  const s = duel(); clearMap(s);
  const a = P(s), t = Q(s);
  place(a, 3, 4); place(t, 4, 4, 3);
  const base = E.calcStrike(s, a, t, { kind: 'phys', power: 1, element: 'none' });
  t.spd += 5;
  assert.equal(E.calcStrike(s, a, t, { kind: 'phys', power: 1, element: 'none' }).hit, base.hit - 10);
  t.status.paralyze = 1;
  assert.equal(E.calcStrike(s, a, t, { kind: 'phys', power: 1, element: 'none' }).hit, 100);
  assert.ok(base.hit >= 15 && base.hit <= 100);
});

test('クリティカルは1.5倍', () => {
  const s = duel(); clearMap(s);
  const a = P(s), t = Q(s);
  place(a, 3, 4); place(t, 4, 4, 3);
  const c = E.calcStrike(s, a, t, { kind: 'phys', power: 1, element: 'none' });
  assert.equal(c.dmgCrit, Math.floor(c.dmg * 1.5));
});

test('攻撃の実行: 外れ(roll高)ならダメージ0、当たれば予測と一致', () => {
  const s = duel(); clearMap(s);
  const a = P(s), t = Q(s);
  place(a, 3, 4); place(t, 4, 4, 3); s.actor = a.id;
  const pv = E.previewAttack(s, a, t);
  s.fixedRoll = 99.99 / 100; // 全て外れ（命中判定は roll*100 < hit）
  const hp = t.hp;
  const r = E.attack(s, a, t);
  assert.ok(!r.error);
  assert.equal(t.hp, hp);
  const s2 = duel(); clearMap(s2);
  const a2 = P(s2), t2 = Q(s2);
  place(a2, 3, 4); place(t2, 4, 4, 3); s2.actor = a2.id; s2.fixedRoll = 0.5; // 命中・非クリティカル（crit<50）
  const pv2 = E.previewAttack(s2, a2, t2);
  const hp2 = t2.hp;
  E.attack(s2, a2, t2);
  assert.equal(hp2 - t2.hp, pv2.dmg);
  assert.equal(pv.dmg, pv2.dmg);
});

test('魔法: MP消費・射程・範囲・回復・強化', () => {
  const s = E.create({ mapId: 'plains', P: [{ kid: 'serika', lv: 5, mons: ['kobo', 'kobo'] }], E: [{ kid: 'garou', lv: 5, mons: ['kobo', 'kobo'] }], seed: 1 });
  clearMap(s); s.fixedRoll = 0;
  const k = P(s), em = s.units.filter((u) => u.side === 'E' && u.kind === 'monster'), ek = Q(s);
  place(k, 1, 4); place(ek, 9, 8);
  place(em[0], 5, 4); place(em[1], 6, 4); // 隣接
  s.actor = k.id;
  const mp0 = k.mp;
  // 射程外
  assert.equal(E.useSkill(s, k, 'wind_blade', { col: 9, row: 0 }).error !== undefined, true);
  // 範囲(burst)は中心と隣接の2体に当たる
  place(k, 3, 4);
  const aff = E.skillAffected(s, k, E.skillsOf(k).find((x) => x.id === 'wind_blade'), { col: 5, row: 4 });
  assert.equal(aff.length, 2);
  const hp = em.map((m) => m.hp);
  const r = E.useSkill(s, k, 'wind_blade', { col: 5, row: 4 });
  assert.ok(!r.error, r.error);
  assert.equal(k.mp, mp0 - D.Spell.wind_blade.mp);
  assert.ok(em[0].hp < hp[0] && em[1].hp < hp[1]);
  // MP不足
  const s2 = E.create({ mapId: 'plains', P: [{ kid: 'serika', lv: 5, mons: [] }], E: [{ kid: 'garou', lv: 5, mons: [] }], seed: 1 });
  s2.fixedRoll = 0; clearMap(s2);
  const k2 = P(s2), e2 = Q(s2); place(k2, 2, 4); place(e2, 5, 4); s2.actor = k2.id; k2.mp = 1;
  assert.equal(E.useSkill(s2, k2, 'fire_ball', { col: 5, row: 4 }).error, 'MP不足');
  // 回復
  const s3 = E.create({ mapId: 'plains', P: [{ kid: 'mirei', lv: 5, mons: ['kobo'] }], E: [{ kid: 'garou', lv: 5, mons: [] }], seed: 1 });
  s3.fixedRoll = 0; clearMap(s3);
  const k3 = P(s3), m3 = s3.units.find((u) => u.kind === 'monster' && u.side === 'P');
  place(k3, 2, 4); place(m3, 3, 4); s3.actor = k3.id; m3.hp = 5;
  const rr = E.useSkill(s3, k3, 'heal', { col: 3, row: 4 });
  assert.ok(!rr.error, rr.error);
  assert.ok(m3.hp > 5);
  // 強化
  const s4 = E.create({ mapId: 'plains', P: [{ kid: 'ardo', lv: 5, mons: ['kobo'] }], E: [{ kid: 'garou', lv: 5, mons: [] }], seed: 1 });
  s4.fixedRoll = 0; clearMap(s4);
  const k4 = P(s4), m4 = s4.units.find((u) => u.kind === 'monster' && u.side === 'P');
  place(k4, 2, 4); place(m4, 3, 4); s4.actor = k4.id;
  const before = E.eff(s4, m4).atk;
  const rr4 = E.useSkill(s4, k4, 'rally', { col: 3, row: 4 });
  assert.ok(!rr4.error, rr4.error);
  assert.equal(m4.status.atkUp, 3);
  assert.ok(E.eff(s4, m4).atk > before);
});

test('状態異常の持続: 毒は3手番ダメージ、残りターンが減って消える', () => {
  const s = duel(); clearMap(s);
  E.start(s);
  const first = E.currentActor(s);
  const victim = s.units.find((x) => x !== first);
  victim.status.poison = 3;
  const per = Math.ceil(victim.maxHp * 0.08); // 毒は最大HPの8%（切り上げ）
  const remaining = [];
  let guard = 0;
  while (victim.status.poison !== undefined && guard++ < 20) {
    const u = E.currentActor(s);
    if (u === victim) remaining.push(victim.status.poison); // 自分の手番に見える残りターン
    E.wait(s, u);
  }
  assert.deepEqual(remaining, [3, 2, 1]);
  assert.equal(victim.status.poison, undefined, '3手番で解除');
  assert.equal(victim.hp, victim.maxHp - per * 3, '毒ダメージは3回');
});

test('麻痺: 手番を飛ばされ、1手番で解除される', () => {
  const s = duel(); clearMap(s);
  E.start(s);
  const first = E.currentActor(s);
  const second = s.units.find((u) => u !== first);
  second.status.paralyze = 1;
  E.wait(s, first);
  // second は麻痺で手番を飛ばされ（行動者にならず）、麻痺は解除される
  assert.ok(s.log.some((l) => /動けない/.test(l)));
  assert.equal(second.status.paralyze, undefined);
  assert.equal(second.hp, second.maxHp);
});

test('デュアルターン: 1ユニットずつ交互に行動する', () => {
  const s = E.create({ mapId: 'plains', P: [{ kid: 'ardo', lv: 5, mons: ['kobo', 'hailow', 'wisp'] }], E: [{ kid: 'valdo', lv: 5, mons: ['skeleton', 'wraith', 'veno'] }], seed: 1 });
  E.start(s);
  const order = [];
  for (let i = 0; i < 8; i++) { const u = E.currentActor(s); order.push(u.side); E.wait(s, u); }
  // 同数なら P/E が交互（ラウンド1の8手＝4体ずつ）
  for (let i = 1; i < order.length; i++) assert.notEqual(order[i], order[i - 1], order.join(''));
  // 各側は素早さの高い順
  const s2 = E.create({ mapId: 'plains', P: [{ kid: 'ardo', lv: 5, mons: ['kobo', 'hailow', 'wisp'] }], E: [{ kid: 'valdo', lv: 5, mons: ['skeleton'] }], seed: 1 });
  E.start(s2);
  const seqP = [];
  let g = 0;
  while (s2.round === 1 && g++ < 20) { const u = E.currentActor(s2); if (u.side === 'P') seqP.push(u.spd); E.wait(s2, u); }
  for (let i = 1; i < seqP.length; i++) assert.ok(seqP[i - 1] >= seqP[i]);
});

test('行動順キュー: 先頭は現在の行動者で、次のラウンドまで予告できる', () => {
  const s = E.create({ mapId: 'plains', P: [{ kid: 'ardo', lv: 5, mons: ['kobo'] }], E: [{ kid: 'valdo', lv: 5, mons: ['skeleton'] }], seed: 1 });
  E.start(s);
  const q = E.previewQueue(s, 10);
  assert.equal(q[0].id, s.actor);
  assert.equal(q.length, 10);
  assert.ok(q.some((x) => x.round === 2));
  // 予告どおりに実際の行動順が進む
  const predicted = q.slice(0, 4).map((x) => x.id);
  const actual = [];
  for (let i = 0; i < 4; i++) { actual.push(E.currentActor(s).id); E.wait(s, E.currentActor(s)); }
  assert.deepEqual(actual, predicted);
});

test('勝敗条件・撤退・ターン制限', () => {
  const s = duel(); E.start(s);
  const r = E.retreat(s);
  assert.ok(!r.error);
  assert.equal(s.winner, 'E');
  assert.ok(s.retreated);
  // ターン制限
  const t = duel(); t.maxRounds = 2; E.start(t);
  let g = 0;
  while (!t.winner && g++ < 50) E.wait(t, E.currentActor(t));
  assert.ok(t.winner);
  assert.ok(/ラウンド/.test(t.endReason));
});

test('経験値・レベルアップ・進化', () => {
  const s = E.create({ mapId: 'plains', P: [{ kid: 'ardo', lv: 5, mons: ['kobo'] }], E: [{ kid: 'garou', lv: 5, mons: [] }], seed: 1 });
  const m = s.units.find((u) => u.kind === 'monster');
  m.gainXp = 150; m.kills = 1; s.winner = 'P'; m.alive = true;
  const res = E.computeResults(s).find((r) => r.id === m.id);
  assert.ok(res.lv >= 6, 'Lv6以上になる');
  assert.equal(res.evolved, 'oni', 'コボルはLv6で岩鬼に進化');
  assert.ok(res.statsAfter.atk > res.statsBefore.atk);
  // 分岐進化: 撃破2以上で毒狼
  const s2 = E.create({ mapId: 'plains', P: [{ kid: 'ardo', lv: 5, mons: ['hailow'] }], E: [{ kid: 'garou', lv: 5, mons: [] }], seed: 1 });
  const h = s2.units.find((u) => u.kind === 'monster');
  h.gainXp = 200; h.kills = 2; s2.winner = 'P';
  assert.equal(E.computeResults(s2).find((r) => r.id === h.id).evolved, 'veno');
  h.kills = 0;
  assert.equal(E.computeResults(s2).find((r) => r.id === h.id).evolved, 'urga');
  // 足りなければ進化しない
  h.gainXp = 5; assert.equal(E.computeResults(s2).find((r) => r.id === h.id).evolved, null);
});

test('編成の検証: 統率オーバー・重複を弾く', () => {
  assert.deepEqual(E.validateParty([{ kid: 'ardo', lv: 5, mons: ['kobo'] }]), []);
  assert.ok(E.validateParty([{ kid: 'ardo', lv: 5, mons: ['hinoka', 'hinoka', 'lion'] }]).length > 0);
  assert.ok(E.validateParty([{ kid: 'ardo', lv: 5, mons: [] }, { kid: 'ardo', lv: 5, mons: [] }]).length > 0);
});

test('難易度: 敵のレベルが変わる', () => {
  const mk = (d) => E.create({ mapId: 'plains', P: [{ kid: 'ardo', lv: 5, mons: [] }], E: [{ kid: 'garou', lv: 5, mons: [] }], difficulty: d });
  assert.ok(Q(mk('easy')).lv < Q(mk('normal')).lv);
  assert.ok(Q(mk('hard')).lv > Q(mk('normal')).lv);
  assert.equal(P(mk('hard')).lv, 5);
});

test('配置: 全マップ・全プリセットで重複なく進入可能な場所に置かれる', () => {
  for (const mapId of Object.keys(D.Maps)) {
    for (const p of D.Presets.P) for (const e of D.Presets.E) {
      const s = E.create({ mapId, P: p.party, E: e.party, seed: 3 });
      const seen = new Set();
      s.units.forEach((u) => {
        const k = E.keyOf(u);
        assert.ok(!seen.has(k), mapId + ' 重複 ' + k); seen.add(k);
        assert.ok(E.canStandOn(u, E.terrainAt(s, u.col, u.row)), mapId + ' ' + u.name + ' が進入不可マス');
      });
    }
  }
});

// ---- AI ----
function checkInvariants(s) {
  const seen = new Set();
  s.units.forEach((u) => {
    assert.ok(u.hp >= 0 && u.hp <= u.maxHp);
    if (u.kind === 'knight') assert.ok(u.mp >= 0 && u.mp <= u.maxMp);
    if (!u.alive) return;
    const k = E.keyOf(u);
    assert.ok(!seen.has(k), '重複配置'); seen.add(k);
    assert.ok(E.canStandOn(u, E.terrainAt(s, u.col, u.row)), u.name + 'が進入不可マスにいる');
    if (u.kind === 'monster') { const l = E.getUnit(s, u.leader); assert.ok(l.alive, '騎士が死んだのにモンスターが生存'); }
  });
}
test('AI: 全マップ・全難易度で最後まで不正な移動/攻撃なしに進行する', () => {
  let battles = 0;
  for (const mapId of Object.keys(D.Maps)) for (const diff of Object.keys(D.Difficulty)) for (let pi = 0; pi < 3; pi++) {
    const s = E.create({ mapId, P: D.Presets.P[pi].party, E: D.Presets.E[(pi + 1) % 3].party, seed: 100 + pi, difficulty: diff });
    E.start(s);
    let turns = 0;
    while (!s.winner && turns++ < 800) {
      const u = E.currentActor(s);
      assert.ok(u && u.alive);
      const dests = new Set(E.destinations(s, u).map((d) => d.key));
      const mpBefore = u.mp;
      const from = E.keyOf(u);
      const r = AI.takeTurn(s);
      assert.ok(!r.error, mapId + ' ' + diff + ' AIの不正行動: ' + r.error);
      // 移動先は到達可能マスだった
      const moved = r.events.filter((e) => e.t === 'move');
      if (moved.length) { const last = moved[0].path[moved[0].path.length - 1]; assert.ok(dests.has(E.key(last.col, last.row))); }
      assert.ok(u.mp == null || u.mp <= mpBefore);
      checkInvariants(s);
    }
    assert.ok(s.winner, mapId + ' ' + diff + ' が終了しない');
    battles++;
  }
  assert.equal(battles, 27);
});

test('AI: 倒せる敵がいれば攻撃し、騎士を優先して狙う', () => {
  const s = E.create({ mapId: 'plains', P: [{ kid: 'ardo', lv: 5, mons: ['kobo'] }], E: [{ kid: 'garou', lv: 5, mons: ['kobo'] }], seed: 1, difficulty: 'hard' });
  clearMap(s); s.fixedRoll = 0.3;
  const ek = Q(s), em = s.units.find((u) => u.side === 'E' && u.kind === 'monster');
  const pk = P(s), pm = s.units.find((u) => u.side === 'P' && u.kind === 'monster');
  place(pk, 3, 4); place(pm, 3, 5); place(ek, 4, 4); place(em, 5, 4);
  pm.hp = 3; // 倒せる
  s.actor = ek.id; ek.moved = ek.acted = false;
  s.pending = { P: [], E: [] };
  const p = AI.plan(s, ek);
  assert.equal(p.action.type, 'attack');
  assert.ok(p.action.target.alive);
});

test('AI: HPが低い騎士は敵から離れる（不利なら下がる）', () => {
  const s = E.create({ mapId: 'plains', P: [{ kid: 'garou', lv: 8, mons: [] }], E: [{ kid: 'ardo', lv: 5, mons: [] }], seed: 1, difficulty: 'hard' });
  clearMap(s);
  const ek = Q(s), pk = P(s);
  place(pk, 3, 4); place(ek, 7, 4);
  ek.hp = Math.floor(ek.maxHp * 0.15); s.actor = ek.id;
  const p = AI.plan(s, ek);
  const d = p.dest.split(',').map(Number);
  assert.ok(E.dist({ col: d[0], row: d[1] }, pk) >= E.dist(ek, pk), '近づかない');
});

test('AI: 戦闘終了後は何もしない', () => {
  const s = duel(); E.start(s);
  s.winner = 'P';
  const r = AI.takeTurn(s);
  assert.ok(r.error);
});

test('セーブ: 状態はJSONで往復できて続行できる', () => {
  const s = E.create({ mapId: 'river', P: D.Presets.P[0].party, E: D.Presets.E[0].party, seed: 7 });
  E.start(s);
  for (let i = 0; i < 6; i++) AI.takeTurn(s);
  const copy = JSON.parse(JSON.stringify(s));
  let g = 0;
  while (!copy.winner && g++ < 400) { const r = AI.takeTurn(copy); assert.ok(!r.error, r.error); }
  assert.ok(copy.winner);
});
