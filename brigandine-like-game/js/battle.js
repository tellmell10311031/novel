/* 戦術戦闘（ヴァンダルハーツ2式デュアルターン）。DOM非依存。 */
(function (g) {
  'use strict';
  const BG = (g.BG = g.BG || {});
  const COLS = 9, ROWS = 7, MAX_ROUND = 12;
  BG.BATTLE_COLS = COLS; BG.BATTLE_ROWS = ROWS; BG.BATTLE_MAX_ROUND = MAX_ROUND;

  /* 乱数（mulberry32）。o.rs に状態を持つオブジェクトを渡す */
  function rnd(o) {
    o.rs = (o.rs + 0x6d2b79f5) >>> 0;
    let t = o.rs;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  }
  BG.rnd = rnd;

  const dist = (a, b) => Math.abs(a.x - b.x) + Math.abs(a.y - b.y);
  const terr = (b, x, y) => BG.TERRAIN[b.terrain[y][x]];
  const alive = (b, side) => b.units.filter((u) => !u.dead && (side === undefined || u.side === side));
  const unitAt = (b, x, y) => b.units.find((u) => !u.dead && u.x === x && u.y === y);
  const byId = (b, id) => b.units.find((u) => u.uid === id);
  BG.battleUnit = byId;

  function log(b, msg) { b.log.push(msg); }
  function fx(b, u, text, kind) { b.fx.push({ uid: u.uid, text, kind: kind || 'dmg' }); }

  /* ---------- 生成 ---------- */
  function genTerrain(b) {
    const t = [];
    for (let y = 0; y < ROWS; y++) {
      const row = [];
      for (let x = 0; x < COLS; x++) {
        const r = rnd(b);
        let k = 'plain';
        if (r < 0.12) k = 'forest';
        else if (r < 0.19) k = 'mountain';
        else if (r < 0.26) k = 'water';
        if (x <= 1 || x >= COLS - 2) k = r < 0.1 ? 'forest' : 'plain';
        row.push(k);
      }
      t.push(row);
    }
    if (b.castleBattle) {
      for (let y = 0; y < ROWS; y++) {
        if (y < 2 || y > 4) t[y][5] = 'wall';
        else t[y][5] = 'plain';
      }
    }
    return t;
  }

  function placeSide(b, units, side) {
    const knights = units.filter((u) => u.kind === 'knight');
    const mons = units.filter((u) => u.kind !== 'knight');
    const order = [3, 2, 4, 1, 5, 0, 6];
    const colA = side === 0 ? [0, 1] : [COLS - 1, COLS - 2];
    const cells = [];
    const kCells = order.map((y) => ({ x: colA[0], y }));
    const mCells = order.map((y) => ({ x: colA[1], y }));
    knights.forEach((u, i) => { const c = kCells.shift(); u.x = c.x; u.y = c.y; });
    const rest = mCells.concat(kCells);
    mons.forEach((u) => { const c = rest.shift(); u.x = c.x; u.y = c.y; });
    return cells;
  }

  /* spec: {seed, castleBattle, attackers:[unitSpec], defenders:[unitSpec], controllers:[..]} */
  BG.createBattle = function (spec) {
    const b = {
      rs: spec.seed >>> 0, cols: COLS, rows: ROWS, round: 0, maxRound: MAX_ROUND,
      castleBattle: spec.castleBattle !== false, units: [], log: [], fx: [],
      lists: [[], []], lastSide: -1, cur: null, finished: null,
      controllers: spec.controllers || ['ai', 'ai'], hadKnights: [false, false],
      meta: spec.meta || {}, uidSeq: 0,
    };
    b.terrain = genTerrain(b);
    [spec.attackers, spec.defenders].forEach((arr, side) => {
      const us = arr.map((s) => Object.assign({}, s, {
        uid: 'u' + ++b.uidSeq, side, dead: false, done: false, moved: false,
        st: { poison: 0, stun: 0, atkUp: 0, defUp: 0 }, xp: 0, kills: 0, dmgDealt: 0, x: 0, y: 0,
        mp: s.mp || 0, maxMp: s.maxMp || 0, skills: s.skills || [], ab: s.ab || [],
      }));
      placeSide(b, us, side);
      us.forEach((u) => b.units.push(u));
      b.hadKnights[side] = us.some((u) => u.kind === 'knight');
    });
    log(b, '戦闘開始！');
    newRound(b);
    advance(b);
    return b;
  };

  function sortBySpd(list) {
    return list.slice().sort((a, c) => c.spd - a.spd || (a.uid < c.uid ? -1 : 1));
  }
  function newRound(b) {
    b.round++;
    b.units.forEach((u) => { u.done = false; u.moved = false; });
    b.lists = [0, 1].map((s) => sortBySpd(alive(b, s)).map((u) => u.uid));
    b.lastSide = -1;
    log(b, `── 第${b.round}ラウンド ──`);
  }
  function pickSide(b, lists, lastSide) {
    const a = lists[0].length, d = lists[1].length;
    if (!a) return 1;
    if (!d) return 0;
    if (lastSide === -1) {
      const sa = byId(b, lists[0][0]).spd, sd = byId(b, lists[1][0]).spd;
      return sd > sa ? 1 : 0;
    }
    return 1 - lastSide;
  }
  /* 次に行動する順番（表示用）。先頭が現在行動中のユニット */
  BG.peekOrder = function (b, n) {
    if (b.finished) return [];
    const out = [];
    if (b.cur) out.push(b.cur);
    const lists = b.lists.map((l) => l.filter((id) => !byId(b, id).dead));
    let last = b.cur ? byId(b, b.cur).side : b.lastSide;
    while (out.length < n && (lists[0].length || lists[1].length)) {
      const s = pickSide(b, lists, last);
      out.push(lists[s].shift());
      last = s;
    }
    return out;
  };

  function advance(b) {
    let guard = 0;
    while (!b.finished && guard++ < 500) {
      b.lists = b.lists.map((l) => l.filter((id) => !byId(b, id).dead));
      if (!b.lists[0].length && !b.lists[1].length) {
        if (b.round >= b.maxRound) { finish(b, 1, 'timeout'); return; }
        newRound(b);
        continue;
      }
      const side = pickSide(b, b.lists, b.lastSide);
      b.lastSide = side;
      const u = byId(b, b.lists[side].shift());
      b.cur = u.uid;
      if (u.st.poison > 0) {
        u.st.poison--;
        log(b, `${u.name}は毒で3のダメージ`);
        fx(b, u, '-3', 'poison');
        u.hp -= 3;
        if (u.hp <= 0) { kill(b, null, u); if (checkEnd(b)) return; continue; }
      }
      if (u.st.stun > 0) {
        u.st.stun--;
        log(b, `${u.name}は麻痺して動けない`);
        fx(b, u, '麻痺', 'status');
        tickBuffs(u);
        u.done = true;
        continue;
      }
      return;
    }
  }
  function tickBuffs(u) {
    if (u.st.atkUp > 0) u.st.atkUp--;
    if (u.st.defUp > 0) u.st.defUp--;
  }
  function finish(b, winner, reason) {
    b.finished = { winner, reason };
    b.cur = null;
    const names = { annihilation: '敵全滅', knights: '敵騎士全滅', timeout: 'ターン制限', retreat: '撤退' };
    log(b, `戦闘終了：${winner === 0 ? '侵攻側' : '防衛側'}の勝利（${names[reason] || reason}）`);
  }
  function checkEnd(b) {
    if (b.finished) return true;
    for (let s = 0; s < 2; s++) {
      const o = alive(b, s);
      if (!o.length) { finish(b, 1 - s, 'annihilation'); return true; }
      if (b.hadKnights[s] && !o.some((u) => u.kind === 'knight')) { finish(b, 1 - s, 'knights'); return true; }
    }
    return false;
  }
  function endUnit(b, u) {
    u.done = true;
    tickBuffs(u);
    if (checkEnd(b)) return;
    advance(b);
  }

  /* ---------- 移動・射程 ---------- */
  BG.reach = function (b, u) {
    const best = {};
    const k = (x, y) => y * COLS + x;
    best[k(u.x, u.y)] = 0;
    const open = [{ x: u.x, y: u.y, c: 0 }];
    const dirs = [[1, 0], [-1, 0], [0, 1], [0, -1]];
    const mov = u.moved ? 0 : u.mov;
    while (open.length) {
      open.sort((a, c) => a.c - c.c);
      const cur = open.shift();
      if (cur.c > best[k(cur.x, cur.y)]) continue;
      for (const [dx, dy] of dirs) {
        const nx = cur.x + dx, ny = cur.y + dy;
        if (nx < 0 || ny < 0 || nx >= COLS || ny >= ROWS) continue;
        const occ = unitAt(b, nx, ny);
        if (occ && occ.side !== u.side) continue;
        const step = u.ab.includes('flying') ? 1 : terr(b, nx, ny).cost;
        const nc = cur.c + step;
        if (nc > mov) continue;
        if (best[k(nx, ny)] === undefined || nc < best[k(nx, ny)]) {
          best[k(nx, ny)] = nc;
          open.push({ x: nx, y: ny, c: nc });
        }
      }
    }
    const out = [];
    Object.keys(best).forEach((key) => {
      const kk = +key, x = kk % COLS, y = Math.floor(kk / COLS);
      const occ = unitAt(b, x, y);
      if (occ && occ !== u) return; // 味方の上で止まれない
      out.push({ x, y, cost: best[key] });
    });
    return out;
  };

  /* ---------- 計算 ---------- */
  function calcDamage(b, att, def, skill) {
    const pow = (skill && skill.pow) || 1;
    const el = skill ? skill.el : att.el;
    const mult = el ? BG.elemMult(el, def.el) : 1;
    const atk = att.atk * (att.st.atkUp > 0 ? 1.35 : 1);
    const df = def.def * (def.st.defUp > 0 ? 1.4 : 1);
    const red = skill && skill.magic ? 0 : terr(b, def.x, def.y).def;
    return Math.max(1, (atk * pow - df * 0.5) * mult * (1 - red));
  }
  function hitRate(b, att, def, skill) {
    let h = 90 + (att.spd - def.spd) * 1.5 - terr(b, def.x, def.y).eva;
    if (skill && skill.magic) h += 5;
    return Math.round(Math.max(35, Math.min(99, h)));
  }
  BG.calcDamage = calcDamage;
  BG.hitRate = hitRate;

  BG.preview = function (b, att, def, skill) {
    const base = calcDamage(b, att, def, skill);
    const el = skill ? skill.el : att.el;
    const pv = {
      hit: hitRate(b, att, def, skill),
      avg: Math.max(1, Math.round(base)),
      min: Math.max(1, Math.round(base * 0.9)),
      max: Math.max(1, Math.round(base * 1.1)),
      mult: el ? BG.elemMult(el, def.el) : 1,
      counter: null,
    };
    const canCounter = !(skill && skill.magic);
    if (canCounter && dist(att, def) <= def.rng && !def.dead) {
      pv.counter = { hit: hitRate(b, def, att), avg: Math.max(1, Math.round(calcDamage(b, def, att) * 0.7)) };
    }
    return pv;
  };

  BG.targetsInRange = function (b, u, range, kind) {
    return b.units.filter((t) => {
      if (t.dead) return false;
      const d = dist(u, t);
      if (d < 1 && t !== u) return false;
      if (d > range) return false;
      if (kind === 'enemy') return t.side !== u.side;
      return t.side === u.side; // 味方（自分含む）
    });
  };
  BG.skillList = (u) => u.skills.map((id) => BG.SKILLS[id]).filter(Boolean);

  /* ---------- 行動 ---------- */
  function addXp(u, n) { u.xp += n; }
  function kill(b, src, t) {
    t.dead = true;
    t.hp = 0;
    fx(b, t, '撃破', 'kill');
    if (src) { src.kills++; addXp(src, t.kind === 'knight' ? 25 : 10); }
    log(b, `${t.name}は倒れた`);
    if (t.kind === 'knight') {
      b.units.forEach((m) => {
        if (!m.dead && m.side === t.side && m.owner === t.refId) {
          m.dead = true; m.hp = 0; m.vanished = true;
          fx(b, m, '消滅', 'kill');
        }
      });
      if (b.units.some((m) => m.vanished && m.side === t.side && m.owner === t.refId)) log(b, `${t.name}の配下モンスターは消滅した`);
    }
  }
  function applyDamage(b, src, t, dmg, tag) {
    t.hp -= dmg;
    if (src) { src.dmgDealt += dmg; addXp(src, 3); }
    fx(b, t, '-' + dmg, tag || 'dmg');
    if (t.hp <= 0) kill(b, src, t);
  }
  function strike(b, u, t, skill) {
    const pv = BG.preview(b, u, t, skill);
    const nm = skill ? `${u.name}の${skill.name}` : `${u.name}の攻撃`;
    if (rnd(b) * 100 >= pv.hit) {
      log(b, `${nm}！ ${t.name}にかわされた`);
      fx(b, t, 'MISS', 'miss');
      return 0;
    }
    const crit = !skill && rnd(b) < 0.05;
    let dmg = Math.max(1, Math.round(calcDamage(b, u, t, skill) * (0.9 + rnd(b) * 0.2) * (crit ? 1.5 : 1)));
    const adv = pv.mult > 1 ? '（有利）' : pv.mult < 1 ? '（不利）' : '';
    log(b, `${nm}！ ${t.name}に${dmg}ダメージ${crit ? '【会心】' : ''}${adv}`);
    applyDamage(b, u, t, dmg, crit ? 'crit' : 'dmg');
    if (!t.dead) {
      if (u.ab.includes('poison') && !skill && t.st.poison <= 0) { t.st.poison = 3; log(b, `${t.name}は毒を受けた`); fx(b, t, '毒', 'status'); }
      if (u.ab.includes('stun') && !skill && rnd(b) < 0.35) { t.st.stun = 1; log(b, `${t.name}は麻痺した`); fx(b, t, '麻痺', 'status'); }
    }
    if (u.ab.includes('drain') && !skill && !u.dead) {
      const h = Math.min(u.maxHp - u.hp, Math.round(dmg / 2));
      if (h > 0) { u.hp += h; fx(b, u, '+' + h, 'heal'); log(b, `${u.name}はHPを${h}吸収した`); }
    }
    const isAoe = skill ? skill.aoe : u.ab.includes('aoe');
    if (isAoe) {
      b.units.filter((o) => !o.dead && o.side !== u.side && o !== t && dist(o, t) === 1).forEach((o) => {
        const d2 = Math.max(1, Math.round(calcDamage(b, u, o, skill) * 0.5));
        log(b, `　範囲攻撃：${o.name}に${d2}ダメージ`);
        applyDamage(b, u, o, d2);
      });
    }
    return dmg;
  }
  function counter(b, u, t, skill) {
    if (t.dead || u.dead) return;
    if (skill && skill.magic) return;
    if (dist(u, t) > t.rng) return;
    if (t.st.stun > 0) return;
    if (rnd(b) * 100 >= hitRate(b, t, u)) { log(b, `　${t.name}の反撃は外れた`); return; }
    const d = Math.max(1, Math.round(calcDamage(b, t, u) * 0.7 * (0.9 + rnd(b) * 0.2)));
    log(b, `　${t.name}の反撃！ ${u.name}に${d}ダメージ`);
    applyDamage(b, t, u, d);
  }

  function assertTurn(b, u) {
    if (b.finished) throw new Error('戦闘は終了しています');
    if (b.cur !== u.uid) throw new Error('そのユニットの手番ではありません');
  }
  BG.doMove = function (b, u, x, y) {
    assertTurn(b, u);
    if (x === u.x && y === u.y) return true;
    const r = BG.reach(b, u).find((c) => c.x === x && c.y === y);
    if (!r) return false;
    u.x = x; u.y = y; u.moved = true;
    return true;
  };
  BG.doAttack = function (b, u, t) {
    assertTurn(b, u);
    if (t.dead || t.side === u.side || dist(u, t) > u.rng) return false;
    strike(b, u, t, null);
    counter(b, u, t, null);
    endUnit(b, u);
    return true;
  };
  BG.doSkill = function (b, u, skillId, t) {
    assertTurn(b, u);
    const sk = BG.SKILLS[skillId];
    if (!sk || !u.skills.includes(skillId) || u.mp < sk.mp || t.dead) return false;
    if (dist(u, t) > sk.range) return false;
    if (sk.type === 'attack') {
      if (t.side === u.side) return false;
      u.mp -= sk.mp;
      strike(b, u, t, sk);
      counter(b, u, t, sk);
    } else {
      if (t.side !== u.side) return false;
      u.mp -= sk.mp;
      if (sk.type === 'heal') {
        const amt = Math.min(t.maxHp - t.hp, 12 + Math.round(u.atk * 0.9 + u.lv));
        t.hp += amt;
        addXp(u, 4);
        fx(b, t, '+' + amt, 'heal');
        log(b, `${u.name}の${sk.name}！ ${t.name}のHPが${amt}回復`);
      } else {
        t.st[sk.stat] = 3;
        addXp(u, 3);
        fx(b, t, sk.name, 'status');
        log(b, `${u.name}の${sk.name}！ ${t.name}を強化した`);
      }
    }
    endUnit(b, u);
    return true;
  };
  BG.healAmountMon = (u) => 8 + Math.round(u.atk * 1.2);
  BG.doMonHeal = function (b, u, t) {
    assertTurn(b, u);
    if (!u.ab.includes('heal') || t.side !== u.side || t.dead || dist(u, t) > u.rng) return false;
    const amt = Math.min(t.maxHp - t.hp, BG.healAmountMon(u));
    t.hp += amt;
    addXp(u, 4);
    fx(b, t, '+' + amt, 'heal');
    log(b, `${u.name}の回復！ ${t.name}のHPが${amt}回復`);
    endUnit(b, u);
    return true;
  };
  BG.doWait = function (b, u) {
    assertTurn(b, u);
    log(b, `${u.name}は待機した`);
    endUnit(b, u);
    return true;
  };
  BG.doRetreat = function (b) {
    if (b.finished) return false;
    log(b, '侵攻側は撤退した');
    finish(b, 1, 'retreat');
    return true;
  };

  /* ---------- AI ---------- */
  function scoreTargetOption(b, u, t, skill) {
    const pv = BG.preview(b, u, t, skill);
    const exp = Math.min(t.hp, pv.avg) * (pv.hit / 100);
    let s = exp;
    if (pv.avg >= t.hp) s += t.maxHp * 0.5 * (pv.hit / 100);
    if (t.kind === 'knight') s += 6;
    if (skill && skill.aoe || (!skill && u.ab.includes('aoe'))) {
      b.units.forEach((o) => { if (!o.dead && o.side !== u.side && o !== t && dist(o, t) === 1) s += Math.min(o.hp, pv.avg * 0.5) * 0.9; });
    }
    if (pv.counter) s -= pv.counter.avg * (pv.counter.hit / 100) * (u.kind === 'knight' ? 0.9 : 0.5);
    if (skill) s -= skill.mp * 0.4;
    return s;
  }
  BG.aiAct = function (b) {
    const u = byId(b, b.cur);
    if (!u) return;
    const ox = u.x, oy = u.y, om = u.moved;
    const tiles = BG.reach(b, u);
    let best = null;
    const skills = BG.skillList(u).filter((s) => u.mp >= s.mp);
    for (const tile of tiles) {
      u.x = tile.x; u.y = tile.y;
      const tdef = terr(b, tile.x, tile.y).def * 12;
      const consider = (sc, act) => { sc += tdef - tile.cost * 0.2; if (!best || sc > best.sc) best = { sc, tile, act }; };
      for (const t of BG.targetsInRange(b, u, u.rng, 'enemy')) consider(scoreTargetOption(b, u, t, null), { type: 'attack', t });
      for (const sk of skills) {
        if (sk.type === 'attack') {
          for (const t of BG.targetsInRange(b, u, sk.range, 'enemy')) consider(scoreTargetOption(b, u, t, sk), { type: 'skill', sk, t });
        } else if (sk.type === 'heal') {
          for (const t of BG.targetsInRange(b, u, sk.range, 'ally')) {
            const miss = t.maxHp - t.hp;
            if (miss >= 12) consider(Math.min(miss, 12 + u.atk * 0.9) * 1.1 - sk.mp * 0.4, { type: 'skill', sk, t });
          }
        } else if (sk.type === 'buff') {
          for (const t of BG.targetsInRange(b, u, sk.range, 'ally')) {
            if (t.st[sk.stat] > 0) continue;
            if (b.round > 1 && t.hp > t.maxHp * 0.4) consider(5 + (t.kind === 'knight' ? 2 : 0) - sk.mp * 0.3, { type: 'skill', sk, t });
          }
        }
      }
      if (u.ab.includes('heal')) {
        for (const t of BG.targetsInRange(b, u, u.rng, 'ally')) {
          const miss = t.maxHp - t.hp;
          if (miss >= 10) consider(Math.min(miss, BG.healAmountMon(u)) * 1.1, { type: 'mheal', t });
        }
      }
    }
    u.x = ox; u.y = oy; u.moved = om;
    if (best && best.sc > 0) {
      BG.doMove(b, u, best.tile.x, best.tile.y);
      const a = best.act;
      let ok = false;
      if (a.type === 'attack') ok = BG.doAttack(b, u, a.t);
      else if (a.type === 'skill') ok = BG.doSkill(b, u, a.sk.id, a.t);
      else ok = BG.doMonHeal(b, u, a.t);
      if (ok) return;
    }
    // 攻撃できない：最も近い敵に接近
    const foes = alive(b, 1 - u.side);
    let bestTile = { x: u.x, y: u.y }, bestD = Infinity, bestBonus = 0;
    for (const tile of tiles) {
      let d = Infinity;
      for (const f of foes) d = Math.min(d, Math.abs(f.x - tile.x) + Math.abs(f.y - tile.y) - (f.kind === 'knight' ? 0.5 : 0));
      const bonus = terr(b, tile.x, tile.y).def;
      if (d < bestD - 1e-9 || (Math.abs(d - bestD) < 1e-9 && bonus > bestBonus)) { bestD = d; bestTile = tile; bestBonus = bonus; }
    }
    BG.doMove(b, u, bestTile.x, bestTile.y);
    BG.doWait(b, u);
  };
  BG.autoPlay = function (b, cap) {
    let n = 0;
    cap = cap || 3000;
    while (!b.finished && n++ < cap) BG.aiAct(b);
    if (!b.finished) finish(b, 1, 'timeout');
    return b;
  };
})(typeof window !== 'undefined' ? window : globalThis);
