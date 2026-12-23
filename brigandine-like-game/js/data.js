/* データ定義（DOM非依存）。ブラウザでは window.BL、Node では globalThis.BL に登録される。
   固有名詞・数値はすべてオリジナル。 */
(function (root) {
  'use strict';
  const BL = root.BL || (root.BL = {});

  // ---- 属性 -------------------------------------------------------------
  BL.ELEMENTS = { none: '無', fire: '炎', ice: '氷', thunder: '雷', wind: '風', holy: '聖', dark: '闇' };
  // key は value に対して有利。 炎→氷→風→雷→炎 の循環、聖⇔闇は互いに有利。
  BL.BEATS = { fire: 'ice', ice: 'wind', wind: 'thunder', thunder: 'fire', holy: 'dark', dark: 'holy' };
  BL.ELEM_COLORS = { none: '#bbb', fire: '#ff7043', ice: '#4fc3f7', thunder: '#ffee58', wind: '#81c784', holy: '#fff59d', dark: '#9575cd' };

  // ---- 地形 -------------------------------------------------------------
  // cost: 移動コスト / def: 被ダメ軽減率 / eva: 回避補正 / ground: 地上ユニットが進入可能か
  BL.TERRAIN = {
    '.': { id: 'plain', name: '平地', cost: 1, def: 0, eva: 0, ground: true, color: '#8fbf6a' },
    f: { id: 'forest', name: '森', cost: 2, def: 0.1, eva: 10, ground: true, color: '#4e8f4a' },
    m: { id: 'mountain', name: '山', cost: 3, def: 0.2, eva: 5, ground: true, color: '#9b8a76' },
    '~': { id: 'water', name: '水辺', cost: 1, def: 0, eva: 0, ground: false, color: '#4a90d9' },
    W: { id: 'wall', name: '城壁', cost: 1, def: 0.25, eva: 0, ground: false, color: '#8a8f99' },
    G: { id: 'gate', name: '城門', cost: 1, def: 0.1, eva: 0, ground: true, color: '#a57c52' },
    '=': { id: 'bridge', name: '橋', cost: 1, def: 0, eva: 0, ground: true, color: '#b8895a' },
  };

  // ---- 武器・防具 -------------------------------------------------------
  // hands: 1=片手 2=両手 / dual: 二刀流可 / range: [最小,最大] / weight: 重量
  BL.WEAPON_TYPES = {
    sword: { name: '剣', range: [1, 1], weight: 4, hands: 1, dual: true, atk: 12, mag: 0 },
    axe: { name: '斧', range: [1, 1], weight: 7, hands: 2, dual: false, atk: 17, mag: 0 },
    spear: { name: '槍', range: [1, 2], weight: 5, hands: 2, dual: false, atk: 14, mag: 0 },
    bow: { name: '弓', range: [2, 4], weight: 3, hands: 2, dual: false, atk: 12, mag: 0 },
    throw: { name: '投擲', range: [2, 3], weight: 2, hands: 1, dual: true, atk: 9, mag: 0 },
    shield: { name: '盾', range: [1, 1], weight: 5, hands: 1, dual: false, atk: 3, mag: 0, def: 4 },
    dagger: { name: '短剣', range: [1, 1], weight: 2, hands: 1, dual: true, atk: 8, mag: 0, hit: 10, crit: 8 },
    staff: { name: '杖', range: [1, 2], weight: 3, hands: 1, dual: false, atk: 5, mag: 14 },
    special: { name: '特殊', range: [1, 2], weight: 4, hands: 1, dual: false, atk: 10, mag: 4 },
  };
  BL.ARMOR_TYPES = {
    plate: { name: '鎧', hp: 60, mp: 6, ep: 10, mov: 3, weight: 8, def: 11, flying: false },
    robe: { name: 'ローブ', hp: 40, mp: 28, ep: 10, mov: 4, weight: 3, def: 4, flying: false },
    wings: { name: '翼', hp: 46, mp: 14, ep: 12, mov: 5, weight: 3, def: 6, flying: true },
    light: { name: '軽装', hp: 48, mp: 12, ep: 14, mov: 5, weight: 2, def: 6, flying: false },
  };

  // ---- 状態異常 ---------------------------------------------------------
  BL.STATUS = {
    poison: { name: '毒', color: '#ab47bc' },
    para: { name: '麻痺', color: '#fdd835' },
    atkUp: { name: '攻↑', color: '#ef5350' },
    defUp: { name: '防↑', color: '#42a5f5' },
    atkDown: { name: '攻↓', color: '#8d6e63' },
    defDown: { name: '防↓', color: '#78909c' },
  };

  // ---- スキル（武器にセットして使う。モンスター固有スキルは monster:true） -------------
  // kind: phys|magic|heal|buff  cost: {mp|ep}  area: single|cross(十字・腕2)|circle(3x3)
  // target: enemy|ally|self  sp: 習得に必要なスキルポイント
  const S = (o) => Object.assign({ area: 'single', target: 'enemy', power: 100, range: [1, 1] }, o);
  BL.SKILLS = {
    // 剣
    flame_slash: S({ name: '炎斬', weapon: 'sword', kind: 'phys', cost: { ep: 4 }, power: 150, element: 'fire', sp: 20, desc: '炎をまとう斬撃' }),
    holy_blade: S({ name: '聖剣閃', weapon: 'sword', kind: 'phys', cost: { ep: 6 }, power: 175, element: 'holy', sp: 50, desc: '聖なる一閃' }),
    // 斧
    cleave: S({ name: '旋風斬', weapon: 'axe', kind: 'phys', cost: { ep: 5 }, power: 105, area: 'circle', element: 'wind', sp: 20, desc: '周囲3x3を薙ぎ払う' }),
    skull_crush: S({ name: '兜割り', weapon: 'axe', kind: 'phys', cost: { ep: 4 }, power: 140, status: { type: 'defDown', turns: 3 }, sp: 35, desc: '防御低下を与える' }),
    // 槍
    long_thrust: S({ name: '長突き', weapon: 'spear', kind: 'phys', cost: { ep: 3 }, power: 130, range: [2, 2], sp: 15, desc: '2マス先を突く' }),
    ice_lance: S({ name: '氷槍', weapon: 'spear', kind: 'phys', cost: { ep: 4 }, power: 135, range: [1, 2], element: 'ice', sp: 35, desc: '氷の穂先' }),
    // 弓
    pierce_shot: S({ name: '貫通矢', weapon: 'bow', kind: 'phys', cost: { ep: 3 }, power: 135, range: [2, 5], sp: 15, desc: '遠くまで届く矢' }),
    fire_arrow: S({ name: '火矢', weapon: 'bow', kind: 'phys', cost: { ep: 5 }, power: 105, range: [2, 4], area: 'circle', element: 'fire', sp: 35, desc: '着弾点周囲を燃やす' }),
    // 投擲
    bomb: S({ name: '爆裂弾', weapon: 'throw', kind: 'phys', cost: { ep: 4 }, power: 100, range: [2, 3], area: 'circle', element: 'fire', sp: 20, desc: '範囲爆発' }),
    // 盾
    bulwark: S({ name: '守護の構え', weapon: 'shield', kind: 'buff', cost: { ep: 3 }, target: 'self', range: [0, 0], status: { type: 'defUp', turns: 3 }, sp: 10, desc: '自分の防御を上げる' }),
    // 短剣
    venom_stab: S({ name: '毒刃', weapon: 'dagger', kind: 'phys', cost: { ep: 3 }, power: 90, element: 'dark', status: { type: 'poison', turns: 3 }, sp: 15, desc: '毒を与える' }),
    numb_stab: S({ name: '痺れ針', weapon: 'dagger', kind: 'phys', cost: { ep: 4 }, power: 80, element: 'thunder', status: { type: 'para', turns: 2 }, sp: 30, desc: '麻痺を与える' }),
    // 杖（魔法）
    fire_ball: S({ name: '火球', weapon: 'staff', kind: 'magic', cost: { mp: 8 }, power: 115, range: [2, 4], area: 'circle', element: 'fire', sp: 15, desc: '範囲(3x3)攻撃魔法' }),
    frost_nova: S({ name: '氷嵐', weapon: 'staff', kind: 'magic', cost: { mp: 9 }, power: 105, range: [2, 4], area: 'cross', element: 'ice', sp: 25, desc: '十字範囲の攻撃魔法' }),
    thunder: S({ name: '落雷', weapon: 'staff', kind: 'magic', cost: { mp: 6 }, power: 160, range: [2, 4], element: 'thunder', sp: 20, desc: '単体に強力な雷' }),
    gale: S({ name: '烈風', weapon: 'staff', kind: 'magic', cost: { mp: 5 }, power: 125, range: [1, 3], element: 'wind', sp: 10, desc: '手軽な風の刃' }),
    heal: S({ name: '癒し', weapon: 'staff', kind: 'heal', cost: { mp: 5 }, power: 100, range: [0, 3], target: 'ally', element: 'holy', sp: 10, desc: '味方1体のHP回復' }),
    holy_light: S({ name: '聖光', weapon: 'staff', kind: 'magic', cost: { mp: 7 }, power: 150, range: [1, 3], element: 'holy', sp: 30, desc: '聖属性の光' }),
    dark_curse: S({ name: '闇の呪い', weapon: 'staff', kind: 'magic', cost: { mp: 6 }, power: 100, range: [1, 3], element: 'dark', status: { type: 'atkDown', turns: 3 }, sp: 30, desc: '攻撃低下を与える' }),
    bless: S({ name: '加護', weapon: 'staff', kind: 'buff', cost: { mp: 5 }, range: [0, 3], target: 'ally', status: { type: 'atkUp', turns: 3 }, element: 'holy', sp: 20, desc: '味方の攻撃を上げる' }),
    // 特殊
    rally: S({ name: '鼓舞', weapon: 'special', kind: 'buff', cost: { ep: 4 }, range: [0, 2], area: 'circle', target: 'ally', status: { type: 'atkUp', turns: 2 }, sp: 20, desc: '周囲の味方の攻撃を上げる' }),
    soul_drain: S({ name: '魂吸い', weapon: 'special', kind: 'magic', cost: { ep: 4 }, power: 110, range: [1, 2], element: 'dark', sp: 30, desc: '闇の力で攻撃' }),
    // ---- モンスター固有 ----
    breath_fire: S({ monster: true, name: '炎ブレス', kind: 'magic', cost: { ep: 4 }, power: 120, range: [1, 3], area: 'cross', element: 'fire', desc: 'ブレス（十字範囲）' }),
    sonic_wave: S({ monster: true, name: '衝撃波', kind: 'phys', cost: { ep: 3 }, power: 115, range: [1, 3], element: 'wind', desc: '風の衝撃波' }),
    poison_fang: S({ monster: true, name: '毒牙', kind: 'phys', cost: { ep: 3 }, power: 90, element: 'dark', status: { type: 'poison', turns: 3 }, desc: '毒を与える' }),
    paralyze_shock: S({ monster: true, name: '麻痺の雷', kind: 'magic', cost: { ep: 4 }, power: 80, range: [1, 2], element: 'thunder', status: { type: 'para', turns: 2 }, desc: '麻痺を与える' }),
    heal_wave: S({ monster: true, name: '癒しの波', kind: 'heal', cost: { ep: 4 }, power: 90, range: [0, 3], target: 'ally', element: 'holy', desc: '味方のHP回復' }),
    rage: S({ monster: true, name: '猛り', kind: 'buff', cost: { ep: 3 }, range: [0, 0], target: 'self', status: { type: 'atkUp', turns: 3 }, desc: '自己強化(攻撃↑)' }),
    regen: S({ monster: true, name: '自己再生', kind: 'heal', cost: { ep: 3 }, range: [0, 0], target: 'self', healPct: 0.3, power: 0, desc: '最大HPの30%回復' }),
    holy_ray: S({ monster: true, name: '聖なる光線', kind: 'magic', cost: { ep: 5 }, power: 140, range: [2, 4], element: 'holy', desc: '遠距離の光' }),
    stone_slam: S({ monster: true, name: '大地砕き', kind: 'phys', cost: { ep: 5 }, power: 110, range: [1, 1], area: 'circle', desc: '周囲を叩く' }),
  };

  // ---- 騎士 -------------------------------------------------------------
  // weapons[].slots = セット中スキル。pool[type] = 習得済みスキル。
  const K = (o) => o;
  BL.KNIGHTS = {
    rina: K({ name: 'ライナ', title: '蒼炎の剣士', level: 5, str: 14, mag: 6, vit: 12, spd: 9, cmd: 3, armor: 'plate',
      weapons: [{ type: 'sword', name: '蒼炎の剣', element: 'fire', atk: 4, slots: ['flame_slash'], sp: 22 }, { type: 'shield', name: '鉄の盾', element: 'none', atk: 0, slots: ['bulwark'], sp: 5 }],
      pool: { sword: ['flame_slash'], shield: ['bulwark'] } }),
    seres: K({ name: 'セレス', title: '氷の魔導士', level: 5, str: 6, mag: 16, vit: 8, spd: 8, cmd: 3, armor: 'robe',
      weapons: [{ type: 'staff', name: '霜の杖', element: 'ice', atk: 4, slots: ['frost_nova', 'heal', 'thunder'], slotMax: 3, sp: 28 }],
      pool: { staff: ['frost_nova', 'heal', 'thunder', 'gale', 'fire_ball'] } }),
    garon: K({ name: 'ガロン', title: '大地の戦斧', level: 5, str: 16, mag: 4, vit: 14, spd: 6, cmd: 3, armor: 'plate',
      weapons: [{ type: 'axe', name: '岩砕きの斧', element: 'none', atk: 5, slots: ['cleave'], sp: 25 }],
      pool: { axe: ['cleave'] } }),
    mina: K({ name: 'ミナ', title: '風の射手', level: 5, str: 11, mag: 8, vit: 8, spd: 12, cmd: 3, armor: 'light',
      weapons: [{ type: 'bow', name: '疾風の弓', element: 'wind', atk: 4, slots: ['pierce_shot'], sp: 18 }, { type: 'dagger', name: '予備の短剣', element: 'none', atk: 1, slots: [], sp: 0 }],
      pool: { bow: ['pierce_shot'], dagger: [] } }),
    verk: K({ name: 'ヴェルク', title: '黒鉄の将', level: 5, str: 16, mag: 4, vit: 14, spd: 6, cmd: 3, armor: 'plate',
      weapons: [{ type: 'axe', name: '黒鉄の斧', element: 'dark', atk: 5, slots: ['skull_crush'], sp: 20 }],
      pool: { axe: ['skull_crush'] } }),
    isolde: K({ name: 'イゾルデ', title: '闇の巫女', level: 5, str: 5, mag: 16, vit: 8, spd: 8, cmd: 3, armor: 'robe',
      weapons: [{ type: 'staff', name: '夜の杖', element: 'dark', atk: 4, slots: ['dark_curse', 'heal', 'fire_ball'], slotMax: 3, sp: 20 }],
      pool: { staff: ['dark_curse', 'heal', 'fire_ball', 'bless'] } }),
    kaiser: K({ name: 'カイゼル', title: '翼槍の騎士', level: 5, str: 14, mag: 6, vit: 10, spd: 11, cmd: 3, armor: 'wings',
      weapons: [{ type: 'spear', name: '翼槍', element: 'thunder', atk: 4, slots: ['long_thrust'], sp: 20 }],
      pool: { spear: ['long_thrust'] } }),
    noa: K({ name: 'ノア', title: '影の刃', level: 5, str: 12, mag: 6, vit: 8, spd: 14, cmd: 3, armor: 'light',
      weapons: [{ type: 'dagger', name: '影の短剣', element: 'dark', atk: 3, slots: ['venom_stab'], slotMax: 2, sp: 20 }, { type: 'dagger', name: '双牙の短剣', element: 'dark', atk: 3, slots: [], sp: 0 }],
      pool: { dagger: ['venom_stab', 'numb_stab'] } }),
  };

  // ---- モンスター -------------------------------------------------------
  // evolve: [{to, level}]（複数候補あり）
  const M = (o) => Object.assign({ flying: false, range: [1, 1], mag: 10, skills: [] }, o);
  BL.MONSTERS = {
    drakit: M({ name: '子竜ドラキット', element: 'fire', hp: 70, atk: 24, def: 10, mag: 18, spd: 8, mov: 4, weight: 5, skills: ['breath_fire'], evolve: [{ to: 'volcadra', level: 8 }], color: '#e5533d' }),
    volcadra: M({ name: '炎竜ヴォルカドラ', element: 'fire', hp: 108, atk: 34, def: 15, mag: 28, spd: 9, mov: 5, weight: 9, flying: true, skills: ['breath_fire', 'rage'], color: '#c62828' }),
    gelatin: M({ name: 'ライムゼリー', element: 'ice', hp: 85, atk: 16, def: 13, mag: 14, spd: 4, mov: 3, weight: 3, skills: ['regen'], evolve: [{ to: 'frostjelly', level: 8 }], color: '#6fd3f0' }),
    frostjelly: M({ name: '氷核ジェリア', element: 'ice', hp: 125, atk: 24, def: 19, mag: 22, spd: 5, mov: 3, weight: 4, skills: ['regen', 'paralyze_shock'], color: '#26a6d1' }),
    windbat: M({ name: 'ウィンドバット', element: 'wind', hp: 55, atk: 20, def: 8, spd: 13, mov: 6, weight: 2, flying: true, skills: ['sonic_wave'], evolve: [{ to: 'stormbat', level: 8 }], color: '#7cb342' }),
    stormbat: M({ name: 'ストームバット', element: 'wind', hp: 82, atk: 29, def: 12, spd: 15, mov: 7, weight: 3, flying: true, skills: ['sonic_wave', 'poison_fang'], color: '#558b2f' }),
    fairy: M({ name: '森の射手フェリア', element: 'wind', hp: 50, atk: 22, def: 7, mag: 20, spd: 10, mov: 4, weight: 2, range: [2, 4], skills: ['heal_wave'], color: '#aed581' }),
    shadowwolf: M({ name: '影狼シャドウルフ', element: 'dark', hp: 75, atk: 26, def: 9, spd: 12, mov: 5, weight: 4, skills: ['poison_fang'], evolve: [{ to: 'direwolf', level: 9 }, { to: 'moonwolf', level: 9 }], color: '#5e4b8b' }),
    direwolf: M({ name: '凶狼ダイアウルフ', element: 'dark', hp: 112, atk: 38, def: 14, spd: 13, mov: 6, weight: 6, skills: ['poison_fang', 'rage'], color: '#311b92' }),
    moonwolf: M({ name: '月狼ルナウルフ', element: 'holy', hp: 105, atk: 32, def: 14, mag: 26, spd: 13, mov: 6, weight: 6, skills: ['heal_wave', 'holy_ray'], color: '#e0d6a8' }),
    thunderbird: M({ name: '雷鳥サンダーバード', element: 'thunder', hp: 60, atk: 22, def: 9, mag: 20, spd: 12, mov: 5, weight: 3, flying: true, skills: ['paralyze_shock'], color: '#fbc02d' }),
    golem: M({ name: '岩人形グランド', element: 'none', hp: 135, atk: 27, def: 20, spd: 3, mov: 2, weight: 14, skills: ['stone_slam'], evolve: [{ to: 'irongolem', level: 9 }], color: '#8d8579' }),
    irongolem: M({ name: '鋼人形アイアン', element: 'none', hp: 190, atk: 38, def: 28, spd: 3, mov: 2, weight: 18, skills: ['stone_slam', 'rage'], color: '#607d8b' }),
    lune: M({ name: '光獣リューン', element: 'holy', hp: 72, atk: 18, def: 11, mag: 24, spd: 9, mov: 4, weight: 4, range: [1, 2], skills: ['heal_wave', 'holy_ray'], color: '#fff176' }),
    gargoyle: M({ name: 'ガーゴイル', element: 'dark', hp: 92, atk: 28, def: 18, spd: 7, mov: 4, weight: 8, flying: true, skills: ['rage'], color: '#757575' }),
    skeleton: M({ name: 'スケルトン兵', element: 'dark', hp: 66, atk: 24, def: 12, spd: 6, mov: 3, weight: 5, skills: ['poison_fang'], color: '#cfd8dc' }),
  };

  // ---- 編成プリセット -----------------------------------------------------
  // lord: 指揮する騎士のキー。level: 初期レベル。
  const E = (def, lord, level) => ({ def, lord, level });
  BL.FORMATIONS = {
    balance: { name: 'バランス隊', desc: '剣士と魔導士にドラゴンと妖精', units: [
      E('knight:rina'), E('knight:seres'), E('mon:drakit', 'rina', 5), E('mon:fairy', 'seres', 5), E('mon:golem', 'rina', 5), E('mon:windbat', 'seres', 5)] },
    knights: { name: '騎士隊', desc: '騎士4人の精鋭', units: [
      E('knight:rina'), E('knight:garon'), E('knight:mina'), E('knight:seres'), E('mon:gelatin', 'seres', 5)] },
    beasts: { name: '魔獣軍団', desc: '騎士1人と魔獣5体', units: [
      E('knight:garon'), E('mon:shadowwolf', 'garon', 5), E('mon:thunderbird', 'garon', 5), E('mon:lune', 'garon', 5), E('mon:gargoyle', 'garon', 5), E('mon:skeleton', 'garon', 5)] },
    darkLegion: { name: '黒鉄軍', desc: '斧将と闇の巫女（敵向け）', units: [
      E('knight:verk'), E('knight:isolde'), E('mon:skeleton', 'verk', 5), E('mon:gargoyle', 'verk', 5), E('mon:shadowwolf', 'isolde', 5), E('mon:gelatin', 'isolde', 5)] },
    wingRaid: { name: '翼槍隊', desc: '飛行騎士と影の刃（敵向け）', units: [
      E('knight:kaiser'), E('knight:noa'), E('mon:thunderbird', 'kaiser', 5), E('mon:windbat', 'kaiser', 5), E('mon:drakit', 'noa', 5), E('mon:fairy', 'noa', 5)] },
    duel: { name: '読み合い練習(3体)', desc: '騎士+モンスター2体の少数戦', units: [
      E('knight:rina'), E('mon:windbat', 'rina', 5), E('mon:shadowwolf', 'rina', 5)] },
    duelEnemy: { name: '読み合い練習の相手(3体)', desc: '騎士+モンスター2体の少数戦', units: [
      E('knight:verk'), E('mon:thunderbird', 'verk', 5), E('mon:skeleton', 'verk', 5)] },
  };

  // ---- マップ -----------------------------------------------------------
  // terrain: 文字、height: 数字（高低差）。player/enemy: 出撃可能マス。
  BL.MAPS = {
    plain: {
      name: '平原', desc: '開けた野戦。中央の丘を取った側が有利。', w: 10, h: 10,
      terrain: ['..........', '..f.......', '.....m....', '..........', '...ff.....', '.....ff...', '....m.....', '..........', '.......f..', '..........'],
      height: ['0000000000', '0000000000', '0000111000', '0000111000', '0000000000', '0000000000', '0011100000', '0011100000', '0000000000', '0000000000'],
      player: [[7, 8], [8, 7], [8, 8], [7, 7], [9, 7], [7, 9], [9, 9], [8, 9]],
      enemy: [[2, 1], [1, 2], [1, 1], [2, 2], [0, 2], [2, 0], [0, 0], [1, 0]],
    },
    river: {
      name: '森と川', desc: '川で分断。橋は2か所、飛行ユニットは川を越えられる。', w: 10, h: 10,
      terrain: ['ff...~....', 'f....~..f.', '.....~....', '.....=....', '..ff.~.ff.', '.....~....', '.....=....', '...f.~....', 'f....~.ff.', 'ff...~...f'],
      height: Array(10).fill('0000101000'),
      player: [[7, 6], [8, 6], [7, 7], [8, 7], [6, 7], [7, 8], [9, 6], [6, 8]],
      enemy: [[1, 2], [2, 2], [1, 3], [3, 2], [2, 4], [3, 3], [0, 3], [1, 4]],
    },
    castle: {
      name: '城攻め', desc: '高所の城壁に守られた敵。城門か飛行で攻める。', w: 10, h: 10,
      terrain: ['....W.....', '....W...f.', '....W.....', '....W..ff.', '....G.....', '....W.....', '....W..f..', '....W.....', '....W.f...', '....W.....'],
      height: ['2222211000', '2222211000', '2222211000', '2222211000', '2222111000', '2222211000', '2222211000', '2222211000', '2222211000', '2222211000'],
      player: [[8, 5], [8, 4], [8, 6], [9, 5], [7, 5], [7, 4], [7, 6], [9, 4]],
      enemy: [[2, 2], [2, 4], [3, 3], [3, 5], [1, 3], [2, 6], [3, 4], [1, 5]],
    },
    duel: {
      name: '対峙の小道（読み合い練習）', desc: '小さな丘がある8x8。少数戦で同時行動の読み合いを練習。', w: 8, h: 8,
      terrain: ['........', '........', '..f.....', '...m....', '....m...', '.....f..', '........', '........'],
      height: ['00000000', '00000000', '00000000', '00122000', '00122000', '00000000', '00000000', '00000000'],
      player: [[6, 5], [5, 6], [6, 6], [7, 6], [6, 7], [7, 5]],
      enemy: [[1, 2], [2, 1], [1, 1], [0, 1], [1, 0], [0, 2]],
    },
  };

  BL.DIFFICULTY = {
    easy: { name: 'やさしい', enemyMul: 0.85 },
    normal: { name: 'ふつう', enemyMul: 1.0 },
    hard: { name: 'むずかしい', enemyMul: 1.2 },
  };

  BL.DIR_NAMES = ['↗', '↘', '↙', '↖']; // 0:y-1 1:x+1 2:y+1 3:x-1（盤面上の見た目）
  BL.DIRS = [[0, -1], [1, 0], [0, 1], [-1, 0]];

  if (typeof module !== 'undefined' && module.exports) module.exports = BL;
})(typeof window !== 'undefined' ? window : globalThis);
