/* 戦闘エンジン（DOM非依存）。同時行動(デュアルターン)・ぶつかり合い・向き・高低差・ZOC・指揮範囲。 */
(function (root) {
  'use strict';
  const BL = root.BL || (root.BL = {});
  if (!BL.SKILLS && typeof require !== 'undefined') require('./data.js');

  const manhattan = (a, b) => Math.abs(a[0] - b[0]) + Math.abs(a[1] - b[1]);
  BL.manhattan = manhattan;
  const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));

  // ---- 乱数（シード付き。テストで再現できる） --------------------------------
  BL.rand = function (state) {
    let t = (state.rngState = (state.rngState + 0x6d2b79f5) >>> 0);
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };

  // ---- ユニット生成 -----------------------------------------------------
  function parseDef(def) {
    const i = def.indexOf(':');
    return { kind: def.slice(0, i), id: def.slice(i + 1) };
  }
  const clone = (o) => JSON.parse(JSON.stringify(o));

  /** entry: {def, lord, level} と、任意で保存済みの進行データ(profile)から生成する */
  BL.buildUnit = function (entry, side, id, profile) {
    const pd = parseDef(entry.def);
    const u = {
      id, side, key: entry.def, lordKey: entry.lord ? 'knight:' + entry.lord : null, lordId: null,
      isKnight: pd.kind === 'knight', x: 0, y: 0, dir: side === 'player' ? 3 : 1,
      acted: false, alive: true, retreated: false, status: {}, expGain: 0, spGain: {}, kills: 0,
    };
    if (u.isKnight) {
      const d = clone(BL.KNIGHTS[pd.id]);
      Object.assign(u, { name: d.name, title: d.title, level: d.level, exp: 0, str: d.str, magStat: d.mag, vit: d.vit, spdStat: d.spd,
        cmd: d.cmd, armor: d.armor, weapons: d.weapons, pool: d.pool });
      if (entry.level) u.level = entry.level;
      if (profile) {
        u.level = profile.level; u.exp = profile.exp;
        if (profile.weapons) profile.weapons.forEach((w, i) => { if (u.weapons[i]) { u.weapons[i].sp = w.sp; u.weapons[i].slots = w.slots.slice(); } });
        if (profile.pool) u.pool = clone(profile.pool);
        ['str', 'magStat', 'vit', 'spdStat'].forEach((k) => { if (profile[k] != null) u[k] = profile[k]; });
      }
    } else {
      u.species = (profile && profile.species) || pd.id;
      u.level = (profile && profile.level) || entry.level || 5;
      u.exp = (profile && profile.exp) || 0;
    }
    BL.recalc(u);
    u.hp = u.maxHp; u.mp = u.maxMp; u.ep = Math.floor(u.maxEp / 2);
    return u;
  };

  BL.equippedWeapons = function (u) {
    if (!u.isKnight) return [];
    const main = u.weapons[0];
    const res = [main];
    const off = u.weapons[1];
    if (off && BL.WEAPON_TYPES[main.type].hands === 1) {
      const mt = BL.WEAPON_TYPES[main.type], ot = BL.WEAPON_TYPES[off.type];
      if (off.type === 'shield' || (mt.dual && ot.dual)) res.push(off);
    }
    return res;
  };

  /** 装備・レベルから能力を再計算する（HP等の現在値は呼び出し側で調整） */
  BL.recalc = function (u) {
    if (u.isKnight) {
      const ar = BL.ARMOR_TYPES[u.armor];
      const eq = BL.equippedWeapons(u);
      const main = eq[0], mt = BL.WEAPON_TYPES[main.type];
      let atk = u.str + mt.atk + main.atk, def = Math.floor(u.vit * 0.4) + ar.def, mag = u.magStat, weight = ar.weight;
      eq.forEach((w, i) => {
        const t = BL.WEAPON_TYPES[w.type];
        weight += t.weight; mag += t.mag + (t.mag ? w.atk : 0);
        if (w.type === 'shield') def += t.def;
        else if (i === 1) atk += Math.floor((t.atk + w.atk) / 2);
      });
      u.baseAtk = atk; u.baseDef = def; u.baseMag = mag; u.baseSpd = u.spdStat; u.baseMov = ar.mov;
      u.weight = weight; u.flying = ar.flying; u.element = main.element || 'none';
      u.range = mt.range.slice(); u.hitBonus = mt.hit || 0; u.critBonus = mt.crit || 0;
      u.maxHp = ar.hp + u.level * 5 + u.vit * 2; u.maxMp = ar.mp + mag; u.maxEp = ar.ep;
    } else {
      const sp = BL.MONSTERS[u.species];
      const sc = 1 + 0.06 * (u.level - 5);
      u.name = sp.name; u.element = sp.element; u.flying = sp.flying; u.range = sp.range.slice();
      u.baseAtk = Math.round(sp.atk * sc); u.baseDef = Math.round(sp.def * sc); u.baseMag = Math.round(sp.mag * sc);
      u.baseSpd = sp.spd; u.baseMov = sp.mov; u.weight = sp.weight; u.hitBonus = 0; u.critBonus = 0;
      u.maxHp = Math.round(sp.hp * sc); u.maxMp = 0; u.maxEp = 12;
    }
    if (u.hp != null) { u.hp = Math.min(u.hp, u.maxHp); u.mp = Math.min(u.mp, u.maxMp); u.ep = Math.min(u.ep, u.maxEp); }
    return u;
  };

  BL.availableSkills = function (u) {
    if (!u.isKnight) return BL.MONSTERS[u.species].skills.slice();
    const out = [];
    BL.equippedWeapons(u).forEach((w) => w.slots.forEach((s) => { if (s && out.indexOf(s) < 0) out.push(s); }));
    return out;
  };

  BL.canPay = (u, skill) => !skill.cost || ((skill.cost.mp || 0) <= u.mp && (skill.cost.ep || 0) <= u.ep);

  // ---- バトル生成 -------------------------------------------------------
  BL.createBattle = function (opt) {
    const map = BL.MAPS[opt.map];
    const diff = BL.DIFFICULTY[opt.difficulty || 'normal'];
    const state = {
      mapKey: opt.map, map, w: map.w, h: map.h, turn: 1, turnLimit: opt.turnLimit || 20, difficulty: opt.difficulty || 'normal',
      rngState: (opt.seed == null ? 12345 : opt.seed) >>> 0, units: [], log: [], over: null, rounds: 0, initialKnights: { player: 0, enemy: 0 },
    };
    const make = (list, side, prefix, profiles) => {
      const zone = map[side];
      const keys = {};
      list.forEach((entry, i) => {
        const n = (keys[entry.def] = (keys[entry.def] || 0) + 1);
        const key = n > 1 ? entry.def + '#' + n : entry.def;
        const prof = profiles && profiles[key];
        const u = BL.buildUnit(entry, side, prefix + i, prof);
        u.key = key;
        if (opt.positions && opt.positions[u.id]) { u.x = opt.positions[u.id][0]; u.y = opt.positions[u.id][1]; }
        else { u.x = zone[i % zone.length][0]; u.y = zone[i % zone.length][1]; }
        if (side === 'enemy') {
          const m = diff.enemyMul; u.baseAtk = Math.round(u.baseAtk * m); u.baseMag = Math.round(u.baseMag * m);
          u.maxHp = Math.round(u.maxHp * m); u.hp = u.maxHp;
        }
        state.units.push(u);
      });
    };
    make(opt.player, 'player', 'p', opt.profiles);
    make(opt.enemy, 'enemy', 'e');
    state.units.forEach((u) => {
      if (u.lordKey) { const l = state.units.find((x) => x.side === u.side && x.key === u.lordKey); if (l) u.lordId = l.id; }
      if (u.isKnight) state.initialKnights[u.side]++;
    });
    return state;
  };

  // ---- 参照ヘルパ -------------------------------------------------------
  BL.getUnit = (state, id) => state.units.find((u) => u.id === id);
  BL.inBounds = (state, x, y) => x >= 0 && y >= 0 && x < state.w && y < state.h;
  BL.cell = function (state, x, y) {
    const ch = state.map.terrain[y][x];
    return { t: BL.TERRAIN[ch], ch, h: +state.map.height[y][x] };
  };
  BL.unitAt = (state, x, y) => state.units.find((u) => u.alive && u.x === x && u.y === y) || null;
  BL.alive = (state, side) => state.units.filter((u) => u.alive && (!side || u.side === side));
  BL.unacted = (state, side) =>
    BL.alive(state, side).filter((u) => !u.acted).sort((a, b) => effSpd(b) - effSpd(a) || (a.id < b.id ? -1 : 1));
  const effSpd = (u) => u.baseSpd;

  /** 実効能力（状態異常・指揮範囲を反映）。pos を渡すとその位置での指揮範囲で計算 */
  BL.effStats = function (state, u, pos) {
    const px = pos ? pos[0] : u.x, py = pos ? pos[1] : u.y;
    let atk = u.baseAtk, def = u.baseDef, mag = u.baseMag, spd = u.baseSpd, mov = u.baseMov, hit = u.hitBonus;
    let inCmd = null;
    if (!u.isKnight && u.lordId) {
      const lord = BL.getUnit(state, u.lordId);
      inCmd = !!(lord && lord.alive && manhattan([px, py], [lord.x, lord.y]) <= lord.cmd);
      if (inCmd) { atk *= 1.1; def *= 1.1; mag *= 1.1; hit += 5; }
      else { atk *= 0.9; def *= 0.9; mag *= 0.9; hit -= 10; mov = Math.max(1, mov - 1); }
    }
    const st = u.status;
    if (st.atkUp) { atk *= 1.25; mag *= 1.25; }
    if (st.atkDown) { atk *= 0.8; mag *= 0.8; }
    if (st.defUp) def *= 1.3;
    if (st.defDown) def *= 0.8;
    if (st.para) mov = 0;
    return { atk, def, mag, spd, mov, hit, inCmd };
  };

  // ---- 移動範囲 ---------------------------------------------------------
  /** Map("x,y" → {x,y,cost,prev}) を返す。敵ユニットで止まり(ZOC)、味方は通過のみ可。 */
  BL.reach = function (state, u) {
    const mov = BL.effStats(state, u).mov;
    const k = (x, y) => x + ',' + y;
    const nodes = new Map([[k(u.x, u.y), { x: u.x, y: u.y, cost: 0, prev: null }]]);
    const enemies = BL.alive(state).filter((o) => o.side !== u.side);
    const zoc = (x, y) => enemies.some((e) => Math.abs(e.x - x) + Math.abs(e.y - y) === 1);
    const open = [[u.x, u.y, 0]];
    while (open.length) {
      open.sort((a, b) => a[2] - b[2]);
      const [cx, cy, cc] = open.shift();
      if (cc > nodes.get(k(cx, cy)).cost) continue;
      if ((cx !== u.x || cy !== u.y) && zoc(cx, cy)) continue; // 敵に隣接したら停止
      const cur = BL.cell(state, cx, cy);
      for (const d of BL.DIRS) {
        const nx = cx + d[0], ny = cy + d[1];
        if (!BL.inBounds(state, nx, ny)) continue;
        const nc = BL.cell(state, nx, ny);
        let cost;
        if (u.flying) cost = 1;
        else {
          if (!nc.t.ground) continue;
          const dh = nc.h - cur.h;
          if (Math.abs(dh) > 2) continue;
          cost = nc.t.cost + Math.max(0, dh);
        }
        const occ = BL.unitAt(state, nx, ny);
        if (occ && occ.side !== u.side) continue;
        const total = cc + cost;
        if (total > mov) continue;
        const old = nodes.get(k(nx, ny));
        if (old && old.cost <= total) continue;
        nodes.set(k(nx, ny), { x: nx, y: ny, cost: total, prev: k(cx, cy) });
        open.push([nx, ny, total]);
      }
    }
    // 味方がいるマスは通過のみ（停止先にできない）。経路復元用に nodes は保持する。
    const out = new Map();
    nodes.forEach((v, key) => {
      const occ = BL.unitAt(state, v.x, v.y);
      if (!occ || occ.id === u.id) out.set(key, v);
    });
    out.nodes = nodes;
    return out;
  };
  BL.pathTo = function (reach, x, y) {
    const path = [];
    let node = reach.nodes.get(x + ',' + y);
    while (node) {
      path.unshift([node.x, node.y]);
      node = node.prev ? reach.nodes.get(node.prev) : null;
    }
    return path;
  };

  // ---- 射程・範囲 -------------------------------------------------------
  BL.rangeOf = (u, skill) => (skill ? skill.range : u.range);
  BL.attackCells = function (state, u, pos, skill) {
    const [mn, mx] = BL.rangeOf(u, skill);
    const out = [];
    for (let y = pos[1] - mx; y <= pos[1] + mx; y++)
      for (let x = pos[0] - mx; x <= pos[0] + mx; x++) {
        if (!BL.inBounds(state, x, y)) continue;
        const d = manhattan(pos, [x, y]);
        if (d >= mn && d <= mx) out.push([x, y]);
      }
    return out;
  };
  BL.areaCells = function (state, area, c) {
    const out = [[c[0], c[1]]];
    if (area === 'cross') {
      for (const d of BL.DIRS) for (let i = 1; i <= 2; i++) out.push([c[0] + d[0] * i, c[1] + d[1] * i]);
    } else if (area === 'circle') {
      for (let dy = -1; dy <= 1; dy++) for (let dx = -1; dx <= 1; dx++) if (dx || dy) out.push([c[0] + dx, c[1] + dy]);
    }
    return out.filter((p) => BL.inBounds(state, p[0], p[1]));
  };

  // ---- 向き（正面・側面・背面） ------------------------------------------
  /** target から見た attacker の方向。0=正面 1,3=側面 2=背面 */
  BL.relation = function (att, tgt) {
    const dx = att.x - tgt.x, dy = att.y - tgt.y;
    if (!dx && !dy) return 0;
    const dirIdx = Math.abs(dx) >= Math.abs(dy) ? (dx > 0 ? 1 : 3) : dy > 0 ? 2 : 0;
    return (dirIdx - tgt.dir + 4) % 4;
  };
  BL.dirToward = function (from, to) {
    const dx = to[0] - from[0], dy = to[1] - from[1];
    if (!dx && !dy) return null;
    return Math.abs(dx) >= Math.abs(dy) ? (dx > 0 ? 1 : 3) : dy > 0 ? 2 : 0;
  };
  BL.elemMult = function (att, def) {
    if (!att || att === 'none' || !def || def === 'none') return 1;
    if (BL.BEATS[att] === def) return 1.3;
    if (BL.BEATS[def] === att) return 0.75;
    return 1;
  };

  // ---- ダメージ・命中計算 ------------------------------------------------
  /** att/tgt は x,y,dir を持つユニット（または位置を差し替えた複製） */
  BL.calcAttack = function (state, att, tgt, skill, o) {
    o = o || {};
    const as = BL.effStats(state, att), ts = BL.effStats(state, tgt);
    const kind = skill ? skill.kind : 'phys';
    const magic = kind === 'magic';
    const ac = BL.cell(state, att.x, att.y), tc = BL.cell(state, tgt.x, tgt.y);
    const rel = BL.relation(att, tgt);
    const dh = ac.h - tc.h;
    const dist = manhattan([att.x, att.y], [tgt.x, tgt.y]);
    // 命中
    let eva = ts.spd * 0.9 + tc.t.eva;
    if (magic) eva *= 0.5;
    let hit = (magic ? 92 : 88) + as.hit + as.spd * 0.4 - eva + (rel === 0 ? 0 : rel === 2 ? 16 : 8) + clamp(dh * 5, -15, 15);
    hit = clamp(Math.round(hit), 5, 99);
    // ダメージ
    const power = skill ? skill.power : 100;
    const A = magic ? as.mag : as.atk;
    const raw = Math.max(1, A * power / 100 - ts.def * 0.5);
    const elem = BL.elemMult(skill && skill.element ? skill.element : att.element, tgt.element);
    const facing = rel === 0 ? 1 : rel === 2 ? 1.25 : 1.12;
    const height = 1 + clamp(dh * 0.07, -0.21, 0.21);
    const terr = 1 - tc.t.def;
    const rng = dist > 1 ? 1 - 0.04 * (dist - 1) : 1;
    const dmg = Math.max(1, Math.round(raw * elem * facing * height * terr * rng * (o.falloff || 1)));
    const crit = clamp(5 + (rel === 2 ? 10 : 0) + (att.critBonus || 0), 0, 60);
    return { hit, dmg, crit, rel, elem, height: dh, dist, terrainDef: tc.t.def };
  };
  BL.calcHeal = function (state, att, tgt, skill) {
    const as = BL.effStats(state, att);
    if (skill.healPct) return Math.round(tgt.maxHp * skill.healPct);
    return Math.max(1, Math.round(as.mag * skill.power / 100 + 8));
  };

  /** 攻撃指示時の予測。対象マスに「今いる」ユニットがそのまま留まった場合の値 */
  BL.forecast = function (state, u, pos, dir, skillId, target) {
    const skill = skillId ? BL.SKILLS[skillId] : null;
    const a = Object.assign({}, u, { x: pos[0], y: pos[1], dir });
    const center = skill && skill.target === 'self' ? pos : target;
    const cells = BL.areaCells(state, skill ? skill.area : 'single', center);
    const out = { cells, entries: [] };
    cells.forEach((c) => {
      const t = BL.unitAt(state, c[0], c[1]);
      if (!t || t.id === u.id && !(skill && (skill.target === 'self' || skill.target === 'ally'))) return;
      const isCenter = c[0] === center[0] && c[1] === center[1];
      if (!skill || skill.target === 'enemy') {
        if (t.side === u.side) return;
        out.entries.push(Object.assign({ unit: t, type: 'damage' }, BL.calcAttack(state, a, t, skill, { falloff: isCenter ? 1 : 0.7 })));
      } else if (skill.target === 'ally' || skill.target === 'self') {
        if (t.side !== u.side || (skill.target === 'self' && t.id !== u.id)) return;
        out.entries.push({ unit: t, type: skill.kind === 'heal' ? 'heal' : 'buff', hit: 100, amount: skill.kind === 'heal' ? BL.calcHeal(state, a, t, skill) : 0, status: skill.status });
      }
    });
    return out;
  };

  // ---- 行動指示の検証 ---------------------------------------------------
  BL.validatePlan = function (state, plan) {
    const u = BL.getUnit(state, plan.unitId);
    if (!u || !u.alive) return { ok: false, reason: 'ユニットが存在しない/戦闘不能' };
    if (u.acted) return { ok: false, reason: '行動済み' };
    if (!Array.isArray(plan.to) || !BL.inBounds(state, plan.to[0], plan.to[1])) return { ok: false, reason: '盤面外' };
    const r = BL.reach(state, u);
    if (!r.has(plan.to[0] + ',' + plan.to[1])) return { ok: false, reason: '移動できないマス' };
    const occ = BL.unitAt(state, plan.to[0], plan.to[1]);
    if (occ && occ.id !== u.id) return { ok: false, reason: '他のユニットがいるマス' };
    if (!(plan.dir >= 0 && plan.dir <= 3)) return { ok: false, reason: '向きが不正' };
    const act = plan.action || { type: 'wait' };
    if (act.type === 'wait') return { ok: true };
    let skill = null;
    if (act.type === 'skill') {
      skill = BL.SKILLS[act.skillId];
      if (!skill || BL.availableSkills(u).indexOf(act.skillId) < 0) return { ok: false, reason: '使えないスキル' };
      if (!BL.canPay(u, skill)) return { ok: false, reason: 'MP/EP不足' };
    } else if (act.type !== 'attack') return { ok: false, reason: '不明な行動' };
    if (!(skill && skill.target === 'self')) {
      if (!Array.isArray(act.target) || !BL.inBounds(state, act.target[0], act.target[1])) return { ok: false, reason: '対象が盤面外' };
      const d = manhattan(plan.to, act.target), [mn, mx] = BL.rangeOf(u, skill);
      if (d < mn || d > mx) return { ok: false, reason: '射程外' };
    }
    return { ok: true };
  };

  // ---- 同時行動の解決 ---------------------------------------------------
  function addStatus(u, s) {
    u.status[s.type] = Math.max(u.status[s.type] || 0, s.turns);
  }

  BL.resolveRound = function (state, planA, planB) {
    if (state.over) return [];
    const plans = [planA, planB].filter(Boolean);
    const events = [];
    const info = plans.map((p) => {
      const v = BL.validatePlan(state, p);
      if (!v.ok) throw new Error('不正な行動指示: ' + v.reason + ' (' + p.unitId + ')');
      const u = BL.getUnit(state, p.unitId);
      const r = BL.reach(state, u);
      return { p, u, from: [u.x, u.y], to: p.to.slice(), path: BL.pathTo(r, p.to[0], p.to[1]), bounced: false };
    });
    events.push({ type: 'round', units: info.map((i) => i.u.id) });

    // 1) 移動（同じマスを目指したら軽い方が弾かれる）
    if (info.length === 2) {
      const [a, b] = info;
      const same = a.to[0] === b.to[0] && a.to[1] === b.to[1];
      const aMoves = a.to[0] !== a.from[0] || a.to[1] !== a.from[1];
      const bMoves = b.to[0] !== b.from[0] || b.to[1] !== b.from[1];
      if (same && aMoves && bMoves) {
        if (a.u.weight < b.u.weight) a.bounced = true;
        else if (b.u.weight < a.u.weight) b.bounced = true;
        else a.bounced = b.bounced = true;
      } else if (same && !aMoves) b.bounced = true; // 通常は発生しない（指示検証で弾かれる）
      else if (same && !bMoves) a.bounced = true;
    }
    info.forEach((i) => {
      if (i.bounced) { events.push({ type: 'bump', unitId: i.u.id, from: i.from, to: i.to, path: i.path }); i.to = i.from.slice(); }
      else if (i.to[0] !== i.from[0] || i.to[1] !== i.from[1]) events.push({ type: 'move', unitId: i.u.id, from: i.from, to: i.to, path: i.path });
    });
    info.forEach((i) => { i.u.x = i.to[0]; i.u.y = i.to[1]; i.u.dir = i.p.dir; });

    // 2) 行動（攻撃は「マス」に対して発動。移動後の位置にいるユニットに当たる）
    const effects = [];
    info.forEach((i) => {
      const act = i.p.action || { type: 'wait' };
      const a = i.u;
      if (act.type === 'wait') { events.push({ type: 'wait', unitId: a.id }); return; }
      const skill = act.type === 'skill' ? BL.SKILLS[act.skillId] : null;
      const center = skill && skill.target === 'self' ? [a.x, a.y] : act.target;
      const [mn, mx] = BL.rangeOf(a, skill);
      const d = manhattan([a.x, a.y], center);
      if (d < mn || d > mx) { events.push({ type: 'fizzle', unitId: a.id, skill: skill && skill.name, cell: center }); return; }
      if (skill) { a.mp -= skill.cost.mp || 0; a.ep -= skill.cost.ep || 0; }
      else a.ep = Math.min(a.maxEp, a.ep + 3);
      if (a.isKnight) {
        const w = skill ? BL.equippedWeapons(a).find((w) => w.slots.indexOf(act.skillId) >= 0) : a.weapons[0];
        if (w) { w.sp = (w.sp || 0) + (skill ? 5 : 3); a.spGain[w.name] = (a.spGain[w.name] || 0) + (skill ? 5 : 3); }
      }
      const cells = BL.areaCells(state, skill ? skill.area : 'single', center);
      const hostile = !skill || skill.target === 'enemy';
      const base = { type: 'act', unitId: a.id, skill: skill ? skill.name : '通常攻撃', skillId: act.skillId || null, cell: center, cells, kind: skill ? skill.kind : 'phys', element: skill && skill.element ? skill.element : a.element, targets: [] };
      let any = false;
      cells.forEach((c) => {
        const t = BL.unitAt(state, c[0], c[1]);
        if (!t) return;
        if (hostile && t.side === a.side) return;
        if (!hostile && skill.target === 'ally' && t.side !== a.side) return;
        if (!hostile && skill.target === 'self' && t.id !== a.id) return;
        any = true;
        const isCenter = c[0] === center[0] && c[1] === center[1];
        if (hostile) {
          const calc = BL.calcAttack(state, a, t, skill, { falloff: isCenter ? 1 : 0.7 });
          const hit = BL.rand(state) * 100 < calc.hit;
          const crit = hit && BL.rand(state) * 100 < calc.crit;
          effects.push({ a, t, type: 'damage', hit, crit, calc, skill, dmg: crit ? Math.round(calc.dmg * 1.5) : calc.dmg });
        } else effects.push({ a, t, type: skill.kind === 'heal' ? 'heal' : 'buff', skill, amount: skill.kind === 'heal' ? BL.calcHeal(state, a, t, skill) : 0 });
      });
      events.push(base);
      if (!any) events.push({ type: 'whiff', unitId: a.id, cell: center, skill: base.skill });
    });

    // 3) 効果の適用（全員の効果を確定した後に同時に反映）
    effects.forEach((e) => {
      const { a, t } = e;
      if (e.type === 'damage') {
        if (!e.hit) { events.push({ type: 'miss', unitId: a.id, targetId: t.id, cell: [t.x, t.y] }); return; }
        const before = t.hp;
        t.hp = Math.max(0, t.hp - e.dmg);
        const lost = before - t.hp;
        a.expGain += 6 + t.level * 2;
        const ev = { type: 'hit', unitId: a.id, targetId: t.id, dmg: lost, crit: e.crit, rel: e.calc.rel, elem: e.calc.elem, hp: t.hp, cell: [t.x, t.y] };
        if (e.skill && e.skill.status && t.hp > 0) { addStatus(t, e.skill.status); ev.status = e.skill.status.type; }
        events.push(ev);
        if (t.hp <= 0 && t.alive) { t.alive = false; a.kills++; a.expGain += 20 + t.level * 5; events.push({ type: 'down', unitId: t.id, by: a.id }); }
      } else if (e.type === 'heal') {
        if (!t.alive) return;
        const before = t.hp;
        t.hp = Math.min(t.maxHp, t.hp + e.amount);
        a.expGain += 5;
        events.push({ type: 'heal', unitId: a.id, targetId: t.id, amount: t.hp - before, hp: t.hp, cell: [t.x, t.y] });
      } else if (e.type === 'buff') {
        if (!t.alive) return;
        addStatus(t, e.skill.status);
        a.expGain += 3;
        events.push({ type: 'buff', unitId: a.id, targetId: t.id, status: e.skill.status.type, turns: e.skill.status.turns, cell: [t.x, t.y] });
      }
    });

    info.forEach((i) => { i.u.acted = true; });

    // 4) 騎士が倒れたら配下は撤退
    state.units.filter((u) => u.isKnight && !u.alive).forEach((k) => {
      state.units.filter((m) => m.alive && m.lordId === k.id).forEach((m) => {
        m.alive = false; m.retreated = true; events.push({ type: 'retreat', unitId: m.id, lordId: k.id });
      });
    });

    state.rounds++;
    checkOver(state, events);
    if (!state.over && BL.alive(state).every((u) => u.acted)) endTurn(state, events);
    events.forEach((e) => state.log.push(Object.assign({ turn: state.turn }, e)));
    return events;
  };

  function defeated(state, side) {
    const al = BL.alive(state, side);
    return state.initialKnights[side] > 0 ? !al.some((u) => u.isKnight) : al.length === 0;
  }
  function checkOver(state, events) {
    const p = defeated(state, 'player'), e = defeated(state, 'enemy');
    if (p || e) {
      state.over = { winner: p && e ? 'draw' : p ? 'enemy' : 'player', reason: 'knights' };
      events.push({ type: 'over', over: state.over });
    }
  }

  function endTurn(state, events) {
    state.units.filter((u) => u.alive).forEach((u) => {
      if (u.status.poison) {
        const d = Math.min(u.hp - 1, Math.max(1, Math.ceil(u.maxHp * 0.08)));
        if (d > 0) { u.hp -= d; events.push({ type: 'poison', unitId: u.id, dmg: d, hp: u.hp, cell: [u.x, u.y] }); }
      }
      Object.keys(u.status).forEach((k) => { u.status[k]--; if (u.status[k] <= 0) delete u.status[k]; });
      u.acted = false;
      u.mp = Math.min(u.maxMp, u.mp + 2);
    });
    state.turn++;
    events.push({ type: 'turnEnd', turn: state.turn });
    if (state.turn > state.turnLimit) {
      const hp = (s) => BL.alive(state, s).reduce((a, u) => a + u.hp, 0);
      const ph = hp('player'), eh = hp('enemy');
      state.over = { winner: ph > eh ? 'player' : ph < eh ? 'enemy' : 'draw', reason: 'timeup' };
      events.push({ type: 'over', over: state.over });
    }
  }

  /** 撤退（その戦闘は敗北扱いで終了） */
  BL.retreat = function (state, side) {
    state.over = { winner: side === 'player' ? 'enemy' : 'player', reason: 'retreat' };
    return state.over;
  };

  // ---- 経験値・成長・進化 -------------------------------------------------
  BL.expNeeded = (level) => 60 + level * 20;
  /** 戦闘後の処理。結果リストを返し、ユニットのレベル等を更新する */
  BL.finalizeBattle = function (state) {
    const res = [];
    state.units.filter((u) => u.side === 'player').forEach((u) => {
      const r = { id: u.id, name: u.name, gained: 0, levelBefore: u.level, levelAfter: u.level, evolved: null, spGain: u.spGain, alive: u.alive };
      let gain = u.expGain + (state.over && state.over.winner === 'player' ? 20 : 5);
      if (state.over && state.over.reason === 'retreat') gain = Math.floor(gain / 2);
      r.gained = gain;
      u.exp += gain;
      while (u.exp >= BL.expNeeded(u.level) && u.level < 30) {
        u.exp -= BL.expNeeded(u.level); u.level++;
        if (u.isKnight) { u.str++; u.vit++; if (u.level % 2 === 0) { u.magStat++; u.spdStat++; } }
      }
      r.levelAfter = u.level;
      if (!u.isKnight) {
        const sp = BL.MONSTERS[u.species];
        const cand = (sp.evolve || []).filter((e) => e.level <= u.level);
        if (cand.length) { r.evolveOptions = cand.map((c) => c.to); r.evolved = cand[0].to; u.species = cand[0].to; }
      }
      BL.recalc(u);
      res.push(r);
    });
    return res;
  };
  BL.exportProfile = function (u) {
    const p = { level: u.level, exp: u.exp };
    if (u.isKnight) {
      p.str = u.str; p.magStat = u.magStat; p.vit = u.vit; p.spdStat = u.spdStat;
      p.weapons = u.weapons.map((w) => ({ sp: w.sp || 0, slots: w.slots.slice() }));
      p.pool = clone(u.pool);
    } else p.species = u.species;
    return p;
  };

  // ---- 武器スキルの習得・付け替え -----------------------------------------
  BL.learnable = function (u, wIdx) {
    const w = u.weapons[wIdx];
    const pool = u.pool[w.type] || [];
    return Object.keys(BL.SKILLS).filter((id) => BL.SKILLS[id].weapon === w.type && pool.indexOf(id) < 0 && BL.SKILLS[id].sp <= (w.sp || 0));
  };
  BL.learnSkill = function (u, wIdx, id) {
    const w = u.weapons[wIdx], s = BL.SKILLS[id];
    if (!s || s.weapon !== w.type) return false;
    u.pool[w.type] = u.pool[w.type] || [];
    if (u.pool[w.type].indexOf(id) >= 0 || (w.sp || 0) < s.sp) return false;
    w.sp -= s.sp; u.pool[w.type].push(id);
    return true;
  };
  /** スロットへセット（習得済み・同種武器のみ、スロット数制限あり）。skillId=null で外す */
  BL.setSlot = function (u, wIdx, slot, id) {
    const w = u.weapons[wIdx];
    const max = w.slotMax || 2;
    if (slot < 0 || slot >= max) return false;
    if (id === null) { w.slots.splice(slot, 1); return true; }
    const s = BL.SKILLS[id];
    if (!s || s.weapon !== w.type || (u.pool[w.type] || []).indexOf(id) < 0) return false;
    if (w.slots.indexOf(id) >= 0 && w.slots[slot] !== id) return false;
    if (slot > w.slots.length) slot = w.slots.length;
    w.slots[slot] = id;
    BL.recalc(u);
    return true;
  };

  if (typeof module !== 'undefined' && module.exports) module.exports = BL;
})(typeof window !== 'undefined' ? window : globalThis);
