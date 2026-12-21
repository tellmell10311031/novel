// プレースホルダーのスキン（オリジナル SVG 描画）。
//
// 【絵の差し替え方】
//   スキンは「render(form, ctx) → HTML 文字列」を持つ単純なオブジェクトです。
//   別のファイル（例: skins/image.js）で同じ形の PetSkins.image を作り、
//   renderer.js の ACTIVE_SKIN を書き換えるだけで、ゲームロジックを触らずに絵を変えられます。
//   form : { id, name, color, ... }（src/logic.js の FORMS）。id は 'a0'〜'd2' の12種類。
//   ctx  : { stage(1-4), type(0-2), pose('walk'|'run'|'sit'|'sleep'|'stretch'|'chase'|'happy'), mood(0-100) }
//   画像素材なら  `<img src="skins/img/${form.id}_${ctx.pose}.png">`  を返せばよい。
//   動き（歩き・跳ね・伸び）は style.css の #pet.pose-* で付けているので、静止画でも動きます。
(function () {
  const shade = (hex, k) => {
    const n = parseInt(hex.slice(1), 16);
    const c = v => Math.max(0, Math.min(255, Math.round(v * k)));
    return `rgb(${c(n >> 16)},${c((n >> 8) & 255)},${c(n & 255)})`;
  };

  // 系統ごとのパーツ（0=食いしん坊:丸い耳 1=おしゃべり:大きな口/アンテナ 2=あそび好き:とがった耳+しっぽ）
  function parts(type, color) {
    const dark = shade(color, 0.75);
    if (type === 0) return `<circle cx="52" cy="48" r="14" fill="${color}"/><circle cx="108" cy="48" r="14" fill="${color}"/>
      <circle cx="52" cy="48" r="7" fill="${dark}"/><circle cx="108" cy="48" r="7" fill="${dark}"/>`;
    if (type === 1) return `<path d="M80 30 Q80 14 92 10" stroke="${dark}" stroke-width="4" fill="none" stroke-linecap="round"/>
      <circle cx="93" cy="9" r="6" fill="${dark}"/>`;
    return `<path d="M42 52 L50 20 L68 42 Z" fill="${color}"/><path d="M118 52 L110 20 L92 42 Z" fill="${color}"/>
      <path d="M130 120 Q158 110 150 82" stroke="${color}" stroke-width="9" fill="none" stroke-linecap="round"/>`;
  }

  function render(form, ctx) {
    const c = form.color, dark = shade(c, 0.75), light = shade(c, 1.15);
    const sleeping = ctx.pose === 'sleep';
    const happy = ctx.pose === 'happy' || ctx.mood > 85;
    const sad = ctx.mood < 25;
    // 段階が進むほど少し大人っぽく：頬の模様や飾りを足す
    const deco = ctx.stage >= 3 ? `<path d="M64 40 L80 28 L96 40" stroke="#fff" stroke-width="3" fill="none" opacity=".7"/>` : '';
    const deco2 = ctx.stage >= 4 ? `<circle cx="80" cy="22" r="5" fill="#ffe066" stroke="#d4a017" stroke-width="2"/>` : '';
    const eyes = sleeping
      ? `<path d="M56 82 Q64 88 72 82 M88 82 Q96 88 104 82" stroke="#333" stroke-width="3" fill="none" stroke-linecap="round"/>`
      : happy
        ? `<path d="M56 84 Q64 74 72 84 M88 84 Q96 74 104 84" stroke="#333" stroke-width="3" fill="none" stroke-linecap="round"/>`
        : `<circle cx="64" cy="82" r="6" fill="#333"/><circle cx="96" cy="82" r="6" fill="#333"/>
           <circle cx="66" cy="80" r="2" fill="#fff"/><circle cx="98" cy="80" r="2" fill="#fff"/>`;
    const mouth = ctx.pose === 'stretch' ? `<ellipse cx="80" cy="102" rx="6" ry="7" fill="#7a2b2b"/>`
      : sad ? `<path d="M72 104 Q80 98 88 104" stroke="#333" stroke-width="3" fill="none" stroke-linecap="round"/>`
      : form.p.chatty >= 1.8 ? `<path d="M68 98 Q80 114 92 98 Z" fill="#7a2b2b"/>`
      : `<path d="M72 98 Q80 106 88 98" stroke="#333" stroke-width="3" fill="none" stroke-linecap="round"/>`;
    return `<svg viewBox="0 0 160 160" xmlns="http://www.w3.org/2000/svg">
      <ellipse cx="80" cy="150" rx="46" ry="7" fill="rgba(0,0,0,.18)"/>
      ${parts(ctx.type, c)}
      <ellipse cx="80" cy="96" rx="56" ry="50" fill="${c}" stroke="${dark}" stroke-width="3"/>
      <ellipse cx="80" cy="112" rx="34" ry="26" fill="${light}" opacity=".6"/>
      ${deco}${deco2}
      <circle cx="46" cy="98" r="7" fill="#ff8aa0" opacity=".55"/><circle cx="114" cy="98" r="7" fill="#ff8aa0" opacity=".55"/>
      ${eyes}${mouth}
      ${sleeping ? '<text x="116" y="50" font-size="20" fill="#556">z</text><text x="128" y="34" font-size="14" fill="#556">z</text>' : ''}
    </svg>`;
  }

  window.PetSkins = window.PetSkins || {};
  window.PetSkins.placeholder = { render };
})();
