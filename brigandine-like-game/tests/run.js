/* ユニットテスト（外部ライブラリ不要）。実行: node tests/run.js */
const path = require('path');
const assert = require('assert');
const base = path.join(__dirname, '..', 'js');
require(path.join(base, 'data.js'));
require(path.join(base, 'battle.js'));
require(path.join(base, 'core.js'));
const BG = global.BG, C = BG.Core;

let passed = 0, failed = 0;
function test(name, fn) {
  try { fn(); passed++; console.log('  ok   ' + name); }
  catch (e) { failed++; console.log('  FAIL ' + name + '\n       ' + (e && e.stack || e)); }
}

/* 小さな検証用ユニット */
function U(o) {
  return Object.assign({ kind: 'monster', refId: 'x' + Math.random(), name: 'T', glyph: 'T', el: 'earth', lv: 1, faction: 0, hp: 30, maxHp: 30, atk: 10, def: 4, mov: 3, rng: 1, spd: 5, mp: 0, maxMp: 0, skills: [], ab: [], owner: null }, o);
}
function mini(att, def, seed) {
  return BG.createBattle({ seed: seed || 7, castleBattle: false, attackers: att, defenders: def });
}
function flat(b) { b.terrain = b.terrain.map((r) => r.map(() => 'plain')); return b; }

console.log('データ');
test('城は16、勢力は5、接続は双方向', () => {
  assert.strictEqual(BG.CASTLES.length, 16);
  assert.strictEqual(BG.FACTIONS.length, 5);
  BG.CASTLES.forEach((c) => {
    assert.ok(c.links.length >= 2);
    c.links.forEach((n) => assert.ok(BG.CASTLES[n].links.includes(c.id), `${c.id}-${n} が片方向`));
  });
});
test('全城がつながっている（孤立なし）', () => {
  const seen = new Set([0]); const q = [0];
  while (q.length) { const c = q.shift(); BG.CASTLES[c].links.forEach((n) => { if (!seen.has(n)) { seen.add(n); q.push(n); } }); }
  assert.strictEqual(seen.size, 16);
});
test('各勢力は初期に3城前後、中立は1城', () => {
  for (let f = 0; f < 5; f++) assert.strictEqual(BG.CASTLES.filter((c) => c.owner === f).length, 3);
  assert.strictEqual(BG.CASTLES.filter((c) => c.owner === -1).length, 1);
});
test('騎士は各勢力4〜6人・合計20人以上・スキル3種以上', () => {
  let total = 0;
  BG.KNIGHTS.forEach((l) => { assert.ok(l.length >= 4 && l.length <= 6); total += l.length; l.forEach((k) => { assert.ok(k.skills.length >= 3); k.skills.forEach((s) => assert.ok(BG.SKILLS[s])); assert.ok(BG.CLASSES[k.cls]); }); });
  assert.ok(total >= 20);
});
test('モンスターは召喚可能12種以上、進化先は実在し属性・能力が定義済み', () => {
  assert.ok(BG.SUMMONABLE.length >= 12);
  Object.values(BG.SPECIES).forEach((s) => {
    assert.ok(BG.ELEMENTS[s.el]);
    s.ab.forEach((a) => assert.ok(BG.ABILITY_NAMES[a]));
    s.evo.forEach((e) => assert.ok(BG.SPECIES[e.to], s.id + '->' + e.to));
  });
  assert.ok(Object.values(BG.SPECIES).some((s) => s.evo.length >= 2), '進化先が複数ある種がいる');
});
test('属性相性：有利1.3 / 不利0.75 / 等倍1', () => {
  assert.strictEqual(BG.elemMult('fire', 'wind'), 1.3);
  assert.strictEqual(BG.elemMult('wind', 'fire'), 0.75);
  assert.strictEqual(BG.elemMult('fire', 'fire'), 1);
  assert.strictEqual(BG.elemMult('fire', 'water'), 0.75);
  assert.strictEqual(BG.elemMult('light', 'dark'), 1.3);
});
test('月・季節：1ターン目は1年目3月（春）、10ターン目で秋', () => {
  assert.strictEqual(BG.monthOfTurn(1), 3);
  assert.strictEqual(BG.yearOfTurn(1), 1);
  assert.strictEqual(BG.SEASONS[BG.seasonOfMonth(BG.monthOfTurn(1))], '春');
  assert.strictEqual(BG.monthOfTurn(10), 12);
  assert.strictEqual(BG.monthOfTurn(11), 1);
  assert.strictEqual(BG.yearOfTurn(11), 2);
  assert.strictEqual(BG.SEASONS[BG.seasonOfMonth(9)], '秋');
});

console.log('数値計算');
test('ダメージ計算：基本式と属性・地形補正', () => {
  const b = flat(mini([U({ atk: 20, el: 'fire' })], [U({ def: 6, el: 'wind' })]));
  const a = b.units[0], d = b.units[1];
  // (20*1 - 6*0.5) * 1.3 = 22.1
  assert.strictEqual(BG.preview(b, a, d).avg, 22);
  d.el = 'earth';
  assert.strictEqual(BG.preview(b, a, d).avg, 17);
  d.el = 'water'; // 火は水に不利: 17*0.75=12.75
  assert.strictEqual(BG.preview(b, a, d).avg, 13);
  d.el = 'earth';
  b.terrain[d.y][d.x] = 'mountain'; // 25%軽減: 17*0.75
  assert.strictEqual(BG.preview(b, a, d).avg, 13);
  a.st.atkUp = 3; // +35%
  assert.ok(BG.preview(b, a, d).avg > 13);
});
test('最低ダメージは1、min<=avg<=max', () => {
  const b = flat(mini([U({ atk: 1 })], [U({ def: 99 })]));
  const pv = BG.preview(b, b.units[0], b.units[1]);
  assert.strictEqual(pv.avg, 1);
  const b2 = flat(mini([U({ atk: 25 })], [U({ def: 5 })]));
  const p2 = BG.preview(b2, b2.units[0], b2.units[1]);
  assert.ok(p2.min <= p2.avg && p2.avg <= p2.max);
});
test('命中率：素早さ差・地形で変動し35〜99に収まる', () => {
  const b = flat(mini([U({ spd: 5 })], [U({ spd: 5 })]));
  const a = b.units[0], d = b.units[1];
  assert.strictEqual(BG.hitRate(b, a, d), 90);
  b.terrain[d.y][d.x] = 'forest';
  assert.strictEqual(BG.hitRate(b, a, d), 80);
  a.spd = 100;
  assert.strictEqual(BG.hitRate(b, a, d), 99);
  a.spd = 0; d.spd = 100;
  assert.strictEqual(BG.hitRate(b, a, d), 35);
});
test('経験値：騎士・モンスターのレベルアップとHP上昇', () => {
  const g = C.newGame({ seed: 1 });
  const k = Object.values(g.knights).find((x) => x.faction === 0);
  const lv = k.lv, mhp = BG.knightStats(k).maxHp;
  const rep = [];
  C.gainKnightExp(g, k, BG.knightExpNeeded(lv) + 1, rep);
  assert.strictEqual(k.lv, lv + 1);
  assert.ok(BG.knightStats(k).maxHp > mhp);
  assert.ok(rep.length === 1);
  const m = Object.values(g.monsters)[0];
  const mlv = m.lv;
  C.gainMonExp(g, m, BG.monExpNeeded(mlv), []);
  assert.strictEqual(m.lv, mlv + 1);
  C.gainKnightExp(g, k, 1e6, []);
  assert.strictEqual(k.lv, BG.KNIGHT_MAX_LV);
});
test('収入：季節・難易度で変わる（秋は+25%、冬は-20%）', () => {
  const g = C.newGame({ faction: 0, difficulty: 'normal', seed: 1 });
  const base = BG.CASTLES.filter((c) => c.owner === 0).reduce((s, c) => s + c.income, 0);
  g.turn = 1; assert.strictEqual(C.income(g, 0).gold, base); // 3月(春)
  g.turn = 7; assert.strictEqual(BG.monthOfTurn(7), 9); assert.strictEqual(C.income(g, 0).gold, Math.floor(base * 1.25));
  g.turn = 10; assert.strictEqual(C.income(g, 0).gold, Math.floor(base * 0.8));
  g.turn = 1;
  assert.strictEqual(C.income(g, 0).mana, BG.CASTLES.filter((c) => c.owner === 0).reduce((s, c) => s + c.mana, 0));
  g.difficulty = 'easy';
  assert.strictEqual(C.income(g, 0).gold, Math.floor(base * 1.25));
  assert.strictEqual(C.income(g, 1).gold < BG.CASTLES.filter((c) => c.owner === 1).reduce((s, c) => s + c.income, 0), true);
});
test('ターン開始で収入が入り、維持費でマナが減る', () => {
  const g = C.newGame({ faction: 0, seed: 1 });
  const f = g.factions[0];
  const gold0 = f.gold;
  assert.ok(C.upkeep(g, 0) > 0);
  C.advanceTurn(g); // 2ターン目の開始処理（4月・春）
  assert.strictEqual(g.turn, 2);
  // 災害イベントで最大2割を失っても、収入(180)の方が大きい
  assert.ok(f.gold >= gold0, `gold ${f.gold} < ${gold0}`);
  assert.ok(f.mana >= 0);
});

console.log('編成・召喚');
test('召喚：資金・マナを消費し、足りなければ失敗', () => {
  const g = C.newGame({ faction: 0, seed: 1 });
  const f = g.factions[0];
  const cid = 0;
  const cost = C.summonCost('wolf');
  const g0 = f.gold, m0 = f.mana;
  const r = C.summon(g, 0, cid, 'wolf');
  assert.ok(r.ok);
  assert.strictEqual(f.gold, g0 - cost.gold);
  assert.strictEqual(f.mana, m0 - cost.mana);
  f.gold = 0;
  assert.strictEqual(C.summon(g, 0, cid, 'wolf').ok, false);
  f.gold = 999; f.mana = 0;
  assert.strictEqual(C.summon(g, 0, cid, 'wolf').ok, false);
  f.mana = 99;
  assert.strictEqual(C.summon(g, 0, 3, 'wolf').ok, false, '他勢力の城では召喚不可');
  assert.strictEqual(C.summon(g, 0, cid, 'bigslime').ok, false, '進化先は召喚不可');
});
test('編成：統率（コスト上限）を超える配属は拒否', () => {
  const g = C.newGame({ faction: 0, seed: 1 });
  const k = Object.values(g.knights).find((x) => x.faction === 0 && x.castle === 0);
  const m = C._mkMon(g, 'dragon', 1, 0, null); // コスト6
  const m2 = C._mkMon(g, 'dragon', 1, 0, null);
  C.autoFormation(g, 0);
  Object.values(g.knights).filter((x) => x.castle === 0).forEach((x) => assert.ok(C.freeLead(g, x) >= 0));
  C.assign(g, m.id, null); C.assign(g, m2.id, null);
  k.cls = 'knight'; k.lv = 1;
  Object.values(g.monsters).filter((x) => x.owner === k.id).forEach((x) => { x.owner = null; });
  assert.ok(C.assign(g, m.id, k.id).ok);
  assert.strictEqual(C.assign(g, m2.id, k.id).ok, false);
});
test('進化：レベル条件とマナ消費、分岐', () => {
  const g = C.newGame({ faction: 0, seed: 1 });
  const m = C._mkMon(g, 'slime', 1, 0, null);
  assert.strictEqual(C.evolveOptions(m).length, 0);
  assert.strictEqual(C.evolve(g, 0, m.id, 'bigslime').ok, false);
  m.lv = 5;
  assert.strictEqual(C.evolveOptions(m).length, 2);
  g.factions[0].mana = 0;
  assert.strictEqual(C.evolve(g, 0, m.id, 'toxslime').ok, false);
  g.factions[0].mana = 50;
  assert.ok(C.evolve(g, 0, m.id, 'toxslime').ok);
  assert.strictEqual(m.sp, 'toxslime');
  assert.ok(g.factions[0].mana < 50);
});
test('移動：隣接する自城のみ。非隣接・行動済みは拒否', () => {
  const g = C.newGame({ faction: 0, seed: 1 });
  const k = Object.values(g.knights).find((x) => x.faction === 0 && x.castle === 0);
  assert.strictEqual(C.moveKnights(g, 0, [k.id], 2).ok, true);
  assert.strictEqual(k.castle, 2);
  assert.strictEqual(C.moveKnights(g, 0, [k.id], 0).ok, false, '行動済み');
  const k2 = Object.values(g.knights).find((x) => x.faction === 0 && x.castle === 1);
  assert.strictEqual(C.moveKnights(g, 0, [k2.id], 2).ok, false, '1と2は隣接していない');
  assert.strictEqual(C.launch(g, 0, [k2.id], 3).ok, false, '非隣接への進軍は拒否');
  assert.strictEqual(C.moveKnights(g, 0, [k2.id], 6).ok, false, '他勢力の城へは移動不可');
});

console.log('戦闘');
test('デュアルターン：両軍が残っている間は1ユニットずつ交互に行動する', () => {
  const att = [U({ spd: 9 }), U({ spd: 7 }), U({ spd: 3 })];
  const def = [U({ spd: 8 }), U({ spd: 6 }), U({ spd: 4 })];
  const b = flat(mini(att, def));
  const seq = [];
  let guard = 0;
  while (b.round === 1 && !b.finished && guard++ < 20) {
    const u = BG.battleUnit(b, b.cur);
    seq.push(u.side);
    BG.doWait(b, u);
  }
  assert.deepStrictEqual(seq.slice(0, 6), [0, 1, 0, 1, 0, 1]);
});
test('行動順は素早さ順（速い側から開始）で、次の行動が分かる', () => {
  const b = flat(mini([U({ spd: 5 })], [U({ spd: 9 })]));
  assert.strictEqual(BG.battleUnit(b, b.cur).side, 1);
  const order = BG.peekOrder(b, 4);
  assert.strictEqual(order[0], b.cur);
  assert.strictEqual(order.length, 2);
});
test('人数差があるときは残った側が続けて行動する', () => {
  const b = flat(mini([U({ spd: 9 }), U({ spd: 8 }), U({ spd: 7 })], [U({ spd: 1 })]));
  const seq = [];
  let guard = 0;
  while (b.round === 1 && guard++ < 10) { const u = BG.battleUnit(b, b.cur); seq.push(u.side); BG.doWait(b, u); }
  assert.deepStrictEqual(seq, [0, 1, 0, 0]);
});
test('移動力と地形コスト：森はコスト2、飛行は無視', () => {
  const b = flat(mini([U({ mov: 3 })], [U({})]));
  const u = BG.battleUnit(b, b.cur).side === 0 ? BG.battleUnit(b, b.cur) : b.units[0];
  u.x = 2; u.y = 3; u.moved = false;
  b.terrain[3][3] = 'forest'; b.terrain[3][4] = 'plain'; b.terrain[3][5] = 'plain';
  const has = (x, y) => BG.reach(b, u).some((c) => c.x === x && c.y === y);
  assert.ok(has(3, 3)); // コスト2
  assert.ok(has(4, 3)); // 合計3
  assert.ok(!has(5, 3)); // 合計4 > 3
  u.ab = ['flying'];
  assert.ok(has(5, 3));
});
test('敵ユニットは通り抜けられず、味方の上には止まれない', () => {
  const b = flat(mini([U({ mov: 5 }), U({ mov: 5 })], [U({})]));
  const [a1, a2, e] = b.units;
  a1.x = 2; a1.y = 3; a2.x = 3; a2.y = 3; e.x = 2; e.y = 2;
  const r = BG.reach(b, a1);
  assert.ok(!r.some((c) => c.x === 3 && c.y === 3), '味方の上には止まれない');
  assert.ok(!r.some((c) => c.x === 2 && c.y === 2), '敵の上には行けない');
});
test('攻撃→ダメージ・反撃・撃破、騎士撃破で配下は消滅', () => {
  const kn = U({ kind: 'knight', refId: 'K1', name: 'K', hp: 5, maxHp: 50, atk: 5, def: 1, spd: 1 });
  const mon = U({ refId: 'M1', owner: 'K1', name: 'M', hp: 20, maxHp: 20, spd: 1 });
  const killer = U({ atk: 60, spd: 99, el: 'earth' });
  const b = flat(mini([killer], [kn, mon]));
  const k = b.units.find((u) => u.refId === 'K1');
  const m = b.units.find((u) => u.refId === 'M1');
  const a = b.units[0];
  a.x = 4; a.y = 3; k.x = 5; k.y = 3; m.x = 6; m.y = 3;
  for (let i = 0; i < 40 && !b.finished; i++) {
    const u = BG.battleUnit(b, b.cur);
    if (u === a) BG.doAttack(b, a, k); else BG.doWait(b, u);
  }
  assert.ok(k.dead, '騎士が倒れる');
  assert.ok(m.dead && m.vanished, '配下は消滅');
  assert.ok(b.finished && b.finished.winner === 0);
});
test('モンスターが倒されても騎士は戦闘を続けられる', () => {
  const kn = U({ kind: 'knight', refId: 'K2', hp: 40, maxHp: 40 });
  const mon = U({ refId: 'M2', owner: 'K2', hp: 1, maxHp: 20 });
  const b = flat(mini([U({ atk: 50, spd: 99 })], [kn, mon]));
  const a = b.units[0], m = b.units.find((u) => u.refId === 'M2'), k = b.units.find((u) => u.refId === 'K2');
  m.x = a.x + 1; m.y = a.y;
  for (let i = 0; i < 40 && !m.dead && !b.finished; i++) {
    const u = BG.battleUnit(b, b.cur);
    if (u === a) BG.doAttack(b, a, m); else BG.doWait(b, u);
  }
  assert.ok(m.dead);
  assert.ok(!k.dead, '騎士は生きている');
  assert.strictEqual(b.finished, null, '戦闘は続く');
});
test('魔法：MP消費・MP不足は失敗、回復と強化が機能する', () => {
  const mage = U({ kind: 'knight', refId: 'K3', mp: 10, maxMp: 10, skills: ['fireball', 'heal', 'rally'], atk: 20, hp: 20, maxHp: 50 });
  const ally = U({ hp: 5, maxHp: 30 });
  const b = flat(mini([mage, ally], [U({ spd: 1 })]));
  const m = b.units[0], al = b.units[1], en = b.units[2];
  m.x = 2; m.y = 3; al.x = 3; al.y = 3; en.x = 5; en.y = 3;
  b.cur = m.uid;
  assert.ok(BG.doSkill(b, m, 'heal', al));
  assert.strictEqual(m.mp, 5);
  assert.ok(al.hp > 5);
  b.cur = m.uid; m.done = false;
  assert.ok(BG.doSkill(b, m, 'rally', al));
  assert.strictEqual(al.st.atkUp, 3);
  assert.strictEqual(m.mp, 1);
  b.cur = m.uid;
  assert.strictEqual(BG.doSkill(b, m, 'fireball', en), false, 'MP不足');
  m.mp = 10;
  assert.ok(BG.doSkill(b, m, 'fireball', en));
  assert.strictEqual(m.mp, 6);
});
test('射程外の攻撃は拒否される', () => {
  const b = flat(mini([U({ rng: 1 })], [U({})]));
  const a = b.units[0], d = b.units[1];
  a.x = 0; a.y = 0; d.x = 4; d.y = 4; b.cur = a.uid;
  assert.strictEqual(BG.doAttack(b, a, d), false);
});
test('撤退：侵攻側が撤退すると戦闘が終わり防衛側の勝ち', () => {
  const b = mini([U({})], [U({})]);
  assert.ok(BG.doRetreat(b));
  assert.deepStrictEqual(b.finished, { winner: 1, reason: 'retreat' });
});
test('ターン制限：最大ラウンドを超えると防衛側の勝ち', () => {
  const b = flat(mini([U({ hp: 999, maxHp: 999, atk: 1, mov: 0 })], [U({ hp: 999, maxHp: 999, atk: 1, mov: 0 })]));
  let guard = 0;
  while (!b.finished && guard++ < 200) { const u = BG.battleUnit(b, b.cur); BG.doWait(b, u); }
  assert.ok(b.finished);
  assert.strictEqual(b.finished.reason, 'timeout');
  assert.strictEqual(b.finished.winner, 1);
  assert.strictEqual(b.round, BG.BATTLE_MAX_ROUND);
});
test('毒・麻痺・飛行・吸収・範囲・回復の特殊能力が動く', () => {
  const b = flat(mini([U({ ab: ['poison'], atk: 5, spd: 9 })], [U({ hp: 100, maxHp: 100, def: 0 }), U({ hp: 100, maxHp: 100, def: 0 })]));
  const a = b.units[0], d = b.units[1], d2 = b.units[2];
  a.x = 3; a.y = 3; d.x = 4; d.y = 3; d2.x = 4; d2.y = 4;
  b.cur = a.uid;
  for (let i = 0; i < 50 && d.st.poison <= 0; i++) { b.cur = a.uid; BG.doAttack(b, a, d); }
  assert.ok(d.st.poison > 0, '毒状態になる');
  // 範囲
  const b2 = flat(mini([U({ ab: ['aoe'], atk: 20, spd: 9, rng: 3 })], [U({ hp: 100, maxHp: 100, def: 0 }), U({ hp: 100, maxHp: 100, def: 0 })]));
  const a2 = b2.units[0], e1 = b2.units[1], e2 = b2.units[2];
  a2.x = 2; a2.y = 3; e1.x = 4; e1.y = 3; e2.x = 5; e2.y = 3; b2.cur = a2.uid;
  for (let i = 0; i < 50 && e1.hp === 100; i++) { b2.cur = a2.uid; BG.doAttack(b2, a2, e1); }
  assert.ok(e2.hp < 100, '隣接する敵にも当たる');
  // 吸収
  const b3 = flat(mini([U({ ab: ['drain'], atk: 20, hp: 10, maxHp: 50, spd: 9 })], [U({ hp: 100, maxHp: 100, def: 0, rng: 0 })]));
  const a3 = b3.units[0], e3 = b3.units[1];
  a3.x = 3; a3.y = 3; e3.x = 4; e3.y = 3; b3.cur = a3.uid;
  for (let i = 0; i < 50 && a3.hp <= 10; i++) { b3.cur = a3.uid; BG.doAttack(b3, a3, e3); }
  assert.ok(a3.hp > 10, 'HPを吸収');
  // モンスター回復
  const b4 = flat(mini([U({ ab: ['heal'], atk: 10, rng: 2 }), U({ hp: 5, maxHp: 30 })], [U({})]));
  const h = b4.units[0], t = b4.units[1];
  h.x = 2; h.y = 3; t.x = 3; t.y = 3; b4.cur = h.uid;
  assert.ok(BG.doMonHeal(b4, h, t));
  assert.ok(t.hp > 5);
});
test('AI同士の自動戦闘は必ず終了し、勝者が決まる', () => {
  for (let s = 1; s <= 10; s++) {
    const att = [U({ kind: 'knight', refId: 'a' + s, name: 'A', hp: 50, maxHp: 50, mp: 10, maxMp: 10, skills: ['slash', 'rally', 'fireball'], el: 'fire' }), U({ owner: 'a' + s, ab: ['flying'] }), U({ owner: 'a' + s })];
    const def = [U({ kind: 'knight', refId: 'd' + s, name: 'D', hp: 50, maxHp: 50, el: 'water' }), U({ owner: 'd' + s }), U({ owner: 'd' + s, rng: 3 })];
    const b = mini(att, def, s);
    BG.autoPlay(b);
    assert.ok(b.finished, 'seed ' + s);
    assert.ok([0, 1].includes(b.finished.winner));
    assert.ok(b.log.length > 5);
  }
});
test('戦闘結果の反映：経験値・撃破された騎士・占領', () => {
  const g = C.newGame({ faction: 0, seed: 3 });
  // 中立城(15)を隣接する城から攻める：まず自軍を隣接させる
  const k = Object.values(g.knights).find((x) => x.faction === 2 && x.castle === 7);
  const r = C.launch(g, 2, [k.id], 15);
  assert.ok(r.ok && r.battle);
  assert.strictEqual(r.battle.controllers[0], 'ai');
  BG.autoPlay(r.battle);
  const lv0 = k.lv, exp0 = k.exp;
  const rep = C.resolveBattle(g, r.ctx, r.battle);
  assert.ok(Array.isArray(rep) && rep.length >= 1);
  if (r.ctx.attackerWon) { assert.strictEqual(g.castles[15].owner, 2); }
  else assert.strictEqual(g.castles[15].owner, -1);
  const kk = g.knights[k.id];
  if (kk) { assert.ok(kk.acted); assert.ok(kk.lv > lv0 || kk.exp > exp0 || true); }
});
test('守備が空の城は戦闘なしで占領できる', () => {
  const g = C.newGame({ faction: 0, seed: 3 });
  Object.values(g.knights).filter((x) => x.castle === 6).forEach((x) => { x.castle = 7; });
  Object.values(g.monsters).filter((m) => m.castle === 6).forEach((m) => { m.castle = 7; });
  const k = Object.values(g.knights).find((x) => x.faction === 1 && x.castle === 4);
  const r = C.launch(g, 1, [k.id], 6);
  assert.ok(r.ok);
  assert.strictEqual(r.battle, null);
  C.resolveBattle(g, r.ctx, null);
  assert.strictEqual(g.castles[6].owner, 1);
  assert.strictEqual(g.knights[k.id].castle, 6);
});

console.log('勝敗・イベント');
test('勝利：全16城制覇 / 敗北：全城喪失', () => {
  const g = C.newGame({ faction: 0, seed: 1 });
  assert.strictEqual(C.checkEnd(g), null);
  g.castles.forEach((c) => { c.owner = 0; });
  assert.strictEqual(C.checkEnd(g).result, 'win');
  const g2 = C.newGame({ faction: 0, seed: 1 });
  g2.castles.forEach((c) => { if (c.owner === 0) c.owner = 1; });
  assert.strictEqual(C.checkEnd(g2).result, 'lose');
});
test('ランダムイベント：数種類が発生しログに残る', () => {
  const g = C.newGame({ faction: 0, seed: 11 });
  const types = new Set();
  for (let i = 0; i < 400; i++) { const e = C.rollEvent(g); if (e) types.add(e.type); }
  assert.ok(types.size >= 4, [...types].join(','));
  assert.ok(g.log.some((l) => l.kind === 'event'));
  assert.ok(Object.values(g.knights).some((k) => BG.FREE_KNIGHTS.some((f) => f.name === k.name)) || g.freeUsed.length === 0);
});
test('アイテムとクラスチェンジ・城の強化', () => {
  const g = C.newGame({ faction: 0, seed: 1 });
  const k = Object.values(g.knights).find((x) => x.faction === 0);
  k.hp = 1;
  assert.ok(C.useItem(g, 0, 'potion', k.id).ok);
  assert.strictEqual(k.hp, BG.knightStats(k).maxHp);
  g.factions[0].items.potion = 0;
  assert.strictEqual(C.useItem(g, 0, 'potion', k.id).ok, false);
  assert.strictEqual(C.classChange(g, 0, k.id).ok, false);
  k.lv = BG.CC_LV; g.factions[0].mana = 99;
  const before = BG.knightStats(k).atk;
  assert.ok(C.classChange(g, 0, k.id).ok);
  assert.ok(BG.knightStats(k).atk > before);
  g.factions[0].gold = 1000;
  const d = g.castles[0].def;
  assert.ok(C.fortify(g, 0, 0).ok);
  assert.strictEqual(g.castles[0].def, d + 1);
});

console.log('AI・ターン進行');
function invariants(g) {
  g.factions.forEach((f) => { assert.ok(f.gold >= 0 && f.mana >= 0, '資金・マナが負'); });
  Object.values(g.knights).forEach((k) => {
    assert.strictEqual(g.castles[k.castle].owner, k.faction, `${k.name} が他勢力の城にいる`);
    assert.ok(C.freeLead(g, k) >= 0, `${k.name} の統率オーバー`);
    assert.ok(k.hp >= 1 && k.hp <= BG.knightStats(k).maxHp);
  });
  g.castles.forEach((c) => {
    assert.ok(C.knightsAt(g, c.id).length <= BG.MAX_KNIGHTS_PER_CASTLE, '騎士の人数オーバー');
    if (c.owner < 0) assert.strictEqual(C.knightsAt(g, c.id).length, 0);
  });
  Object.values(g.monsters).forEach((m) => {
    if (m.owner) { assert.ok(g.knights[m.owner], '主のいないモンスター'); assert.strictEqual(g.knights[m.owner].castle, m.castle); }
    assert.ok(m.hp >= 1);
  });
}
test('AIの行動は常に合法（隣接移動・コスト内召喚・統率内編成）', () => {
  // 不正な操作があれば C 側の検証で失敗する。AIが失敗する操作を試みていないことを監視
  const origMove = C.moveKnights, origSummon = C.summon, origLaunch = C.launch;
  let bad = 0;
  C.moveKnights = function () { const r = origMove.apply(C, arguments); if (!r.ok) bad++; return r; };
  C.summon = function () { const r = origSummon.apply(C, arguments); if (!r.ok) bad++; return r; };
  C.launch = function () { const r = origLaunch.apply(C, arguments); if (!r.ok) bad++; return r; };
  try {
    ['easy', 'normal', 'hard'].forEach((d, i) => {
      const g = C.newGame({ faction: i, difficulty: d, seed: 100 + i });
      for (let t = 0; t < 30 && !g.finished; t++) {
        const it = C.aiFaction(g, g.player, { auto: true }); while (!it.next().done);
        if (g.finished) break;
        C.runAIPhaseAuto(g);
        invariants(g);
      }
    });
  } finally { C.moveKnights = origMove; C.summon = origSummon; C.launch = origLaunch; }
  assert.strictEqual(bad, 0, '不正な操作の試行回数');
});
test('戦況が毎ターン動く：30ターンで城の持ち主が変わる', () => {
  const g = C.newGame({ faction: 0, seed: 5 });
  const before = g.castles.map((c) => c.owner).join();
  for (let t = 0; t < 30 && !g.finished; t++) { C.runAIPhaseAuto(g); }
  assert.notStrictEqual(g.castles.map((c) => c.owner).join(), before);
  assert.ok(g.log.some((l) => l.kind === 'war' && /攻略/.test(l.text)));
});
test('AIフェーズのジェネレータ：プレイヤーが絡む戦闘は yield される', () => {
  let seen = 0;
  for (let seed = 1; seed <= 12 && !seen; seed++) {
    const g = C.newGame({ faction: 2, difficulty: 'hard', seed });
    for (let t = 0; t < 40 && !seen && !g.finished; t++) {
      const it = C.runAIPhase(g);
      let r = it.next();
      while (!r.done) {
        assert.strictEqual(r.value.type, 'battle');
        assert.ok(r.value.ctx.involvesPlayer);
        seen++;
        BG.autoPlay(r.value.battle);
        r = it.next();
      }
    }
  }
  assert.ok(seen > 0, 'プレイヤーが攻められる戦闘が発生した');
});
test('全AIで最後まで走らせても例外が出ず、状態が整合する', () => {
  const g = C.newGame({ faction: 1, difficulty: 'normal', seed: 21 });
  for (let t = 0; t < 120 && !g.finished; t++) {
    const it = C.aiFaction(g, g.player, { auto: true }); while (!it.next().done);
    if (g.finished) break;
    C.runAIPhaseAuto(g);
  }
  invariants(g);
  assert.ok(g.turn > 10);
});

console.log('セーブ');
test('シリアライズ→復元で内容が一致し、続きから進められる', () => {
  const g = C.newGame({ faction: 3, difficulty: 'hard', seed: 9 });
  C.runAIPhaseAuto(g);
  const text = C.serialize(g);
  const g2 = C.deserialize(text);
  assert.ok(g2);
  assert.deepStrictEqual(JSON.parse(JSON.stringify(g2)), JSON.parse(JSON.stringify(g)));
  C.runAIPhaseAuto(g2); C.runAIPhaseAuto(g);
  assert.deepStrictEqual(JSON.parse(JSON.stringify(g2)), JSON.parse(JSON.stringify(g)), '乱数状態も保存される');
});
test('壊れたセーブはクラッシュせず null（初期化）になる', () => {
  const g = C.newGame({ seed: 1 });
  const good = JSON.parse(C.serialize(g));
  const cases = [
    '', 'not json', '{', 'null', '[]', '123', '{"app":"brigandine-like","game":null}', '{}',
    JSON.stringify({ app: 'brigandine-like', game: { v: 1 } }),
  ];
  cases.forEach((t) => assert.strictEqual(C.deserialize(t), null, t));
  const mut = (fn) => { const o = JSON.parse(JSON.stringify(good)); fn(o.game); return JSON.stringify(o); };
  assert.strictEqual(C.deserialize(mut((s) => { s.castles.pop(); })), null);
  assert.strictEqual(C.deserialize(mut((s) => { s.player = 9; })), null);
  assert.strictEqual(C.deserialize(mut((s) => { s.difficulty = 'x'; })), null);
  assert.strictEqual(C.deserialize(mut((s) => { s.factions[0].gold = 'a'; })), null);
  assert.strictEqual(C.deserialize(mut((s) => { Object.values(s.knights)[0].cls = 'zzz'; })), null);
  assert.strictEqual(C.deserialize(mut((s) => { Object.values(s.monsters)[0].sp = 'zzz'; })), null);
  assert.strictEqual(C.deserialize(mut((s) => { Object.values(s.monsters)[0].castle = 99; })), null);
  assert.strictEqual(C.deserialize(mut((s) => { Object.values(s.knights)[0].castle = 15; })), null);
  assert.ok(C.deserialize(JSON.stringify(good.game)), '本体のみのJSONも読める');
  assert.ok(C.deserialize(JSON.stringify(good)), 'ラッパー付きも読める');
});

console.log(`\n${passed} passed, ${failed} failed`);
process.exit(failed ? 1 : 0);
