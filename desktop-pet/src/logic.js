// 育成ロジック（画面・Electron に依存しない純粋な関数）。
// レンダラーからは window.PetLogic、テストからは require() で使う。
(function (root, factory) {
  if (typeof module === 'object' && module.exports) module.exports = factory();
  else root.PetLogic = factory();
})(typeof self !== 'undefined' ? self : this, function () {
  'use strict';

  const MIN = 60 * 1000, HOUR = 60 * MIN, DAY = 24 * HOUR;
  // 各段階に滞在する時間：1日 → 2日 → 3日 → 1週間
  // 段階1→2は1日後、2→3は2日後、3→4は3日後。最終段階(4)は1週間後に「成熟」する。
  const STAGE_DURATION = [1 * DAY, 2 * DAY, 3 * DAY, 7 * DAY];
  const MAX_STAGE = 4;
  const CARE_KEYS = ['feed', 'talk', 'play']; // type 0 / 1 / 2 に対応
  const CARE_COUNT_COOLDOWN = 30 * 1000; // 連打で傾向を操作できないように

  // personality: speed=歩く速さ(px/秒) run=走りやすさ sleepy=眠りやすさ
  //   curious=カーソルへの興味 lazy=じっとしやすさ chatty=おしゃべり度
  // type 0=食いしん坊系 / 1=おしゃべり系 / 2=あそび好き系
  const P = (speed, run, sleepy, curious, lazy, chatty) => ({ speed, run, sleepy, curious, lazy, chatty });
  const FORMS = [
    [
      { id: 'a0', name: 'ぷにっち', color: '#ffc27a', ending: 'ぷに', p: P(30, 0.2, 1.2, 0.8, 1.2, 0.8) },
      { id: 'a1', name: 'ふわりん', color: '#bfe3ff', ending: 'ふわ', p: P(30, 0.2, 1.0, 1.0, 1.0, 1.4) },
      { id: 'a2', name: 'ころまる', color: '#ffb3c7', ending: 'ころ', p: P(40, 0.5, 0.8, 1.2, 0.7, 1.0) },
    ],
    [
      { id: 'b0', name: 'むちっこ', color: '#ff9f43', ending: 'むち', p: P(35, 0.2, 1.5, 0.8, 1.5, 0.8) },
      { id: 'b1', name: 'おしゃべりん', color: '#74b9ff', ending: 'ぺちゃ', p: P(40, 0.3, 1.0, 1.1, 0.9, 1.8) },
      { id: 'b2', name: 'はしりっこ', color: '#ff6b9d', ending: 'ぴょん', p: P(55, 0.8, 0.7, 1.3, 0.5, 1.0) },
    ],
    [
      { id: 'c0', name: 'ずっしりん', color: '#e17055', ending: 'どすん', p: P(35, 0.1, 1.8, 0.7, 1.8, 0.7) },
      { id: 'c1', name: 'ことのは', color: '#0984e3', ending: 'ですの', p: P(45, 0.3, 1.0, 1.2, 0.8, 2.2) },
      { id: 'c2', name: 'びゅんた', color: '#e84393', ending: 'びゅん', p: P(70, 1.2, 0.6, 1.5, 0.4, 1.0) },
    ],
    [
      { id: 'd0', name: 'ほうようまる', color: '#d35400', ending: 'でござる', p: P(40, 0.15, 2.0, 0.8, 2.0, 0.9) },
      { id: 'd1', name: 'ことだまひめ', color: '#6c5ce7', ending: 'ですわ', p: P(50, 0.3, 1.0, 1.3, 0.8, 2.5) },
      { id: 'd2', name: 'かぜのしん', color: '#d63031', ending: 'だぜ', p: P(85, 1.5, 0.5, 1.6, 0.3, 1.1) },
    ],
  ];

  function formOf(stage, type) { return FORMS[stage - 1][type]; }

  function newState(now, rng) {
    rng = rng || Math.random;
    return {
      version: 1,
      birthAt: now,
      stageStartAt: now,
      stage: 1,
      type: Math.floor(rng() * 3), // 誕生時のタイプはランダム
      care: { feed: 0, talk: 0, play: 0 },
      lastCareAt: { feed: 0, talk: 0, play: 0 },
      totalCare: { feed: 0, talk: 0, play: 0 },
      satiety: 80,
      happiness: 70,
      lastSeenAt: now,
      lastGreetBand: null,
      mature: false,
      history: [],
    };
  }

  // セーブデータが欠けていても動くように補完する。
  function normalize(raw, now) {
    const base = newState(now);
    if (!raw || typeof raw !== 'object') return base;
    const s = Object.assign(base, raw);
    s.care = Object.assign({ feed: 0, talk: 0, play: 0 }, raw.care);
    s.lastCareAt = Object.assign({ feed: 0, talk: 0, play: 0 }, raw.lastCareAt);
    s.totalCare = Object.assign({ feed: 0, talk: 0, play: 0 }, raw.totalCare);
    s.stage = Math.min(MAX_STAGE, Math.max(1, s.stage | 0));
    s.type = [0, 1, 2].includes(s.type) ? s.type : 0;
    if (!Array.isArray(s.history)) s.history = [];
    return s;
  }

  // 傾向（お世話の回数が最も多いもの）から進化先を決める。
  // 同数なら今のタイプを優先、含まれなければ番号の小さい方。
  function decideType(care, prevType) {
    const counts = CARE_KEYS.map(k => care[k] || 0);
    const max = Math.max(...counts);
    if (max === 0 || counts[prevType] === max) return prevType;
    return counts.indexOf(max);
  }

  // 経過時間に応じて進化・成熟させる（複数段階まとめて進むこともある）。
  // 戻り値：今回起きた進化のリスト
  function advance(state, now) {
    const events = [];
    while (state.stage < MAX_STAGE &&
           now - state.stageStartAt >= STAGE_DURATION[state.stage - 1]) {
      const at = state.stageStartAt + STAGE_DURATION[state.stage - 1];
      const from = { stage: state.stage, type: state.type };
      state.type = decideType(state.care, state.type);
      state.stage += 1;
      state.stageStartAt = at;
      state.care = { feed: 0, talk: 0, play: 0 };
      state.history.push({ stage: state.stage, type: state.type, at });
      events.push({ from, to: { stage: state.stage, type: state.type } });
    }
    if (state.stage === MAX_STAGE && !state.mature &&
        now - state.stageStartAt >= STAGE_DURATION[MAX_STAGE - 1]) {
      state.mature = true;
    }
    return events;
  }

  // 満腹度・機嫌は時間で下がる。ずっと放置しても死なない（下限あり）。
  function decay(state, now) {
    const dt = Math.max(0, now - state.lastSeenAt);
    state.satiety = Math.max(10, state.satiety - dt / (10 * HOUR) * 100);
    state.happiness = Math.max(10, state.happiness - dt / (16 * HOUR) * 100);
    state.lastSeenAt = now;
  }

  const clamp = v => Math.max(0, Math.min(100, v));

  function bandOf(hour) {
    if (hour >= 5 && hour < 10) return 'morning';
    if (hour >= 10 && hour < 17) return 'day';
    if (hour >= 17 && hour < 23) return 'evening';
    return 'night';
  }

  const GREET = {
    morning: 'おはよう！',
    day: 'こんにちは！',
    evening: 'こんばんは！',
    night: 'まだ起きてるの？ そろそろ寝よう…',
  };
  // 語尾・口数で性格の違いを出す（簡易）
  function styled(form, text) {
    if (form.p.chatty >= 1.8) return text + ' ' + form.ending + '♪ きょうはね、いろいろあったの！';
    if (form.p.lazy >= 1.5) return text + ' ' + form.ending + '…ふぁ。';
    if (form.p.speed >= 70) return text + ' ' + form.ending + '！ はしろう！';
    return text + ' ' + form.ending;
  }

  function greetingFor(hour, form) { return styled(form, GREET[bandOf(hour)]); }

  // 時間帯が変わったとき（または起動時）だけ挨拶する。
  function pendingGreeting(state, hour) {
    const band = bandOf(hour);
    if (state.lastGreetBand === band) return null;
    state.lastGreetBand = band;
    return greetingFor(hour, formOf(state.stage, state.type));
  }

  function countCare(state, kind, now) {
    if (now - state.lastCareAt[kind] >= CARE_COUNT_COOLDOWN) {
      state.care[kind] += 1;
      state.totalCare[kind] += 1;
      state.lastCareAt[kind] = now;
    }
  }

  // お世話は3つだけ。戻り値は吹き出しに出す台詞。
  function feed(state, now) {
    countCare(state, 'feed', now);
    state.satiety = clamp(state.satiety + 35);
    state.happiness = clamp(state.happiness + 5);
    const f = formOf(state.stage, state.type);
    return state.satiety >= 100 ? 'もうおなかいっぱい！ ' + f.ending : 'もぐもぐ…おいしい！ ' + f.ending;
  }
  function talk(state, now, hour) {
    countCare(state, 'talk', now);
    state.happiness = clamp(state.happiness + 12);
    // 話しかけには挨拶で返す
    return greetingFor(hour, formOf(state.stage, state.type));
  }
  function play(state, now) {
    countCare(state, 'play', now);
    state.happiness = clamp(state.happiness + 25);
    state.satiety = clamp(state.satiety - 8);
    return 'わーい、あそぼあそぼ！ ' + formOf(state.stage, state.type).ending;
  }

  const BEHAVIORS = ['walk', 'run', 'sit', 'sleep', 'stretch', 'chase'];

  // 行動ごとの重み。性格・時間帯・状態で変わる。
  function behaviorWeights(p, ctx) {
    const night = bandOf(ctx.hour) === 'night';
    const hungry = ctx.satiety < 30 ? 1.5 : 1;
    const w = {
      walk: 3 * (p.speed / 40),
      run: 1.5 * p.run,
      sit: 2 * p.lazy,
      sleep: (night ? 3 : 0.4) * p.sleepy * hungry,
      stretch: 0.8 * p.lazy,
      chase: ctx.cursorNear ? 3 * p.curious : 0,
    };
    if (ctx.prev && w[ctx.prev] !== undefined) w[ctx.prev] *= 0.3; // 同じ行動が続きすぎない
    return w;
  }

  function pickBehavior(p, ctx, rng) {
    rng = rng || Math.random;
    const w = behaviorWeights(p, ctx);
    const total = BEHAVIORS.reduce((s, k) => s + w[k], 0);
    let r = rng() * total;
    for (const k of BEHAVIORS) { r -= w[k]; if (r < 0) return k; }
    return 'sit';
  }

  // 次の進化までの残り時間(ms)。最終段階では null。
  function timeToNext(state, now) {
    if (state.stage >= MAX_STAGE) return null;
    return Math.max(0, state.stageStartAt + STAGE_DURATION[state.stage - 1] - now);
  }

  return {
    STAGE_DURATION, MAX_STAGE, FORMS, BEHAVIORS, CARE_KEYS,
    formOf, newState, normalize, decideType, advance, decay, bandOf,
    greetingFor, pendingGreeting, feed, talk, play,
    behaviorWeights, pickBehavior, timeToNext,
  };
});
