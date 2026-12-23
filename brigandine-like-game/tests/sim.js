/* バランス確認用：全勢力をAIにして最後まで進めるシミュレーション。
 * 使い方: node tests/sim.js [最大ターン=250] */
const path = require('path');
const base = path.join(__dirname, '..', 'js');
require(path.join(base, 'data.js'));
require(path.join(base, 'battle.js'));
require(path.join(base, 'core.js'));
const BG = global.BG, C = BG.Core;
const maxTurn = +process.argv[2] || 250;
const rows = [];
for (const diff of ['easy', 'normal', 'hard']) {
  for (const seed of [1, 2, 3, 4, 5]) {
    const g = C.newGame({ faction: seed % 5, difficulty: diff, seed });
    const t0 = Date.now();
    while (!g.finished && g.turn < maxTurn) {
      const it = C.aiFaction(g, g.player, { auto: true });
      while (!it.next().done);
      if (g.finished) break;
      C.runAIPhaseAuto(g);
    }
    const own = BG.FACTIONS.map((f) => C.castlesOf(g, f.id).length);
    const ok = C.validate(JSON.parse(JSON.stringify(g)));
    rows.push([diff, seed, 'turn', g.turn, g.finished ? g.finished.result : '-', own.join('/'), Date.now() - t0 + 'ms', ok ? 'valid' : 'INVALID'].join(' '));
  }
}
console.log(rows.join('\n'));
