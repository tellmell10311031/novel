/* 敵AI（DOM非依存）。エンジンの検証付き関数だけを使って行動するため、不正な移動・攻撃はできない。 */
(function (g) {
  'use strict';
  const BL = (g.BL = g.BL || {});
  if (!BL.Engine && typeof require === 'function') require('./engine.js');
  const D = BL.Data, E = BL.Engine;

  function enemiesOf(state, u) { return state.units.filter((t) => t.alive && t.side !== u.side); }

  function nearest(state, u, list) {
    let best = null, bd = 1e9;
    list.forEach((t) => { const d = E.dist(u, t); if (d < bd) { bd = d; best = t; } });
    return { unit: best, d: bd };
  }

  // 「いまの位置」にいると仮定した位置の良さ（地形・指揮範囲・危険度・前進／後退）
  function positionScore(state, u, W) {
    const enemies = enemiesOf(state, u);
    if (!enemies.length) return 0;
    let s = 0;
    const tb = E.terrainBonus(state, u);
    s += W.terrain * (tb.def * 0.25 + tb.eva * 0.12);
    if (u.kind === 'monster') s += W.command * (E.inCommand(state, u) ? 6 : -14);
    let danger = 0;
    enemies.forEach((e) => {
      if (E.dist(e, u) <= E.eff(state, e).mov + e.range[1]) {
        const st = E.calcStrike(state, e, u, { from: e, kind: 'phys', power: 1, element: e.el });
        let exp = (st.hit / 100) * st.dmg;
        if (e.kind === 'knight' && e.spells.length) {
          const m = E.calcStrike(state, e, u, { from: e, kind: 'magic', power: 1.3, element: e.el });
          exp = Math.max(exp, (m.hit / 100) * m.dmg * 0.8);
        }
        danger += exp / Math.max(1, u.hp);
      }
    });
    const weak = u.hp / u.maxHp < 0.35;
    s -= danger * (u.kind === 'knight' ? 24 : 12) * (weak ? 2.2 : 1) * W.danger;
    const kn = enemies.filter((e) => e.kind === 'knight');
    const nd = nearest(state, u, enemies).d;
    const kd = kn.length ? nearest(state, u, kn).d : nd;
    if (weak && W.retreat) s += Math.min(nd, 8) * 3;
    else {
      const desired = u.range[1];
      s -= Math.abs(nd - desired) * 1.2 + kd * 0.3;
    }
    return s;
  }

  function dmgValue(p, t, W, isSkill) {
    let exp = (p.hit / 100) * p.dmg * (isSkill ? 1 : 1 + (p.crit || 0) / 200);
    let s = (Math.min(exp, t.hp) / t.maxHp) * 45;
    if (p.dmg >= t.hp) s += (p.hit / 100) * 40;
    if (t.kind === 'knight') {
      s *= 1.35;
      if (p.dmg >= t.hp) s += (p.hit / 100) * 80;
    }
    if (W.focus) s += (1 - t.hp / t.maxHp) * 15 + (p.rel === 3 ? 8 : p.rel === 2 ? 4 : 0);
    return s;
  }

  function actionOptions(state, u, W) {
    const opts = [{ type: 'wait', score: 0 }];
    // 通常攻撃
    if (!u.status.paralyze) {
      E.attackTargets(state, u).forEach((t) => {
        const p = E.previewAttack(state, u, t);
        let s = dmgValue(p, t, W, false);
        if (p.counter && !p.kill) s -= (p.counter.hit / 100) * (p.counter.dmg / Math.max(1, u.hp)) * 30;
        opts.push({ type: 'attack', target: t, score: s + 1 });
      });
    }
    // 魔法・特殊能力
    E.skillsOf(u).forEach((sk) => {
      if (!E.skillUsable(state, u, sk).ok) return;
      const def = sk.def;
      // 候補の中心はユニットのいるマスだけに絞る（計算量を抑える）
      const centers = def.target === 'self' ? [{ col: u.col, row: u.row }]
        : state.units.filter((t) => t.alive && (def.target === 'ally' ? t.side === u.side : t.side !== u.side) &&
          E.dist(u, t) >= def.range[0] && E.dist(u, t) <= def.range[1]).map((t) => ({ col: t.col, row: t.row }));
      centers.forEach((c) => {
        const prev = E.previewSkill(state, u, sk, c);
        let s = -(def.mp || 0) * 0.3;
        prev.forEach((pv) => {
          const t = pv.unit;
          if (pv.kind === 'damage') {
            s += dmgValue({ hit: pv.hit, dmg: pv.dmg, rel: 0 }, t, W, true);
            if (def.status && !t.status[Object.keys(def.status)[0]]) s += 9 * ((def.chance == null ? 100 : def.chance) / 100);
          } else if (pv.kind === 'heal') {
            s += (pv.amount / t.maxHp) * 45 * (t.kind === 'knight' ? 1.3 : 1);
          } else {
            const st = Object.keys(def.status)[0];
            const nearFoe = nearest(state, t, enemiesOf(state, u)).d <= 6;
            s += !t.status[st] && nearFoe ? 7 : 0;
          }
        });
        if (s > 0) opts.push({ type: 'skill', skill: sk.id, center: { col: c.col, row: c.row }, score: s });
      });
    });
    return opts;
  }

  /** u の最善手を返す: {dest, action, facing, score} */
  function plan(state, u) {
    const diff = D.Difficulty[state.difficulty] || D.Difficulty.normal;
    const smart = u.side === 'E' ? diff.smart : 1; // 自軍オートは「ふつう」相当
    const noise = u.side === 'E' ? diff.noise : 6;
    const W = { terrain: smart ? 1 : 0.2, command: smart ? 1 : 0.3, danger: smart ? 1 : 0.3, retreat: smart ? 1 : 0, focus: smart >= 2 ? 1 : 0 };
    const orig = { col: u.col, row: u.row, facing: u.facing };
    const enemies = enemiesOf(state, u);
    let best = null;
    const dests = E.destinations(state, u);
    for (const d of dests) {
      u.col = d.col; u.row = d.row;
      const nn = nearest(state, u, enemies);
      if (nn.unit) u.facing = E.dirTo(u, nn.unit);
      const ps = positionScore(state, u, W);
      const opts = actionOptions(state, u, W);
      for (const o of opts) {
        const total = ps + o.score + (rn(state) - 0.5) * 2 * noise - d.cost * 0.05;
        if (!best || total > best.score) best = { dest: d.key, action: o, facing: u.facing, score: total };
      }
    }
    u.col = orig.col; u.row = orig.row; u.facing = orig.facing;
    return best || { dest: E.keyOf(u), action: { type: 'wait' }, facing: u.facing, score: 0 };
  }
  // ノイズ用の乱数（fixedRoll の影響を受けないよう別系統）
  function rn(state) {
    state.aiSeed = ((state.aiSeed == null ? (state.seed ^ 0x9E3779B9) : state.aiSeed) + 0x6D2B79F5) >>> 0;
    let t = state.aiSeed;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  }

  /** 現在の行動者の手番をAIで実行。{events, plan, error?} */
  function takeTurn(state) {
    const u = E.currentActor(state);
    if (!u || state.winner) return { events: [], error: '行動者がいません' };
    const p = plan(state, u);
    const events = [];
    if (p.dest !== E.keyOf(u)) {
      const r = E.move(state, u, p.dest);
      if (r.error) return { events, plan: p, error: 'move:' + r.error };
      events.push(...r.events);
    }
    const a = p.action;
    let r;
    if (a.type === 'attack') r = E.attack(state, u, a.target);
    else if (a.type === 'skill') r = E.useSkill(state, u, a.skill, a.center);
    else r = E.wait(state, u, p.facing);
    if (r.error) return { events, plan: p, error: a.type + ':' + r.error };
    events.push(...r.events);
    return { events, plan: p };
  }

  BL.AI = { plan, takeTurn };
  if (typeof module !== 'undefined' && module.exports) module.exports = BL;
})(typeof globalThis !== 'undefined' ? globalThis : window);
