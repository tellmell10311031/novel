// レンダラー：キャラの行動・お世話ボタン・セーブ。ルールの部分は src/logic.js に分けてある。
(function () {
  'use strict';
  const L = window.PetLogic;
  const ACTIVE_SKIN = 'placeholder'; // 絵を差し替えるときはここを変える（skins/placeholder.js 参照）

  const $ = id => document.getElementById(id);
  const petEl = $('pet'), spriteEl = $('sprite'), bubbleEl = $('bubble'), panelEl = $('panel'), infoEl = $('info');

  let state = null, scale = 1;
  let behavior = { name: 'sit', until: 0, dir: 1 };
  let overridePose = null, overrideUntil = 0;
  let dragging = false, clickThrough = false;
  let lastTick = performance.now(), lastSave = 0, lastSlow = 0;
  let cursorNear = false, cursorDx = 0;
  let renderedKey = '', bubbleTimer = null, panelTimer = null, hovering = false;

  const gameNow = () => Date.now() * scale; // --time-scale 指定時は早送り

  // ---------- 表示 ----------
  function pose() { return performance.now() < overrideUntil ? overridePose : behavior.name; }

  function draw() {
    const form = L.formOf(state.stage, state.type);
    const p = pose();
    const mood = state.happiness;
    const key = [form.id, p, mood > 85, mood < 25].join('|');
    if (key !== renderedKey) {
      renderedKey = key;
      const skin = window.PetSkins[ACTIVE_SKIN];
      spriteEl.innerHTML = skin.render(form, { stage: state.stage, type: state.type, pose: p, mood });
      petEl.className = (dragging ? 'dragging ' : '') + 'pose-' + p;
    }
    petEl.style.setProperty('--scale', [0.6, 0.78, 0.92, 1.05][state.stage - 1]);
    petEl.style.setProperty('--facing', behavior.dir);
  }

  function say(text, ms) {
    bubbleEl.textContent = text;
    bubbleEl.classList.remove('hidden');
    clearTimeout(bubbleTimer);
    bubbleTimer = setTimeout(() => bubbleEl.classList.add('hidden'), ms || 4500);
  }

  const bar = v => `<span class="bar"><i style="width:${Math.round(v)}%"></i></span>`;
  function updateInfo() {
    const form = L.formOf(state.stage, state.type);
    const left = L.timeToNext(state, gameNow());
    let next;
    if (left === null) next = state.mature ? '成熟しました' : '最終形態';
    else {
      const h = left / 3600000 / scale;
      next = '次の進化まで ' + (h >= 24 ? Math.floor(h / 24) + '日' + Math.floor(h % 24) + '時間' : h >= 1 ? Math.floor(h) + '時間' : Math.max(1, Math.ceil(h * 60)) + '分');
    }
    infoEl.innerHTML = `<b>${form.name}</b>（第${state.stage}段階）<br>` +
      `おなか ${bar(state.satiety)} きげん ${bar(state.happiness)}<br>${next}`;
  }

  // ---------- 行動 ----------
  const DURATION = { walk: [3, 7], run: [1.5, 3.5], sit: [3, 8], sleep: [10, 25], stretch: [1.6, 1.6], chase: [4, 8] };

  async function chooseBehavior(prev) {
    const form = L.formOf(state.stage, state.type);
    const c = await window.petApi.cursor();
    cursorNear = !!c && Math.abs(c.dx) < 700 && Math.abs(c.dy) < 500 && Math.abs(c.dx) > 80;
    const name = L.pickBehavior(form.p, { hour: new Date().getHours(), satiety: state.satiety, cursorNear, prev });
    const [a, b] = DURATION[name];
    behavior = { name, until: performance.now() + (a + Math.random() * (b - a)) * 1000,
      dir: Math.random() < 0.5 ? -1 : 1 };
    if (name === 'chase' && c) behavior.dir = c.dx < 0 ? -1 : 1;
    renderedKey = '';
  }

  let moving = false;
  async function tick() {
    const now = performance.now();
    const dt = Math.min(0.2, (now - lastTick) / 1000);
    lastTick = now;
    if (dragging) { draw(); return; }

    if (now >= behavior.until && !moving) await chooseBehavior(behavior.name);
    const form = L.formOf(state.stage, state.type);
    let speed = 0;
    if (behavior.name === 'walk') speed = form.p.speed;
    else if (behavior.name === 'run') speed = form.p.speed * 2.5;
    else if (behavior.name === 'chase') {
      const c = await window.petApi.cursor();
      if (c && Math.abs(c.dx) > 60) { behavior.dir = c.dx < 0 ? -1 : 1; speed = form.p.speed * 2; }
      else behavior.until = now; // 追いついたらおしまい
    }
    if (speed > 0 && pose() !== 'happy') {
      moving = true;
      const r = await window.petApi.moveBy(behavior.dir * speed * dt);
      moving = false;
      if (r.blocked) behavior.dir *= -1;
    }
    draw();
  }

  // ---------- ゲーム進行（1秒ごと） ----------
  function slowTick() {
    const n = gameNow();
    L.decay(state, n);
    const events = L.advance(state, n);
    if (events.length) {
      const e = events[events.length - 1];
      const nf = L.formOf(e.to.stage, e.to.type);
      say(`✨ 進化したよ！ ${nf.name} になった！`, 8000);
      overridePose = 'happy'; overrideUntil = performance.now() + 2000;
      save();
    } else {
      const g = L.pendingGreeting(state, new Date().getHours());
      if (g) say(g);
    }
    renderedKey = '';
    if (!panelEl.classList.contains('hidden')) updateInfo();
  }

  function save() { lastSave = Date.now(); return window.petApi.save(state); }

  // ---------- お世話 ----------
  function care(kind) {
    const n = gameNow();
    let text;
    if (kind === 'feed') text = L.feed(state, n);
    else if (kind === 'talk') text = L.talk(state, n, new Date().getHours());
    else text = L.play(state, n);
    say(text);
    overridePose = kind === 'play' ? 'run' : 'happy';
    overrideUntil = performance.now() + (kind === 'play' ? 1500 : 1000);
    if (kind === 'play') { behavior = { name: 'run', until: performance.now() + 2500, dir: behavior.dir }; }
    renderedKey = '';
    updateInfo();
    save();
    showPanel();
  }

  function showPanel() {
    updateInfo();
    panelEl.classList.remove('hidden');
    clearTimeout(panelTimer);
    panelTimer = setTimeout(() => { if (!hovering) panelEl.classList.add('hidden'); }, 6000);
  }

  panelEl.addEventListener('click', e => {
    const b = e.target.closest('button[data-act]');
    if (b) care(b.dataset.act);
  });

  // ---------- ドラッグ移動／クリック透過のホバー判定 ----------
  let dragStart = null;
  petEl.addEventListener('pointerdown', e => {
    if (clickThrough) return;
    dragStart = { x: e.screenX, y: e.screenY, moved: false };
    petEl.setPointerCapture(e.pointerId);
  });
  petEl.addEventListener('pointermove', e => {
    if (!dragStart) return;
    const dx = e.screenX - dragStart.x, dy = e.screenY - dragStart.y;
    if (!dragStart.moved && Math.hypot(dx, dy) < 4) return;
    if (!dragStart.moved) { dragStart.moved = true; dragging = true; renderedKey = ''; petEl.classList.add('dragging'); }
    window.petApi.dragBy(dx, dy);
    dragStart.x = e.screenX; dragStart.y = e.screenY;
  });
  petEl.addEventListener('pointerup', e => {
    if (!dragStart) return;
    const wasDrag = dragStart.moved;
    dragStart = null; dragging = false; renderedKey = '';
    petEl.classList.remove('dragging');
    if (!wasDrag) showPanel(); // ただのクリック：お世話パネルを出す
    else { behavior = { name: 'sit', until: performance.now() + 2000, dir: behavior.dir }; }
  });

  // 透明な部分はクリックを後ろのアプリへ通す。キャラとパネルの上だけ操作できる。
  let ignoring = true;
  function setIgnore(v) {
    if (v === ignoring || clickThrough) return;
    ignoring = v;
    window.petApi.setIgnoreMouse(v);
  }
  document.addEventListener('mousemove', e => {
    const over = !!document.elementFromPoint(e.clientX, e.clientY)?.closest('[data-hit]');
    hovering = over;
    setIgnore(dragging ? false : !over);
  });

  window.petApi.onMode(m => {
    clickThrough = m.clickThrough;
    ignoring = true;
    document.body.style.opacity = clickThrough ? '0.6' : '1';
    if (clickThrough) say('クリック透過モード（Ctrl+Alt+P で戻せるよ）', 3500);
    else window.petApi.setIgnoreMouse(true);
  });

  // ---------- 起動 ----------
  async function init() {
    const loaded = await window.petApi.load();
    scale = loaded.timeScale || 1;
    const n = gameNow();
    state = loaded.state ? L.normalize(loaded.state, n) : L.newState(n);
    // 閉じている間の経過も反映（放置しても進化は進む。満腹度などは下限まで）
    L.decay(state, n);
    L.advance(state, n);
    save();
    draw();
    setInterval(tick, 50);
    setInterval(slowTick, 1000);
    setInterval(() => save(), 30000);
    window.addEventListener('beforeunload', () => { window.petApi.save(state); });
    slowTick();
  }
  init();
})();
