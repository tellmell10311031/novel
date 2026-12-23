/* ゲームデータ定義（DOM非依存）。勢力・城・騎士・モンスター名はすべてオリジナル。 */
(function (g) {
  'use strict';
  const BG = (g.BG = g.BG || {});

  /* ---------- 属性 ---------- */
  BG.ELEMENTS = {
    fire: { name: '火', color: '#e5533d' },
    water: { name: '水', color: '#3d8fe5' },
    earth: { name: '地', color: '#a07a3c' },
    wind: { name: '風', color: '#4cbf7a' },
    light: { name: '光', color: '#e8c93a' },
    dark: { name: '闇', color: '#8a54c9' },
  };
  // key は value に対して有利
  BG.BEATS = { fire: 'wind', wind: 'earth', earth: 'water', water: 'fire', light: 'dark', dark: 'light' };
  BG.ELEM_ADV = 1.3;
  BG.ELEM_DIS = 0.75;
  BG.elemMult = function (att, def) {
    if (!att || !def) return 1;
    if (BG.BEATS[att] === def) return BG.ELEM_ADV;
    if (BG.BEATS[def] === att) return BG.ELEM_DIS;
    return 1;
  };

  /* ---------- 地形 ---------- */
  BG.TERRAIN = {
    plain: { name: '平地', cost: 1, def: 0, eva: 0, color: '#cfe3a8' },
    forest: { name: '森', cost: 2, def: 0.15, eva: 10, color: '#7fb069' },
    mountain: { name: '山', cost: 3, def: 0.25, eva: 5, color: '#b9a98f' },
    water: { name: '水辺', cost: 3, def: -0.1, eva: -5, color: '#8ec5e8' },
    wall: { name: '城壁', cost: 2, def: 0.3, eva: 0, color: '#9a9a9a' },
  };

  /* ---------- 季節・難易度 ---------- */
  BG.SEASONS = ['春', '夏', '秋', '冬'];
  BG.seasonOfMonth = function (m) {
    if (m >= 3 && m <= 5) return 0;
    if (m >= 6 && m <= 8) return 1;
    if (m >= 9 && m <= 11) return 2;
    return 3;
  };
  BG.SEASON_INCOME = [1.0, 1.0, 1.25, 0.8];
  BG.monthOfTurn = (t) => ((t + 1) % 12) + 1; // 1ターン目 = 3月
  BG.yearOfTurn = (t) => Math.floor((t + 1) / 12) + 1;

  BG.DIFFICULTY = {
    easy: { label: 'やさしい', aiIncome: 0.8, playerIncome: 1.25, aiThreshold: 1.6, aiBattleBonus: 0.92 },
    normal: { label: 'ふつう', aiIncome: 1.0, playerIncome: 1.0, aiThreshold: 1.15, aiBattleBonus: 1.0 },
    hard: { label: 'むずかしい', aiIncome: 1.25, playerIncome: 1.0, aiThreshold: 0.95, aiBattleBonus: 1.08 },
  };

  /* ---------- モンスター ---------- */
  // ab: flying 飛行 / aoe 範囲 / heal 回復 / poison 毒 / drain 吸収 / stun 麻痺
  const M = (id, name, glyph, el, cost, hp, atk, def, mov, rng, ab, evo, summon) => ({
    id, name, glyph, el, cost, hp, atk, def, mov, rng, ab: ab || [], evo: evo || [], summon: !!summon,
  });
  const list = [
    M('slime', 'スライム', '粘', 'water', 1, 18, 6, 2, 3, 1, [], [{ lv: 5, to: 'bigslime' }, { lv: 5, to: 'toxslime' }], 1),
    M('goblin', 'ゴブリン', '小', 'earth', 1, 20, 7, 3, 3, 1, [], [{ lv: 6, to: 'hobgoblin' }], 1),
    M('wolf', 'ウルフ', '狼', 'wind', 2, 24, 9, 3, 5, 1, [], [{ lv: 7, to: 'direwolf' }], 1),
    M('imp', '炎の精', '炎', 'fire', 2, 18, 10, 2, 4, 3, [], [{ lv: 7, to: 'flamelord' }], 1),
    M('skeleton', 'スケルトン', '骨', 'dark', 2, 26, 9, 5, 3, 1, [], [{ lv: 7, to: 'deathknight' }], 1),
    M('harpy', 'ハーピー', '翼', 'wind', 2, 20, 8, 3, 5, 1, ['flying'], [{ lv: 7, to: 'stormbird' }], 1),
    M('priest', '癒しの精', '癒', 'light', 2, 20, 5, 3, 3, 2, ['heal'], [{ lv: 7, to: 'angel' }], 1),
    M('spider', 'ヴェノムスパイダー', '蜘', 'dark', 2, 22, 8, 3, 4, 1, ['poison'], [{ lv: 7, to: 'queenspider' }], 1),
    M('golem', 'ゴーレム', '岩', 'earth', 3, 40, 10, 8, 2, 1, [], [{ lv: 8, to: 'irongolem' }], 1),
    M('undine', 'ウンディーネ', '泉', 'water', 3, 24, 9, 3, 3, 3, ['aoe'], [{ lv: 8, to: 'tidespirit' }], 1),
    M('salamander', 'サラマンダー', '蜥', 'fire', 3, 34, 13, 5, 3, 1, [], [{ lv: 8, to: 'firedrake' }, { lv: 8, to: 'lavabeast' }], 1),
    M('basilisk', 'バジリスク', '蛇', 'earth', 3, 28, 10, 4, 3, 1, ['stun'], [], 1),
    M('wyvern', 'ワイバーン', '飛', 'wind', 4, 38, 14, 6, 5, 1, ['flying'], [{ lv: 9, to: 'skydrake' }], 1),
    M('vampire', 'ヴァンパイア', '吸', 'dark', 4, 32, 12, 5, 4, 1, ['drain'], [{ lv: 9, to: 'vampirelord' }], 1),
    M('unicorn', 'ユニコーン', '角', 'light', 4, 36, 12, 6, 5, 2, ['heal'], [], 1),
    M('dragon', 'ドラゴン', '竜', 'fire', 6, 60, 20, 10, 4, 1, ['flying'], [], 1),
    // 進化先（召喚不可）
    M('bigslime', '大スライム', '大', 'water', 2, 34, 9, 5, 3, 1, []),
    M('toxslime', '毒スライム', '毒', 'dark', 2, 26, 8, 3, 3, 1, ['poison']),
    M('hobgoblin', 'ホブゴブリン', '豪', 'earth', 2, 36, 12, 6, 3, 1, []),
    M('direwolf', '魔狼', '魔', 'wind', 3, 40, 14, 5, 6, 1, []),
    M('flamelord', '炎の大精霊', '焔', 'fire', 3, 28, 16, 3, 4, 3, ['aoe']),
    M('deathknight', '死霊騎士', '霊', 'dark', 3, 44, 15, 8, 3, 1, []),
    M('stormbird', '嵐鳥', '嵐', 'wind', 3, 36, 13, 5, 6, 1, ['flying']),
    M('angel', '天使', '天', 'light', 3, 34, 9, 5, 4, 2, ['heal']),
    M('queenspider', '毒蜘蛛女王', '女', 'dark', 3, 36, 12, 5, 5, 1, ['poison']),
    M('irongolem', '鉄巨兵', '鉄', 'earth', 4, 64, 16, 13, 2, 1, []),
    M('tidespirit', '大海の精', '海', 'water', 4, 40, 14, 5, 3, 3, ['aoe']),
    M('firedrake', '火竜', '火', 'fire', 5, 58, 20, 8, 4, 1, ['flying']),
    M('lavabeast', '溶岩獣', '溶', 'fire', 5, 70, 18, 12, 3, 1, []),
    M('skydrake', '天翔竜', '空', 'wind', 5, 56, 20, 9, 6, 1, ['flying']),
    M('vampirelord', '吸血公', '公', 'dark', 5, 52, 18, 8, 5, 1, ['drain']),
  ];
  BG.SPECIES = {};
  list.forEach((s) => (BG.SPECIES[s.id] = s));
  BG.SUMMONABLE = list.filter((s) => s.summon).map((s) => s.id);
  BG.ABILITY_NAMES = { flying: '飛行', aoe: '範囲攻撃', heal: '回復', poison: '毒', drain: '吸収', stun: '麻痺' };

  BG.MON_MAX_LV = 15;
  BG.monGoldCost = (sp) => BG.SPECIES[sp].cost * 15;
  BG.monManaCost = (sp) => BG.SPECIES[sp].cost * 2;
  BG.monExpNeeded = (lv) => 15 + lv * 10;
  BG.monsterStats = function (mon) {
    const sp = BG.SPECIES[mon.sp];
    const f = 1 + 0.07 * (mon.lv - 1);
    return {
      maxHp: Math.round(sp.hp * f), atk: Math.round(sp.atk * f), def: Math.round(sp.def * f),
      mov: sp.mov, rng: sp.rng, spd: sp.mov * 2 + (sp.ab.includes('flying') ? 1 : 0), cost: sp.cost,
    };
  };

  /* ---------- スキル ---------- */
  BG.SKILLS = {
    slash: { id: 'slash', name: '烈斬', mp: 3, range: 1, type: 'attack', pow: 1.5, el: null, desc: '近接の強打(威力1.5倍)' },
    fireball: { id: 'fireball', name: '火球', mp: 4, range: 3, type: 'attack', pow: 1.4, el: 'fire', magic: true, desc: '火属性の攻撃魔法' },
    frost: { id: 'frost', name: '氷槍', mp: 4, range: 3, type: 'attack', pow: 1.4, el: 'water', magic: true, desc: '水属性の攻撃魔法' },
    gale: { id: 'gale', name: '烈風', mp: 5, range: 3, type: 'attack', pow: 1.1, el: 'wind', magic: true, aoe: true, desc: '風属性・周囲にも当たる' },
    quake: { id: 'quake', name: '地裂', mp: 5, range: 2, type: 'attack', pow: 1.2, el: 'earth', magic: true, aoe: true, desc: '地属性・周囲にも当たる' },
    holy: { id: 'holy', name: '聖光', mp: 5, range: 3, type: 'attack', pow: 1.4, el: 'light', magic: true, desc: '光属性の攻撃魔法' },
    shadow: { id: 'shadow', name: '影刃', mp: 4, range: 3, type: 'attack', pow: 1.4, el: 'dark', magic: true, desc: '闇属性の攻撃魔法' },
    heal: { id: 'heal', name: 'ヒール', mp: 5, range: 2, type: 'heal', desc: '味方1体のHPを回復' },
    rally: { id: 'rally', name: '鼓舞', mp: 4, range: 3, type: 'buff', stat: 'atkUp', desc: '味方1体の攻撃力+35%(3手番)' },
    barrier: { id: 'barrier', name: '守護', mp: 4, range: 3, type: 'buff', stat: 'defUp', desc: '味方1体の防御力+40%(3手番)' },
  };

  /* ---------- クラス（騎士） ---------- */
  // base は Lv1 の能力。growth は1Lvごとの上昇。
  BG.CLASSES = {
    knight: { name: '騎士', hp: 52, atk: 13, def: 8, mov: 4, rng: 1, lead: 8, spd: 6, mp: 10, g: { hp: 5, atk: 1.3, def: 0.9 }, up: '聖騎士' },
    mage: { name: '魔導士', hp: 38, atk: 12, def: 4, mov: 3, rng: 2, lead: 7, spd: 5, mp: 24, g: { hp: 3.5, atk: 1.4, def: 0.5 }, up: '大魔導士' },
    archer: { name: '弓兵', hp: 40, atk: 12, def: 5, mov: 4, rng: 3, lead: 6, spd: 8, mp: 10, g: { hp: 4, atk: 1.2, def: 0.6 }, up: '狙撃兵' },
    cleric: { name: '聖職者', hp: 40, atk: 8, def: 5, mov: 3, rng: 2, lead: 8, spd: 5, mp: 22, g: { hp: 4, atk: 0.9, def: 0.7 }, up: '司教' },
    dragoon: { name: '竜騎士', hp: 48, atk: 14, def: 7, mov: 5, rng: 1, lead: 6, spd: 7, mp: 8, g: { hp: 4.5, atk: 1.3, def: 0.8 }, flying: true, up: '竜騎将' },
    tamer: { name: '魔獣使い', hp: 42, atk: 10, def: 5, mov: 4, rng: 1, lead: 12, spd: 6, mp: 12, g: { hp: 4, atk: 1.0, def: 0.7 }, up: '魔獣王' },
  };
  BG.KNIGHT_MAX_LV = 20;
  BG.CC_LV = 10;
  BG.knightExpNeeded = (lv) => 40 + lv * 25;
  BG.knightStats = function (k) {
    const c = BG.CLASSES[k.cls];
    const n = k.lv - 1;
    const cc = k.cc ? 1 : 0;
    return {
      maxHp: Math.round(c.hp + c.g.hp * n + cc * 12),
      atk: Math.round(c.atk + c.g.atk * n + cc * 3),
      def: Math.round(c.def + c.g.def * n + cc * 2),
      mov: c.mov + cc * (k.cls === 'dragoon' ? 1 : 0),
      rng: c.rng,
      lead: c.lead + Math.floor(n / 3) + cc * 2,
      spd: c.spd + Math.floor(n / 2),
      maxMp: c.mp + Math.floor(n * 1.5) + cc * 6,
      flying: !!c.flying,
    };
  };
  BG.className = (k) => (k.cc ? BG.CLASSES[k.cls].up : BG.CLASSES[k.cls].name);

  /* ---------- 城（16） ---------- */
  const C = (id, name, x, y, income, mana, def, owner, links) => ({ id, name, x, y, income, mana, def, owner, links });
  BG.CASTLES = [
    C(0, 'ルミナ城', 14, 16, 70, 6, 3, 0, [1, 2]),
    C(1, 'ハルモニア砦', 32, 9, 50, 5, 2, 0, [0, 6]),
    C(2, '白鷺城', 20, 40, 60, 6, 2, 0, [0, 7, 8]),
    C(3, 'ガルドヘイム', 82, 13, 70, 6, 3, 1, [4, 5]),
    C(4, '紅蓮砦', 66, 28, 55, 5, 2, 1, [3, 5, 6, 15]),
    C(5, '鉄鎖城', 90, 40, 50, 5, 2, 1, [3, 4, 9]),
    C(6, '翠嵐城', 48, 19, 65, 7, 3, 2, [1, 4, 7]),
    C(7, '風待ち砦', 44, 42, 50, 6, 2, 2, [2, 6, 8, 15]),
    C(8, '深緑城', 34, 60, 55, 6, 2, 2, [2, 7, 12, 13]),
    C(9, '夜啼城', 84, 62, 70, 6, 3, 3, [5, 10, 11, 15]),
    C(10, '黒曜砦', 66, 82, 55, 5, 2, 3, [9, 11, 13, 15]),
    C(11, '影沼城', 90, 88, 50, 6, 2, 3, [9, 10]),
    C(12, '潮騒城', 12, 62, 70, 6, 3, 4, [8, 13, 14]),
    C(13, '珊瑚砦', 30, 84, 55, 5, 2, 4, [8, 10, 12, 14]),
    C(14, '蒼波港', 10, 90, 55, 5, 2, 4, [12, 13]),
    C(15, '古都ヴェルナ', 60, 56, 110, 10, 4, -1, [4, 7, 9, 10]),
  ];
  BG.MAX_KNIGHTS_PER_CASTLE = 4;
  BG.MAX_MONS_PER_CASTLE = 18;

  /* ---------- 勢力 ---------- */
  BG.FACTIONS = [
    { id: 0, name: 'アルセリア王国', short: 'アルセリア', color: '#d9a721', el: 'light', desc: '光の加護を受けた王国。回復と守りに優れる。', prefs: ['priest', 'unicorn', 'golem', 'goblin', 'slime'] },
    { id: 1, name: 'ガルド帝国', short: 'ガルド', color: '#d8412f', el: 'fire', desc: '火と竜を操る軍事国家。攻撃力が高い。', prefs: ['salamander', 'imp', 'wyvern', 'wolf', 'goblin'] },
    { id: 2, name: 'シルヴァ森林同盟', short: 'シルヴァ', color: '#2f9e5b', el: 'wind', desc: '風と大地の民。機動力と射撃に優れる。', prefs: ['wolf', 'harpy', 'golem', 'basilisk', 'goblin'] },
    { id: 3, name: 'ノクターン教団', short: 'ノクターン', color: '#7b43b8', el: 'dark', desc: '闇の秘術を使う教団。毒と吸収で粘り強い。', prefs: ['skeleton', 'spider', 'vampire', 'imp', 'slime'] },
    { id: 4, name: 'ミストラル海洋連合', short: 'ミストラル', color: '#2f7fd0', el: 'water', desc: '水の民の連合。魔法とバランスに優れる。', prefs: ['undine', 'slime', 'harpy', 'priest', 'basilisk'] },
  ];

  /* ---------- 騎士 ---------- */
  // [名前, クラス, 属性, 初期Lv, スキル3種]
  const K = (name, cls, el, lv, skills) => ({ name, cls, el, lv, skills });
  BG.KNIGHTS = [
    [
      K('女王エルミナ', 'knight', 'light', 5, ['slash', 'holy', 'rally']),
      K('騎士団長ハルト', 'knight', 'earth', 4, ['slash', 'barrier', 'quake']),
      K('魔導士ソフィリア', 'mage', 'light', 3, ['holy', 'heal', 'frost']),
      K('弓兵ミレーネ', 'archer', 'wind', 3, ['slash', 'gale', 'rally']),
      K('聖職者カイル', 'cleric', 'light', 2, ['heal', 'barrier', 'holy']),
    ],
    [
      K('皇帝ザルガ', 'knight', 'fire', 5, ['slash', 'fireball', 'rally']),
      K('竜騎士ヴォルク', 'dragoon', 'fire', 4, ['slash', 'fireball', 'barrier']),
      K('魔導士イグナ', 'mage', 'fire', 3, ['fireball', 'gale', 'rally']),
      K('魔獣使いバルド', 'tamer', 'earth', 3, ['slash', 'quake', 'rally']),
      K('弓兵ネヴァ', 'archer', 'wind', 2, ['slash', 'gale', 'fireball']),
    ],
    [
      K('族長ティルナ', 'archer', 'wind', 5, ['slash', 'gale', 'rally']),
      K('弓兵ファルコ', 'archer', 'wind', 4, ['slash', 'gale', 'barrier']),
      K('魔獣使いロウェン', 'tamer', 'earth', 3, ['slash', 'quake', 'heal']),
      K('騎士ハウゼル', 'knight', 'earth', 3, ['slash', 'quake', 'barrier']),
      K('聖職者エイラ', 'cleric', 'light', 2, ['heal', 'holy', 'rally']),
    ],
    [
      K('教主ヴァルゼ', 'mage', 'dark', 5, ['shadow', 'frost', 'rally']),
      K('魔導士ディスカ', 'mage', 'dark', 4, ['shadow', 'fireball', 'barrier']),
      K('竜騎士カラス', 'dragoon', 'dark', 3, ['slash', 'shadow', 'rally']),
      K('騎士ザイン', 'knight', 'dark', 3, ['slash', 'shadow', 'barrier']),
      K('魔獣使いオルカ', 'tamer', 'water', 2, ['slash', 'frost', 'heal']),
    ],
    [
      K('提督ナミル', 'knight', 'water', 5, ['slash', 'frost', 'rally']),
      K('魔導士シェルナ', 'mage', 'water', 4, ['frost', 'heal', 'gale']),
      K('弓兵トリス', 'archer', 'wind', 3, ['slash', 'frost', 'rally']),
      K('魔獣使いポセル', 'tamer', 'water', 3, ['slash', 'frost', 'barrier']),
      K('聖職者マリナ', 'cleric', 'water', 2, ['heal', 'frost', 'barrier']),
    ],
  ];
  // 在野の騎士（イベントで加入）
  BG.FREE_KNIGHTS = [
    K('流浪の剣士ライゼル', 'knight', 'fire', 4, ['slash', 'fireball', 'rally']),
    K('隠者ノーム', 'mage', 'earth', 4, ['quake', 'heal', 'barrier']),
    K('狩人ユーリ', 'archer', 'wind', 4, ['slash', 'gale', 'rally']),
    K('巡礼者ルシア', 'cleric', 'light', 3, ['heal', 'holy', 'barrier']),
    K('傭兵ガロウ', 'dragoon', 'dark', 4, ['slash', 'shadow', 'rally']),
    K('旅の調教師ピピ', 'tamer', 'water', 3, ['slash', 'frost', 'heal']),
  ];

  /* ---------- アイテム ---------- */
  BG.ITEMS = {
    potion: { name: '癒しの薬', desc: '騎士のHPを全回復', },
    tome: { name: '賢者の書', desc: '騎士に経験値+80', },
    elixir: { name: '魔力の霊薬', desc: '騎士のMPを全回復', },
  };
})(typeof window !== 'undefined' ? window : globalThis);
