const test = require('node:test');
const assert = require('node:assert');
const L = require('../src/logic.js');
const DAY = 24 * 3600 * 1000;

test('全12種類の姿が定義されている', () => {
  assert.strictEqual(L.FORMS.length, 4);
  const ids = new Set();
  L.FORMS.forEach(s => { assert.strictEqual(s.length, 3); s.forEach(f => ids.add(f.id)); });
  assert.strictEqual(ids.size, 12);
});

test('進化間隔は 1日→2日→3日→1週間', () => {
  assert.deepStrictEqual(L.STAGE_DURATION, [1, 2, 3, 7].map(d => d * DAY));
  const s = L.newState(0, () => 0);
  L.advance(s, DAY - 1); assert.strictEqual(s.stage, 1);
  L.advance(s, DAY); assert.strictEqual(s.stage, 2);
  L.advance(s, 3 * DAY - 1); assert.strictEqual(s.stage, 2);
  L.advance(s, 3 * DAY); assert.strictEqual(s.stage, 3);
  L.advance(s, 6 * DAY); assert.strictEqual(s.stage, 4);
  assert.strictEqual(s.mature, false);
  L.advance(s, 13 * DAY); assert.strictEqual(s.mature, true);
  assert.strictEqual(s.stage, 4);
});

test('お世話の傾向で進化先が変わる', () => {
  const run = kind => {
    const s = L.newState(0, () => 0);
    for (let i = 0; i < 3; i++) {
      const t = i * 60000;
      if (kind === 'feed') L.feed(s, t); else if (kind === 'talk') L.talk(s, t, 12); else L.play(s, t);
    }
    L.advance(s, DAY);
    return s.type;
  };
  assert.deepStrictEqual(['feed', 'talk', 'play'].map(run), [0, 1, 2]);
});

test('お世話なしなら同じ系統のまま／同数は現在のタイプ優先', () => {
  assert.strictEqual(L.decideType({ feed: 0, talk: 0, play: 0 }, 2), 2);
  assert.strictEqual(L.decideType({ feed: 2, talk: 2, play: 0 }, 1), 1);
  assert.strictEqual(L.decideType({ feed: 2, talk: 2, play: 0 }, 2), 0);
});

test('長時間起動しなくても放置分の進化がまとめて起きる', () => {
  const s = L.newState(0, () => 1);
  const ev = L.advance(s, 30 * DAY);
  assert.strictEqual(ev.length, 3);
  assert.strictEqual(s.stage, 4);
  assert.strictEqual(s.mature, true);
});

test('連打では傾向が増えない（クールダウン）', () => {
  const s = L.newState(0, () => 0);
  L.feed(s, 100000); L.feed(s, 101000); L.feed(s, 102000);
  assert.strictEqual(s.care.feed, 1);
});

test('満腹度は下がるが下限がある', () => {
  const s = L.newState(0, () => 0);
  L.decay(s, 1000 * DAY);
  assert.strictEqual(s.satiety, 10);
});

test('時間帯の挨拶は帯が変わったときだけ／話しかけには挨拶で返す', () => {
  const s = L.newState(0, () => 0);
  assert.ok(L.pendingGreeting(s, 8));
  assert.strictEqual(L.pendingGreeting(s, 9), null);
  assert.ok(L.pendingGreeting(s, 12));
  assert.match(L.talk(s, 0, 20), /こんばんは/);
});

test('行動選択：夜は寝やすく、性格で重みが違う', () => {
  const p = L.FORMS[0][0].p;
  const base = { satiety: 80, cursorNear: false };
  assert.ok(L.behaviorWeights(p, { ...base, hour: 2 }).sleep > L.behaviorWeights(p, { ...base, hour: 12 }).sleep);
  assert.strictEqual(L.behaviorWeights(p, { ...base, hour: 12 }).chase, 0);
  assert.ok(L.behaviorWeights(p, { ...base, hour: 12, cursorNear: true }).chase > 0);
  assert.ok(L.behaviorWeights(L.FORMS[3][2].p, { ...base, hour: 12 }).run >
            L.behaviorWeights(L.FORMS[3][0].p, { ...base, hour: 12 }).run);
  assert.ok(L.BEHAVIORS.includes(L.pickBehavior(p, { ...base, hour: 12 }, () => 0.5)));
});

test('壊れたセーブデータでも補完して読める', () => {
  const s = L.normalize({ stage: 99, type: 7, care: { feed: 3 } }, 1000);
  assert.strictEqual(s.stage, 4);
  assert.strictEqual(s.type, 0);
  assert.strictEqual(s.care.feed, 3);
  assert.strictEqual(s.care.talk, 0);
  assert.strictEqual(L.normalize(null, 5).birthAt, 5);
});
