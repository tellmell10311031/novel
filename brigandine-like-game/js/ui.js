/* 画面（DOM）。ゲームロジックは core.js / battle.js にあり、ここは表示と入力だけを扱う。 */
(function () {
  'use strict';
  const BG = window.BG, C = BG.Core, D = BG;
  const $app = document.getElementById('app');
  let game = null;
  let screen = 'title';
  const ui = {
    notice: '', pickF: 0, pickD: 'normal', sel: null, selK: [], targeting: false, modal: null, bt: null,
    aiGen: null, busy: false, toast: '', logFilter: 'all', afterReport: null,
  };

  const esc = (s) => String(s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const facColor = (fid) => (fid >= 0 && D.FACTIONS[fid] ? D.FACTIONS[fid].color : '#7a7f88');
  const facName = (fid) => (fid >= 0 ? D.FACTIONS[fid].name : '中立（古都の守備隊）');
  const elChip = (el) => `<span class="el" style="background:${D.ELEMENTS[el].color}">${D.ELEMENTS[el].name}</span>`;
  const pct = (a, b) => Math.max(0, Math.min(100, Math.round((a / b) * 100)));

  /* ---------- 保存 ---------- */
  function store(op, val) {
    try {
      if (op === 'get') return window.localStorage.getItem(C.SAVE_KEY);
      if (op === 'set') window.localStorage.setItem(C.SAVE_KEY, val);
      if (op === 'del') window.localStorage.removeItem(C.SAVE_KEY);
    } catch (e) { /* プライベートモード等では保存しない */ }
    return null;
  }
  function autosave() { if (game && game.phase === 'player') store('set', C.serialize(game)); }
  function loadSaved() {
    const text = store('get');
    if (!text) return null;
    const g = C.deserialize(text);
    if (!g) { store('del'); ui.notice = '保存データが壊れていたため、初期化しました。はじめから遊べます。'; }
    return g;
  }
  function toast(msg) {
    ui.toast = msg; render();
    setTimeout(() => { if (ui.toast === msg) { ui.toast = ''; render(); } }, 2200);
  }

  /* ---------- 描画の入口 ---------- */
  function render() {
    let html = '';
    if (screen === 'title') html = titleHTML();
    else if (screen === 'select') html = selectHTML();
    else if (screen === 'map') html = mapHTML();
    else if (screen === 'battle') html = battleHTML();
    else if (screen === 'result') html = resultHTML();
    html += modalHTML();
    if (ui.busy) html += '<div class="busy">他勢力が行動中…</div>';
    if (ui.toast) html += `<div class="toast">${esc(ui.toast)}</div>`;
    const keep = $app.querySelector('.panel');
    const st = keep ? keep.scrollTop : 0;
    $app.innerHTML = html;
    const p = $app.querySelector('.panel');
    if (p) p.scrollTop = st;
    const bl = $app.querySelector('.blog');
    if (bl) bl.scrollTop = bl.scrollHeight;
    if (screen === 'battle') playFx();
  }

  /* ---------- タイトル／勢力選択／結果 ---------- */
  function titleHTML() {
    const has = !!store('get');
    const n = ui.notice ? `<div class="notice">${esc(ui.notice)}</div>` : '';
    return `<div class="screen center"><div class="title-wrap">
      <div class="sub">大陸征服シミュレーションRPG</div>
      <h1>大陸戦記</h1>
      <p class="sub">5つの勢力が覇を競う大陸で、16の城をすべて手に入れよう。<br>モンスターを召喚し、騎士を率いて戦う、ブラウザで遊べる戦略ゲームです。</p>
      ${n}
      <button class="pri" data-act="new">はじめから</button>
      <button data-act="continue" ${has ? '' : 'disabled'}>つづきから</button>
      <button data-act="help">遊び方</button>
      <button data-act="saveMenu">セーブデータの書き出し／読み込み</button>
    </div></div>`;
  }
  function selectHTML() {
    const cards = D.FACTIONS.map((f) => {
      const cs = D.CASTLES.filter((c) => c.owner === f.id).map((c) => c.name).join('・');
      const ks = D.KNIGHTS[f.id].map((k) => k.name).join('、');
      return `<div class="card ${ui.pickF === f.id ? 'on' : ''}" data-act="pickF" data-f="${f.id}" style="border-left:8px solid ${f.color}">
        <b class="fn">${esc(f.name)}</b> ${elChip(f.el)}
        <div class="sub">${esc(f.desc)}</div><div class="sub">城：${esc(cs)}</div><div class="sub">騎士：${esc(ks)}</div></div>`;
    }).join('');
    const diffs = Object.keys(D.DIFFICULTY).map((k) => `<button class="${ui.pickD === k ? 'on' : ''}" data-act="pickD" data-d="${k}">${D.DIFFICULTY[k].label}</button>`).join('');
    const desc = { easy: '敵の収入と積極性が控えめ。自軍の収入が増えます。', normal: '標準的な難しさです。', hard: '敵の収入・戦闘力が上がり、積極的に攻めてきます。' }[ui.pickD];
    return `<div class="screen"><h2 style="text-align:center">勢力を選ぶ</h2>
      <div class="cards">${cards}</div>
      <h3 style="text-align:center">難易度</h3><div class="seg">${diffs}</div><p class="sub" style="text-align:center">${desc}</p>
      <div class="row" style="justify-content:center;margin-top:8px"><button data-act="toTitle">戻る</button><button class="pri" data-act="start">この勢力で始める</button></div></div>`;
  }
  function resultHTML() {
    const s = C.summary(game), win = game.finished.result === 'win';
    return `<div class="screen center"><div class="title-wrap">
      <h1>${win ? '大陸統一！' : '敗北…'}</h1>
      <p>${win ? `${esc(facName(game.player))}は全16城を制覇し、大陸の覇者となった。` : `${esc(facName(game.player))}はすべての城を失った。`}</p>
      <div class="box" style="text-align:left">
        <div>経過ターン：<b>${s.turns}</b>（${esc(C.dateLabel(game, s.turns))}）</div>
        <div>難易度：${D.DIFFICULTY[game.difficulty].label}</div>
        <div>最終保有城：${s.castles} / 16</div>
        <div>戦闘：${s.battlesWon}勝 ${s.battlesLost}敗</div>
        <div>攻略した城：${s.captured}　失った城：${s.lostCastles}</div>
        <div>倒した敵：${s.kills}　失った騎士：${s.knightsLost}　失ったモンスター：${s.monstersLost}</div>
      </div>
      <button data-act="log">戦況ログを見る</button>
      <button class="pri" data-act="toTitle">タイトルへ</button></div></div>`;
  }

  /* ---------- マップ画面 ---------- */
  function playerF() { return game.factions[game.player]; }
  function mapSVG() {
    const links = [];
    D.CASTLES.forEach((c) => c.links.forEach((n) => {
      if (c.id < n) {
        const o = D.CASTLES[n];
        const hl = ui.sel === c.id || ui.sel === n;
        links.push(`<line class="link ${hl ? 'hl' : ''}" x1="${c.x}" y1="${c.y}" x2="${o.x}" y2="${o.y}"/>`);
      }
    }));
    const adj = ui.targeting && ui.sel !== null ? D.CASTLES[ui.sel].links : [];
    const nodes = D.CASTLES.map((c) => {
      const gc = game.castles[c.id];
      const kn = C.knightsAt(game, c.id).length;
      const cls = ['node'];
      if (ui.sel === c.id) cls.push('sel');
      if (adj.includes(c.id)) cls.push(gc.owner === game.player ? 'tgt-f' : 'tgt-e');
      return `<g class="${cls.join(' ')}" transform="translate(${c.x} ${c.y})" data-act="castle" data-id="${c.id}">
        <circle r="7" fill="transparent"/>
        <circle class="ring" r="5.6"/>
        <circle class="body" r="4.1" fill="${facColor(gc.owner)}"/>
        <text class="cnt" x="0" y="1.1">${gc.owner === -1 ? '中' : kn}</text>
        <text x="0" y="8.6">${esc(c.name)}</text>
      </g>`;
    }).join('');
    return `<svg viewBox="0 0 100 100" preserveAspectRatio="xMidYMid meet" role="img" aria-label="大陸マップ">
      <rect class="sea" width="100" height="100"/>
      <path class="land" d="M9 10 L45 5 L78 6 L94 20 L95 55 L94 90 L55 95 L12 94 L6 55 Z"/>
      ${links.join('')}${nodes}</svg>
      <div class="legend">${D.FACTIONS.map((f) => `<span><i style="background:${f.color}"></i>${esc(f.short)}${f.id === game.player ? '★' : ''}</span>`).join('')}<span><i style="background:#7a7f88"></i>中立</span></div>`;
  }
  function mapHTML() {
    const f = playerF(), inc = C.income(game, game.player), up = C.upkeep(game, game.player);
    const d = C.date(game);
    return `<div class="game">
      <div class="top">
        <div class="date">第${game.turn}ターン　${d.year}年目 ${d.month}月（${d.season}）</div>
        <div class="res"><span>💰${f.gold} <span class="sub">(+${inc.gold})</span></span><span>🔮${f.mana} <span class="sub">(+${inc.mana}/-${up})</span></span><span>🏰${C.castlesOf(game, game.player).length}/16</span></div>
        <div class="btns"><button class="sm" data-act="log">ログ</button><button class="sm" data-act="help">遊び方</button><button class="sm" data-act="saveMenu">セーブ</button><button class="sm pri" data-act="endTurn">ターン終了</button></div>
      </div>
      <div class="main"><div class="mapbox">${mapSVG()}</div><div class="panel">${panelHTML()}</div></div></div>`;
  }
  function hintHTML() {
    const t = game.tut;
    if (!t || !t.on || game.turn > 1) return '';
    let msg;
    if (!t.summoned) msg = '① 自分の城（★の色）をタップして選び、「召喚」でモンスターを呼びましょう。資金とマナを使います。';
    else if (!t.moved) msg = '② 騎士にチェックを入れ、「移動／進軍」→ 光っている隣の城をタップ。味方の城なら移動、敵の城なら戦闘です。';
    else if (!t.ended) msg = '③ 準備ができたら右上の「ターン終了」。他の勢力が動き、翌月になります。';
    else return '';
    return `<div class="hint">🧭 <b>はじめの1ターン</b><br>${msg}<div style="text-align:right"><button class="sm" data-act="hideTut">案内を閉じる</button></div></div>`;
  }
  function monChip(m) {
    const sp = D.SPECIES[m.sp], s = D.monsterStats(m);
    return `<span class="mon" title="${esc(sp.name)}"><span class="tok" style="background:${D.ELEMENTS[sp.el].color}">${sp.glyph}</span>${esc(sp.name)} Lv${m.lv} <span class="sub">${m.hp}/${s.maxHp}</span></span>`;
  }
  function knightCard(k, opts) {
    opts = opts || {};
    const s = D.knightStats(k), mons = C.monstersOf(game, k.id);
    const used = mons.reduce((a, m) => a + D.SPECIES[m.sp].cost, 0);
    const sel = ui.selK.includes(k.id);
    const skills = k.skills.map((id) => `${D.SKILLS[id].name}(${D.SKILLS[id].mp})`).join('・');
    return `<div class="kcard ${sel ? 'sel' : ''} ${k.acted ? 'done' : ''}">
      <div class="row"><b>${k.lord ? '👑' : ''}${esc(k.name)}</b>${elChip(k.el)}<span class="chip">${esc(D.className(k))} Lv${k.lv}</span>${k.acted ? '<span class="chip">行動済</span>' : ''}
        <span class="grow"></span>${opts.pick && !k.acted ? `<button class="sm ${sel ? 'pri' : ''}" data-act="pickK" data-id="${k.id}">${sel ? '✔ 選択中' : '選択'}</button>` : ''}</div>
      <div class="sub">HP ${k.hp}/${s.maxHp}　攻${s.atk} 防${s.def} 移${s.mov} 射${s.rng} 統率 ${used}/${s.lead}　経験 ${k.exp}/${k.lv >= D.KNIGHT_MAX_LV ? '-' : D.knightExpNeeded(k.lv)}</div>
      <div class="bar"><i style="width:${pct(k.hp, s.maxHp)}%"></i></div>
      <div class="sub">技：${esc(skills)}</div>
      <div class="mons">${mons.map(monChip).join('') || '<span class="sub">配下なし</span>'}</div></div>`;
  }
  function panelHTML() {
    let html = hintHTML();
    if (ui.sel === null) return html + '<div class="box">マップの城をタップすると、詳細と操作が表示されます。</div>';
    const cid = ui.sel, c = D.CASTLES[cid], gc = game.castles[cid];
    const mine = gc.owner === game.player;
    const ks = C.knightsAt(game, cid);
    let h = `<div class="box"><div class="row"><b style="font-size:17px">🏰 ${esc(c.name)}</b><span class="chip" style="border-color:${facColor(gc.owner)}">${esc(facName(gc.owner))}</span></div>
      <div class="sub">収入 💰${c.income}/月　マナ 🔮${c.mana}/月　防衛 ${'■'.repeat(gc.def)}${'□'.repeat(Math.max(0, 6 - gc.def))}（守備側の防御+${(gc.def * 1.5).toFixed(1)}）</div>
      <div class="sub">隣接：${c.links.map((n) => `${esc(D.CASTLES[n].name)}(${esc(facName(game.castles[n].owner).slice(0, 5))})`).join('、')}</div></div>`;
    if (ui.targeting) html += `<div class="hint">移動／進軍先の城をマップでタップしてください（光っている城）。<button class="sm" data-act="cancelTarget">やめる</button></div>`;
    if (mine) {
      const free = ks.filter((k) => !k.acted);
      h += `<div class="box"><div class="row">
        <button data-act="openSummon">召喚</button><button data-act="openForm">編成・育成</button><button data-act="openItems">アイテム</button>
        <button data-act="fortify" ${gc.def >= 6 ? 'disabled' : ''}>城を強化(💰${C.fortifyCost(gc)})</button></div></div>`;
      h += `<div class="box"><div class="row"><b>騎士（${ks.length}/${D.MAX_KNIGHTS_PER_CASTLE}）</b><span class="grow"></span>
        <button class="sm" data-act="selAll">全員選択</button>
        <button class="sm pri" data-act="goto" ${ui.selK.length ? '' : 'disabled'}>移動／進軍</button>
        <button class="sm" data-act="restSel" ${ui.selK.length ? '' : 'disabled'}>待機・回復</button></div>
        ${ks.map((k) => knightCard(k, { pick: true })).join('') || '<div class="sub">騎士がいません</div>'}
        <div class="sub" style="margin-top:4px">予備のモンスター：${C.reserveAt(game, cid).map(monChip).join('') || 'なし'}</div>
        ${free.length ? '' : '<div class="sub">この城の騎士はみな行動済みです。</div>'}</div>`;
    } else {
      const roster = C.defenderRoster(game, cid);
      h += `<div class="box"><b>守備の様子</b>
        ${ks.map((k) => `<div class="sub">・${esc(k.name)}（${esc(D.className(k))} Lv${k.lv}）</div>`).join('') || '<div class="sub">騎士はいない</div>'}
        <div class="sub">戦闘に出るモンスター：${roster.mons.map((m) => `${esc(D.SPECIES[m.sp].name)}Lv${m.lv}`).join('、') || 'なし'}</div></div>`;
      if (ui.selK.length) h += `<button class="pri" data-act="invadeTo" data-id="${cid}" ${D.CASTLES[ui.selK.length ? game.knights[ui.selK[0]].castle : 0].links.includes(cid) ? '' : 'disabled'}>選択中の騎士で進軍</button>`;
    }
    return html + h;
  }

  /* ---------- 戦闘画面 ---------- */
  const SPEEDS = [{ n: 'ゆっくり', ms: 900 }, { n: 'ふつう', ms: 450 }, { n: 'はやい', ms: 120 }, { n: 'スキップ', ms: 0 }];
  function curUnit() { const b = ui.bt.battle; return b.cur ? BG.battleUnit(b, b.cur) : null; }
  function isPlayerTurn() {
    const bs = ui.bt, b = bs.battle;
    if (b.finished || bs.auto) return false;
    const u = curUnit();
    return !!u && b.controllers[u.side] === 'player';
  }
  function targetSet() {
    const bs = ui.bt, b = bs.battle, u = curUnit(), out = { enemy: [], ally: [] };
    if (!u || !isPlayerTurn()) return out;
    if (bs.mode === 'skill') {
      const sk = D.SKILLS[bs.skill];
      if (sk && u.mp >= sk.mp) (sk.type === 'attack' ? out.enemy : out.ally).push(...BG.targetsInRange(b, u, sk.range, sk.type === 'attack' ? 'enemy' : 'ally'));
    } else if (bs.mode === 'heal') out.ally.push(...BG.targetsInRange(b, u, u.rng, 'ally'));
    else out.enemy.push(...BG.targetsInRange(b, u, u.rng, 'enemy'));
    return out;
  }
  function battleHTML() {
    const bs = ui.bt, b = bs.battle, u = curUnit();
    const playerTurn = isPlayerTurn();
    const mv = new Set(), tg = targetSet();
    if (playerTurn && !u.moved) BG.reach(b, u).forEach((t) => mv.add(t.x + ',' + t.y));
    const tgE = new Set(tg.enemy.map((x) => x.uid)), tgA = new Set(tg.ally.map((x) => x.uid));
    let cells = '';
    for (let y = 0; y < b.rows; y++) {
      for (let x = 0; x < b.cols; x++) {
        const tk = b.terrain[y][x], T = D.TERRAIN[tk];
        const cu = b.units.find((q) => !q.dead && q.x === x && q.y === y);
        const cls = ['cell'];
        if (!cu && mv.has(x + ',' + y)) cls.push('mv');
        if (cu && tgE.has(cu.uid)) cls.push('tg');
        if (cu && tgA.has(cu.uid)) cls.push('tgA');
        if (cu && u && cu.uid === u.uid) cls.push('cur');
        if (cu && bs.pending && bs.pending.uid === cu.uid) cls.push('pend');
        cells += `<div class="${cls.join(' ')}" style="--tc:${T.color}" data-act="bcell" data-x="${x}" data-y="${y}">${tk !== 'plain' ? `<span class="tl">${T.name}</span>` : ''}${cu ? unitHTML(cu) : ''}</div>`;
      }
    }
    const order = BG.peekOrder(b, 8).map((id, i) => {
      const q = BG.battleUnit(b, id);
      return `<span class="q ${i === 0 ? 'first' : ''}">${i === 0 ? '<small>行動中</small>' : i === 1 ? '<small>次</small>' : ''}<span class="tok" style="background:${facColor(q.faction)};${q.side === 0 ? 'border-color:#4aa3ff' : 'border-color:#ff6a5a'}">${q.glyph}</span></span>`;
    }).join('');
    const sp = SPEEDS[bs.speed];
    let panel = '';
    if (b.finished) {
      const w = b.finished.winner, names = { annihilation: '敵全滅', knights: '敵騎士全滅', timeout: 'ターン制限', retreat: '撤退' };
      panel = `<div class="pv"><b>戦闘終了：${w === 0 ? '侵攻側' : '防衛側'}の勝利（${names[b.finished.reason]}）</b><div class="row" style="margin-top:6px"><button class="pri" data-act="bdone">結果を確認する</button></div></div>`;
    } else if (u) {
      const sk = BG.skillList(u);
      const unitInfo = `<div class="row"><b>${esc(u.name)}</b>${elChip(u.el)}<span class="chip">Lv${u.lv}</span><span class="chip">${b.controllers[u.side] === 'player' && !bs.auto ? 'あなたの手番' : '自動行動'}</span></div>
        <div class="sub">HP ${u.hp}/${u.maxHp}${u.maxMp ? `　MP ${u.mp}/${u.maxMp}` : ''}　攻${u.atk} 防${u.def} 移${u.mov} 射${u.rng}</div><div class="bar"><i style="width:${pct(u.hp, u.maxHp)}%"></i></div>`;
      let cmds = '';
      if (playerTurn) {
        cmds = `<div class="sub">青いマスをタップで移動、赤い敵をタップで攻撃（命中率とダメージを確認してから決定）</div><div class="cmds">
          <button data-act="bmode" data-m="move" class="${bs.mode === 'move' ? 'pri' : ''}">通常攻撃</button>
          ${sk.map((s) => `<button data-act="bskill" data-id="${s.id}" class="${bs.mode === 'skill' && bs.skill === s.id ? 'pri' : ''}" ${u.mp < s.mp ? 'disabled' : ''}>${esc(s.name)} MP${s.mp}</button>`).join('')}
          ${u.ab.includes('heal') ? `<button data-act="bmode" data-m="heal" class="${bs.mode === 'heal' ? 'pri' : ''}">回復</button>` : ''}
          <button data-act="bwait">待機</button>
          ${b.controllers[0] === 'player' ? '<button class="dng" data-act="bretreat">撤退</button>' : ''}</div>`;
        if (bs.mode === 'skill') cmds += `<div class="sub">${esc(D.SKILLS[bs.skill].desc)}（射程${D.SKILLS[bs.skill].range}）</div>`;
      }
      panel = unitInfo + cmds + pendingHTML();
    }
    const log = b.log.slice(-40).map((l) => `<div>${esc(l)}</div>`).join('');
    return `<div class="battle">
      <div class="bhead"><b>${esc(b.meta.castle || '')}の戦い</b><span class="chip">第${b.round}/${b.maxRound}ラウンド</span>
        <span class="sub">勝利条件：敵全滅 / 敵騎士全滅（${b.maxRound}ラウンドで防衛側の勝ち）</span></div>
      <div class="bhead"><span class="sub">行動順</span><div class="queue">${order}</div>
        <span class="grow"></span><button class="sm ${bs.auto ? 'pri' : ''}" data-act="bauto">${bs.auto ? 'オート中(解除)' : 'オート'}</button>
        <button class="sm" data-act="bspeed">速度:${sp.n}</button><button class="sm" data-act="bskip">スキップ</button></div>
      <div class="field">${cells}</div>
      <div class="bpanel">${panel}</div>
      <div class="blog">${log}</div></div>`;
  }
  function unitHTML(u) {
    const sts = (u.st.poison > 0 ? '毒' : '') + (u.st.stun > 0 ? '麻' : '') + (u.st.atkUp > 0 ? '攻↑' : '') + (u.st.defUp > 0 ? '防↑' : '');
    return `<div class="unit s${u.side} ${u.kind === 'knight' ? 'knight' : ''}" data-uid="${u.uid}" style="--c:${facColor(u.faction)};--ec:${D.ELEMENTS[u.el].color}">${u.glyph}
      <span class="ec"></span>${sts ? `<span class="st">${sts}</span>` : ''}<span class="hp"><u style="width:${pct(u.hp, u.maxHp)}%"></u></span></div>`;
  }
  function pendingHTML() {
    const bs = ui.bt;
    if (!bs.pending) return '';
    const b = bs.battle, u = curUnit(), t = BG.battleUnit(b, bs.pending.uid);
    if (!u || !t || t.dead) return '';
    if (bs.pending.mode === 'heal') return `<div class="pv"><b>${esc(t.name)}</b> を回復（約${BG.healAmountMon(u)}）<div class="row" style="margin-top:6px"><button class="pri" data-act="bconfirm">決定</button><button data-act="bcancel">やめる</button></div></div>`;
    if (bs.pending.mode === 'skill' && D.SKILLS[bs.pending.skill].type !== 'attack') {
      const sk = D.SKILLS[bs.pending.skill];
      return `<div class="pv"><b>${esc(sk.name)}</b> → ${esc(t.name)}（${esc(sk.desc)}）<div class="row" style="margin-top:6px"><button class="pri" data-act="bconfirm">決定</button><button data-act="bcancel">やめる</button></div></div>`;
    }
    const sk = bs.pending.mode === 'skill' ? D.SKILLS[bs.pending.skill] : null;
    const pv = BG.preview(b, u, t, sk);
    const adv = pv.mult > 1 ? '<span style="color:#7dffb0">属性有利</span>' : pv.mult < 1 ? '<span style="color:#ff9a8a">属性不利</span>' : '等倍';
    return `<div class="pv"><b>${sk ? esc(sk.name) : '通常攻撃'}</b> → ${esc(t.name)}（HP ${t.hp}/${t.maxHp}）<br>
      命中 <b>${pv.hit}%</b>　ダメージ <b>${pv.min}〜${pv.max}</b>（${adv}）${pv.counter ? `<br>反撃：命中${pv.counter.hit}% / 約${pv.counter.avg}` : '<br>反撃なし'}
      <div class="row" style="margin-top:6px"><button class="pri" data-act="bconfirm">決定</button><button data-act="bcancel">やめる</button></div></div>`;
  }
  function playFx() {
    const b = ui.bt && ui.bt.battle;
    if (!b || !b.fx.length) return;
    b.fx.splice(0).forEach((f) => {
      const el = $app.querySelector(`[data-uid="${f.uid}"]`);
      const cell = el ? el.parentElement : null;
      if (!cell) return;
      const s = document.createElement('span');
      s.className = 'fx ' + f.kind; s.textContent = f.text;
      cell.appendChild(s);
    });
  }

  /* ---------- モーダル ---------- */
  function modalHTML() {
    const m = ui.modal;
    if (!m) return '';
    let title = '', body = '', foot = '<button data-act="closeModal">閉じる</button>';
    if (m.type === 'help') { title = '遊び方'; body = helpHTML(); }
    else if (m.type === 'log') { title = '戦況ログ'; body = logHTML(); }
    else if (m.type === 'save') { title = 'セーブデータ'; body = saveHTML(); }
    else if (m.type === 'summon') { title = '召喚'; body = summonHTML(); }
    else if (m.type === 'form') { title = '編成・育成'; body = formHTML(); }
    else if (m.type === 'items') { title = 'アイテム'; body = itemsHTML(); }
    else if (m.type === 'invade') { title = '進軍の確認'; body = invadeHTML(); foot = ''; }
    else if (m.type === 'report') { title = m.title; body = m.lines.map((l) => `<p>${esc(l)}</p>`).join(''); foot = '<button class="pri" data-act="reportOk">OK</button>'; }
    else if (m.type === 'event') { title = '出来事：' + m.ev.title; body = `<p>${esc(m.ev.text)}</p>`; foot = '<button class="pri" data-act="eventOk">OK</button>'; }
    else if (m.type === 'summary') { title = '今月の戦況'; body = m.lines.map((l) => `<div class="logline war">${esc(l)}</div>`).join('') || '<p class="sub">大きな動きはなかった。</p>'; foot = '<button class="pri" data-act="summaryOk">OK</button>'; }
    return `<div class="overlay"><div class="modal"><div class="head"><h2>${esc(title)}</h2></div>${body}<div class="row" style="margin-top:10px;justify-content:flex-end">${foot}</div></div></div>`;
  }
  function helpHTML() {
    return `<h3>ゲームの目的</h3><p>全16城を手に入れれば勝利。自分の城がすべてなくなると敗北です。</p>
      <h3>1ターンの流れ（1ターン＝1か月）</h3><p>①あなたの番：城をタップして操作 → ②「ターン終了」で他勢力が動く → ③翌月。月初に各城の収入（資金💰とマナ🔮）が入ります。秋は収入+25%、冬は-20%。モンスターの維持にマナがかかります。</p>
      <h3>あなたの番にできること</h3><ul>
      <li><b>召喚</b>：資金とマナでモンスターを呼びます。騎士の「統率」（コスト上限）の範囲で配下にできます。</li>
      <li><b>編成・育成</b>：モンスターの付け替え、進化（レベル到達＋マナ）、騎士のクラスチェンジ（Lv10〜）。</li>
      <li><b>移動／進軍</b>：騎士を選び、線でつながった隣の城へ。味方の城は移動、敵の城は戦闘（最大2人で出撃）。</li>
      <li><b>待機・回復</b>：HPを回復します。<b>アイテム</b>：薬や書で騎士を強化。<b>城を強化</b>：守備の防御が上がります。</li></ul>
      <h3>戦闘（デュアルターン）</h3><p>両軍が<b>1ユニットずつ交互</b>に行動します。順番は素早さ順で、画面上部の「行動順」に表示されます。自分の番になったら、青いマスをタップして移動、赤い敵をタップして攻撃（命中率と予測ダメージが出るので「決定」）。魔法は騎士のMPを使います。「待機」で手番を終えます。</p>
      <p>属性（火→風→地→水→火、光⇔闇）で有利だとダメージ1.3倍、不利だと0.75倍。森や山、城壁は守りを固めますが移動に手間がかかります。</p>
      <p>勝利条件：敵全滅／敵騎士全滅。12ラウンドで決着しないと防衛側の勝ちです。侵攻側は「撤退」で元の城へ戻れます。騎士が倒れると配下は消えますが、モンスターが倒れても騎士は戦えます。「オート」「スキップ」で戦闘を早送りできます。</p>
      <h3>その他</h3><p>ときどき在野騎士の加入・宝物・災害などの出来事が起きます。内容は「ログ」で見返せます。ゲームは自動保存され、「セーブ」からJSONの書き出し／読み込みができます。</p>`;
  }
  function logHTML() {
    const f = ui.logFilter;
    const tabs = [['all', '全て'], ['war', '戦況'], ['event', 'イベント']].map(([k, n]) => `<button class="sm ${f === k ? 'pri' : ''}" data-act="logFilter" data-f="${k}">${n}</button>`).join('');
    const lines = game.log.filter((l) => f === 'all' || l.kind === f).slice().reverse().slice(0, 200)
      .map((l) => `<div class="logline ${l.kind}"><span class="sub">第${l.turn}ターン(${esc(C.dateLabel(game, l.turn))})</span> ${esc(l.text)}</div>`).join('');
    return `<div class="row">${tabs}</div>${lines || '<p class="sub">記録はまだありません。</p>'}`;
  }
  function saveHTML() {
    const text = game ? C.serialize(game) : '';
    return `<p class="sub">進行は自動で保存されます。別の端末へ移すときは、書き出したJSONを読み込んでください。</p>
      ${game ? `<h3>書き出し</h3><textarea id="exp" readonly>${esc(text)}</textarea><div class="row"><button data-act="download">ファイルに保存</button><button data-act="copyExp">コピー</button></div>` : ''}
      <h3>読み込み</h3><input type="file" id="impfile" accept=".json,application/json"><textarea id="imp" placeholder="ここにJSONを貼り付けて「読み込む」"></textarea>
      <div class="row"><button class="pri" data-act="import">読み込む</button><button class="dng" data-act="wipe">保存データを消す</button></div>`;
  }
  function summonHTML() {
    const f = playerF(), cid = ui.sel, gc = game.castles[cid];
    const ks = C.knightsAt(game, cid);
    const rows = D.SUMMONABLE.map((id) => {
      const s = D.SPECIES[id], cost = C.summonCost(id);
      const ab = s.ab.map((a) => D.ABILITY_NAMES[a]).join('・');
      const ok = f.gold >= cost.gold && f.mana >= cost.mana && ks.length > 0;
      return `<div class="list-row"><span class="tok" style="background:${D.ELEMENTS[s.el].color}">${s.glyph}</span>
        <div class="grow"><b>${esc(s.name)}</b> ${elChip(s.el)} <span class="sub">コスト${s.cost}</span><div class="sub">HP${s.hp} 攻${s.atk} 防${s.def} 移${s.mov} 射${s.rng}${ab ? '　' + esc(ab) : ''}${s.evo.length ? '　進化Lv' + s.evo[0].lv : ''}</div></div>
        <button class="sm pri" data-act="summon" data-sp="${id}" ${ok ? '' : 'disabled'}>💰${cost.gold} 🔮${cost.mana}</button></div>`;
    }).join('');
    return `<p>${esc(D.CASTLES[cid].name)}で召喚　資金💰${f.gold}　マナ🔮${f.mana}　城のモンスター ${C.monstersAt(game, cid).length}/${D.MAX_MONS_PER_CASTLE}</p>
      <p class="sub">${ks.length ? '召喚したモンスターは、統率に余裕のある騎士へ自動で配属されます（余れば予備）。' : '召喚には城に騎士が必要です。'}</p>${rows}`;
  }
  function formHTML() {
    const cid = ui.sel, ks = C.knightsAt(game, cid), f = playerF();
    const monRow = (m) => {
      const evo = C.evolveOptions(m).map((o) => `<button class="sm" data-act="evolve" data-m="${m.id}" data-to="${o.to}" ${f.mana >= C.evolveCost(o.to) ? '' : 'disabled'}>進化→${esc(D.SPECIES[o.to].name)}(🔮${C.evolveCost(o.to)})</button>`).join('');
      const assign = ks.filter((k) => k.id !== m.owner).map((k) => `<button class="sm" data-act="assign" data-m="${m.id}" data-k="${k.id}" ${C.freeLead(game, k) >= D.SPECIES[m.sp].cost ? '' : 'disabled'}>→${esc(k.name.slice(-4))}</button>`).join('');
      return `<div class="list-row">${monChip(m)}<span class="sub">経験${m.exp}/${m.lv >= D.MON_MAX_LV ? '-' : D.monExpNeeded(m.lv)}</span>${m.owner ? `<button class="sm" data-act="assign" data-m="${m.id}" data-k="">外す</button>` : ''}${assign}${evo}</div>`;
    };
    const blocks = ks.map((k) => `<div class="box"><div class="row"><b>${esc(k.name)}</b><span class="chip">${esc(D.className(k))} Lv${k.lv}</span><span class="sub">統率 ${D.knightStats(k).lead - C.freeLead(game, k)}/${D.knightStats(k).lead}</span><span class="grow"></span>
      ${k.lv >= D.CC_LV && !k.cc ? `<button class="sm" data-act="cc" data-k="${k.id}" ${f.mana >= 20 ? '' : 'disabled'}>クラスチェンジ(🔮20)</button>` : ''}</div>
      ${C.monstersOf(game, k.id).map(monRow).join('') || '<div class="sub">配下なし</div>'}</div>`).join('');
    const rs = C.reserveAt(game, cid);
    return `<div class="row"><button data-act="autoForm">おまかせ編成</button><span class="sub">マナ🔮${f.mana}</span></div>${blocks}<div class="box"><b>予備のモンスター</b>${rs.map(monRow).join('') || '<div class="sub">なし</div>'}</div>`;
  }
  function itemsHTML() {
    const f = playerF(), ks = C.knightsAt(game, ui.sel);
    const rows = Object.keys(D.ITEMS).map((id) => {
      const it = D.ITEMS[id], n = f.items[id] || 0;
      return `<div class="box"><b>${esc(it.name)}</b> ×${n} <span class="sub">${esc(it.desc)}${id === 'elixir' ? '（次の戦闘でMP+6）' : ''}</span><div class="row" style="margin-top:4px">${ks.map((k) => `<button class="sm" data-act="useItem" data-it="${id}" data-k="${k.id}" ${n > 0 ? '' : 'disabled'}>${esc(k.name)}</button>`).join('') || '<span class="sub">騎士がいません</span>'}</div></div>`;
    }).join('');
    return rows;
  }
  function invadeHTML() {
    const m = ui.modal, to = m.to;
    const att = C.attackerRoster(game, game.player, ui.selK), def = C.defenderRoster(game, to);
    const a = C.rosterPower(att), d = C.rosterPower(def) * (1 + 0.08 * game.castles[to].def);
    const ratio = d <= 0 ? 9 : a / d;
    const verdict = ratio >= 1.4 ? '有利' : ratio >= 0.85 ? '互角' : '不利';
    const side = (r) => r.knights.map((k) => `${esc(k.name)}(Lv${k.lv})`).concat(r.mons.map((x) => `${esc(D.SPECIES[x.sp].name)}Lv${x.lv}`)).join('、') || 'なし';
    return `<p><b>${esc(D.CASTLES[to].name)}</b>（${esc(facName(game.castles[to].owner))}）へ進軍します。</p>
      <div class="box"><b>自軍</b><div class="sub">${side(att)}</div></div><div class="box"><b>敵軍</b><div class="sub">${side(def)}</div></div>
      <p>戦力の目安：<b>${verdict}</b>　<span class="sub">（戦闘は出撃順に最大${C.MAX_UNITS}体まで。撤退すると元の城へ戻ります）</span></p>
      <div class="row"><button class="pri" data-act="fight" data-manual="1">手動で戦う</button><button data-act="fight" data-manual="0">オートで戦う</button><button data-act="closeModal">やめる</button></div>`;
  }

  /* ---------- 戦闘の進行 ---------- */
  function openBattle(battle, ctx, opts) {
    ui.bt = { battle, ctx, auto: !!opts.auto, speed: 1, mode: 'move', skill: null, pending: null, timer: null, fromAI: !!opts.fromAI };
    screen = 'battle';
    ui.modal = null;
    battleLoop();
  }
  function battleLoop() {
    const bs = ui.bt;
    if (!bs) return;
    clearTimeout(bs.timer);
    const b = bs.battle;
    const skip = SPEEDS[bs.speed].ms === 0;
    if (skip) {
      let guard = 0;
      while (!b.finished && !isPlayerTurn() && guard++ < 4000) BG.aiAct(b);
      b.fx.length = 0;
      render();
      return;
    }
    render();
    if (b.finished || isPlayerTurn()) return;
    bs.timer = setTimeout(() => {
      if (ui.bt !== bs || b.finished || isPlayerTurn()) return;
      BG.aiAct(b);
      battleLoop();
    }, SPEEDS[bs.speed].ms);
  }
  function endBattleScreen() {
    const bs = ui.bt;
    clearTimeout(bs.timer);
    if (bs.fromAI) {
      // AIフェーズのジェネレータが結果を反映する
      const ctx = bs.ctx;
      const r = ui.aiGen.next();
      ui.bt = null; screen = 'map';
      ui.modal = { type: 'report', title: reportTitle(ctx), lines: ctx.report && ctx.report.length ? ctx.report : ['戦闘が終わった。'] };
      ui.afterReport = () => handleAIResult(r);
      render();
    } else {
      const lines = C.resolveBattle(game, bs.ctx, bs.battle);
      const title = reportTitle(bs.ctx);
      ui.bt = null; screen = 'map'; ui.selK = [];
      ui.modal = { type: 'report', title, lines: lines.length ? lines : ['戦闘が終わった。'] };
      ui.afterReport = () => { if (game.finished) { screen = 'result'; } autosave(); render(); };
      render();
    }
  }
  function reportTitle(ctx) {
    const P = game.player, pAtt = ctx.att === P;
    const won = pAtt ? ctx.attackerWon : !ctx.attackerWon;
    return `戦闘結果：${won ? '勝利' : ctx.reason === 'retreat' ? '撤退' : '敗北'}`;
  }

  /* ---------- ターン終了・AIフェーズ ---------- */
  function endTurn() {
    if (game.finished || ui.busy) return;
    if (game.tut) game.tut.ended = true;
    ui.busy = true; ui.selK = []; ui.targeting = false; ui.prevTurn = game.turn;
    ui.aiGen = C.runAIPhase(game);
    render();
    setTimeout(stepAI, 30);
  }
  function stepAI() { handleAIResult(ui.aiGen.next()); }
  function handleAIResult(r) {
    if (game.finished) { ui.busy = false; screen = 'result'; autosave(); render(); return; }
    if (!r.done) {
      ui.busy = false;
      openBattle(r.value.battle, r.value.ctx, { fromAI: true });
      return;
    }
    ui.busy = false; ui.aiGen = null;
    game.phase = 'player';
    autosave();
    if (game.turn > 1 && game.tut) game.tut.on = false;
    const lines = game.log.filter((l) => l.turn === ui.prevTurn && l.kind === 'war').map((l) => l.text);
    const evs = game.events.splice(0);
    const queue = [];
    queue.push({ type: 'summary', lines });
    evs.forEach((ev) => queue.push({ type: 'event', ev }));
    ui.queue = queue;
    nextQueued();
  }
  function nextQueued() {
    ui.modal = ui.queue && ui.queue.length ? ui.queue.shift() : null;
    render();
  }

  /* ---------- 操作 ---------- */
  function startGame() {
    game = C.newGame({ faction: ui.pickF, difficulty: ui.pickD, seed: (Date.now() ^ (Math.random() * 1e9)) >>> 0 });
    screen = 'map';
    ui.sel = C.castlesOf(game, game.player)[0].id;
    ui.selK = []; ui.targeting = false; ui.modal = null;
    autosave();
    render();
  }
  function selectCastle(id) {
    if (ui.targeting && ui.sel !== null) {
      const src = ui.sel;
      if (D.CASTLES[src].links.includes(id)) {
        const own = game.castles[id].owner === game.player;
        if (own) {
          const r = C.moveKnights(game, game.player, ui.selK, id);
          if (!r.ok) { toast(r.error); return; }
          game.tut && (game.tut.moved = true);
          ui.targeting = false; ui.selK = []; ui.sel = id; autosave(); render();
          return;
        }
        const chk = C.canInvade(game, game.player, ui.selK, id);
        if (!chk.ok) { toast(chk.error); return; }
        ui.modal = { type: 'invade', to: id }; ui.targeting = false; render();
        return;
      }
      toast('隣接している城だけを選べます');
      return;
    }
    if (ui.sel !== id) { ui.selK = []; }
    ui.sel = id; render();
  }
  function startInvasion(manual) {
    const to = ui.modal.to;
    const res = C.launch(game, game.player, ui.selK, to);
    if (!res.ok) { ui.modal = null; toast(res.error); return; }
    game.tut && (game.tut.moved = true);
    if (!res.battle) {
      const lines = C.resolveBattle(game, res.ctx, null);
      ui.selK = []; ui.modal = { type: 'report', title: '無血入城', lines };
      ui.afterReport = () => { if (game.finished) screen = 'result'; autosave(); render(); };
      render();
      return;
    }
    openBattle(res.battle, res.ctx, { auto: !manual });
  }
  function doBattleAction(fn) {
    const bs = ui.bt;
    try { fn(bs.battle, curUnit()); } catch (e) { toast('その操作はできません'); }
    bs.pending = null; bs.mode = 'move'; bs.skill = null;
    battleLoop();
  }
  function onBattleCell(x, y) {
    const bs = ui.bt, b = bs.battle;
    if (!isPlayerTurn()) return;
    const u = curUnit();
    const t = b.units.find((q) => !q.dead && q.x === x && q.y === y);
    const tg = targetSet();
    if (t && (tg.enemy.includes(t) || tg.ally.includes(t))) {
      bs.pending = { mode: bs.mode, skill: bs.skill, uid: t.uid };
      render();
      return;
    }
    if (!t || t === u) {
      if (!u.moved && (x !== u.x || y !== u.y)) {
        if (BG.doMove(b, u, x, y)) { bs.pending = null; render(); return; }
      }
    }
    bs.pending = null;
    render();
  }

  const H = {
    new() { screen = 'select'; render(); },
    continue() { const g = loadSaved(); if (g) { game = g; screen = g.finished ? 'result' : 'map'; ui.sel = C.castlesOf(game, game.player)[0] ? C.castlesOf(game, game.player)[0].id : null; ui.selK = []; ui.notice = ''; } render(); },
    toTitle() { screen = 'title'; ui.modal = null; ui.notice = ''; render(); },
    pickF(d) { ui.pickF = +d.f; render(); },
    pickD(d) { ui.pickD = d.d; render(); },
    start() { startGame(); },
    help() { ui.modal = { type: 'help' }; render(); },
    log() { ui.modal = { type: 'log' }; render(); },
    logFilter(d) { ui.logFilter = d.f; render(); },
    saveMenu() { ui.modal = { type: 'save' }; render(); },
    closeModal() { ui.modal = null; render(); },
    hideTut() { if (game.tut) game.tut.on = false; autosave(); render(); },
    castle(d) { selectCastle(+d.id); },
    pickK(d) {
      const i = ui.selK.indexOf(d.id);
      if (i >= 0) ui.selK.splice(i, 1); else ui.selK.push(d.id);
      ui.targeting = false; render();
    },
    selAll() { ui.selK = C.knightsAt(game, ui.sel).filter((k) => !k.acted).map((k) => k.id); ui.targeting = false; render(); },
    goto() { if (ui.selK.length) { ui.targeting = true; render(); } },
    cancelTarget() { ui.targeting = false; render(); },
    invadeTo(d) { const id = +d.id; const chk = C.canInvade(game, game.player, ui.selK, id); if (!chk.ok) return toast(chk.error); ui.modal = { type: 'invade', to: id }; render(); },
    fight(d) { startInvasion(d.manual === '1'); },
    restSel() { ui.selK.forEach((id) => C.rest(game, id)); game.tut && (game.tut.moved = true); ui.selK = []; autosave(); render(); },
    openSummon() { ui.modal = { type: 'summon' }; render(); },
    summon(d) {
      const r = C.summon(game, game.player, ui.sel, d.sp);
      if (!r.ok) return toast(r.error);
      game.tut && (game.tut.summoned = true);
      autosave(); render();
    },
    openForm() { ui.modal = { type: 'form' }; render(); },
    assign(d) { const r = C.assign(game, d.m, d.k || null); if (!r.ok) return toast(r.error); autosave(); render(); },
    autoForm() { C.autoFormation(game, ui.sel); autosave(); render(); },
    evolve(d) { const r = C.evolve(game, game.player, d.m, d.to); if (!r.ok) return toast(r.error); autosave(); render(); },
    cc(d) { const r = C.classChange(game, game.player, d.k); if (!r.ok) return toast(r.error); autosave(); render(); },
    openItems() { ui.modal = { type: 'items' }; render(); },
    useItem(d) { const r = C.useItem(game, game.player, d.it, d.k); if (!r.ok) return toast(r.error); autosave(); render(); },
    fortify() { const r = C.fortify(game, game.player, ui.sel); if (!r.ok) return toast(r.error); autosave(); render(); },
    endTurn() { endTurn(); },
    reportOk() { const f = ui.afterReport; ui.afterReport = null; ui.modal = null; if (f) f(); else render(); },
    eventOk() { nextQueued(); },
    summaryOk() { nextQueued(); },
    // 戦闘
    bcell(d) { onBattleCell(+d.x, +d.y); },
    bmode(d) { ui.bt.mode = d.m; ui.bt.skill = null; ui.bt.pending = null; render(); },
    bskill(d) { ui.bt.mode = 'skill'; ui.bt.skill = d.id; ui.bt.pending = null; render(); },
    bcancel() { ui.bt.pending = null; render(); },
    bconfirm() {
      const bs = ui.bt, p = bs.pending;
      if (!p) return;
      const t = BG.battleUnit(bs.battle, p.uid);
      doBattleAction((b, u) => {
        if (p.mode === 'skill') BG.doSkill(b, u, p.skill, t);
        else if (p.mode === 'heal') BG.doMonHeal(b, u, t);
        else BG.doAttack(b, u, t);
      });
    },
    bwait() { doBattleAction((b, u) => BG.doWait(b, u)); },
    bretreat() { if (window.confirm('撤退しますか？ 侵攻軍は元の城へ戻ります。')) doBattleAction((b) => BG.doRetreat(b)); },
    bauto() { ui.bt.auto = !ui.bt.auto; ui.bt.pending = null; battleLoop(); },
    bspeed() { ui.bt.speed = (ui.bt.speed + 1) % 3; battleLoop(); },
    bskip() { ui.bt.speed = 3; battleLoop(); },
    bdone() { endBattleScreen(); },
    // セーブ
    download() {
      const blob = new Blob([C.serialize(game)], { type: 'application/json' });
      const a = document.createElement('a');
      a.href = URL.createObjectURL(blob);
      a.download = `taikuri-senki-turn${game.turn}.json`;
      document.body.appendChild(a); a.click(); a.remove();
      setTimeout(() => URL.revokeObjectURL(a.href), 1000);
    },
    copyExp() {
      const t = $app.querySelector('#exp');
      if (!t) return;
      t.select();
      try { if (navigator.clipboard) navigator.clipboard.writeText(t.value); else document.execCommand('copy'); toast('コピーしました'); } catch (e) { toast('選択した文字をコピーしてください'); }
    },
    import() {
      const t = $app.querySelector('#imp');
      importText(t ? t.value : '');
    },
    wipe() { if (window.confirm('保存データを消しますか？')) { store('del'); toast('保存データを消しました'); } },
  };
  function importText(text) {
    const g = C.deserialize(text);
    if (!g) { toast('読み込めませんでした（形式が正しくありません）'); return; }
    game = g; screen = g.finished ? 'result' : 'map'; ui.modal = null; ui.selK = []; ui.targeting = false;
    ui.sel = C.castlesOf(game, game.player)[0] ? C.castlesOf(game, game.player)[0].id : null;
    autosave(); render();
    toast('読み込みました');
  }

  $app.addEventListener('click', (e) => {
    const el = e.target.closest('[data-act]');
    if (!el || el.disabled) return;
    const fn = H[el.dataset.act];
    if (fn) fn(el.dataset);
  });
  $app.addEventListener('change', (e) => {
    if (e.target && e.target.id === 'impfile' && e.target.files && e.target.files[0]) {
      const rd = new FileReader();
      rd.onload = () => importText(String(rd.result || ''));
      rd.onerror = () => toast('ファイルを読めませんでした');
      rd.readAsText(e.target.files[0]);
    }
  });

  /* ---------- 起動 ---------- */
  (function init() {
    const g = loadSaved();
    if (g) ui.hasSave = true;
    render();
  })();
})();
