/* UI（DOM・描画・操作）。ゲームロジックは engine.js / ai.js に任せる。 */
(function () {
  'use strict';
  const BL = window.BL, D = BL.Data, E = BL.Engine, AI = BL.AI;
  const $ = (s) => document.querySelector(s);
  const SAVE_BATTLE = 'hexsenki-battle-v1', SAVE_SETUP = 'hexsenki-setup-v1', SAVE_SEEN = 'hexsenki-seen-guide-v1';
  const esc = (s) => String(s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const store = {
    get(k) { try { return localStorage.getItem(k); } catch (e) { return null; } },
    set(k, v) { try { localStorage.setItem(k, v); } catch (e) { /* 容量不足などは無視 */ } },
    del(k) { try { localStorage.removeItem(k); } catch (e) { /* ignore */ } },
  };

  // ================= 編成（セットアップ） =================
  const clone = (o) => JSON.parse(JSON.stringify(o));
  function defaultSetup() {
    return { mapId: 'plains', difficulty: 'normal', carry: false, P: normParty(clone(D.Presets.P[0].party)), E: normParty(clone(D.Presets.E[0].party)) };
  }
  function normParty(party) {
    if (!Array.isArray(party)) return null;
    const out = [];
    for (const p of party.slice(0, 2)) {
      if (!p || !D.Knight[p.kid]) return null;
      const mons = [];
      for (const m of (Array.isArray(p.mons) ? p.mons : []).slice(0, 4)) {
        const mm = typeof m === 'string' ? { id: m } : m;
        if (!mm || !D.Monster[mm.id]) return null;
        mons.push({ id: mm.id, lv: Number.isFinite(mm.lv) ? mm.lv : undefined, xp: Number.isFinite(mm.xp) ? mm.xp : 0 });
      }
      out.push({ kid: p.kid, lv: Math.max(1, Math.min(30, Math.floor(Number(p.lv) || 5))), xp: Number.isFinite(p.xp) ? p.xp : 0, mons });
    }
    return out.length ? out : null;
  }
  function normSetup(o) {
    const d = defaultSetup();
    if (!o || typeof o !== 'object') return d;
    const P = normParty(o.P), Eq = normParty(o.E);
    return {
      mapId: D.Maps[o.mapId] ? o.mapId : d.mapId, difficulty: D.Difficulty[o.difficulty] ? o.difficulty : d.difficulty, carry: !!o.carry,
      P: P && !E.validateParty(P).length ? P : d.P, E: Eq && !E.validateParty(Eq).length ? Eq : d.E,
    };
  }
  function loadSetup() { try { return normSetup(JSON.parse(store.get(SAVE_SETUP))); } catch (e) { return defaultSetup(); } }
  function saveSetup() { store.set(SAVE_SETUP, JSON.stringify(setup)); }
  let setup = loadSetup();

  // 戦闘セーブの検証（壊れたデータでも落ちない）
  function validState(s) {
    try {
      if (!s || typeof s !== 'object' || !Array.isArray(s.units) || !s.map || !Array.isArray(s.map.tiles)) return null;
      if (!D.Maps[s.mapId]) return null;
      if (s.map.tiles.length !== s.map.w * s.map.h || s.map.w !== D.Maps[s.mapId].w || s.map.h !== D.Maps[s.mapId].h) return null;
      if (!s.map.tiles.every((t) => D.Terrain[t])) return null;
      if (!s.pending || !Array.isArray(s.pending.P) || !Array.isArray(s.pending.E)) return null;
      if (!Number.isFinite(s.round) || !Number.isFinite(s.seed) || !Array.isArray(s.log)) return null;
      const ids = new Set();
      for (const u of s.units) {
        const tpl = u.kind === 'knight' ? D.Knight[u.tpl] : u.kind === 'monster' ? D.Monster[u.tpl] : null;
        if (!tpl || !['P', 'E'].includes(u.side) || !Number.isFinite(u.hp) || !Number.isFinite(u.lv) || !Number.isInteger(u.col) || !Number.isInteger(u.row)) return null;
        if (!E.inMap(s.map, u.col, u.row) || ids.has(u.id)) return null;
        ids.add(u.id);
        const hp = u.hp, mp = u.mp, st = u.status && typeof u.status === 'object' ? u.status : {}, cd = u.cd && typeof u.cd === 'object' ? u.cd : {};
        E.applyStats(u);
        u.hp = Math.max(0, Math.min(u.maxHp, hp)); if (u.kind === 'knight') u.mp = Math.max(0, Math.min(u.maxMp, Number.isFinite(mp) ? mp : u.maxMp));
        u.status = {}; Object.keys(st).forEach((k) => { if (D.Status[k] && Number.isFinite(st[k])) u.status[k] = st[k]; });
        u.cd = {}; Object.keys(cd).forEach((k) => { if (D.Ability[k] && Number.isFinite(cd[k])) u.cd[k] = cd[k]; });
        u.facing = ((u.facing | 0) % 6 + 6) % 6;
        u.alive = !!u.alive && u.hp > 0; u.moved = !!u.moved; u.acted = !!u.acted; u.retreated = !!u.retreated;
        ['xp', 'gainXp', 'kills', 'dmgDealt', 'startXp'].forEach((k) => { if (!Number.isFinite(u[k])) u[k] = 0; });
        if (!Number.isFinite(u.startLv)) u.startLv = u.lv;
        if (!(u.kind === 'knight' ? D.Knight : D.Monster)[u.startTpl]) u.startTpl = u.tpl;
        const pp = u.prevPos;
        u.prevPos = pp && Number.isInteger(pp.col) && Number.isInteger(pp.row) && E.inMap(s.map, pp.col, pp.row) ? { col: pp.col, row: pp.row, facing: ((pp.facing | 0) % 6 + 6) % 6 } : null;
      }
      for (const u of s.units) if (u.kind === 'monster' && !ids.has(u.leader)) return null;
      if (s.winner) return null;
      if (!['P', 'E'].includes(s.nextSide)) s.nextSide = 'P';
      if (!Number.isFinite(s.maxRounds) || s.maxRounds < 1) s.maxRounds = 20;
      if (!Number.isFinite(s.nextId)) s.nextId = Math.max(...s.units.map((u) => u.id)) + 1;
      for (const side of ['P', 'E']) { s.pending[side] = s.pending[side].filter((id) => ids.has(id)); }
      if (s.actor != null && !ids.has(s.actor)) return null;
      if (s.actor != null && !E.getUnit(s, s.actor).alive) return null;
      if (!s.units.some((u) => u.kind === 'knight' && u.side === 'P') || !s.units.some((u) => u.kind === 'knight' && u.side === 'E')) return null;
      s.log = s.log.map(String).slice(-400);
      if (!D.Difficulty[s.difficulty]) s.difficulty = 'normal';
      return s;
    } catch (e) { return null; }
  }
  function loadBattle() { try { return validState(JSON.parse(store.get(SAVE_BATTLE))); } catch (e) { return null; } }
  function saveBattle() { if (st && !st.winner) store.set(SAVE_BATTLE, JSON.stringify(st)); else store.del(SAVE_BATTLE); }

  // ================= 画面切替・共通UI =================
  function show(id) {
    document.querySelectorAll('.screen').forEach((s) => s.classList.toggle('active', s.id === id));
    window.scrollTo(0, 0);
    if (id === 'screen-title') $('#btn-continue').hidden = !loadBattle();
  }
  function toast(msg) {
    const t = $('#toast'); t.textContent = msg; t.hidden = false;
    clearTimeout(toast.t); toast.t = setTimeout(() => { t.hidden = true; }, 1800);
  }
  function modal(html, buttons) {
    $('#modal-body').innerHTML = html;
    const b = $('#modal-btns'); b.innerHTML = '';
    (buttons || [{ label: '閉じる' }]).forEach((bt) => {
      const el = document.createElement('button');
      el.className = 'btn' + (bt.primary ? ' primary' : '') + (bt.danger ? ' danger' : '');
      el.textContent = bt.label;
      el.onclick = () => { if (!bt.keep) closeModal(); if (bt.fn) bt.fn(); };
      b.appendChild(el);
    });
    $('#modal').hidden = false;
  }
  function closeModal() { $('#modal').hidden = true; }

  // ================= 編成画面 =================
  const optName = (id) => D.Monster[id].name + '（コスト' + D.Monster[id].cost + '・' + D.Element[D.Monster[id].el].name + '）';
  function renderSetup() {
    const mapBtns = Object.values(D.Maps).map((m) => `<button class="chip ${setup.mapId === m.id ? 'sel' : ''}" data-set="map" data-v="${m.id}">${m.name}<small>${m.desc}</small></button>`).join('');
    const diffBtns = Object.keys(D.Difficulty).map((k) => `<button class="chip ${setup.difficulty === k ? 'sel' : ''}" data-set="diff" data-v="${k}">${D.Difficulty[k].name}<small>敵Lv ${D.Difficulty[k].enemyLv >= 0 ? '+' : ''}${D.Difficulty[k].enemyLv}${k === 'easy' ? '・AIは単純' : k === 'hard' ? '・AIは連携' : ''}</small></button>`).join('');
    const partyHtml = (side) => {
      const label = side === 'P' ? '自軍' : '敵軍';
      const presets = D.Presets[side].map((p, i) => `<button class="chip" data-set="preset" data-side="${side}" data-v="${i}">${p.name}</button>`).join('');
      const cards = setup[side].map((p, i) => {
        const kn = D.Knight[p.kid];
        const cost = E.partyCost(p.mons);
        const knOpts = Object.keys(D.Knight).map((k) => `<option value="${k}" ${k === p.kid ? 'selected' : ''}>${D.Knight[k].name}（${D.Knight[k].cls}）</option>`).join('');
        const slots = [0, 1, 2, 3].map((j) => {
          const cur = p.mons[j] ? p.mons[j].id : '';
          const opts = '<option value="">（なし）</option>' + Object.keys(D.Monster).map((m) => `<option value="${m}" ${m === cur ? 'selected' : ''}>${optName(m)}</option>`).join('');
          return `<select data-set="mon" data-side="${side}" data-i="${i}" data-j="${j}">${opts}</select>`;
        }).join('');
        return `<div class="kcard"><div class="row"><select data-set="knight" data-side="${side}" data-i="${i}">${knOpts}</select>
          <span class="stepper">Lv <button class="btn small" data-set="lv" data-side="${side}" data-i="${i}" data-v="-1">−</button><b>${p.lv}</b><button class="btn small" data-set="lv" data-side="${side}" data-i="${i}" data-v="1">＋</button></span>
          ${setup[side].length > 1 ? `<button class="btn small" data-set="rmk" data-side="${side}" data-i="${i}">外す</button>` : ''}</div>
          <div style="font-size:12px;color:var(--muted)">${esc(kn.desc)} 指揮範囲${kn.cmd}／魔法：${kn.spells.map((s) => D.Spell[s].name).join('・')}</div>
          <div class="row">統率 <span class="cost ${cost > kn.lead ? 'over' : ''}">${cost}/${kn.lead}</span></div>
          <div class="mons">${slots}</div></div>`;
      }).join('');
      const add = setup[side].length < 2 ? `<button class="btn small" data-set="addk" data-side="${side}">＋ 騎士を追加</button>` : '';
      return `<div class="party ${side}"><h3>${label}の編成</h3><div class="opt-row">${presets}</div>${cards}${add}</div>`;
    };
    const lvNote = setup.carry ? '（経験値を引き継ぎ中）' : '';
    $('#setup-body').innerHTML = `<h3>マップ</h3><div class="opt-row">${mapBtns}</div>
      <h3>難易度</h3><div class="opt-row">${diffBtns}</div>
      ${partyHtml('P')}${partyHtml('E')}
      <label style="display:flex;gap:8px;align-items:center;margin:10px 0"><input type="checkbox" id="chk-carry" ${setup.carry ? 'checked' : ''} style="width:22px;height:22px"> 戦闘後のレベル・進化を次の戦闘に引き継ぐ ${lvNote}</label>
      <button class="btn small" data-set="reset">編成を初期化</button>
      <div id="setup-err" class="err"></div>`;
  }
  function onSetupClick(e) {
    const t = e.target.closest('[data-set]'); if (!t) return;
    const k = t.dataset.set, side = t.dataset.side, i = +t.dataset.i;
    if (k === 'map') setup.mapId = t.dataset.v;
    else if (k === 'diff') setup.difficulty = t.dataset.v;
    else if (k === 'preset') setup[side] = normParty(clone(D.Presets[side][+t.dataset.v].party));
    else if (k === 'lv') { const p = setup[side][i]; p.lv = Math.max(1, Math.min(30, p.lv + +t.dataset.v)); p.xp = 0; p.mons.forEach((m) => { delete m.lv; m.xp = 0; }); }
    else if (k === 'rmk') setup[side].splice(i, 1);
    else if (k === 'addk') {
      const used = new Set(setup[side].map((p) => p.kid));
      const kid = Object.keys(D.Knight).find((x) => !used.has(x));
      setup[side].push({ kid, lv: setup[side][0].lv, mons: [] });
    } else if (k === 'reset') setup = defaultSetup();
    else return;
    saveSetup(); renderSetup();
  }
  function onSetupChange(e) {
    const t = e.target;
    if (t.id === 'chk-carry') { setup.carry = t.checked; saveSetup(); renderSetup(); return; }
    if (!t.dataset || !t.dataset.set) return;
    const side = t.dataset.side, i = +t.dataset.i;
    if (t.dataset.set === 'knight') {
      if (setup[side].some((p, idx) => idx !== i && p.kid === t.value)) { toast('同じ騎士は2人入れられません'); renderSetup(); return; }
      setup[side][i].kid = t.value;
    } else if (t.dataset.set === 'mon') {
      const j = +t.dataset.j, mons = setup[side][i].mons;
      const arr = [0, 1, 2, 3].map((x) => (x === j ? (t.value ? { id: t.value, xp: 0 } : null) : mons[x] || null));
      setup[side][i].mons = arr.filter(Boolean);
    }
    saveSetup(); renderSetup();
  }

  // ================= 戦闘 =================
  let st = null;
  const ui = { mode: 'main', sel: null, pathKey: null, dests: new Set(), reach: null, skill: null, target: null, speed: 1, skip: false, busy: false, auto: false,
    showCmd: false, areaFx: null, banner: '', tile: null, disp: { pos: {}, hp: {}, alive: {}, gone: {}, fade: {}, flash: {} } };
  const R = 20, HW = Math.sqrt(3) * R, VS = 1.5 * R;
  const ctr = (c, r) => ({ x: HW / 2 + (c + 0.5 * (r & 1)) * HW, y: R + r * VS });
  const hexPts = (cx, cy, rr) => [0, 1, 2, 3, 4, 5].map((i) => { const a = (Math.PI / 180) * (60 * i - 30); return (cx + rr * Math.cos(a)).toFixed(1) + ',' + (cy + rr * Math.sin(a)).toFixed(1); }).join(' ');
  const sleep = (ms) => (ui.skip ? Promise.resolve() : new Promise((r) => setTimeout(r, ms / ui.speed)));
  const actor = () => (st ? E.currentActor(st) : null);
  const myTurn = () => { const a = actor(); return !!a && a.side === 'P' && !ui.auto && !ui.busy && !st.winner; };

  function startBattle(state, resumed) {
    st = state; ui.mode = 'main'; ui.sel = null; ui.pathKey = null; ui.target = null; ui.skill = null; ui.busy = false; ui.skip = false; ui.auto = false;
    ui.showCmd = false; ui.areaFx = null; ui.banner = ''; ui.tile = null; clearDisp();
    show('screen-battle'); setupBoard(); $('#btn-auto').textContent = 'オート:OFF'; $('#btn-auto').classList.remove('on');
    $('#miniLog').innerHTML = ''; draw(); renderQueue(); updatePanel();
    const intro = () => {
      const seen = store.get(SAVE_SEEN);
      const guide = seen ? '' : `<h3>はじめての操作</h3><ol style="padding-left:20px;margin:4px 0">
        <li>画面上の<b>行動順</b>（左が今動くユニット）に従い、敵と<b>1体ずつ交互</b>に動きます。</li>
        <li><b>青いマス</b>を<b>2回タップ</b>で移動（1回目は経路の確認）。</li>
        <li>「攻撃」→赤いマスの敵をタップ→<b>命中率・ダメージ・反撃</b>を見て決定。</li>
        <li>「魔法/技」は範囲を確認してから発動。「待機」で手番終了。</li></ol>`;
      const mp = D.Maps[st.mapId];
      modal(`<h2>${resumed ? '戦闘を再開' : '戦闘開始'}：${esc(st.map.name)}</h2>
        <p>🏆 <b>勝利条件</b>：敵の騎士を全滅させる<br>💀 <b>敗北条件</b>：自軍の騎士が全滅する／撤退する<br>⏱ <b>制限</b>：${st.maxRounds}ラウンド（超えると残存戦力で判定）<br>現在：ラウンド${st.round}／難易度 ${D.Difficulty[st.difficulty].name}</p>${guide}`,
        [{ label: '戦闘開始', primary: true, fn: () => { store.set(SAVE_SEEN, '1'); advance(); } }]);
    };
    intro();
  }
  function newBattle() {
    const errs = E.validateParty(setup.P).concat(E.validateParty(setup.E));
    if (errs.length) { $('#setup-err').textContent = errs.join(' / '); return; }
    const state = E.create({ mapId: setup.mapId, difficulty: setup.difficulty, P: clone(setup.P), E: clone(setup.E), seed: (Math.random() * 4294967296) >>> 0 });
    E.start(state);
    startBattle(state, false);
  }
  function setupBoard() {
    const w = st.map.w, h = st.map.h;
    const vw = (w + 0.5) * HW, vh = R * 2 + (h - 1) * VS;
    const svg = $('#board'); svg.setAttribute('viewBox', `0 0 ${vw.toFixed(1)} ${vh.toFixed(1)}`);
    svg.dataset.vw = vw; svg.dataset.vh = vh;
  }
  function clearDisp() { ui.disp = { pos: {}, hp: {}, alive: {}, gone: {}, fade: {}, flash: {} }; }
  function snapshot() {
    clearDisp();
    st.units.forEach((u) => { ui.disp.pos[u.id] = { col: u.col, row: u.row }; ui.disp.hp[u.id] = u.hp; ui.disp.alive[u.id] = u.alive; });
  }

  // ----- 描画 -----
  function terrainDeco(t, cx, cy) {
    switch (t) {
      case 'forest': return `<circle cx="${cx - 5}" cy="${cy + 2}" r="6" fill="#2f6b34"/><circle cx="${cx + 5}" cy="${cy - 2}" r="7" fill="#3a7d3e"/><circle cx="${cx}" cy="${cy + 6}" r="4.5" fill="#2a5f2e"/>`;
      case 'mountain': return `<path d="M${cx - 12},${cy + 8} L${cx - 2},${cy - 10} L${cx + 4},${cy} L${cx + 8},${cy - 5} L${cx + 14},${cy + 8} Z" fill="#7e6f61"/><path d="M${cx - 2},${cy - 10} l-4,8 l4,-2 l3,3 z" fill="#e8e8f0"/>`;
      case 'water': return `<path d="M${cx - 10},${cy - 2} q3,-4 5,0 t5,0 t5,0 M${cx - 8},${cy + 5} q3,-4 5,0 t5,0" stroke="#d9ecff" stroke-width="1.6" fill="none"/>`;
      case 'wall': return `<rect x="${cx - 11}" y="${cy - 9}" width="22" height="18" fill="#5c6070"/><path d="M${cx - 11},${cy} h22 M${cx - 4},${cy - 9} v9 M${cx + 5},${cy} v9" stroke="#2c2f3a" stroke-width="1.3"/>`;
      case 'gate': return `<rect x="${cx - 10}" y="${cy - 9}" width="20" height="18" fill="#6a4a2a"/><path d="M${cx - 6},${cy + 9} v-9 a6,6 0 0 1 12,0 v9z" fill="#2b1c0e"/>`;
      case 'bridge': return `<rect x="${cx - 13}" y="${cy - 7}" width="26" height="14" fill="#a8803f"/><path d="M${cx - 8},${cy - 7} v14 M${cx - 2},${cy - 7} v14 M${cx + 4},${cy - 7} v14 M${cx + 10},${cy - 7} v14" stroke="#6b4e22" stroke-width="1.3"/>`;
      default: return '';
    }
  }
  function overlays() {
    const m = new Map(); // key -> [classes]
    const add = (c, r, cls) => { const k = E.key(c, r); if (!m.has(k)) m.set(k, []); m.get(k).push(cls); };
    const a = actor();
    const inspect = ui.sel != null ? E.getUnit(st, ui.sel) : null;
    if (ui.showCmd || (inspect && inspect.alive && inspect !== a && ui.mode === 'main')) {
      const base = inspect || a;
      const kn = base ? E.knightOf(st, base) : null;
      if (kn && kn.alive) for (let r = 0; r < st.map.h; r++) for (let c = 0; c < st.map.w; c++) if (E.dist(kn, { col: c, row: r }) <= kn.cmd) add(c, r, 'cmd');
    }
    if (a && myTurn()) {
      if (ui.mode === 'main') {
        if (!a.moved && !a.acted) ui.dests.forEach((k) => { if (k !== E.keyOf(a)) { const [c, r] = k.split(',').map(Number); add(c, r, 'mv'); } });
        E.attackTargets(st, a).forEach((t) => add(t.col, t.row, 'atk0'));
      } else if (ui.mode === 'attack') {
        E.attackTargets(st, a).forEach((t) => add(t.col, t.row, 'atk'));
        E.tilesInRange(st, a, a.range[0], a.range[1]).forEach((t) => add(t.col, t.row, 'rng'));
      } else if (ui.mode === 'skill' && ui.skill) {
        const sk = E.skillsOf(a).find((s) => s.id === ui.skill);
        E.skillTargetTiles(st, a, sk).forEach((t) => add(t.col, t.row, 'rng'));
        if (ui.target) E.areaTiles(st, sk.def.target === 'self' ? 'single' : sk.def.shape, ui.target).forEach((t) => add(t.col, t.row, 'area'));
      } else if (ui.mode === 'face') {
        E.neighbors(st, a).forEach((n) => add(n.col, n.row, 'rng'));
      }
    }
    if (ui.areaFx) ui.areaFx.forEach((t) => add(t.col, t.row, 'fx'));
    return m;
  }
  function posOf(u) { return ui.disp.pos[u.id] || u; }
  function drawUnit(u, a) {
    const p = posOf(u), cc = ctr(p.col, p.row);
    const hpv = ui.disp.hp[u.id] != null ? ui.disp.hp[u.id] : u.hp;
    const frac = Math.max(0, Math.min(1, hpv / u.maxHp));
    const ang = -60 * u.facing * Math.PI / 180;
    const fx = cc.x + Math.cos(ang) * 15.5, fy = cc.y + Math.sin(ang) * 15.5;
    const tri = `${(fx + Math.cos(ang) * 4).toFixed(1)},${(fy + Math.sin(ang) * 4).toFixed(1)} ${(fx + Math.cos(ang + 2.2) * 4).toFixed(1)},${(fy + Math.sin(ang + 2.2) * 4).toFixed(1)} ${(fx + Math.cos(ang - 2.2) * 4).toFixed(1)},${(fy + Math.sin(ang - 2.2) * 4).toFixed(1)}`;
    const stKeys = Object.keys(u.status);
    const stTxt = stKeys.map((k) => D.Status[k].name + u.status[k]).join(' ');
    const isAct = a && a.id === u.id;
    const done = u.acted && !isAct;
    const cls = ['unit', u.side, u.kind, ui.disp.fade[u.id] ? 'fade' : '', ui.disp.flash[u.id] ? 'flash' : '', done ? 'done' : ''].join(' ');
    const hpColor = frac > 0.5 ? '#3fb97a' : frac > 0.25 ? '#e5b829' : '#e5533d';
    return `<g class="${cls}" data-c="${p.col}" data-r="${p.row}">
      ${isAct ? `<circle class="ring" cx="${cc.x}" cy="${cc.y}" r="16"/>` : ''}${ui.sel === u.id && !isAct ? `<circle class="ring sel" cx="${cc.x}" cy="${cc.y}" r="16"/>` : ''}
      <circle class="body" cx="${cc.x}" cy="${cc.y}" r="12.5" style="stroke:${D.Element[u.el].color}"/>
      <text class="glyph" x="${cc.x}" y="${cc.y + 0.5}">${esc(u.glyph)}</text>
      <polygon points="${tri}" fill="#fff"/>
      ${u.kind === 'knight' ? `<text x="${cc.x + 9}" y="${cc.y - 9}" font-size="10" fill="#ffd23f" style="paint-order:stroke;stroke:#000;stroke-width:2px">♛</text>` : ''}
      <rect class="hpbg" x="${cc.x - 11}" y="${cc.y + 13}" width="22" height="4" rx="1"/><rect x="${cc.x - 11}" y="${cc.y + 13}" width="${(22 * frac).toFixed(1)}" height="4" rx="1" fill="${hpColor}"/>
      ${stTxt ? `<text class="stt" x="${cc.x}" y="${cc.y - 15}">${esc(stTxt)}</text>` : ''}</g>`;
  }
  function draw() {
    if (!st) return;
    const a = actor();
    const ov = overlays();
    let tiles = '', over = '', labels = '';
    for (let r = 0; r < st.map.h; r++) for (let c = 0; c < st.map.w; c++) {
      const tk = st.map.tiles[r * st.map.w + c], T = D.Terrain[tk], cc = ctr(c, r);
      tiles += `<g data-c="${c}" data-r="${r}"><polygon class="hex" points="${hexPts(cc.x, cc.y, R - 0.4)}" fill="${T.color}"/>${terrainDeco(tk, cc.x, cc.y)}</g>`;
      const cl = ov.get(E.key(c, r));
      if (cl) cl.forEach((x) => { over += `<polygon class="hex ov-${x}" points="${hexPts(cc.x, cc.y, R - 1)}" data-c="${c}" data-r="${r}"/>`; });
    }
    let path = '';
    if (ui.pathKey && ui.reach && a) {
      const pts = E.pathTo(ui.reach, ui.pathKey).map((p) => { const q = ctr(p.col, p.row); return q.x.toFixed(1) + ',' + q.y.toFixed(1); });
      if (pts.length > 1) path = `<polyline class="pathline" points="${pts.join(' ')}"/>`;
    }
    const units = st.units.filter((u) => u.alive || (ui.disp.alive[u.id] && !ui.disp.gone[u.id])).sort((x, y) => posOf(x).row - posOf(y).row).map((u) => drawUnit(u, a)).join('');
    $('#board').innerHTML = tiles + over + path + units;
  }
  function popup(c, r, text, cls) {
    if (ui.skip) return;
    const cc = ctr(c, r), vw = +$('#board').dataset.vw, vh = +$('#board').dataset.vh;
    const d = document.createElement('div');
    d.className = 'pop ' + cls; d.textContent = text;
    d.style.left = (cc.x / vw * 100) + '%'; d.style.top = (cc.y / vh * 100) + '%';
    $('#fx').appendChild(d);
    setTimeout(() => d.remove(), 950);
  }
  function renderQueue() {
    if (!st) return;
    const q = E.previewQueue(st, 9);
    let html = '', lastRound = null;
    q.forEach((it, i) => {
      const u = E.getUnit(st, it.id);
      if (lastRound != null && it.round !== lastRound) html += `<span class="q-sep">R${it.round}▶</span>`;
      lastRound = it.round;
      html += `<div class="q ${u.side} ${u.kind} ${i === 0 && st.actor != null ? 'cur' : ''} ${ui.sel === u.id ? 'sel' : ''}" data-uid="${u.id}" title="${esc(u.name)}">${esc(u.glyph)}</div>`;
    });
    const a = actor();
    $('#queue').innerHTML = html;
    $('#roundInfo').innerHTML = `<span>ラウンド ${st.round}／${st.maxRounds}　${esc(st.map.name)}</span><span>${a ? (a.side === 'P' ? '▶ 自軍' : '▶ 敵軍') + 'の手番：' + esc(a.name) : ''}</span>`;
  }

  // ----- パネル -----
  const elTag = (el) => `<span class="tag el" style="background:${D.Element[el].color}">${D.Element[el].name}</span>`;
  function unitCardHtml(u) {
    const e = E.eff(st, u);
    const tb = E.terrainBonus(st, u);
    const kn = u.kind === 'monster' ? E.getUnit(st, u.leader) : null;
    const sts = Object.keys(u.status).map((k) => `<span class="tag st">${D.Status[k].name} 残り${u.status[k]}手番</span>`).join('');
    const abil = u.abil.map((a) => `<span class="tag" title="${esc(D.Ability[a].desc)}">${D.Ability[a].name}${D.Ability[a].active && u.cd[a] ? '(あと' + u.cd[a] + ')' : ''}</span>`).join('');
    const spells = u.kind === 'knight' ? u.spells.map((s) => `<span class="tag">${D.Spell[s].name}(MP${D.Spell[s].mp})</span>`).join('') : '';
    const hpf = Math.max(0, u.hp / u.maxHp * 100);
    return `<div class="nm">${u.side === 'P' ? '🟦' : '🟥'} ${esc(u.name)} ${elTag(u.el)} <span style="font-weight:400">${u.kind === 'knight' ? esc(u.cls) : 'モンスター'} Lv${u.lv}</span>${u.alive ? '' : '（戦闘不能）'}</div>
      <div class="bar-hp"><i style="width:${hpf}%"></i></div>
      <div class="stats"><span>HP ${u.hp}/${u.maxHp}</span>${u.kind === 'knight' ? `<span>MP ${u.mp}/${u.maxMp}</span>` : ''}<span>攻${Math.round(e.atk)}</span><span>防${Math.round(e.def)}</span><span>魔${Math.round(e.mag)}</span><span>速${u.spd}</span><span>移動${e.mov}</span><span>射程${u.range[0] === u.range[1] ? u.range[0] : u.range[0] + '-' + u.range[1]}</span></div>
      <div>地形：${tb.name}（防御${tb.def >= 0 ? '+' : ''}${tb.def}% 回避${tb.eva >= 0 ? '+' : ''}${tb.eva}）${u.kind === 'knight' ? ' 指揮範囲' + u.cmd + 'マス・統率' + u.lead : kn ? ' 指揮下：' + esc(kn.name) + (e.inCmd ? '（範囲内：能力+15%）' : '（<span style="color:#ff9b8f">範囲外：補正なし・移動-1・技不可</span>）') : ''}</div>
      <div>${sts || '<span class="tag">状態異常なし</span>'}${abil}${spells}</div>`;
  }
  function hintText(a) {
    if (!a) return '';
    if (st.winner) return '戦闘終了';
    if (ui.auto) return 'オートバトル中（自軍もAIが操作します）';
    if (a.side !== 'P') return '敵の行動中…（スキップで早送り）';
    switch (ui.mode) {
      case 'attack': return '攻撃する敵（赤いマス）をタップ。やめるには「戻る」。';
      case 'skill': return ui.skill ? (ui.target ? '範囲（橙）を確認して「発動」。別の対象をタップで変更。' : '対象のマス（紫）をタップ。') : '使う魔法・技を選んでください。';
      case 'face': return '向けたい方向の隣のマスをタップ（向きで側面・背面攻撃の補正が変わります）。';
      default:
        if (ui.pathKey) return '同じ青いマスをもう一度タップ、または「ここへ移動」で移動確定。';
        if (a.acted) return '';
        return a.moved ? '攻撃・魔法・待機を選んでください。移動は「取消」でやり直せます。' : '【あなたの手番】青いマスをタップ→もう一度タップで移動。移動しなくても攻撃できます。';
    }
  }
  const pct = (n) => Math.round(n) + '%';
  function previewHtml(a) {
    if (!a || !myTurn()) return '';
    if (ui.mode === 'attack' && ui.target != null) {
      const t = E.getUnit(st, ui.target);
      const p = E.previewAttack(st, a, t);
      const rel = ['正面', '斜め前', '側面（+10命中/+10%ダメ）', '背面（+20命中/+25%ダメ）'][p.rel];
      let h = `<b>${esc(t.name)}</b> に攻撃：命中 <b>${pct(p.hit)}</b>／ダメージ <b>${p.dmg}</b>（クリティカル ${pct(p.crit)}で${p.dmgCrit}）${p.kill ? ' <b style="color:#ff9b8f">撃破可能！</b>' : ''}<br>
        属性：${p.el > 1 ? '有利×1.3' : p.el < 1 ? '不利×0.75' : '等倍'}／地形：${esc(p.terr.name)}（防御${p.terr.def}%・回避${p.terr.eva}）／向き：${rel}<br>`;
      if (p.counter) h += `反撃あり：命中 ${pct(p.counter.hit)}／ダメージ約 <b>${p.counter.dmg}</b>${p.counter.dmg >= a.hp ? ' <b style="color:#ff9b8f">（危険！）</b>' : ''}`;
      else h += `反撃なし（${t.status.paralyze ? '麻痺中' : '相手の射程外'}）`;
      if (p.dist > 1 && a.range[0] >= 2) h += `<br>距離${p.dist}：遠距離ダメージ減衰あり`;
      return h;
    }
    if (ui.mode === 'skill' && ui.skill && ui.target) {
      const sk = E.skillsOf(a).find((s) => s.id === ui.skill);
      const pv = E.previewSkill(st, a, sk, ui.target);
      let h = `<b>${sk.def.name}</b>（${E.SHAPE_NAME[sk.def.shape]}）${sk.def.mp ? 'MP' + sk.def.mp : 'クールダウン' + sk.def.cd}<br>`;
      pv.forEach((x) => {
        h += `・${esc(x.unit.name)}：` + (x.kind === 'damage' ? `命中${pct(x.hit)} ダメージ${x.dmg}${x.el > 1 ? '［有利］' : x.el < 1 ? '［不利］' : ''}${x.kill ? ' 撃破！' : ''}${x.status ? ' ＋' + Object.keys(x.status).map((k) => D.Status[k].name + x.status[k] + '手番').join('') + (x.chance < 100 ? '(' + x.chance + '%)' : '') : ''}`
          : x.kind === 'heal' ? `回復 +${x.amount}` : `${Object.keys(x.status).map((k) => D.Status[k].name + x.status[k] + '手番').join('')}`) + '<br>';
      });
      return h + '<span style="color:var(--muted)">魔法・技に反撃はありません</span>';
    }
    if (ui.mode === 'main' && ui.pathKey && ui.reach) {
      const n = ui.reach.get(ui.pathKey);
      const mv = E.eff(st, a).mov;
      return `移動：コスト <b>${n.cost}/${mv}</b>　行き先の地形：${esc(E.terrainAt(st, n.col, n.row).name)}（防御${E.terrainBonus(st, Object.assign({}, a, { col: n.col, row: n.row })).def}%）`;
    }
    if (ui.tile) { const T = E.terrainAt(st, ui.tile.col, ui.tile.row); return `<b>${T.name}</b>：移動コスト${T.cost >= 99 ? '通行不可（飛行は1）' : T.cost}／防御+${T.def}%／回避+${T.eva}／高さ${T.h}`; }
    return '';
  }
  function actionsHtml(a) {
    if (!a || st.winner) return '';
    if (!myTurn()) return '';
    const B = (act, label, cls, sub, dis) => `<button class="btn ${cls || ''}" data-bact="${act}" ${dis ? 'disabled' : ''}>${label}${sub ? `<span class="sub">${sub}</span>` : ''}</button>`;
    if (ui.mode === 'attack') {
      return (ui.target != null ? B('confirm-attack', '⚔ 攻撃する', 'primary half') : '') + B('back', '戻る', ui.target != null ? '' : 'wide');
    }
    if (ui.mode === 'skill') {
      if (!ui.skill) {
        const sks = E.skillsOf(a);
        return sks.map((sk) => { const us = E.skillUsable(st, a, sk); const d = sk.def; return B('skill:' + sk.id, d.name, '', (d.mp ? 'MP' + d.mp : 'CD' + d.cd) + '・射程' + d.range[0] + '-' + d.range[1] + '・' + E.SHAPE_NAME[d.shape || 'single'] + (us.ok ? '' : '・' + us.why), !us.ok); }).join('') + B('back', '戻る', 'wide');
      }
      return (ui.target ? B('confirm-skill', '✨ 発動', 'primary half') : '') + B('back', '戻る', ui.target ? '' : 'wide');
    }
    if (ui.mode === 'face') return B('back', '戻る', 'wide');
    const hasSk = E.skillsOf(a).length > 0;
    let h = '';
    if (ui.pathKey) h += B('go', '▶ ここへ移動', 'primary wide');
    h += B('attack', '⚔ 攻撃', '', E.attackTargets(st, a).length ? '射程内に' + E.attackTargets(st, a).length + '体' : '対象なし', a.acted || a.status.paralyze);
    h += B('skill', '✨ 魔法/技', '', hasSk ? '' : 'なし', a.acted || !hasSk);
    h += B('wait', '⏸ 待機', '', '手番を終える');
    h += B('undo', '↩ 取消', '', '移動をやり直す', !a.moved || a.acted);
    h += B('face', '🧭 向き', '', '向きを決めて終了');
    h += B('info', 'ℹ 詳細', '', '勝利条件など');
    return h;
  }
  function updatePanel() {
    if (!st) return;
    const a = actor();
    const inspect = (ui.sel != null && E.getUnit(st, ui.sel)) || a;
    $('#hint').textContent = hintText(a);
    $('#unitCard').innerHTML = inspect ? unitCardHtml(inspect) : '';
    $('#preview').innerHTML = previewHtml(a);
    $('#actions').innerHTML = actionsHtml(a);
    $('#btn-cmd').classList.toggle('on', ui.showCmd);
    $('#btn-skip').classList.toggle('on', ui.skip);
    renderQueue();
    const lines = st.log.slice(-4);
    $('#miniLog').innerHTML = lines.map((l) => `<div>${esc(l)}</div>`).join('');
  }
  function refresh() { updatePanel(); draw(); }

  // ----- 進行 -----
  async function play(events) {
    for (const ev of events) {
      if (!st) return;
      switch (ev.t) {
        case 'turn': break;
        case 'act': {
          ui.banner = esc(E.getUnit(st, ev.id).name) + (ev.name === '攻撃' ? ' の攻撃' : '「' + esc(ev.name) + '」');
          $('#banner').innerHTML = ui.skip ? '' : `<span>${ui.banner}</span>`;
          if (ev.area && ev.name !== '攻撃') { ui.areaFx = ev.area; draw(); await sleep(380); ui.areaFx = null; }
          else { await sleep(150); }
          break;
        }
        case 'move': {
          const u = E.getUnit(st, ev.id);
          for (let i = 1; i < ev.path.length; i++) { ui.disp.pos[u.id] = ev.path[i]; draw(); await sleep(115); }
          delete ui.disp.pos[u.id]; draw();
          break;
        }
        case 'dmg': {
          const u = E.getUnit(st, ev.id);
          ui.disp.hp[u.id] = ev.hp; ui.disp.flash[u.id] = true;
          popup(u.col, u.row, (ev.crit ? '💥' : '') + ev.amount, ev.crit ? 'crit' : 'dmg');
          draw(); await sleep(ev.crit ? 520 : 380); delete ui.disp.flash[u.id]; draw();
          break;
        }
        case 'miss': { const u = E.getUnit(st, ev.id); popup(u.col, u.row, 'MISS', 'miss'); await sleep(260); break; }
        case 'heal': { const u = E.getUnit(st, ev.id); ui.disp.hp[u.id] = ev.hp; popup(u.col, u.row, '+' + ev.amount, 'heal'); draw(); await sleep(380); break; }
        case 'status': { const u = E.getUnit(st, ev.id); if (ev.turns > 0) popup(u.col, u.row, D.Status[ev.status].name, 'st'); break; }
        case 'die': { const u = E.getUnit(st, ev.id); ui.disp.fade[u.id] = true; ui.disp.hp[u.id] = 0; draw(); await sleep(480); ui.disp.gone[u.id] = true; draw(); break; }
        case 'log': appendMini(ev.text); break;
        default: break;
      }
    }
    $('#banner').innerHTML = '';
    clearDisp();
    draw();
  }
  function appendMini(text) {
    const box = $('#miniLog'); const d = document.createElement('div'); d.textContent = text; box.appendChild(d);
    while (box.children.length > 4) box.removeChild(box.firstChild);
  }
  async function exec(fn) {
    if (ui.busy) return false;
    snapshot();
    const r = fn();
    if (r.error) { clearDisp(); toast(r.error); return false; }
    ui.busy = true; ui.pathKey = null; ui.target = null; ui.skill = null; ui.mode = 'main'; ui.tile = null;
    await play(r.events);
    ui.busy = false;
    return true;
  }
  async function advance() {
    if (!st) return;
    let guard = 0;
    for (;;) {
      if (!st) return;
      if (st.winner) { saveBattle(); refresh(); return finish(); }
      let a = actor();
      if (!a) { E.nextActor(st, []); a = actor(); if (!a && !st.winner) { toast('戦闘を続行できません'); return; } if (!a) continue; }
      saveBattle();
      if (a.side === 'E' || ui.auto) {
        ui.busy = true; ui.mode = 'main'; ui.sel = a.id; ui.pathKey = null; ui.target = null; ui.skill = null; ui.tile = null;
        refresh();
        await sleep(280);
        snapshot();
        let r = AI.takeTurn(st);
        if (r.error) { console.warn('AI error', r.error); r = E.wait(st, E.currentActor(st)); if (r.error) { console.error(r.error); break; } }
        await play(r.events || []);
        ui.busy = false;
        if (++guard % 8 === 0) await new Promise((res) => setTimeout(res, 0));
        continue;
      }
      beginPlayerTurn(a);
      return;
    }
  }
  function beginPlayerTurn(a) {
    ui.busy = false; ui.skip = false; ui.mode = 'main'; ui.sel = a.id; ui.pathKey = null; ui.target = null; ui.skill = null; ui.tile = null;
    ui.reach = a.moved || a.acted ? null : E.reach(st, a);
    ui.dests = new Set(a.moved || a.acted ? [] : E.destinations(st, a).map((d) => d.key));
    refresh();
  }

  async function finish() {
    ui.busy = true;
    store.del(SAVE_BATTLE);
    const res = E.computeResults(st);
    if (setup.carry && st.winner !== undefined) applyCarry(res);
    const win = st.winner === 'P', draw_ = st.winner === 'draw';
    const rows = res.map((r) => {
      const lvTxt = r.lv > r.startLv ? `<span class="up">Lv${r.startLv}→${r.lv}↑</span>` : `Lv${r.lv}`;
      const evo = r.evolved ? `<br><span class="evo">★進化！ ${esc(r.name)} → ${esc(r.newName)}</span>` : '';
      const dst = r.lv > r.startLv || r.evolved ? `<br><small>HP${r.statsBefore.hp}→${r.statsAfter.hp} 攻${r.statsBefore.atk}→${r.statsAfter.atk} 防${r.statsBefore.def}→${r.statsAfter.def}</small>` : '';
      return `<tr><td>${esc(r.name)}${r.alive ? '' : '（撤退/戦闘不能）'}</td><td>+${r.gained}EXP</td><td>${lvTxt}${evo}${dst}</td><td>撃破${r.kills}</td></tr>`;
    }).join('');
    const title = st.retreated ? '撤退' : win ? '勝利！' : draw_ ? '引き分け' : '敗北…';
    modal(`<h2 class="${win ? 'win' : 'lose'}">${title}</h2><p>${esc(st.endReason)}（${st.round}ラウンド）　${esc(st.map.name)}／${D.Difficulty[st.difficulty].name}${setup.carry ? '<br>※ レベル・進化は次の戦闘に引き継がれます' : ''}</p>
      <h3>戦闘結果</h3><table class="res"><tr><th>ユニット</th><th>獲得</th><th>成長</th><th></th></tr>${rows}</table>`,
      [{ label: '同じ編成でもう一度', primary: true, fn: () => { newBattle(); } }, { label: '編成を変える', fn: () => { renderSetup(); show('screen-setup'); } }, { label: 'タイトルへ', fn: () => show('screen-title') }]);
  }
  function applyCarry(res) {
    let pi = -1, mj = 0;
    res.forEach((r) => {
      if (r.kind === 'knight') { pi++; mj = 0; const p = setup.P[pi]; if (p) { p.lv = r.lv; p.xp = r.xp; } }
      else { const p = setup.P[pi]; if (p && p.mons[mj]) { p.mons[mj] = { id: r.tpl, lv: r.lv, xp: r.xp }; } mj++; }
    });
    setup = normSetup(setup); saveSetup();
  }

  // ----- 操作 -----
  function onBoardClick(e) {
    const g = e.target.closest('[data-c]'); if (!g) return;
    onTile(+g.dataset.c, +g.dataset.r);
  }
  function onTile(c, r) {
    if (!st) return;
    const occ = E.unitAt(st, c, r);
    const a = actor();
    if (!myTurn()) { if (occ) { ui.sel = occ.id; refresh(); } return; }
    const k = E.key(c, r);
    if (ui.mode === 'main') {
      if (!a.moved && !a.acted && ui.dests.has(k) && k !== E.keyOf(a) && !occ) {
        if (ui.pathKey === k) { doMove(k); return; }
        ui.pathKey = k; ui.tile = null; ui.sel = a.id;
      } else if (occ) { ui.sel = occ.id; ui.pathKey = null; ui.tile = null; }
      else { ui.pathKey = null; ui.tile = { col: c, row: r }; }
    } else if (ui.mode === 'attack') {
      if (occ && E.attackTargets(st, a).includes(occ)) { ui.target = occ.id; ui.sel = occ.id; }
      else if (occ) ui.sel = occ.id;
    } else if (ui.mode === 'skill' && ui.skill) {
      const sk = E.skillsOf(a).find((s) => s.id === ui.skill);
      if (E.skillTargetTiles(st, a, sk).some((t) => t.col === c && t.row === r)) { ui.target = { col: c, row: r }; if (occ) ui.sel = occ.id; }
      else if (occ) ui.sel = occ.id;
    } else if (ui.mode === 'face') {
      const n = E.neighbors(st, a).find((x) => x.col === c && x.row === r);
      if (n) { doWait(n.dir); return; }
    }
    refresh();
  }
  async function doMove(k) {
    const a = actor();
    const ok = await exec(() => E.move(st, a, k));
    if (ok) { saveBattle(); beginPlayerTurn(a); }
  }
  async function doWait(dir) {
    const a = actor();
    const ok = await exec(() => E.wait(st, a, dir));
    if (ok) await advance();
  }
  async function onAction(act) {
    const a = actor(); if (!a || !myTurn()) return;
    if (act === 'attack') { ui.mode = 'attack'; ui.target = null; ui.pathKey = null; ui.tile = null; if (!E.attackTargets(st, a).length) toast('射程内に敵がいません（移動してから攻撃できます）'); }
    else if (act === 'skill') { ui.mode = 'skill'; ui.skill = null; ui.target = null; ui.pathKey = null; ui.tile = null; }
    else if (act.startsWith('skill:')) {
      ui.skill = act.slice(6); ui.target = null;
      const sk = E.skillsOf(a).find((s) => s.id === ui.skill);
      if (sk.def.target === 'self') ui.target = { col: a.col, row: a.row };
      else if (!E.skillTargetTiles(st, a, sk).length) toast('射程内に対象がいません');
    }
    else if (act === 'back') { if (ui.mode === 'skill' && ui.skill) { ui.skill = null; ui.target = null; } else { ui.mode = 'main'; ui.target = null; ui.skill = null; } }
    else if (act === 'go') { if (ui.pathKey) return doMove(ui.pathKey); }
    else if (act === 'wait') { return doWait(null); }
    else if (act === 'face') { ui.mode = 'face'; ui.pathKey = null; ui.tile = null; }
    else if (act === 'undo') {
      const ok = await exec(() => E.undoMove(st, a));
      if (ok) { saveBattle(); beginPlayerTurn(a); }
      return;
    }
    else if (act === 'confirm-attack') {
      const t = E.getUnit(st, ui.target);
      const ok = await exec(() => E.attack(st, a, t)); if (ok) await advance(); return;
    }
    else if (act === 'confirm-skill') {
      const sid = ui.skill, tgt = ui.target;
      const ok = await exec(() => E.useSkill(st, a, sid, tgt)); if (ok) await advance(); return;
    }
    else if (act === 'info') {
      modal(`<h2>戦闘の条件</h2><p>🏆 勝利：敵の騎士を全滅させる<br>💀 敗北：自軍の騎士が全滅／撤退<br>⏱ ${st.maxRounds}ラウンドで残存戦力判定（現在${st.round}）<br>騎士が倒れると配下のモンスターは撤退します。</p>`, [{ label: '閉じる' }]);
    }
    refresh();
  }

  function toolbar(act) {
    if (act === 'speed') { ui.speed = ui.speed === 1 ? 2 : 1; $('#btn-speed').textContent = '速度:' + (ui.speed === 1 ? '等速' : '2倍速'); }
    else if (act === 'skip') { ui.skip = !ui.skip; if (ui.skip) $('#fx').innerHTML = ''; refresh(); }
    else if (act === 'auto') {
      ui.auto = !ui.auto; $('#btn-auto').textContent = 'オート:' + (ui.auto ? 'ON' : 'OFF'); $('#btn-auto').classList.toggle('on', ui.auto);
      ui.pathKey = null; ui.target = null; ui.skill = null; ui.mode = 'main';
      refresh();
      if (ui.auto && !ui.busy) advance();
      else if (!ui.auto && !ui.busy && actor() && actor().side === 'P') beginPlayerTurn(actor());
    }
    else if (act === 'cmd') { ui.showCmd = !ui.showCmd; refresh(); }
    else if (act === 'log') showLog();
    else if (act === 'retreat') {
      if (st.winner) return;
      modal('<h2>撤退しますか？</h2><p>撤退すると敗北扱いになり、戦闘結果画面に進みます。</p>', [
        { label: '撤退する', danger: true, fn: () => { const r = E.retreat(st); if (!r.error) { ui.busy = false; finish(); } } }, { label: '続ける', primary: true }]);
    }
  }
  function showLog() {
    const html = st.log.map((l) => {
      let cls = '';
      if (/撃破|撤退した/.test(l)) cls = 'kill'; else if (/クリティカル/.test(l)) cls = 'crit'; else if (l.startsWith('──')) cls = 'round'; else if (/「/.test(l)) cls = 'skill'; else if (/勝利|敗北|時間切れ/.test(l)) cls = 'end';
      return `<div class="${cls}">${esc(l)}</div>`;
    }).join('');
    modal(`<h2>行動ログ</h2><div class="logbox">${html || 'まだ記録がありません'}</div>`, [{ label: '閉じる', primary: true }]);
    const body = $('#modal-body'); body.scrollTop = body.scrollHeight;
  }

  // ================= 遊び方 =================
  function renderHelp() {
    const terr = Object.keys(D.Terrain).map((k) => { const t = D.Terrain[k]; return `<tr><td>${t.name}</td><td>${t.cost >= 99 ? '×' : t.cost}</td><td>${t.def}%</td><td>${t.eva}</td><td>${t.h}</td></tr>`; }).join('');
    const mon = Object.values(D.Monster).map((m) => `<tr><td>${m.name}</td><td>${D.Element[m.el].name}</td><td>${m.cost}</td><td>${m.abil.map((a) => D.Ability[a].name).join('・') || '-'}</td></tr>`).join('');
    const sp = Object.values(D.Spell).map((s) => `<tr><td>${s.name}</td><td>${s.mp}</td><td>${s.range[0]}-${s.range[1]}</td><td>${E.SHAPE_NAME[s.shape]}</td><td>${s.desc}</td></tr>`).join('');
    $('#help-body').className = 'scroll help-body';
    $('#help-body').innerHTML = `
      <h3>ゲームの流れ</h3><p>「テスト戦闘」で編成（騎士・モンスター・マップ・難易度）を選んで戦います。敵の<b>騎士を全滅</b>させれば勝利です。騎士が倒れると配下のモンスターは撤退します。</p>
      <h3>デュアルターン</h3><p>自軍と敵軍が<b>1体ずつ交互</b>に動きます。画面上部の行動順（左が今の行動者）に従い、各軍は素早さの高い順に行動します。1体の手番は「<b>移動 → 攻撃／魔法／技／待機</b>」。移動だけ、攻撃だけでもOK。移動は攻撃前なら「取消」でやり直せます。</p>
      <h3>操作</h3><ul><li><b>青いマス</b>：移動先。<b>1回目のタップで経路を表示、もう一度タップで移動</b>。</li><li><b>攻撃</b>：赤いマスの敵をタップすると、命中率・予測ダメージ・反撃の有無が出ます。</li><li><b>魔法/技</b>：選ぶと射程（紫）→対象タップで範囲（橙）と効果を確認→「発動」。</li><li>ユニットをタップするとステータスと状態異常（残り手番）を確認できます。</li><li><b>指揮範囲</b>ボタンで騎士の指揮範囲（緑の点線）を表示。</li><li>上部ボタン：速度（等速／2倍）、スキップ（敵の動きを早送り）、オート（自軍もAI）、ログ、撤退。</li></ul>
      <h3>位置取り</h3><ul><li><b>向き</b>：ユニットの白い三角が向き。<b>側面+10命中/+10%ダメージ、背面+20命中/+25%ダメージ</b>（魔法は影響なし）。</li><li><b>ZOC</b>：敵に隣接したマスに入ると、そこで移動が止まります。</li><li><b>指揮範囲</b>：モンスターは自分の騎士の指揮範囲内で能力+15%。範囲外は補正なし・移動力-1・特殊能力が使えません。</li><li>高低差：高い所から攻撃すると+5%/段（最大±10%）。</li></ul>
      <h3>反撃と射程</h3><ul><li>近接攻撃は、相手の射程内なら<b>反撃</b>を受けます（反撃は75%の威力）。</li><li>遠距離攻撃（射程2以上）は最小射程があり、近すぎると撃てません。近接のみの相手には反撃されませんが、距離で威力が下がります。</li><li>魔法・技は反撃されません。</li></ul>
      <h3>属性</h3><p>火→風→地→水→火 の順に有利（×1.3）、逆は不利（×0.75）。光と闇は互いに有利。</p>
      <h3>地形</h3><table><tr><th>地形</th><th>移動</th><th>防御</th><th>回避</th><th>高さ</th></tr>${terr}</table><p>飛行は水・山・城壁を越えられ（コスト1）、地形の防御補正は受けません。水棲は水辺を泳げます。</p>
      <h3>状態異常</h3><ul>${Object.values(D.Status).map((s) => `<li><b>${s.name}</b>：${s.desc}</li>`).join('')}</ul>
      <h3>魔法（騎士）</h3><table><tr><th>名前</th><th>MP</th><th>射程</th><th>範囲</th><th>効果</th></tr>${sp}</table>
      <h3>モンスター（${Object.keys(D.Monster).length}種）</h3><table><tr><th>名前</th><th>属性</th><th>コスト</th><th>能力</th></tr>${mon}</table>
      <h3>経験値・進化</h3><p>戦闘で経験値が入り、結果画面でレベルアップ・進化を確認できます。編成画面の「引き継ぎ」を入れると次の戦闘に成長が反映されます。</p>
      <h3>敵AI</h3><p>倒せる相手や騎士を優先し、地形の防御や指揮範囲を意識して動き、HPが減ると後退します。難易度で敵のレベルとAIの賢さが変わります。</p>`;
  }

  // ================= データ入出力 =================
  function showData() {
    modal(`<h2>データの書き出し／読み込み</h2><p style="font-size:13px">編成と中断中の戦闘をJSONで保存・復元できます。</p>
      <textarea id="data-text" placeholder="ここに書き出し／貼り付け"></textarea><div id="data-msg" class="err"></div>`, [
      { label: '書き出し', keep: true, fn: () => { $('#data-text').value = JSON.stringify({ app: 'hexsenki', v: 1, setup, battle: loadBattle() || null }, null, 1); $('#data-msg').textContent = ''; } },
      { label: 'ファイルに保存', keep: true, fn: () => { const blob = new Blob([JSON.stringify({ app: 'hexsenki', v: 1, setup, battle: loadBattle() || null })], { type: 'application/json' }); const a = document.createElement('a'); a.href = URL.createObjectURL(blob); a.download = 'hexsenki-save.json'; a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 1000); } },
      { label: '読み込み', primary: true, keep: true, fn: () => {
        try {
          const o = JSON.parse($('#data-text').value);
          if (!o || o.app !== 'hexsenki') throw new Error('このゲームのデータではありません');
          setup = normSetup(o.setup); saveSetup();
          const b = o.battle ? validState(o.battle) : null;
          if (o.battle && !b) { $('#data-msg').textContent = '編成は読み込みましたが、戦闘データが壊れていたため破棄しました'; store.del(SAVE_BATTLE); }
          else { if (b) store.set(SAVE_BATTLE, JSON.stringify(b)); closeModal(); toast('読み込みました'); }
          $('#btn-continue').hidden = !loadBattle();
        } catch (e) { $('#data-msg').textContent = '読み込めませんでした：' + (e.message || '形式が正しくありません'); }
      } },
      { label: '初期化', danger: true, keep: true, fn: () => { store.del(SAVE_BATTLE); store.del(SAVE_SETUP); store.del(SAVE_SEEN); setup = defaultSetup(); $('#btn-continue').hidden = true; $('#data-msg').textContent = '初期化しました'; } },
      { label: '閉じる' }]);
  }

  // ================= イベント登録 =================
  document.addEventListener('click', (e) => {
    const t = e.target.closest('[data-act],[data-bact],[data-uid]');
    if (!t) return;
    if (t.dataset.uid) { if (st) { ui.sel = +t.dataset.uid; refresh(); } return; }
    if (t.dataset.bact) { onAction(t.dataset.bact); return; }
    const act = t.dataset.act;
    switch (act) {
      case 'to-title': if (st && !st.winner) saveBattle(); st = null; show('screen-title'); break;
      case 'to-setup': renderSetup(); show('screen-setup'); break;
      case 'to-help': renderHelp(); show('screen-help'); break;
      case 'to-data': showData(); break;
      case 'start-battle': newBattle(); break;
      case 'continue': { const s = loadBattle(); if (s) startBattle(s, true); else { toast('続きのデータがありません'); $('#btn-continue').hidden = true; } break; }
      default: if (['speed', 'skip', 'auto', 'cmd', 'log', 'retreat'].includes(act)) toolbar(act);
    }
  });
  $('#board').addEventListener('click', onBoardClick);
  $('#setup-body').addEventListener('click', onSetupClick);
  $('#setup-body').addEventListener('change', onSetupChange);
  show('screen-title');

  // テスト・デバッグ用に公開
  window.HexSenki = { get state() { return st; }, get setup() { return setup; } };
})();
