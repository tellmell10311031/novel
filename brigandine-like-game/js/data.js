/* データ定義（DOM非依存）。ブラウザでは window.BL、Node では globalThis.BL に登録される。 */
(function (g) {
  'use strict';
  const BL = (g.BL = g.BL || {});

  // ---- 属性 ----
  const Element = {
    fire: { name: '火', color: '#e5533d' },
    water: { name: '水', color: '#3d8be5' },
    earth: { name: '地', color: '#b08a3e' },
    wind: { name: '風', color: '#4fc28a' },
    light: { name: '光', color: '#e8cf45' },
    dark: { name: '闇', color: '#8a5cc4' },
    none: { name: '無', color: '#999' },
  };
  // 火→風→地→水→火 の四すくみ、光⇔闇は互いに有利
  const ADV = { fire: 'wind', wind: 'earth', earth: 'water', water: 'fire', light: 'dark', dark: 'light' };
  function elementMult(atkEl, defEl) {
    if (!atkEl || !defEl || atkEl === 'none' || defEl === 'none') return 1;
    if (ADV[atkEl] === defEl) return 1.3;
    if (ADV[defEl] === atkEl) return 0.75;
    return 1;
  }

  // ---- 地形 ----
  // cost: 地上の移動コスト(99=進入不可), flyCost: 飛行, swimCost: 水棲
  // def: 被ダメージ軽減%, eva: 回避補正, h: 高さ
  const Terrain = {
    plain: { name: '平地', cost: 1, flyCost: 1, def: 0, eva: 0, h: 0, color: '#9cc77a', short: '' },
    forest: { name: '森', cost: 2, flyCost: 1, def: 15, eva: 15, h: 0, color: '#58935a', short: '森' },
    mountain: { name: '山', cost: 3, flyCost: 1, def: 25, eva: 10, h: 2, color: '#a39485', short: '山' },
    water: { name: '水辺', cost: 99, flyCost: 1, swimCost: 1, def: 0, eva: 0, h: -1, color: '#6aa6dc', short: '水' },
    wall: { name: '城壁', cost: 99, flyCost: 1, def: 30, eva: 5, h: 2, color: '#7b7f8c', short: '壁' },
    gate: { name: '城門', cost: 1, flyCost: 1, def: 20, eva: 5, h: 1, color: '#b9915c', short: '門' },
    bridge: { name: '橋', cost: 1, flyCost: 1, def: 0, eva: 0, h: 0, color: '#c8a46e', short: '橋' },
  };

  // ---- 状態異常 ----
  const Status = {
    poison: { name: '毒', color: '#9a4fc4', desc: '自分の手番の開始時に最大HPの8%のダメージ' },
    paralyze: { name: '麻痺', color: '#d6b229', desc: '手番を飛ばされる' },
    atkUp: { name: '攻↑', color: '#e5533d', desc: '攻撃・魔力+25%' },
    defUp: { name: '防↑', color: '#3d8be5', desc: '防御+25%' },
    defDown: { name: '防↓', color: '#7a7a7a', desc: '防御-25%' },
  };

  // ---- 特殊能力（モンスター） ----
  // active:true は手番に使う能力（クールダウンあり）。それ以外は常時効果。
  const Ability = {
    flying: { name: '飛行', desc: '水・山・城壁を越えて移動できる（移動コスト1）。地形の防御補正は受けないが回避+10。' },
    swim: { name: '水棲', desc: '水辺を移動でき、水辺では防御+10%・回避+15。' },
    poison_touch: { name: '毒牙', desc: '攻撃が当たると60%で毒（3手番）。' },
    para_touch: { name: '麻痺撃', desc: '攻撃が当たると25%で麻痺（1手番）。' },
    regen: { name: '再生', desc: '自分の手番の開始時に最大HPの10%回復。' },
    breath: {
      name: 'ブレス', active: true, kind: 'damage', range: [2, 3], shape: 'burst', power: 1.1, cd: 3,
      desc: '自属性の範囲攻撃（中心＋隣接6マス）。敵のみに当たる。',
    },
    mend: {
      name: '癒しの波', active: true, kind: 'heal', range: [0, 2], shape: 'single', target: 'ally', power: 1.4, cd: 2,
      desc: '味方1体のHPを回復する。',
    },
    howl: {
      name: '咆哮', active: true, kind: 'buff', range: [0, 0], shape: 'single', target: 'self', status: { atkUp: 3 }, cd: 4,
      desc: '自分の攻撃を3手番上げる（自己強化）。',
    },
  };

  // ---- 魔法（騎士） ----
  // shape: single(単体) / burst(中心＋隣接6マス) / blast(半径2)
  const Spell = {
    fire_ball: { name: '火球', mp: 6, range: [2, 4], shape: 'single', kind: 'damage', element: 'fire', power: 1.5, desc: '火の球を放つ単体攻撃。' },
    ice_lance: { name: '氷槍', mp: 8, range: [2, 4], shape: 'single', kind: 'damage', element: 'water', power: 1.4, desc: '水の槍で射抜く単体攻撃。' },
    wind_blade: { name: '風刃', mp: 10, range: [1, 3], shape: 'burst', kind: 'damage', element: 'wind', power: 1.0, desc: '風の刃が中心と周囲6マスの敵を切り裂く。' },
    stone_rain: { name: '岩雨', mp: 14, range: [2, 4], shape: 'blast', kind: 'damage', element: 'earth', power: 0.9, desc: '半径2マスに岩を降らせる広範囲攻撃。' },
    holy_light: { name: '聖光', mp: 9, range: [1, 3], shape: 'single', kind: 'damage', element: 'light', power: 1.4, desc: '光の一撃。闇属性に特に有効。' },
    thunder_bind: { name: '痺雷', mp: 10, range: [2, 3], shape: 'single', kind: 'damage', element: 'wind', power: 0.8, status: { paralyze: 1 }, chance: 70, desc: '雷で打ち、70%で麻痺（1手番）。' },
    dark_mist: { name: '衰弱の霧', mp: 9, range: [2, 4], shape: 'burst', kind: 'damage', element: 'dark', power: 0.6, status: { defDown: 3 }, chance: 100, desc: '闇の霧。小ダメージ＋防御ダウン（3手番）。範囲攻撃。' },
    heal: { name: '癒しの光', mp: 6, range: [0, 3], shape: 'single', kind: 'heal', target: 'ally', power: 1.5, desc: '味方1体のHPを回復する。' },
    guard: { name: '守護の加護', mp: 8, range: [0, 3], shape: 'burst', kind: 'buff', target: 'ally', status: { defUp: 3 }, desc: '範囲内の味方の防御を3手番上げる。' },
    rally: { name: '鼓舞', mp: 7, range: [0, 3], shape: 'single', kind: 'buff', target: 'ally', status: { atkUp: 3 }, desc: '味方1体の攻撃を3手番上げる。' },
  };

  // ---- 成長：Lv n のステータス = round(基本 + 成長*(n-1)) ----
  function expNeed(lv) { return 50 + lv * 10; }

  // ---- モンスター ----
  // cost: 騎士の統率(コスト上限)に対して消費。range [min,max]
  const M = (o) => Object.assign({ range: [1, 1], abil: [], evolve: [], mag: 10, g: {} }, o);
  const G = (hp, atk, def, mag, spd) => ({ hp, atk, def, mag, spd });
  const Monster = {
    kobo: M({ name: 'コボル', glyph: 'コ', el: 'earth', cost: 2, hp: 38, atk: 16, def: 6, mag: 4, spd: 8, mov: 4, g: G(4, 1.6, 0.8, 0.3, 0.3),
      evolve: [{ to: 'oni', lv: 6 }], desc: '小柄な岩の小鬼。数をそろえやすい。' }),
    oni: M({ name: '岩鬼ゴルガ', glyph: 'ゴ', el: 'earth', cost: 5, hp: 78, atk: 30, def: 14, mag: 6, spd: 7, mov: 4, g: G(6, 2.0, 1.1, 0.4, 0.3),
      abil: ['howl'], desc: '頑強な岩の鬼。咆哮で攻撃を高める。' }),
    hailow: M({ name: '灰狼ハイロ', glyph: 'ハ', el: 'wind', cost: 3, hp: 42, atk: 20, def: 6, mag: 4, spd: 13, mov: 6, g: G(4, 1.7, 0.7, 0.3, 0.4),
      evolve: [{ to: 'urga', lv: 6, label: '通常' }, { to: 'veno', lv: 6, kills: 2, label: '撃破2以上' }], desc: '足の速い狼。進化先は戦いぶりで変わる。' }),
    urga: M({ name: '牙王ウルガ', glyph: 'ウ', el: 'wind', cost: 5, hp: 74, atk: 31, def: 10, mag: 5, spd: 15, mov: 7, g: G(6, 2.1, 0.9, 0.3, 0.4), desc: '群れを率いる牙の王。素早い。' }),
    veno: M({ name: '毒狼ヴェノ', glyph: 'ヴ', el: 'dark', cost: 5, hp: 68, atk: 28, def: 9, mag: 8, spd: 14, mov: 6, g: G(5, 1.9, 0.9, 0.4, 0.4),
      abil: ['poison_touch'], desc: '毒の牙を持つ狼。' }),
    wisp: M({ name: '浮火ポウ', glyph: 'ポ', el: 'fire', cost: 3, hp: 30, atk: 12, def: 4, mag: 22, spd: 10, mov: 5, range: [2, 3], g: G(3, 0.8, 0.5, 1.8, 0.3),
      abil: ['flying'], evolve: [{ to: 'hinoka', lv: 7 }], desc: '宙に浮かぶ火の玉。遠くから焼く。' }),
    hinoka: M({ name: '焔竜ヒノカ', glyph: 'ヒ', el: 'fire', cost: 6, hp: 80, atk: 28, def: 12, mag: 30, spd: 11, mov: 6, g: G(6, 1.6, 0.9, 2.2, 0.3),
      abil: ['flying', 'breath'], desc: '炎のブレスを吐く飛竜。' }),
    nixie: M({ name: '水精ミナ', glyph: 'ミ', el: 'water', cost: 3, hp: 32, atk: 10, def: 5, mag: 20, spd: 9, mov: 4, range: [2, 3], g: G(3, 0.7, 0.5, 1.7, 0.3),
      abil: ['swim', 'mend'], evolve: [{ to: 'namihime', lv: 7 }], desc: '水辺に棲む精霊。味方を癒せる。' }),
    namihime: M({ name: '蒼波姫ナミ', glyph: 'ナ', el: 'water', cost: 5, hp: 58, atk: 14, def: 9, mag: 32, spd: 10, mov: 5, range: [2, 3], g: G(4, 0.8, 0.7, 2.3, 0.3),
      abil: ['swim', 'mend'], desc: '波を操る姫。強い癒しの力。' }),
    serpent: M({ name: '大蛇ウネリ', glyph: 'ウ', el: 'water', cost: 4, hp: 60, atk: 22, def: 8, mag: 6, spd: 8, mov: 4, g: G(5, 1.6, 0.8, 0.3, 0.3),
      abil: ['swim', 'para_touch'], desc: '水を泳ぐ大蛇。噛まれると痺れる。' }),
    hayate: M({ name: '風翼ハヤ', glyph: 'ハ', el: 'wind', cost: 3, hp: 34, atk: 18, def: 5, mag: 6, spd: 14, mov: 7, g: G(3.5, 1.5, 0.6, 0.4, 0.4),
      abil: ['flying'], desc: '空を駆ける俊足の怪鳥。' }),
    gargoyle: M({ name: '石翼ガーゴ', glyph: 'ガ', el: 'earth', cost: 4, hp: 56, atk: 22, def: 15, mag: 4, spd: 7, mov: 5, g: G(5, 1.5, 1.2, 0.3, 0.3),
      abil: ['flying'], desc: '石の体で空を飛ぶ。とても硬い。' }),
    wraith: M({ name: '幽鬼レムル', glyph: 'レ', el: 'dark', cost: 4, hp: 36, atk: 14, def: 6, mag: 24, spd: 11, mov: 5, range: [2, 3], g: G(3, 0.9, 0.5, 1.9, 0.3),
      abil: ['flying', 'para_touch'], desc: '闇の霊。触れた者を痺れさせる。' }),
    lion: M({ name: '聖獣ルミナ', glyph: 'ル', el: 'light', cost: 6, hp: 82, atk: 30, def: 13, mag: 18, spd: 12, mov: 6, g: G(6, 1.9, 1.0, 1.2, 0.4),
      abil: ['howl'], desc: '光をまとう獅子。闇に強い。' }),
    skeleton: M({ name: '骨兵ホネ', glyph: 'ホ', el: 'dark', cost: 2, hp: 40, atk: 15, def: 8, mag: 2, spd: 6, mov: 4, g: G(4, 1.4, 0.9, 0.2, 0.2),
      abil: ['regen'], evolve: [{ to: 'bonelord', lv: 6 }], desc: '骨の兵。ゆっくり再生する。' }),
    bonelord: M({ name: '骨将ガシャ', glyph: 'ガ', el: 'dark', cost: 5, hp: 76, atk: 28, def: 15, mag: 10, spd: 7, mov: 4, g: G(6, 1.9, 1.2, 0.5, 0.3),
      abil: ['regen'], desc: '骨の将軍。再生しながら戦う。' }),
    treant: M({ name: '樹人トレン', glyph: 'ト', el: 'earth', cost: 5, hp: 90, atk: 24, def: 16, mag: 8, spd: 4, mov: 3, g: G(7, 1.5, 1.2, 0.5, 0.2),
      abil: ['regen'], desc: '動きは遅いが非常に硬い大樹。' }),
  };

  // ---- 騎士 ----
  // lead: 統率（配下モンスターのコスト合計の上限）, cmd: 指揮範囲(ヘクス)
  const K = (o) => Object.assign({ range: [1, 1], spells: [] }, o);
  const KG = (hp, atk, def, mag, spd, mp) => ({ hp, atk, def, mag, spd, mp });
  const Knight = {
    ardo: K({ name: 'アルド', cls: 'ロード', glyph: 'ア', el: 'earth', hp: 84, mp: 24, atk: 26, def: 16, mag: 12, spd: 9, mov: 4, lead: 12, cmd: 4,
      spells: ['guard', 'rally', 'heal'], g: KG(8, 2.0, 1.3, 0.8, 0.4, 2), desc: '堅実な指揮官。味方を支える。' }),
    serika: K({ name: 'セリカ', cls: 'ソーサラー', glyph: 'セ', el: 'fire', hp: 64, mp: 44, atk: 14, def: 8, mag: 28, spd: 10, mov: 4, lead: 10, cmd: 3,
      spells: ['fire_ball', 'wind_blade', 'thunder_bind'], g: KG(6, 0.8, 0.7, 2.4, 0.4, 4), desc: '火と風の魔術師。' }),
    mirei: K({ name: 'ミレイ', cls: 'プリースト', glyph: 'ミ', el: 'light', hp: 62, mp: 48, atk: 12, def: 9, mag: 26, spd: 9, mov: 4, lead: 11, cmd: 4,
      spells: ['heal', 'guard', 'holy_light', 'rally'], g: KG(6, 0.7, 0.8, 2.2, 0.3, 4), desc: '癒しと光の使い手。' }),
    garou: K({ name: 'ガロウ', cls: 'バーサーカー', glyph: 'ガ', el: 'fire', hp: 92, mp: 14, atk: 32, def: 12, mag: 6, spd: 11, mov: 5, lead: 9, cmd: 3,
      spells: ['rally', 'fire_ball'], g: KG(9, 2.4, 0.9, 0.4, 0.5, 1), desc: '突撃を好む猛将。' }),
    valdo: K({ name: 'ヴァルド', cls: 'ダークナイト', glyph: 'ヴ', el: 'dark', hp: 88, mp: 30, atk: 28, def: 15, mag: 18, spd: 8, mov: 4, lead: 11, cmd: 4,
      spells: ['dark_mist', 'thunder_bind', 'rally'], g: KG(8, 2.0, 1.2, 1.3, 0.3, 3), desc: '闇の力で戦う騎士。' }),
    rine: K({ name: 'リーネ', cls: 'アーチャー', glyph: 'リ', el: 'wind', hp: 66, mp: 28, atk: 27, def: 9, mag: 14, spd: 13, mov: 5, range: [2, 3], lead: 9, cmd: 3,
      spells: ['wind_blade', 'rally', 'ice_lance'], g: KG(6, 2.1, 0.7, 1.0, 0.6, 2), desc: '遠距離から射抜く弓使い。近づかれると撃てない。' }),
    rowen: K({ name: 'ロウエン', cls: 'ガーディアン', glyph: 'ロ', el: 'water', hp: 100, mp: 26, atk: 22, def: 20, mag: 12, spd: 6, mov: 3, lead: 13, cmd: 4,
      spells: ['guard', 'heal', 'ice_lance'], g: KG(10, 1.6, 1.6, 0.8, 0.2, 2), desc: '鉄壁の守り手。動きは遅い。' }),
    kain: K({ name: 'ケイン', cls: 'ランサー', glyph: 'ケ', el: 'wind', hp: 80, mp: 20, atk: 28, def: 13, mag: 10, spd: 12, mov: 5, lead: 10, cmd: 3,
      spells: ['rally', 'wind_blade', 'guard'], g: KG(7, 2.1, 1.0, 0.7, 0.5, 2), desc: '機動力に優れた槍の騎士。' }),
    nadia: K({ name: 'ナディア', cls: 'ウィッチ', glyph: 'ナ', el: 'dark', hp: 60, mp: 50, atk: 12, def: 7, mag: 29, spd: 11, mov: 4, lead: 10, cmd: 3,
      spells: ['dark_mist', 'ice_lance', 'stone_rain', 'thunder_bind'], g: KG(5, 0.7, 0.6, 2.5, 0.4, 4), desc: '範囲魔法を得意とする魔女。' }),
    zaid: K({ name: 'ザイド', cls: 'ロード', glyph: 'ザ', el: 'fire', hp: 88, mp: 26, atk: 29, def: 14, mag: 14, spd: 9, mov: 4, lead: 12, cmd: 4,
      spells: ['fire_ball', 'rally', 'guard'], g: KG(8, 2.1, 1.1, 1.0, 0.4, 2), desc: '炎を宿す将。' }),
    elma: K({ name: 'エルマ', cls: 'ドルイド', glyph: 'エ', el: 'earth', hp: 68, mp: 42, atk: 15, def: 10, mag: 25, spd: 8, mov: 4, lead: 12, cmd: 4,
      spells: ['heal', 'stone_rain', 'guard', 'ice_lance'], g: KG(6, 0.9, 0.9, 2.1, 0.3, 4), desc: '大地の恵みで仲間を守る。' }),
    luca: K({ name: 'ルカ', cls: 'ホーリーナイト', glyph: 'ル', el: 'light', hp: 86, mp: 30, atk: 27, def: 15, mag: 20, spd: 10, mov: 4, lead: 11, cmd: 4,
      spells: ['holy_light', 'heal', 'rally'], g: KG(8, 1.9, 1.2, 1.5, 0.4, 3), desc: '光の剣で闇を払う。' }),
  };

  // ---- マップ ----
  // . 平地 f 森 m 山 w 水辺 # 城壁 G 城門 = 橋
  function mk(id, name, desc, rows, extra) {
    const h = rows.length, w = rows[0].length;
    const key = { '.': 'plain', f: 'forest', m: 'mountain', w: 'water', '#': 'wall', G: 'gate', '=': 'bridge' };
    const tiles = [];
    rows.forEach((r) => { if (r.length !== w) throw new Error('map width mismatch: ' + id); for (const ch of r) tiles.push(key[ch]); });
    return Object.assign({ id, name, desc, w, h, tiles }, extra);
  }
  const Maps = {
    plains: mk('plains', '広がる草原', '開けた平原。中央の丘（山）と林を取り合う。', [
      '...f.......',
      '..ff...m...',
      '....f..mm..',
      '.......m.ww',
      '..f.....www',
      '.......m.ww',
      '....f..mm..',
      '..ff...m...',
      '...f.......',
    ], { zone: { P: [0, 2], E: [8, 10] }, maxRounds: 20 }),
    river: mk('river', '森と川', '川を橋で渡る。森は守りに強いが動きにくい。', [
      '.ff..w..ff.',
      'ff...w...ff',
      '.f...=...f.',
      '.....w.....',
      'ff...w...ff',
      '.....w.....',
      '.f...=...f.',
      'ff...w...ff',
      '.ff..w..ff.',
    ], { zone: { P: [0, 2], E: [8, 10] }, maxRounds: 20 }),
    castle: mk('castle', '城攻め', '右手の城を攻める。城壁の中は守りが堅い。城門が唯一の入口（飛行は壁越え可）。', [
      '.....w.#...',
      '..f..w.#...',
      '.....w.#.m.',
      '..f..w.#...',
      '.....=.G...',
      '..f..w.#...',
      '.....w.#.m.',
      '..f..w.#...',
      '.....w.#...',
    ], { zone: { P: [0, 3], E: [8, 10] }, maxRounds: 25 }),
  };

  // ---- 難易度 ----
  const Difficulty = {
    easy: { name: 'やさしい', enemyLv: -2, noise: 30, smart: 0 },
    normal: { name: 'ふつう', enemyLv: 0, noise: 8, smart: 1 },
    hard: { name: 'むずかしい', enemyLv: 2, noise: 0, smart: 2 },
  };

  // ---- 固定編成（プリセット） ----
  const Presets = {
    P: [
      { name: 'バランス編成', party: [{ kid: 'ardo', lv: 5, mons: ['kobo', 'hailow', 'nixie', 'wisp'] }] },
      { name: '魔法重視編成', party: [{ kid: 'serika', lv: 5, mons: ['kobo', 'skeleton', 'wisp'] }, { kid: 'mirei', lv: 5, mons: ['hayate', 'nixie'] }] },
      { name: '突撃編成', party: [{ kid: 'garou', lv: 5, mons: ['hailow', 'hayate', 'serpent'] }] },
    ],
    E: [
      { name: '魔物の群れ', party: [{ kid: 'valdo', lv: 5, mons: ['skeleton', 'skeleton', 'wraith', 'veno'] }] },
      { name: '炎の軍勢', party: [{ kid: 'zaid', lv: 5, mons: ['wisp', 'kobo', 'gargoyle', 'hailow'] }] },
      { name: '二人の騎士', party: [{ kid: 'rowen', lv: 5, mons: ['treant', 'kobo'] }, { kid: 'nadia', lv: 5, mons: ['wraith', 'serpent'] }] },
    ],
  };

  BL.Data = { Element, ADV, elementMult, Terrain, Status, Ability, Spell, Monster, Knight, Maps, Difficulty, Presets, expNeed };
  if (typeof module !== 'undefined' && module.exports) module.exports = BL;
})(typeof globalThis !== 'undefined' ? globalThis : window);
