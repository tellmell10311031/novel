/* ゲーム全体のロジック（ターン進行・経済・編成・AI・セーブ）。DOM非依存。 */
(function (g) {
  'use strict';
  const BG = (g.BG = g.BG || {});
  const C = (BG.Core = {});
  const D = BG;
  const rnd = (game) => BG.rnd(game);
  const ri = (game, a, b) => a + Math.floor(rnd(game) * (b - a + 1));
  const pick = (game, arr) => arr[Math.floor(rnd(game) * arr.length)];
  const MAX_UNITS = 8, MAX_KNIGHTS_BATTLE = 2;
  const KNIGHT_GLYPH = { knight: '騎', mage: '魔', archer: '弓', cleric: '聖', dragoon: '竜', tamer: '獣' };
  C.MAX_UNITS = MAX_UNITS;

  /* ---------- 基本ヘルパー ---------- */
  C.log = function (game, text, kind) {
    game.log.push({ turn: game.turn, text, kind: kind || 'sys' });
    if (game.log.length > 500) game.log.shift();
  };
  C.date = function (game, turn) {
    const t = turn === undefined ? game.turn : turn;
    const m = D.monthOfTurn(t);
    return { year: D.yearOfTurn(t), month: m, season: D.SEASONS[D.seasonOfMonth(m)] };
  };
  C.dateLabel = function (game, turn) {
    const d = C.date(game, turn);
    return `${d.year}年目 ${d.month}月（${d.season}）`;
  };
  const knightsAt = (game, cid) => Object.values(game.knights).filter((k) => k.castle === cid);
  const monstersAt = (game, cid) => Object.values(game.monsters).filter((m) => m.castle === cid);
  const monstersOf = (game, kid) => Object.values(game.monsters).filter((m) => m.owner === kid);
  const reserveAt = (game, cid) => Object.values(game.monsters).filter((m) => m.castle === cid && m.owner === null);
  const castlesOf = (game, fid) => game.castles.filter((c) => c.owner === fid);
  C.knightsAt = knightsAt; C.monstersAt = monstersAt; C.monstersOf = monstersOf; C.reserveAt = reserveAt; C.castlesOf = castlesOf;
  const kStats = (k) => D.knightStats(k);
  const mStats = (m) => D.monsterStats(m);
  C.freeLead = (game, k) => kStats(k).lead - monstersOf(game, k.id).reduce((s, m) => s + D.SPECIES[m.sp].cost, 0);
  const power = (hp, maxHp, atk, def) => (maxHp * 0.5 + atk * 3 + def * 2) * (0.4 + 0.6 * Math.max(0, hp) / maxHp);
  C.knightPower = (k) => { const s = kStats(k); return power(k.hp, s.maxHp, s.atk, s.def) * 1.3; };
  C.monPower = (m) => { const s = mStats(m); return power(m.hp, s.maxHp, s.atk, s.def); };

  function mkKnight(game, def, fid, cid, isLord) {
    const k = {
      id: 'k' + game.nextId++, name: def.name, cls: def.cls, el: def.el, lv: def.lv, exp: 0, hp: 1,
      faction: fid, castle: cid, skills: def.skills.slice(), acted: false, cc: false, lord: !!isLord,
    };
    k.hp = kStats(k).maxHp;
    game.knights[k.id] = k;
    return k;
  }
  function mkMon(game, sp, lv, cid, owner) {
    const m = { id: 'm' + game.nextId++, sp, lv, exp: 0, hp: 1, castle: cid, owner: owner || null };
    m.hp = mStats(m).maxHp;
    game.monsters[m.id] = m;
    return m;
  }
  C._mkMon = mkMon;

  /* ---------- 新規ゲーム ---------- */
  C.newGame = function (opts) {
    opts = opts || {};
    const game = {
      v: 1, rs: ((opts.seed === undefined ? Date.now() : opts.seed) >>> 0) || 1, turn: 1,
      difficulty: D.DIFFICULTY[opts.difficulty] ? opts.difficulty : 'normal',
      player: opts.faction === undefined ? 0 : opts.faction, phase: 'player', nextId: 1,
      factions: [], castles: [], knights: {}, monsters: {}, log: [], events: [], freeUsed: [], finished: null,
      stats: { battlesWon: 0, battlesLost: 0, captured: 0, lostCastles: 0, knightsLost: 0, monstersLost: 0, kills: 0, startTurn: 1 },
      tut: { on: opts.tutorial !== false, summoned: false, moved: false, ended: false },
    };
    D.FACTIONS.forEach((f) => game.factions.push({ id: f.id, gold: 400, mana: 40, alive: true, items: { potion: 2, tome: 1, elixir: 1 }, lord: null }));
    D.CASTLES.forEach((c) => game.castles.push({ id: c.id, owner: c.owner, def: c.def }));
    D.KNIGHTS.forEach((list, fid) => {
      const cs = D.CASTLES.filter((c) => c.owner === fid).map((c) => c.id);
      const where = [0, 0, 1, 1, 2];
      list.forEach((def, i) => {
        const k = mkKnight(game, def, fid, cs[where[i] % cs.length], i === 0);
        if (i === 0) game.factions[fid].lord = k.id;
        const prefs = D.FACTIONS[fid].prefs;
        let guard = 0, idx = i;
        while (guard++ < 12) {
          const sp = prefs[idx++ % prefs.length];
          if (C.freeLead(game, k) - D.SPECIES[sp].cost < kStats(k).lead * 0.25) break;
          if (C.freeLead(game, k) < D.SPECIES[sp].cost) continue;
          mkMon(game, sp, def.lv >= 4 ? 2 : 1, k.castle, k.id);
        }
      });
    });
    ['golem', 'wyvern', 'salamander', 'vampire', 'undine', 'skeleton'].forEach((sp) => mkMon(game, sp, 3, 15, null));
    C.log(game, `${D.FACTIONS[game.player].name}の統治が始まった。大陸の覇者を目指そう！`, 'sys');
    return game;
  };

  /* ---------- 経済 ---------- */
  C.income = function (game, fid) {
    const mon = D.monthOfTurn(game.turn);
    const sm = D.SEASON_INCOME[D.seasonOfMonth(mon)];
    const df = D.DIFFICULTY[game.difficulty];
    const mult = fid === game.player ? df.playerIncome : df.aiIncome;
    let gold = 0, mana = 0;
    castlesOf(game, fid).forEach((c) => { gold += D.CASTLES[c.id].income; mana += D.CASTLES[c.id].mana; });
    return { gold: Math.floor(gold * sm * mult), mana };
  };
  C.upkeep = function (game, fid) {
    let cost = 0;
    castlesOf(game, fid).forEach((c) => monstersAt(game, c.id).forEach((m) => { cost += D.SPECIES[m.sp].cost; }));
    return Math.ceil(cost * 0.25);
  };
  C.summonCost = (sp) => ({ gold: D.monGoldCost(sp), mana: D.monManaCost(sp) });

  C.summon = function (game, fid, cid, sp) {
    const f = game.factions[fid], c = game.castles[cid], s = D.SPECIES[sp];
    if (!s || !s.summon) return { ok: false, error: 'そのモンスターは召喚できません' };
    if (!c || c.owner !== fid) return { ok: false, error: '自軍の城ではありません' };
    const ks = knightsAt(game, cid);
    if (!ks.length) return { ok: false, error: '召喚には城に騎士が必要です' };
    if (monstersAt(game, cid).length >= D.MAX_MONS_PER_CASTLE) return { ok: false, error: 'この城にはこれ以上モンスターを置けません' };
    const cost = C.summonCost(sp);
    if (f.gold < cost.gold) return { ok: false, error: '資金が足りません' };
    if (f.mana < cost.mana) return { ok: false, error: 'マナが足りません' };
    f.gold -= cost.gold; f.mana -= cost.mana;
    const m = mkMon(game, sp, 1, cid, null);
    // 余裕のある騎士に自動で配属
    const cand = ks.filter((k) => C.freeLead(game, k) >= s.cost).sort((a, b) => C.freeLead(game, b) - C.freeLead(game, a));
    if (cand.length) m.owner = cand[0].id;
    return { ok: true, mon: m };
  };

  C.assign = function (game, monId, kid) {
    const m = game.monsters[monId];
    if (!m) return { ok: false, error: 'モンスターがいません' };
    if (kid === null) { m.owner = null; return { ok: true }; }
    const k = game.knights[kid];
    if (!k || k.castle !== m.castle) return { ok: false, error: '同じ城にいる騎士にだけ編成できます' };
    if (m.owner === kid) return { ok: true };
    if (C.freeLead(game, k) < D.SPECIES[m.sp].cost) return { ok: false, error: '統率力（コスト上限）を超えます' };
    m.owner = kid;
    return { ok: true };
  };

  C.autoFormation = function (game, cid) {
    const ks = knightsAt(game, cid);
    const mons = monstersAt(game, cid);
    mons.forEach((m) => { m.owner = null; });
    if (!ks.length) return;
    mons.sort((a, b) => D.SPECIES[b.sp].cost - D.SPECIES[a.sp].cost || C.monPower(b) - C.monPower(a));
    mons.forEach((m) => {
      const cost = D.SPECIES[m.sp].cost;
      const cand = ks.filter((k) => C.freeLead(game, k) >= cost).sort((a, b) => C.freeLead(game, b) - C.freeLead(game, a));
      if (cand.length) m.owner = cand[0].id;
    });
  };

  /* ---------- 成長 ---------- */
  C.gainKnightExp = function (game, k, n, report) {
    if (k.lv >= D.KNIGHT_MAX_LV) return;
    k.exp += Math.max(0, Math.round(n));
    while (k.lv < D.KNIGHT_MAX_LV && k.exp >= D.knightExpNeeded(k.lv)) {
      k.exp -= D.knightExpNeeded(k.lv);
      const before = kStats(k).maxHp;
      k.lv++;
      k.hp = Math.min(kStats(k).maxHp, k.hp + (kStats(k).maxHp - before));
      if (report) report.push(`${k.name}が Lv${k.lv} に上がった！`);
    }
    if (k.lv >= D.KNIGHT_MAX_LV) k.exp = 0;
  };
  C.gainMonExp = function (game, m, n, report) {
    if (m.lv >= D.MON_MAX_LV) return;
    m.exp += Math.max(0, Math.round(n));
    while (m.lv < D.MON_MAX_LV && m.exp >= D.monExpNeeded(m.lv)) {
      m.exp -= D.monExpNeeded(m.lv);
      const before = mStats(m).maxHp;
      m.lv++;
      m.hp = Math.min(mStats(m).maxHp, m.hp + (mStats(m).maxHp - before));
      if (report) report.push(`${D.SPECIES[m.sp].name}が Lv${m.lv} に上がった！`);
    }
    if (m.lv >= D.MON_MAX_LV) m.exp = 0;
  };
  C.evolveOptions = (m) => D.SPECIES[m.sp].evo.filter((e) => m.lv >= e.lv);
  C.evolveCost = (to) => D.SPECIES[to].cost * 3;
  C.evolve = function (game, fid, monId, to) {
    const m = game.monsters[monId];
    if (!m) return { ok: false, error: 'モンスターがいません' };
    const opt = C.evolveOptions(m).find((e) => e.to === to);
    if (!opt) return { ok: false, error: 'まだ進化できません' };
    const f = game.factions[fid];
    if (game.castles[m.castle].owner !== fid) return { ok: false, error: '自軍のモンスターではありません' };
    const cost = C.evolveCost(to);
    if (f.mana < cost) return { ok: false, error: `マナが足りません（必要 ${cost}）` };
    const k = m.owner ? game.knights[m.owner] : null;
    const extra = D.SPECIES[to].cost - D.SPECIES[m.sp].cost;
    if (k && extra > C.freeLead(game, k)) m.owner = null; // 統率オーバーなら予備へ
    f.mana -= cost;
    const ratio = m.hp / mStats(m).maxHp;
    m.sp = to;
    m.hp = Math.max(1, Math.round(mStats(m).maxHp * ratio));
    return { ok: true };
  };
  C.classChange = function (game, fid, kid) {
    const k = game.knights[kid], f = game.factions[fid];
    if (!k || k.faction !== fid) return { ok: false, error: '騎士がいません' };
    if (k.cc) return { ok: false, error: 'すでにクラスチェンジ済みです' };
    if (k.lv < D.CC_LV) return { ok: false, error: `Lv${D.CC_LV}以上で可能です` };
    if (f.mana < 20) return { ok: false, error: 'マナが足りません（必要 20）' };
    const before = kStats(k).maxHp;
    f.mana -= 20;
    k.cc = true;
    k.hp += kStats(k).maxHp - before;
    return { ok: true };
  };
  C.useItem = function (game, fid, item, kid) {
    const f = game.factions[fid], k = game.knights[kid];
    if (!D.ITEMS[item] || !f.items[item]) return { ok: false, error: 'アイテムがありません' };
    if (!k || k.faction !== fid) return { ok: false, error: '騎士を選んでください' };
    if (item === 'potion') k.hp = kStats(k).maxHp;
    else if (item === 'tome') C.gainKnightExp(game, k, 80, []);
    else if (item === 'elixir') { /* MPは戦闘開始時に全快するため、次の戦闘の準備として即時効果はなし */ k.mpBoost = true; }
    f.items[item]--;
    return { ok: true };
  };
  C.fortifyCost = (c) => 100 * c.def;
  C.fortify = function (game, fid, cid) {
    const c = game.castles[cid], f = game.factions[fid];
    if (c.owner !== fid) return { ok: false, error: '自軍の城ではありません' };
    if (c.def >= 6) return { ok: false, error: 'これ以上強化できません' };
    const cost = C.fortifyCost(c);
    if (f.gold < cost) return { ok: false, error: '資金が足りません' };
    f.gold -= cost; c.def++;
    return { ok: true };
  };

  /* ---------- 移動・休息 ---------- */
  C.canMove = function (game, fid, kids, to) {
    if (!kids.length) return { ok: false, error: '騎士を選んでください' };
    const ks = kids.map((id) => game.knights[id]);
    if (ks.some((k) => !k || k.faction !== fid)) return { ok: false, error: '自軍の騎士ではありません' };
    const from = ks[0].castle;
    if (ks.some((k) => k.castle !== from)) return { ok: false, error: '同じ城の騎士だけ選べます' };
    if (ks.some((k) => k.acted)) return { ok: false, error: '行動済みの騎士がいます' };
    if (!D.CASTLES[from].links.includes(to)) return { ok: false, error: '隣接していない城には進めません' };
    return { ok: true, from, ks };
  };
  C.moveKnights = function (game, fid, kids, to) {
    const r = C.canMove(game, fid, kids, to);
    if (!r.ok) return r;
    if (game.castles[to].owner !== fid) return { ok: false, error: '自軍の城ではありません（敵城へは進軍を使います）' };
    if (knightsAt(game, to).length + kids.length > D.MAX_KNIGHTS_PER_CASTLE) return { ok: false, error: '移動先の城は騎士でいっぱいです' };
    r.ks.forEach((k) => {
      k.castle = to; k.acted = true;
      monstersOf(game, k.id).forEach((m) => { m.castle = to; });
    });
    return { ok: true };
  };
  C.rest = function (game, kid) {
    const k = game.knights[kid];
    if (!k || k.acted) return { ok: false, error: '行動済みです' };
    k.acted = true;
    k.hp = Math.min(kStats(k).maxHp, k.hp + Math.ceil(kStats(k).maxHp * 0.5));
    monstersOf(game, kid).forEach((m) => { m.hp = Math.min(mStats(m).maxHp, m.hp + Math.ceil(mStats(m).maxHp * 0.5)); });
    return { ok: true };
  };

  /* ---------- 戦闘の準備 ---------- */
  function knightSpec(game, k, fid, defBonus, mult) {
    const s = kStats(k);
    const flying = s.flying;
    return {
      kind: 'knight', refId: k.id, name: k.name, glyph: KNIGHT_GLYPH[k.cls], el: k.el, lv: k.lv, faction: fid,
      hp: Math.max(1, Math.round(k.hp * mult)), maxHp: Math.round(s.maxHp * mult), atk: Math.round(s.atk * mult), def: Math.round(s.def + defBonus),
      mov: s.mov, rng: s.rng, spd: s.spd, mp: s.maxMp + (k.mpBoost ? 6 : 0), maxMp: s.maxMp + (k.mpBoost ? 6 : 0), skills: k.skills.slice(), ab: flying ? ['flying'] : [], owner: null,
    };
  }
  function monSpec(game, m, fid, defBonus, mult) {
    const sp = D.SPECIES[m.sp], s = mStats(m);
    return {
      kind: 'monster', refId: m.id, name: sp.name, glyph: sp.glyph, el: sp.el, lv: m.lv, faction: fid,
      hp: Math.max(1, Math.round(m.hp * mult)), maxHp: Math.round(s.maxHp * mult), atk: Math.round(s.atk * mult), def: Math.round(s.def + defBonus),
      mov: s.mov, rng: s.rng, spd: s.spd, mp: 0, maxMp: 0, skills: [], ab: sp.ab.slice(), owner: m.owner,
    };
  }
  function buildSide(game, knights, extraMons, fid, defBonus, mult) {
    const kn = knights.slice().sort((a, b) => C.knightPower(b) - C.knightPower(a)).slice(0, MAX_KNIGHTS_BATTLE);
    let mons = [];
    kn.forEach((k) => monstersOf(game, k.id).forEach((m) => mons.push(m)));
    extraMons.forEach((m) => mons.push(m));
    mons.sort((a, b) => C.monPower(b) - C.monPower(a));
    mons = mons.slice(0, MAX_UNITS - kn.length);
    return {
      knights: kn, mons,
      specs: kn.map((k) => knightSpec(game, k, fid, defBonus, mult)).concat(mons.map((m) => monSpec(game, m, fid, defBonus, mult))),
    };
  }
  C.defenderRoster = function (game, cid) {
    const c = game.castles[cid];
    const mult = c.owner >= 0 && c.owner !== game.player ? D.DIFFICULTY[game.difficulty].aiBattleBonus : 1;
    return buildSide(game, knightsAt(game, cid), reserveAt(game, cid), c.owner, c.def * 1.5, mult);
  };
  C.attackerRoster = function (game, fid, kids) {
    const mult = fid !== game.player ? D.DIFFICULTY[game.difficulty].aiBattleBonus : 1;
    return buildSide(game, kids.map((id) => game.knights[id]), [], fid, 0, mult);
  };
  const sumPower = (r) => r.knights.reduce((s, k) => s + C.knightPower(k), 0) + r.mons.reduce((s, m) => s + C.monPower(m), 0);
  C.rosterPower = sumPower;

  C.canInvade = function (game, fid, kids, to) {
    const r = C.canMove(game, fid, kids, to);
    if (!r.ok) return r;
    if (kids.length > MAX_KNIGHTS_BATTLE) return { ok: false, error: `進軍できる騎士は${MAX_KNIGHTS_BATTLE}人までです` };
    if (game.castles[to].owner === fid) return { ok: false, error: '自軍の城です' };
    return r;
  };

  /* 進軍：戦闘オブジェクトを返す（守備が空なら battle は null で即時占領） */
  C.launch = function (game, fid, kids, to) {
    const chk = C.canInvade(game, fid, kids, to);
    if (!chk.ok) return chk;
    const from = chk.from;
    const target = game.castles[to];
    const att = C.attackerRoster(game, fid, kids);
    const def = C.defenderRoster(game, to);
    const ctx = {
      att: fid, def: target.owner, from, to, kids: kids.slice(), attRoster: att, defRoster: def,
      involvesPlayer: fid === game.player || target.owner === game.player,
    };
    if (!def.specs.length) return { ok: true, ctx, battle: null };
    const controllers = [fid === game.player ? 'player' : 'ai', target.owner === game.player ? 'player' : 'ai'];
    const battle = BG.createBattle({
      seed: Math.floor(rnd(game) * 4294967296), castleBattle: true, attackers: att.specs, defenders: def.specs, controllers,
      meta: { castle: D.CASTLES[to].name, attName: fid >= 0 ? D.FACTIONS[fid].short : '中立', defName: target.owner >= 0 ? D.FACTIONS[target.owner].short : '中立軍' },
    });
    return { ok: true, ctx, battle };
  };

  /* ---------- 戦闘結果の反映 ---------- */
  function fleeTo(game, fid, fromCid, excludeCid) {
    const own = castlesOf(game, fid).filter((c) => c.id !== excludeCid && knightsAt(game, c.id).length < D.MAX_KNIGHTS_PER_CASTLE);
    if (!own.length) return null;
    const linked = own.filter((c) => D.CASTLES[fromCid].links.includes(c.id));
    return (linked.length ? linked : own)[0].id;
  }
  function deleteKnight(game, kid) {
    monstersOf(game, kid).forEach((m) => delete game.monsters[m.id]);
    delete game.knights[kid];
  }
  function ensureLord(game, fid) {
    const f = game.factions[fid];
    if (f.lord && game.knights[f.lord]) return;
    const ks = Object.values(game.knights).filter((k) => k.faction === fid).sort((a, b) => b.lv - a.lv);
    f.lord = ks.length ? ks[0].id : null;
    if (ks.length) { ks[0].lord = true; C.log(game, `${D.FACTIONS[fid].short}の新たな君主に${ks[0].name}が立った`, 'war'); }
  }
  function removeFaction(game, fid) {
    const f = game.factions[fid];
    f.alive = false;
    Object.values(game.knights).filter((k) => k.faction === fid).forEach((k) => deleteKnight(game, k.id));
    C.log(game, `${D.FACTIONS[fid].name}は滅亡した`, 'war');
  }
  // 敗れた騎士の処遇：一定確率で戦死、それ以外は撤退。拠点が無ければ捕虜（君主以外）
  function killKnight(game, k, report) {
    C.log(game, `${k.name}は戦死した`, 'war');
    report.push(`${k.name}は戦死した`);
    if (k.faction === game.player) game.stats.knightsLost++;
    const wasLord = k.lord, fid = k.faction;
    delete game.knights[k.id];
    if (wasLord) ensureLord(game, fid);
  }
  // 配下は消滅。君主以外は一定確率で戦死、それ以外は撤退。拠点が無ければ捕虜か戦死
  function defeatKnight(game, k, victor, retreatCid, excludeCid, report) {
    const fid = k.faction;
    monstersOf(game, k.id).forEach((m) => delete game.monsters[m.id]);
    if (!k.lord && rnd(game) < 0.25) { killKnight(game, k, report); return; }
    const dest = retreatCid !== null && game.castles[retreatCid].owner === fid ? retreatCid : fleeTo(game, fid, k.castle, excludeCid);
    if (dest === null) {
      const vc = !k.lord && victor >= 0 && rnd(game) < 0.5
        ? castlesOf(game, victor).find((c) => knightsAt(game, c.id).length < D.MAX_KNIGHTS_PER_CASTLE) : null;
      if (vc) {
        if (fid === game.player) game.stats.knightsLost++;
        k.faction = victor; k.castle = vc.id; k.hp = Math.max(1, Math.round(kStats(k).maxHp * 0.3)); k.acted = true;
        C.log(game, `${k.name}は捕らえられ、${D.FACTIONS[victor].short}に仕えることになった`, 'war');
        report.push(`${k.name}は捕らえられた`);
        return;
      }
      killKnight(game, k, report);
      return;
    }
    k.castle = dest; k.hp = Math.max(1, Math.round(kStats(k).maxHp * 0.25)); k.acted = true;
    report.push(`${k.name}は${D.CASTLES[dest].name}へ撤退した`);
  }

  C.resolveBattle = function (game, ctx, battle) {
    const report = [];
    const to = game.castles[ctx.to], toName = D.CASTLES[ctx.to].name;
    const attName = D.FACTIONS[ctx.att].short;
    const defName = ctx.def >= 0 ? D.FACTIONS[ctx.def].short : '中立軍';
    const attackerWon = !battle || battle.finished.winner === 0;
    const reason = battle ? battle.finished.reason : 'empty';
    const P = game.player;
    ctx.attackerWon = attackerWon;
    ctx.reason = reason;

    const defeatedIds = new Set();
    if (battle) {
      const pending = [];
      battle.units.forEach((u) => {
        const won = (u.side === 0) === attackerWon;
        if (u.faction === P) game.stats.kills += u.kills;
        if (u.dead) {
          if (u.kind === 'monster') {
            if (game.monsters[u.refId]) { delete game.monsters[u.refId]; if (u.faction === P) game.stats.monstersLost++; }
          } else if (game.knights[u.refId]) pending.push(u);
          return;
        }
        if (u.kind === 'knight') {
          const k = game.knights[u.refId];
          if (!k) return;
          k.hp = Math.max(1, Math.min(kStats(k).maxHp, Math.round(u.hp / (u.maxHp / kStats(k).maxHp))));
          k.mpBoost = false;
          C.gainKnightExp(game, k, u.xp + (won ? 30 : 10), report);
        } else {
          const m = game.monsters[u.refId];
          if (!m) return;
          m.hp = Math.max(1, Math.min(mStats(m).maxHp, Math.round(u.hp / (u.maxHp / mStats(m).maxHp))));
          C.gainMonExp(game, m, u.xp + (won ? 10 : 5), report);
        }
      });
      // 敗北した騎士（侵攻側は元の城へ、防衛側は他の城へ撤退）
      pending.forEach((u) => {
        const k = game.knights[u.refId];
        defeatedIds.add(u.refId);
        if (u.side === 0) defeatKnight(game, k, ctx.def, ctx.from, ctx.to, report);
        else defeatKnight(game, k, ctx.att, null, ctx.to, report);
      });
      // 編成から外れて置いていかれたモンスターは予備に
      const deployed = new Set(ctx.attRoster.mons.map((m) => m.id));
      ctx.kids.forEach((id) => {
        if (game.knights[id]) monstersOf(game, id).forEach((m) => { if (!deployed.has(m.id)) m.owner = null; });
      });
      if (ctx.att === P || ctx.def === P) {
        const playerWon = (ctx.att === P) === attackerWon;
        if (playerWon) game.stats.battlesWon++; else game.stats.battlesLost++;
      }
    }
    ctx.kids.forEach((id) => { if (game.knights[id]) game.knights[id].acted = true; });

    if (attackerWon) {
      const prevOwner = to.owner;
      // 守備側の残存騎士は撤退、予備モンスターは消滅
      knightsAt(game, ctx.to).filter((k) => k.faction === prevOwner).forEach((k) => {
        const dest = fleeTo(game, prevOwner, ctx.to, ctx.to);
        monstersOf(game, k.id).forEach((m) => { if (dest === null) delete game.monsters[m.id]; else m.castle = dest; });
        if (dest === null) {
          if (!k.lord && rnd(game) < 0.5 && ctx.att >= 0) {
            const vc = ctx.from;
            if (knightsAt(game, vc).length < D.MAX_KNIGHTS_PER_CASTLE) { k.faction = ctx.att; k.castle = vc; k.acted = true; k.hp = Math.max(1, Math.round(kStats(k).maxHp * 0.3)); report.push(`${k.name}は捕らえられた`); return; }
          }
          report.push(`${k.name}は行方知れずとなった`);
          const wasLord = k.lord;
          delete game.knights[k.id];
          if (wasLord) ensureLord(game, prevOwner);
        } else { k.castle = dest; k.acted = true; k.hp = Math.max(1, Math.min(k.hp, Math.round(kStats(k).maxHp * 0.5))); }
      });
      reserveAt(game, ctx.to).forEach((m) => delete game.monsters[m.id]);
      monstersAt(game, ctx.to).forEach((m) => delete game.monsters[m.id]);
      to.owner = ctx.att;
      ctx.kids.forEach((id) => {
        const k = game.knights[id];
        if (!k || k.faction !== ctx.att || defeatedIds.has(id)) return;
        k.castle = ctx.to;
        monstersOf(game, id).forEach((m) => { m.castle = ctx.to; });
      });
      C.log(game, `${attName}軍が${defName}の${toName}を攻略した`, 'war');
      report.push(`${toName}を攻略した！`);
      if (ctx.att === P) game.stats.captured++;
      if (prevOwner === P) game.stats.lostCastles++;
      if (prevOwner >= 0 && !castlesOf(game, prevOwner).length) removeFaction(game, prevOwner);
    } else {
      C.log(game, `${defName}軍が${toName}への${attName}軍の侵攻を${reason === 'retreat' ? '退けた（撤退）' : '撃退した'}`, 'war');
      report.push(reason === 'retreat' ? '撤退した。侵攻軍は元の城へ戻る。' : `${toName}の攻略に失敗した…`);
    }
    // 防衛側にも成長を反映済み。行動済みにはしない
    C.checkEnd(game);
    ctx.report = report;
    return report;
  };

  C.checkEnd = function (game) {
    if (game.finished) return game.finished;
    const P = game.player;
    const mine = castlesOf(game, P).length;
    if (mine === 0) game.finished = { result: 'lose', turn: game.turn };
    else if (mine === game.castles.length) game.finished = { result: 'win', turn: game.turn };
    if (game.finished) C.log(game, game.finished.result === 'win' ? '大陸を統一した！' : '全ての城を失った…', 'war');
    return game.finished;
  };

  /* ---------- ターン進行・イベント ---------- */
  function fnameKnight(k) { return k.name; }
  C.rollEvent = function (game) {
    if (rnd(game) >= 0.4) return null;
    const alive = game.factions.filter((f) => f.alive);
    if (!alive.length) return null;
    const f = pick(game, alive), fid = f.id;
    const types = ['recruit', 'recruit', 'treasure', 'treasure', 'treasure', 'disaster', 'disaster', 'blessing', 'blessing', 'plague', 'tournament', 'tournament'];
    let type = pick(game, types);
    const fname = D.FACTIONS[fid].short;
    let ev = null;
    const cs = castlesOf(game, fid);
    if (!cs.length) return null;
    if (type === 'recruit') {
      const avail = D.FREE_KNIGHTS.map((d, i) => i).filter((i) => !game.freeUsed.includes(i));
      const open = cs.filter((c) => knightsAt(game, c.id).length < D.MAX_KNIGHTS_PER_CASTLE);
      if (!avail.length || !open.length) type = 'treasure';
      else {
        const idx = pick(game, avail);
        game.freeUsed.push(idx);
        const c = pick(game, open);
        const k = mkKnight(game, D.FREE_KNIGHTS[idx], fid, c.id, false);
        ev = { title: '在野騎士の加入', text: `在野の騎士「${k.name}」が${fname}に加わった！（${D.CASTLES[c.id].name}）` };
      }
    }
    if (type === 'treasure') {
      const gold = ri(game, 150, 400);
      f.gold += gold;
      let extra = '';
      if (rnd(game) < 0.3) { const it = pick(game, ['potion', 'tome', 'elixir']); f.items[it]++; extra = `さらに「${D.ITEMS[it].name}」も見つかった。`; }
      ev = { title: '宝物発見', text: `${fname}の領内で古い財宝が見つかり、資金が${gold}増えた。${extra}` };
    } else if (type === 'disaster') {
      const c = pick(game, cs);
      const loss = Math.floor(f.gold * 0.2);
      f.gold -= loss;
      monstersAt(game, c.id).forEach((m) => { m.hp = Math.max(1, Math.round(m.hp * 0.7)); });
      ev = { title: '災害', text: `${D.CASTLES[c.id].name}を大洪水が襲った！ ${fname}は資金${loss}を失い、城のモンスターが傷ついた。` };
    } else if (type === 'blessing') {
      const mana = ri(game, 8, 18);
      f.mana += mana;
      ev = { title: '大地の恵み', text: `${fname}の領内でマナの泉が湧き、マナが${mana}増えた。` };
    } else if (type === 'plague') {
      cs.forEach((c) => monstersAt(game, c.id).forEach((m) => { m.hp = Math.max(1, Math.round(m.hp * 0.75)); }));
      ev = { title: '疫病', text: `${fname}のモンスターの間に疫病が広まり、体力が落ちた。` };
    } else if (type === 'tournament') {
      const ks = Object.values(game.knights).filter((k) => k.faction === fid);
      if (!ks.length) return null;
      const k = pick(game, ks);
      C.gainKnightExp(game, k, 60, []);
      ev = { title: '武芸大会', text: `${fname}で武芸大会が開かれ、${fnameKnight(k)}が腕を磨いた（経験値+60）。` };
    }
    if (!ev) return null;
    ev.fid = fid; ev.type = type;
    C.log(game, `[${ev.title}] ${ev.text}`, 'event');
    if (fid === game.player) game.events.push(ev);
    return ev;
  };

  C.beginTurn = function (game) {
    game.factions.forEach((f) => {
      if (!f.alive) return;
      const inc = C.income(game, f.id);
      const up = C.upkeep(game, f.id);
      f.gold += inc.gold;
      f.mana = Math.max(0, f.mana + inc.mana - up);
    });
    Object.values(game.knights).forEach((k) => {
      k.acted = false;
      const s = kStats(k);
      k.hp = Math.min(s.maxHp, k.hp + Math.ceil(s.maxHp * 0.25));
    });
    Object.values(game.monsters).forEach((m) => {
      const s = mStats(m);
      m.hp = Math.min(s.maxHp, m.hp + Math.ceil(s.maxHp * 0.25));
    });
    C.rollEvent(game);
  };
  C.advanceTurn = function (game) {
    game.turn++;
    game.phase = 'player';
    C.beginTurn(game);
  };

  /* AIフェーズ（ジェネレータ）。プレイヤーが絡む戦闘は yield して呼び出し側に委ねる */
  C.runAIPhase = function* (game, opts) {
    game.phase = 'ai';
    for (const f of game.factions) {
      if (!f.alive || f.id === game.player) continue;
      if (game.finished) return;
      yield* C.aiFaction(game, f.id, opts || {});
    }
    if (game.finished) return;
    C.advanceTurn(game);
  };
  C.runAIPhaseAuto = function (game) {
    const it = C.runAIPhase(game, { auto: true });
    let r = it.next();
    while (!r.done) r = it.next();
  };

  /* ---------- AI ---------- */
  function threatOf(game, fid, cid) {
    let t = 0;
    D.CASTLES[cid].links.forEach((n) => {
      const c = game.castles[n];
      if (c.owner !== fid && c.owner >= 0) knightsAt(game, n).forEach((k) => { t += C.knightPower(k) + monstersOf(game, k.id).reduce((s, m) => s + C.monPower(m), 0); });
    });
    return t;
  }
  function aiManage(game, fid) {
    const f = game.factions[fid];
    // 進化
    Object.values(game.monsters).forEach((m) => {
      if (game.castles[m.castle].owner !== fid) return;
      const opts = C.evolveOptions(m);
      if (opts.length && rnd(game) < 0.8) {
        const o = pick(game, opts);
        if (f.mana >= C.evolveCost(o.to) + 4) C.evolve(game, fid, m.id, o.to);
      }
    });
    // クラスチェンジ
    Object.values(game.knights).forEach((k) => { if (k.faction === fid && k.lv >= D.CC_LV && !k.cc && f.mana >= 30) C.classChange(game, fid, k.id); });
    // 召喚（脅威の大きい城から）
    const cs = castlesOf(game, fid).slice().sort((a, b) => threatOf(game, fid, b.id) - threatOf(game, fid, a.id));
    cs.forEach((c) => {
      const ks = knightsAt(game, c.id);
      if (!ks.length) return;
      C.autoFormation(game, c.id);
      for (let i = 0; i < 8; i++) {
        if (monstersAt(game, c.id).length >= D.MAX_MONS_PER_CASTLE) break;
        const maxFree = Math.max(...ks.map((k) => C.freeLead(game, k)));
        const cand = D.SUMMONABLE.filter((sp) => D.SPECIES[sp].cost <= maxFree && D.monGoldCost(sp) <= f.gold && D.monManaCost(sp) <= f.mana);
        if (!cand.length) break;
        const pref = D.FACTIONS[fid].prefs;
        const weights = cand.map((sp) => Math.pow(D.SPECIES[sp].cost, 1.5) * (D.SPECIES[sp].el === D.FACTIONS[fid].el ? 1.5 : 1) * (pref.includes(sp) ? 1.4 : 1));
        let r = rnd(game) * weights.reduce((a, b) => a + b, 0), chosen = cand[0];
        for (let j = 0; j < cand.length; j++) { r -= weights[j]; if (r <= 0) { chosen = cand[j]; break; } }
        const res = C.summon(game, fid, c.id, chosen);
        if (!res.ok) break;
      }
      C.autoFormation(game, c.id);
    });
  }
  function aiFindInvasion(game, fid) {
    const thr = D.DIFFICULTY[game.difficulty].aiThreshold;
    let best = null;
    castlesOf(game, fid).forEach((c) => {
      const all = knightsAt(game, c.id).filter((k) => k.faction === fid && !k.acted);
      const free = all.filter((k) => k.hp >= kStats(k).maxHp * 0.5).sort((a, b) => C.knightPower(b) - C.knightPower(a)).slice(0, MAX_KNIGHTS_BATTLE);
      if (!free.length) return;
      const att = C.attackerRoster(game, fid, free.map((k) => k.id));
      const F = sumPower(att);
      D.CASTLES[c.id].links.forEach((t) => {
        if (game.castles[t].owner === fid) return;
        const def = C.defenderRoster(game, t);
        const Dp = sumPower(def) * (1 + 0.08 * game.castles[t].def);
        let ratio = Dp <= 0 ? 99 : (F / Dp) * (0.9 + rnd(game) * 0.2);
        const remain = knightsAt(game, c.id).length - free.length;
        if (remain === 0 && threatOf(game, fid, c.id) > 0 && ratio < 2) return;
        if (ratio < thr) return;
        const score = ratio + D.CASTLES[t].income / 200;
        if (!best || score > best.score) best = { score, from: c.id, to: t, kids: free.map((k) => k.id) };
      });
    });
    return best;
  }
  function aiMove(game, fid) {
    const owned = castlesOf(game, fid);
    const threat = {}, own = {};
    owned.forEach((c) => {
      threat[c.id] = threatOf(game, fid, c.id);
      own[c.id] = knightsAt(game, c.id).reduce((s, k) => s + C.knightPower(k), 0);
    });
    // 前線までの距離
    const dist = {};
    const q = [];
    owned.forEach((c) => { if (threat[c.id] > 0 || D.CASTLES[c.id].links.some((n) => game.castles[n].owner !== fid)) { dist[c.id] = 0; q.push(c.id); } });
    while (q.length) {
      const cur = q.shift();
      D.CASTLES[cur].links.forEach((n) => { if (game.castles[n].owner === fid && dist[n] === undefined) { dist[n] = dist[cur] + 1; q.push(n); } });
    }
    owned.forEach((c) => {
      const ks = knightsAt(game, c.id).filter((k) => k.faction === fid && !k.acted).sort((a, b) => C.knightPower(b) - C.knightPower(a));
      ks.forEach((k) => {
        if (k.acted) return;
        const here = knightsAt(game, c.id).length;
        const links = D.CASTLES[c.id].links.filter((n) => game.castles[n].owner === fid && knightsAt(game, n).length < D.MAX_KNIGHTS_PER_CASTLE);
        let dest = null;
        if (dist[c.id] > 0 && links.length) {
          const closer = links.filter((n) => dist[n] !== undefined && dist[n] < dist[c.id]);
          if (closer.length) dest = closer.sort((a, b) => knightsAt(game, a).length - knightsAt(game, b).length)[0];
        } else if (here >= 3 && links.length) {
          const needy = links.filter((n) => (threat[n] || 0) > (own[n] || 0)).sort((a, b) => (threat[b] - own[b]) - (threat[a] - own[a]));
          if (needy.length && (threat[c.id] || 0) <= own[c.id]) dest = needy[0];
        }
        if (dest !== null && k.hp >= kStats(k).maxHp * 0.6) C.moveKnights(game, fid, [k.id], dest);
        else if (k.hp < kStats(k).maxHp) C.rest(game, k.id);
      });
    });
  }
  C.aiFaction = function* (game, fid, opts) {
    aiManage(game, fid);
    for (let i = 0; i < 4; i++) {
      if (!game.factions[fid].alive) return;
      const plan = aiFindInvasion(game, fid);
      if (!plan) break;
      const r = C.launch(game, fid, plan.kids, plan.to);
      if (!r.ok) break;
      if (r.battle && r.ctx.involvesPlayer && !opts.auto) {
        yield { type: 'battle', battle: r.battle, ctx: r.ctx };
      }
      if (r.battle && !r.battle.finished) BG.autoPlay(r.battle);
      C.resolveBattle(game, r.ctx, r.battle);
      if (game.finished) return;
    }
    aiMove(game, fid);
    aiManage(game, fid);
  };

  /* ---------- 集計 ---------- */
  C.summary = function (game) {
    return {
      turns: game.turn, castles: castlesOf(game, game.player).length, battlesWon: game.stats.battlesWon,
      battlesLost: game.stats.battlesLost, captured: game.stats.captured, lostCastles: game.stats.lostCastles,
      knightsLost: game.stats.knightsLost, monstersLost: game.stats.monstersLost, kills: game.stats.kills,
    };
  };

  /* ---------- セーブ／ロード ---------- */
  const SAVE_APP = 'brigandine-like';
  C.SAVE_KEY = 'brigandine-like-game-save-v1';
  const isNum = (x) => typeof x === 'number' && isFinite(x);
  const isInt = (x, a, b) => Number.isInteger(x) && x >= a && x <= b;
  C.validate = function (s) {
    try {
      if (!s || typeof s !== 'object' || s.v !== 1) return false;
      if (!isInt(s.turn, 1, 100000) || !isInt(s.player, 0, 4) || !D.DIFFICULTY[s.difficulty]) return false;
      if (!isNum(s.rs) || !isNum(s.nextId)) return false;
      if (!Array.isArray(s.factions) || s.factions.length !== D.FACTIONS.length) return false;
      if (!Array.isArray(s.castles) || s.castles.length !== D.CASTLES.length) return false;
      if (!s.knights || typeof s.knights !== 'object' || !s.monsters || typeof s.monsters !== 'object') return false;
      if (!Array.isArray(s.log) || !s.stats || typeof s.stats !== 'object') return false;
      for (const f of s.factions) {
        if (!f || !isNum(f.gold) || !isNum(f.mana) || typeof f.alive !== 'boolean' || !f.items || typeof f.items !== 'object') return false;
        for (const it of Object.keys(D.ITEMS)) if (!isNum(f.items[it])) return false;
      }
      for (let i = 0; i < s.castles.length; i++) {
        const c = s.castles[i];
        if (!c || c.id !== i || !isInt(c.owner, -1, 4) || !isInt(c.def, 0, 20)) return false;
      }
      for (const k of Object.values(s.knights)) {
        if (!k || typeof k.id !== 'string' || !D.CLASSES[k.cls] || !isInt(k.lv, 1, D.KNIGHT_MAX_LV) || !isNum(k.hp) || !isNum(k.exp)) return false;
        if (!isInt(k.castle, 0, 15) || !isInt(k.faction, 0, 4) || !Array.isArray(k.skills) || k.skills.some((x) => !D.SKILLS[x])) return false;
        if (!D.ELEMENTS[k.el] || s.knights[k.id] !== k) return false;
        if (s.castles[k.castle].owner !== k.faction) return false;
      }
      for (const m of Object.values(s.monsters)) {
        if (!m || typeof m.id !== 'string' || !D.SPECIES[m.sp] || !isInt(m.lv, 1, D.MON_MAX_LV) || !isNum(m.hp) || !isNum(m.exp)) return false;
        if (!isInt(m.castle, 0, 15)) return false;
        if (m.owner !== null) {
          const k = s.knights[m.owner];
          if (!k || k.castle !== m.castle) return false;
        }
      }
      for (const l of s.log) if (!l || typeof l.text !== 'string') return false;
      return true;
    } catch (e) { return false; }
  };
  C.normalize = function (s) {
    s.phase = 'player';
    if (!Array.isArray(s.events)) s.events = [];
    if (!Array.isArray(s.freeUsed)) s.freeUsed = [];
    if (!s.tut || typeof s.tut !== 'object') s.tut = { on: false, summoned: true, moved: true, ended: true };
    ['battlesWon', 'battlesLost', 'captured', 'lostCastles', 'knightsLost', 'monstersLost', 'kills', 'startTurn'].forEach((k) => { if (!isNum(s.stats[k])) s.stats[k] = 0; });
    if (s.finished && (typeof s.finished !== 'object' || !['win', 'lose'].includes(s.finished.result))) s.finished = null;
    if (!s.finished) s.finished = null;
    Object.values(s.knights).forEach((k) => { k.acted = !!k.acted; k.cc = !!k.cc; k.lord = !!k.lord; });
    return s;
  };
  C.serialize = function (game) {
    return JSON.stringify({ app: SAVE_APP, version: 1, savedAt: new Date().toISOString(), game });
  };
  C.deserialize = function (text) {
    try {
      const o = JSON.parse(text);
      const s = o && o.app === SAVE_APP && o.game ? o.game : o;
      if (!C.validate(s)) return null;
      return C.normalize(s);
    } catch (e) { return null; }
  };
})(typeof window !== 'undefined' ? window : globalThis);
