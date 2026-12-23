/* 戦闘エンジン（DOM非依存・Nodeでテスト可能）。状態は JSON 化できる素のオブジェクト。 */
(function (g) {
  'use strict';
  const BL = (g.BL = g.BL || {});
  if (!BL.Data && typeof require === 'function') require('./data.js');
  const D = BL.Data;

  // ================= ヘクス（odd-r オフセット / 向き 0=東 1=北東 2=北西 3=西 4=南西 5=南東） =================
  const DIRS_EVEN = [[1, 0], [0, -1], [-1, -1], [-1, 0], [-1, 1], [0, 1]];
  const DIRS_ODD = [[1, 0], [1, -1], [0, -1], [-1, 0], [0, 1], [1, 1]];
  const key = (c, r) => c + ',' + r;
  const keyOf = (p) => p.col + ',' + p.row;
  function toCube(c, r) { const x = c - ((r - (r & 1)) >> 1); return { x, y: -x - r, z: r }; }
  function dist(a, b) {
    const A = toCube(a.col, a.row), B = toCube(b.col, b.row);
    return Math.max(Math.abs(A.x - B.x), Math.abs(A.y - B.y), Math.abs(A.z - B.z));
  }
  function neighbors(state, p) {
    const d = (p.row & 1) ? DIRS_ODD : DIRS_EVEN;
    const out = [];
    for (let i = 0; i < 6; i++) {
      const c = p.col + d[i][0], r = p.row + d[i][1];
      if (inMap(state.map, c, r)) out.push({ col: c, row: r, dir: i });
    }
    return out;
  }
  function inMap(map, c, r) { return c >= 0 && r >= 0 && c < map.w && r < map.h; }
  function pixel(p) { return { x: p.col + 0.5 * (p.row & 1), y: p.row * 0.8660254 }; }
  // a→b の方角（0..5）。隣接なら隣接方向と一致する。
  function dirTo(a, b) {
    const A = pixel(a), B = pixel(b);
    const ang = Math.atan2(-(B.y - A.y), B.x - A.x);
    return (((Math.round(ang / (Math.PI / 3))) % 6) + 6) % 6;
  }
  // 攻撃者が対象のどの面にいるか: 0=正面 1=斜め前 2=側面 3=背面
  function facingRel(target, from) {
    const d = (dirTo(target, from) - target.facing + 6) % 6;
    return d === 0 ? 0 : (d === 1 || d === 5) ? 1 : (d === 3 ? 3 : 2);
  }
  const FACING_HIT = [0, 0, 10, 20];
  const FACING_DMG = [1, 1, 1.1, 1.25];

  // ================= 乱数 =================
  function rand(state) {
    if (typeof state.fixedRoll === 'number') return state.fixedRoll;
    let t = (state.seed = (state.seed + 0x6D2B79F5) >>> 0);
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  }
  const rollPct = (state) => rand(state) * 100;

  // ================= ユニット生成 =================
  const statAt = (tpl, k, lv) => Math.round(tpl[k] + (tpl.g[k] || 0) * (lv - 1));
  function applyStats(u) {
    const tpl = u.kind === 'knight' ? D.Knight[u.tpl] : D.Monster[u.tpl];
    for (const k of ['atk', 'def', 'mag', 'spd']) u[k] = statAt(tpl, k, u.lv);
    u.maxHp = statAt(tpl, 'hp', u.lv);
    u.mov = tpl.mov;
    u.range = tpl.range.slice();
    u.el = tpl.el;
    u.name = tpl.name;
    u.glyph = tpl.glyph;
    u.abil = (tpl.abil || []).slice();
    if (u.kind === 'knight') { u.maxMp = statAt(tpl, 'mp', u.lv); u.spells = tpl.spells.slice(); u.cmd = tpl.cmd; u.cls = tpl.cls; u.lead = tpl.lead; }
    else u.cost = tpl.cost;
    return u;
  }
  function makeUnit(id, side, kind, tplId, lv, xp, leader) {
    const u = { id, side, kind, tpl: tplId, lv, xp: xp || 0, leader: leader || null, alive: true, status: {}, cd: {}, facing: side === 'P' ? 0 : 3,
      col: 0, row: 0, moved: false, acted: false, prevPos: null, gainXp: 0, kills: 0, dmgDealt: 0, startLv: lv, startTpl: tplId, startXp: xp || 0, retreated: false };
    applyStats(u);
    u.hp = u.maxHp;
    if (kind === 'knight') u.mp = u.maxMp;
    return u;
  }

  // 編成の検証（統率コスト）
  function partyCost(mons) { return mons.reduce((s, m) => s + D.Monster[m.id || m].cost, 0); }
  function validateParty(party) {
    const errs = [];
    if (!Array.isArray(party) || !party.length) errs.push('騎士がいません');
    const seen = new Set();
    (party || []).forEach((p) => {
      const k = D.Knight[p.kid];
      if (!k) { errs.push('不明な騎士'); return; }
      if (seen.has(p.kid)) errs.push(k.name + 'が重複しています');
      seen.add(p.kid);
      const cost = partyCost(p.mons || []);
      if (cost > k.lead) errs.push(k.name + 'の統率オーバー（' + cost + '/' + k.lead + '）');
      if ((p.mons || []).length > 4) errs.push(k.name + 'のモンスターは4体まで');
    });
    return errs;
  }

  // ================= 戦闘生成 =================
  function create(opts) {
    const map = D.Maps[opts.mapId];
    if (!map) throw new Error('unknown map');
    const diff = D.Difficulty[opts.difficulty || 'normal'];
    const state = {
      v: 1, mapId: map.id, map: { id: map.id, name: map.name, w: map.w, h: map.h, tiles: map.tiles.slice() },
      units: [], round: 0, maxRounds: opts.maxRounds || map.maxRounds, pending: { P: [], E: [] }, nextSide: 'P', actor: null,
      winner: null, endReason: '', log: [], seed: (opts.seed == null ? 12345 : opts.seed) >>> 0, difficulty: opts.difficulty || 'normal',
      auto: false, retreated: false, nextId: 1,
    };
    for (const side of ['P', 'E']) {
      const party = (side === 'P' ? opts.P : opts.E) || [];
      const lvShift = side === 'E' ? diff.enemyLv : 0;
      party.forEach((p) => {
        const klv = Math.max(1, p.lv + lvShift);
        const kid = state.nextId++;
        state.units.push(makeUnit(kid, side, 'knight', p.kid, klv, p.xp || 0, null));
        (p.mons || []).forEach((m) => {
          const mm = typeof m === 'string' ? { id: m } : m;
          const mlv = Math.max(1, (mm.lv || p.lv) + lvShift);
          state.units.push(makeUnit(state.nextId++, side, 'monster', mm.id, mlv, mm.xp || 0, kid));
        });
      });
    }
    deploy(state);
    return state;
  }

  function deploy(state) {
    const map = D.Maps[state.mapId];
    for (const side of ['P', 'E']) {
      const [c0, c1] = map.zone[side];
      const used = new Set();
      const mine = state.units.filter((u) => u.side === side);
      const midRow = Math.floor(state.map.h / 2);
      const anchorCol = side === 'P' ? c0 + 1 : c1 - 1;
      const okTile = (c, r, u) => {
        if (c < c0 || c > c1 || !inMap(state.map, c, r) || used.has(key(c, r))) return false;
        const t = D.Terrain[state.map.tiles[r * state.map.w + c]];
        if (u.abil.includes('flying')) return true;
        if (u.abil.includes('swim') && t.swimCost) return true;
        return t.cost < 99;
      };
      const knights = mine.filter((u) => u.kind === 'knight');
      knights.forEach((k, i) => {
        // 騎士は中央付近、2人目は上下にずらす
        const rows = [midRow, midRow - 2, midRow + 2, midRow - 1, midRow + 1];
        let placed = false;
        for (const r of rows.slice(i === 0 ? 0 : 1)) {
          for (const c of [anchorCol, anchorCol + (side === 'P' ? -1 : 1), anchorCol + (side === 'P' ? 1 : -1)]) {
            if (!placed && okTile(c, r, k)) { k.col = c; k.row = r; used.add(key(c, r)); placed = true; }
          }
        }
        if (!placed) placeNearest(k);
      });
      function placeNearest(u, around) {
        const center = around || { col: anchorCol, row: midRow };
        let best = null, bd = 1e9;
        for (let r = 0; r < state.map.h; r++) for (let c = c0; c <= c1; c++) {
          if (!okTile(c, r, u)) continue;
          const d = dist({ col: c, row: r }, center) + (side === 'P' ? (c0 + 3 - c) * 0.01 : 0);
          if (d < bd) { bd = d; best = { col: c, row: r }; }
        }
        if (!best) throw new Error('配置できる場所がありません');
        u.col = best.col; u.row = best.row; used.add(key(best.col, best.row));
      }
      mine.filter((u) => u.kind === 'monster').forEach((m) => {
        const lead = state.units.find((u) => u.id === m.leader);
        // 騎士のやや前方に配置
        const front = { col: lead.col + (side === 'P' ? 1 : -1), row: lead.row };
        placeNearest(m, front);
      });
    }
    state.units.forEach((u) => { u.facing = u.side === 'P' ? 0 : 3; });
  }

  // ================= 参照系 =================
  const getUnit = (state, id) => state.units.find((u) => u.id === id);
  const aliveUnits = (state) => state.units.filter((u) => u.alive);
  const unitAt = (state, c, r) => state.units.find((u) => u.alive && u.col === c && u.row === r);
  const terrainAt = (state, c, r) => D.Terrain[state.map.tiles[r * state.map.w + c]];
  const other = (s) => (s === 'P' ? 'E' : 'P');
  const hasAbil = (u, a) => u.abil.includes(a);

  function knightOf(state, u) { return u.kind === 'knight' ? u : getUnit(state, u.leader); }
  // 指揮範囲内か（騎士自身は常に範囲内）
  function inCommand(state, u, pos) {
    if (u.kind === 'knight') return true;
    const k = getUnit(state, u.leader);
    if (!k || !k.alive) return false;
    return dist(pos || u, k) <= k.cmd;
  }
  const CMD_BONUS = 1.15;
  // 有効ステータス
  function eff(state, u, pos) {
    const inCmd = inCommand(state, u, pos);
    const b = u.kind === 'monster' && inCmd ? CMD_BONUS : 1;
    const au = u.status.atkUp ? 1.25 : 1;
    let df = u.def * b;
    if (u.status.defUp) df *= 1.25;
    if (u.status.defDown) df *= 0.75;
    let mov = u.mov;
    if (u.kind === 'monster' && !inCmd) mov = Math.max(1, mov - 1);
    return { atk: u.atk * b * au, mag: u.mag * b * au, def: df, spd: u.spd, mov, inCmd,
      acc: u.kind === 'monster' ? (inCmd ? 5 : -10) : 0 };
  }
  // 地形による補正
  function terrainBonus(state, u, pos) {
    const p = pos || u;
    const t = terrainAt(state, p.col, p.row);
    if (hasAbil(u, 'flying')) return { def: 0, eva: 10, h: Math.max(1, t.h + 1), name: t.name };
    let def = t.def, eva = t.eva;
    if (hasAbil(u, 'swim') && t.swimCost) { def += 10; eva += 15; }
    return { def, eva, h: t.h, name: t.name };
  }
  function moveCostOf(u, t) {
    if (hasAbil(u, 'flying')) return t.flyCost;
    if (hasAbil(u, 'swim') && t.swimCost) return t.swimCost;
    return t.cost;
  }
  function canStandOn(u, t) { return moveCostOf(u, t) < 99; }
  function inEnemyZoc(state, u, p) {
    return neighbors(state, p).some((n) => { const o = unitAt(state, n.col, n.row); return o && o.side !== u.side; });
  }

  // 移動可能範囲（ダイクストラ）。戻り値: Map key -> {col,row,cost,prev}
  function reach(state, u) {
    const res = new Map();
    const startK = keyOf(u);
    const mov = u.status.paralyze ? 0 : eff(state, u).mov;
    res.set(startK, { col: u.col, row: u.row, cost: 0, prev: null });
    const open = [{ col: u.col, row: u.row, cost: 0 }];
    while (open.length) {
      open.sort((a, b) => a.cost - b.cost);
      const cur = open.shift();
      if (cur.cost > res.get(keyOf(cur)).cost) continue;
      // ZOC: 敵に隣接したマスに入ったらそこで停止（出発マスは除く）
      if (keyOf(cur) !== startK && inEnemyZoc(state, u, cur)) continue;
      for (const n of neighbors(state, cur)) {
        const t = terrainAt(state, n.col, n.row);
        const c = moveCostOf(u, t);
        if (c >= 99) continue;
        const occ = unitAt(state, n.col, n.row);
        if (occ && occ.side !== u.side) continue; // 敵は通れない
        const nc = cur.cost + c;
        if (nc > mov) continue;
        const k = key(n.col, n.row);
        if (!res.has(k) || res.get(k).cost > nc) {
          res.set(k, { col: n.col, row: n.row, cost: nc, prev: keyOf(cur) });
          open.push({ col: n.col, row: n.row, cost: nc });
        }
      }
    }
    return res;
  }
  // 実際に止まれるマス
  function destinations(state, u) {
    const r = reach(state, u);
    const out = [];
    r.forEach((v, k) => {
      const occ = unitAt(state, v.col, v.row);
      if (!occ || occ === u) out.push(Object.assign({ key: k }, v));
    });
    return out;
  }
  function pathTo(reachMap, destKey) {
    const path = [];
    let k = destKey;
    while (k) { const n = reachMap.get(k); if (!n) return []; path.unshift({ col: n.col, row: n.row }); k = n.prev; }
    return path;
  }

  // ================= 範囲 =================
  function tilesInRange(state, from, min, max) {
    const out = [];
    for (let r = 0; r < state.map.h; r++) for (let c = 0; c < state.map.w; c++) {
      const d = dist(from, { col: c, row: r });
      if (d >= min && d <= max) out.push({ col: c, row: r });
    }
    return out;
  }
  function areaTiles(state, shape, center) {
    if (shape === 'single') return [{ col: center.col, row: center.row }];
    if (shape === 'burst') return [{ col: center.col, row: center.row }].concat(neighbors(state, center).map((n) => ({ col: n.col, row: n.row })));
    if (shape === 'blast') return tilesInRange(state, center, 0, 2);
    return [];
  }
  const SHAPE_NAME = { single: '単体', burst: '周囲1マス', blast: '半径2マス' };

  // 通常攻撃の射程内の敵
  function attackTargets(state, u, from) {
    const p = from || u;
    return state.units.filter((t) => t.alive && t.side !== u.side && dist(p, t) >= u.range[0] && dist(p, t) <= u.range[1]);
  }

  // ================= 命中・ダメージ =================
  const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
  /**
   * 1回の打撃の計算。o: {from, kind:'phys'|'magic', power, element, counter}
   * 戻り値: {hit, crit, dmg, dmgCrit, el, rel, dist, terr}
   */
  function calcStrike(state, a, t, o) {
    const from = o.from || a;
    const ea = eff(state, a, from), et = eff(state, t);
    const d = dist(from, t);
    const magic = o.kind === 'magic';
    const tb = terrainBonus(state, t);
    const ab = terrainBonus(state, a, from);
    const rel = magic ? 0 : facingRel(t, from);
    const elm = D.elementMult(o.element || a.el, t.el);
    let base = (magic ? ea.mag : ea.atk) * o.power - et.def * (magic ? 0.35 : 0.5);
    let mult = elm * (1 - tb.def / 100) * FACING_DMG[rel];
    mult *= 1 + 0.05 * clamp(ab.h - tb.h, -2, 2);
    if (!magic && a.range[0] >= 2) mult *= Math.max(0.6, 1 - 0.1 * (d - a.range[0])); // 遠距離の距離減衰
    const dmg = Math.max(1, Math.floor(base * mult));
    let hit, crit;
    if (t.status.paralyze) hit = 100;
    else if (magic) hit = clamp(95 - (tb.eva + 0) * 0.5 + (ea.spd - et.spd), 20, 100);
    else hit = clamp(85 + (ea.spd - et.spd) * 2 + ea.acc - tb.eva + FACING_HIT[rel], 15, 100);
    if (magic) crit = 0;
    else crit = clamp(5 + (ea.spd - et.spd) * 1.5 + (rel === 3 ? 15 : 0), 3, 40);
    hit = Math.round(hit); crit = Math.round(crit);
    return { hit, crit, dmg, dmgCrit: Math.floor(dmg * 1.5), el: elm, rel, dist: d, terr: tb };
  }

  // 通常攻撃のプレビュー（反撃の有無・予測を含む）
  function previewAttack(state, a, t, from) {
    const p = from || a;
    const s = calcStrike(state, a, t, { from: p, kind: 'phys', power: 1, element: a.el });
    const d = s.dist;
    const canCounter = !t.status.paralyze && d >= t.range[0] && d <= t.range[1];
    let counter = null;
    if (canCounter) {
      const c = calcStrike(state, t, a, { from: t, kind: 'phys', power: 0.75, element: t.el });
      counter = { hit: c.hit, crit: c.crit, dmg: c.dmg, dmgCrit: c.dmgCrit, el: c.el };
    }
    return Object.assign(s, { counter, canCounter, kill: s.dmg >= t.hp, killCrit: s.dmgCrit >= t.hp });
  }

  // 魔法／能力の定義を統一的に取得
  function skillDef(id) { return D.Spell[id] || D.Ability[id]; }
  function skillsOf(u) {
    const list = [];
    if (u.kind === 'knight') u.spells.forEach((id) => list.push({ id, type: 'spell', def: D.Spell[id] }));
    u.abil.forEach((id) => { if (D.Ability[id].active) list.push({ id, type: 'ability', def: D.Ability[id] }); });
    return list;
  }
  function skillUsable(state, u, sk) {
    if (u.status.paralyze) return { ok: false, why: '麻痺中' };
    if (sk.type === 'spell') { if (u.mp < sk.def.mp) return { ok: false, why: 'MP不足' }; return { ok: true }; }
    if (!inCommand(state, u)) return { ok: false, why: '指揮範囲外' };
    if ((u.cd[sk.id] || 0) > 0) return { ok: false, why: 'あと' + u.cd[sk.id] + '手番' };
    return { ok: true };
  }
  // スキルの対象にできるマス
  function skillTargetTiles(state, u, sk, from) {
    const p = from || u;
    const def = sk.def;
    if (def.target === 'self') return [{ col: p.col, row: p.row }];
    const tiles = tilesInRange(state, p, def.range[0], def.range[1]);
    return tiles.filter((t) => skillAffected(state, u, sk, t).length > 0);
  }
  // 範囲に含まれる効果対象のユニット
  function skillAffected(state, u, sk, center) {
    const def = sk.def;
    const area = areaTiles(state, def.target === 'self' ? 'single' : def.shape, center);
    const set = new Set(area.map(keyOf));
    return state.units.filter((t) => {
      if (!t.alive || !set.has(keyOf(t))) return false;
      if (def.target === 'self') return t === u;
      if (def.target === 'ally') return t.side === u.side;
      return t.side !== u.side;
    });
  }
  // スキル効果の予測
  function previewSkill(state, u, sk, center, from) {
    const def = sk.def;
    const p = from || u;
    const aff = skillAffected(state, u, sk, center);
    return aff.map((t) => {
      if (def.kind === 'damage') {
        const el = sk.type === 'ability' ? u.el : def.element;
        const s = calcStrike(state, u, t, { from: p, kind: 'magic', power: def.power, element: el });
        return { unit: t, kind: 'damage', hit: s.hit, dmg: s.dmg, el: s.el, kill: s.dmg >= t.hp, status: def.status, chance: def.chance };
      }
      if (def.kind === 'heal') {
        const amt = healAmount(state, u, def);
        return { unit: t, kind: 'heal', amount: Math.min(amt, t.maxHp - t.hp), hit: 100 };
      }
      return { unit: t, kind: 'buff', status: def.status, hit: 100 };
    });
  }
  const healAmount = (state, u, def) => Math.floor(eff(state, u).mag * def.power + 8);

  // ================= イベント／ログ =================
  function say(state, evs, text, cls) { state.log.push(text); if (state.log.length > 400) state.log.shift(); evs.push({ t: 'log', text, cls }); }
  const nm = (u) => (u.side === 'P' ? '' : '敵') + u.name;

  // ================= 行動 =================
  function check(cond, msg) { if (!cond) return { error: msg }; return null; }
  function currentActor(state) { return state.actor == null ? null : getUnit(state, state.actor); }

  function move(state, u, destKey) {
    let e = check(!state.winner, '戦闘は終了しています') || check(state.actor === u.id, '今は行動できません') ||
      check(!u.moved && !u.acted, 'すでに移動しています');
    if (e) return e;
    const r = reach(state, u);
    const node = r.get(destKey);
    if (!node) return { error: '移動できない場所です' };
    const occ = unitAt(state, node.col, node.row);
    if (occ && occ !== u) return { error: '他のユニットがいます' };
    const path = pathTo(r, destKey);
    const evs = [];
    if (path.length > 1) {
      u.prevPos = { col: u.col, row: u.row, facing: u.facing };
      const last = path[path.length - 1], before = path[path.length - 2];
      u.col = last.col; u.row = last.row; u.facing = dirTo(before, last); u.moved = true;
      evs.push({ t: 'move', id: u.id, path, facing: u.facing });
      say(state, evs, nm(u) + 'が移動した（' + terrainAt(state, u.col, u.row).name + '）');
    }
    return { events: evs };
  }
  function undoMove(state, u) {
    if (state.actor !== u.id || !u.moved || u.acted || !u.prevPos) return { error: '取り消せません' };
    const evs = [{ t: 'move', id: u.id, path: [{ col: u.col, row: u.row }, { col: u.prevPos.col, row: u.prevPos.row }], facing: u.prevPos.facing }];
    u.col = u.prevPos.col; u.row = u.prevPos.row; u.facing = u.prevPos.facing; u.moved = false; u.prevPos = null;
    return { events: evs };
  }

  function gainXp(state, u, amt) { u.gainXp += amt; }

  function applyDamage(state, evs, src, t, dmg, opts) {
    opts = opts || {};
    t.hp = Math.max(0, t.hp - dmg);
    if (src) src.dmgDealt += dmg;
    evs.push({ t: 'dmg', id: t.id, amount: dmg, hp: t.hp, crit: !!opts.crit, el: opts.el });
    if (t.hp <= 0) kill(state, evs, src, t);
  }
  function kill(state, evs, src, t) {
    t.alive = false; t.hp = 0;
    evs.push({ t: 'die', id: t.id });
    say(state, evs, nm(t) + 'を撃破！', 'kill');
    if (src && src.side !== t.side) { src.kills++; gainXp(state, src, 20 + t.lv * 3); }
    if (t.kind === 'knight') {
      const followers = state.units.filter((m) => m.alive && m.leader === t.id);
      if (followers.length) {
        followers.forEach((m) => { m.alive = false; m.retreated = true; evs.push({ t: 'die', id: m.id, retreat: true }); });
        say(state, evs, nm(t) + 'が倒れ、配下のモンスター' + followers.length + '体が撤退した', 'kill');
      }
    }
    judge(state, evs);
  }
  function addStatus(state, evs, t, st, turns) {
    t.status[st] = Math.max(t.status[st] || 0, turns);
    evs.push({ t: 'status', id: t.id, status: st, turns: t.status[st] });
    say(state, evs, nm(t) + 'は' + D.Status[st].name + 'になった（' + t.status[st] + '手番）');
  }

  // 通常攻撃
  function attack(state, a, t) {
    let e = check(!state.winner, '戦闘は終了しています') || check(state.actor === a.id, '今は行動できません') ||
      check(!a.acted, 'すでに行動済みです') || check(!a.status.paralyze, '麻痺しています') ||
      check(t && t.alive && t.side !== a.side, '攻撃できない相手です');
    if (e) return e;
    const d = dist(a, t);
    if (d < a.range[0] || d > a.range[1]) return { error: '射程外です' };
    const evs = [];
    a.acted = true; a.prevPos = null;
    a.facing = dirTo(a, t);
    evs.push({ t: 'act', id: a.id, name: '攻撃', target: { col: t.col, row: t.row } });
    strike(state, evs, a, t, 1, false);
    // 反撃
    if (t.alive && a.alive && !t.status.paralyze && d >= t.range[0] && d <= t.range[1]) {
      t.facing = dirTo(t, a);
      strike(state, evs, t, a, 0.75, true);
    }
    if (a.alive || !state.winner) afterAction(state, evs, a);
    return { events: evs };
  }
  function strike(state, evs, a, t, power, isCounter) {
    const s = calcStrike(state, a, t, { kind: 'phys', power, element: a.el });
    const hit = rollPct(state) < s.hit;
    const label = (isCounter ? '【反撃】' : '') + nm(a) + 'の攻撃 → ' + nm(t);
    if (!hit) {
      evs.push({ t: 'miss', id: t.id });
      say(state, evs, label + '：外れた');
      gainXp(state, a, 2);
      return;
    }
    const crit = rollPct(state) < s.crit;
    const dmg = crit ? s.dmgCrit : s.dmg;
    gainXp(state, a, 8 + 2 * Math.max(0, t.lv - a.lv));
    say(state, evs, label + '：' + dmg + 'ダメージ' + (crit ? '（クリティカル！）' : '') + (s.el > 1 ? '［属性有利］' : s.el < 1 ? '［属性不利］' : '') + (s.rel === 3 ? '［背面］' : s.rel === 2 ? '［側面］' : ''), crit ? 'crit' : '');
    applyDamage(state, evs, a, t, dmg, { crit, el: s.el });
    if (t.alive) {
      if (hasAbil(a, 'poison_touch') && rollPct(state) < 60) addStatus(state, evs, t, 'poison', 3);
      if (hasAbil(a, 'para_touch') && rollPct(state) < 25) addStatus(state, evs, t, 'paralyze', 1);
    }
  }

  // 魔法・特殊能力
  function useSkill(state, u, skId, center) {
    const sk = skillsOf(u).find((s) => s.id === skId);
    let e = check(!state.winner, '戦闘は終了しています') || check(state.actor === u.id, '今は行動できません') ||
      check(!u.acted, 'すでに行動済みです') || check(sk, '使えない技です');
    if (e) return e;
    const us = skillUsable(state, u, sk);
    if (!us.ok) return { error: us.why };
    const def = sk.def;
    if (def.target === 'self') center = { col: u.col, row: u.row };
    if (!center) return { error: '対象がありません' };
    const dd = dist(u, center);
    if (dd < def.range[0] || dd > def.range[1]) return { error: '射程外です' };
    const aff = skillAffected(state, u, sk, center);
    if (!aff.length) return { error: '効果対象がいません' };
    const evs = [];
    u.acted = true; u.prevPos = null;
    if (!(center.col === u.col && center.row === u.row)) u.facing = dirTo(u, center);
    if (sk.type === 'spell') u.mp -= def.mp; else u.cd[sk.id] = def.cd;
    evs.push({ t: 'act', id: u.id, name: def.name, target: { col: center.col, row: center.row }, area: areaTiles(state, def.target === 'self' ? 'single' : def.shape, center), el: def.element || u.el });
    say(state, evs, nm(u) + 'の「' + def.name + '」！', 'skill');
    for (const t of aff) {
      if (!u.alive && !t.alive) continue;
      if (def.kind === 'damage') {
        const el = sk.type === 'ability' ? u.el : def.element;
        const s = calcStrike(state, u, t, { kind: 'magic', power: def.power, element: el });
        if (rollPct(state) >= s.hit) { evs.push({ t: 'miss', id: t.id }); say(state, evs, '  ' + nm(t) + 'には当たらなかった'); gainXp(state, u, 2); continue; }
        gainXp(state, u, 8 + 2 * Math.max(0, t.lv - u.lv));
        say(state, evs, '  ' + nm(t) + 'に' + s.dmg + 'ダメージ' + (s.el > 1 ? '［属性有利］' : s.el < 1 ? '［属性不利］' : ''));
        applyDamage(state, evs, u, t, s.dmg, { el: s.el });
        if (t.alive && def.status) {
          if (rollPct(state) < (def.chance == null ? 100 : def.chance)) for (const st in def.status) addStatus(state, evs, t, st, def.status[st]);
        }
      } else if (def.kind === 'heal') {
        const amt = Math.min(healAmount(state, u, def), t.maxHp - t.hp);
        t.hp += amt; gainXp(state, u, 8 + Math.floor(amt / 5));
        evs.push({ t: 'heal', id: t.id, amount: amt, hp: t.hp });
        say(state, evs, '  ' + nm(t) + 'のHPが' + amt + '回復');
      } else if (def.kind === 'buff') {
        gainXp(state, u, 6);
        for (const st in def.status) addStatus(state, evs, t, st, def.status[st]);
      }
    }
    afterAction(state, evs, u);
    return { events: evs };
  }

  function wait(state, u, facing) {
    let e = check(!state.winner, '戦闘は終了しています') || check(state.actor === u.id, '今は行動できません');
    if (e) return e;
    const evs = [];
    if (facing != null) { u.facing = ((facing % 6) + 6) % 6; evs.push({ t: 'face', id: u.id, facing: u.facing }); }
    if (!u.acted) { u.acted = true; u.prevPos = null; say(state, evs, nm(u) + 'は待機した'); }
    afterAction(state, evs, u);
    return { events: evs };
  }

  function afterAction(state, evs, u) {
    if (state.winner) { evs.push({ t: 'end', winner: state.winner }); return; }
    endTurn(state, evs, u);
  }

  // ================= 手番管理 =================
  function sortedIds(state, side) {
    return state.units.filter((u) => u.alive && u.side === side)
      .sort((a, b) => (b.spd - a.spd) || ((a.kind === 'knight' ? 0 : 1) - (b.kind === 'knight' ? 0 : 1)) || (a.id - b.id)).map((u) => u.id);
  }
  function newRound(state) {
    state.round++;
    state.pending = { P: sortedIds(state, 'P'), E: sortedIds(state, 'E') };
    const top = (s) => { const id = state.pending[s][0]; return id ? getUnit(state, id).spd : -1; };
    state.nextSide = top('P') >= top('E') ? 'P' : 'E';
  }
  function endTurn(state, evs, u) {
    // 手番終了処理：状態異常・クールダウンの経過
    for (const st of Object.keys(u.status)) { u.status[st]--; if (u.status[st] <= 0) { delete u.status[st]; evs.push({ t: 'status', id: u.id, status: st, turns: 0 }); } }
    for (const k of Object.keys(u.cd)) if (u.cd[k] > 0) u.cd[k]--;
    state.actor = null;
    nextActor(state, evs);
  }
  function nextActor(state, evs) {
    let guard = 0;
    while (!state.winner && guard++ < 500) {
      if (!state.pending.P.length && !state.pending.E.length) {
        if (state.round >= state.maxRounds) { timeUp(state, evs); break; }
        newRound(state);
        evs.push({ t: 'round', round: state.round });
        say(state, evs, '── ラウンド ' + state.round + ' ──', 'round');
      }
      let side = state.nextSide;
      if (!state.pending[side].length) side = other(side);
      const id = state.pending[side].shift();
      const u = getUnit(state, id);
      if (!u || !u.alive) continue;
      state.nextSide = other(side);
      state.actor = u.id; u.moved = false; u.acted = false; u.prevPos = null;
      evs.push({ t: 'turn', id: u.id });
      startTurn(state, evs, u);
      if (state.winner) break;
      if (!u.alive) continue;
      if (u.status.paralyze) {
        say(state, evs, nm(u) + 'は麻痺していて動けない！');
        u.acted = true;
        for (const st of Object.keys(u.status)) { u.status[st]--; if (u.status[st] <= 0) { delete u.status[st]; evs.push({ t: 'status', id: u.id, status: st, turns: 0 }); } }
        for (const k of Object.keys(u.cd)) if (u.cd[k] > 0) u.cd[k]--;
        state.actor = null;
        continue;
      }
      if (u.alive) return;
    }
    if (state.winner) evs.push({ t: 'end', winner: state.winner });
  }
  function startTurn(state, evs, u) {
    if (u.status.poison) {
      const d = Math.max(1, Math.ceil(u.maxHp * 0.08));
      say(state, evs, nm(u) + 'は毒で' + d + 'ダメージ');
      applyDamage(state, evs, null, u, d);
    }
    if (u.alive && hasAbil(u, 'regen') && u.hp < u.maxHp) {
      const h = Math.min(u.maxHp - u.hp, Math.max(1, Math.ceil(u.maxHp * 0.1)));
      u.hp += h; evs.push({ t: 'heal', id: u.id, amount: h, hp: u.hp });
      say(state, evs, nm(u) + 'は再生して' + h + '回復');
    }
    if (!u.alive && !state.winner) state.actor = null;
  }
  function start(state) {
    const evs = [];
    state.round = 0;
    nextActor(state, evs);
    return evs;
  }

  // 次に動くユニットの列（先頭=現在の行動者）
  function previewQueue(state, n) {
    const out = [];
    const act = currentActor(state);
    if (act) out.push({ id: act.id, round: state.round });
    const pend = { P: state.pending.P.filter((id) => getUnit(state, id).alive), E: state.pending.E.filter((id) => getUnit(state, id).alive) };
    let ns = state.nextSide, round = state.round;
    let guard = 0;
    while (out.length < n && guard++ < 200) {
      if (!pend.P.length && !pend.E.length) {
        round++;
        pend.P = sortedIds(state, 'P'); pend.E = sortedIds(state, 'E');
        const top = (s) => (pend[s][0] ? getUnit(state, pend[s][0]).spd : -1);
        ns = top('P') >= top('E') ? 'P' : 'E';
        if (!pend.P.length && !pend.E.length) break;
      }
      let side = ns;
      if (!pend[side].length) side = other(side);
      out.push({ id: pend[side].shift(), round });
      ns = other(side);
    }
    return out;
  }

  // ================= 勝敗 =================
  const knightsAlive = (state, side) => state.units.filter((u) => u.alive && u.kind === 'knight' && u.side === side);
  function judge(state, evs) {
    if (state.winner) return;
    const p = knightsAlive(state, 'P').length, e = knightsAlive(state, 'E').length;
    if (!p || !e) {
      state.winner = e ? 'E' : 'P';
      state.endReason = state.winner === 'P' ? '敵の騎士を全滅させた' : '自軍の騎士が全滅した';
      say(state, evs, state.winner === 'P' ? '★ 勝利！ 敵の騎士を全滅させた' : '✕ 敗北… 自軍の騎士が全滅した', 'end');
    }
  }
  function sideScore(state, side) {
    let s = 0;
    state.units.filter((u) => u.side === side).forEach((u) => { if (u.alive) s += u.kind === 'knight' ? u.hp / u.maxHp * 10 : u.hp / u.maxHp; });
    return s;
  }
  function timeUp(state, evs) {
    const p = sideScore(state, 'P'), e = sideScore(state, 'E');
    state.winner = p > e ? 'P' : p < e ? 'E' : 'draw';
    state.endReason = state.maxRounds + 'ラウンド経過：残存戦力で判定';
    say(state, evs, '時間切れ（' + state.maxRounds + 'ラウンド）。残存戦力で判定 → ' + (state.winner === 'P' ? '自軍の勝利' : state.winner === 'E' ? '敵軍の勝利' : '引き分け'), 'end');
  }
  function retreat(state) {
    if (state.winner) return { error: '戦闘は終了しています' };
    const evs = [];
    state.winner = 'E'; state.retreated = true; state.endReason = '撤退した';
    say(state, evs, '自軍は撤退した…', 'end');
    evs.push({ t: 'end', winner: 'E', retreat: true });
    return { events: evs };
  }

  // ================= 戦闘結果（経験値・レベルアップ・進化） =================
  // 自軍ユニットの成長を計算して返す（state は変更しない）
  function computeResults(state) {
    const results = [];
    const won = state.winner === 'P';
    state.units.filter((u) => u.side === 'P').forEach((u) => {
      let xp = u.startXp + u.gainXp + (won && u.alive ? 30 : 0);
      const gained = u.gainXp + (won && u.alive ? 30 : 0);
      let lv = u.startLv, tpl = u.startTpl;
      while (xp >= D.expNeed(lv) && lv < 30) { xp -= D.expNeed(lv); lv++; }
      let evolved = null;
      if (u.kind === 'monster') {
        const opts = (D.Monster[tpl].evolve || []).filter((ev) => lv >= ev.lv);
        // 条件つきの分岐を優先、なければ最初の進化先
        const pick = opts.find((ev) => ev.kills && u.kills >= ev.kills) || opts.find((ev) => !ev.kills);
        if (pick) { evolved = pick.to; tpl = pick.to; }
      }
      const before = makeUnit(0, 'P', u.kind, u.startTpl, u.startLv, 0, null);
      const after = makeUnit(0, 'P', u.kind, tpl, lv, xp, null);
      results.push({ id: u.id, kind: u.kind, name: before.name, newName: after.name, alive: u.alive, gained, startLv: u.startLv, lv, xp, tpl, evolved, kills: u.kills,
        dmg: u.dmgDealt, leader: u.leader, statsBefore: { hp: before.maxHp, atk: before.atk, def: before.def, mag: before.mag, spd: before.spd },
        statsAfter: { hp: after.maxHp, atk: after.atk, def: after.def, mag: after.mag, spd: after.spd } });
    });
    return results;
  }

  BL.Engine = {
    key, keyOf, dist, neighbors, dirTo, facingRel, pixel, toCube, inMap, rand, create, start, makeUnit, applyStats, validateParty, partyCost,
    getUnit, aliveUnits, unitAt, terrainAt, knightOf, inCommand, eff, terrainBonus, moveCostOf, canStandOn, inEnemyZoc, reach, destinations, pathTo,
    tilesInRange, areaTiles, attackTargets, calcStrike, previewAttack, skillsOf, skillUsable, skillTargetTiles, skillAffected, previewSkill, skillDef,
    healAmount, move, undoMove, attack, useSkill, wait, retreat, previewQueue, currentActor, computeResults, knightsAlive, sideScore, nextActor, other,
    SHAPE_NAME, CMD_BONUS, FACING_HIT, FACING_DMG,
  };
  if (typeof module !== 'undefined' && module.exports) module.exports = BL;
})(typeof globalThis !== 'undefined' ? globalThis : window);
