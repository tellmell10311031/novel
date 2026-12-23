/* Node テスト用ローダー（ブラウザでは使わない） */
require('./data.js');
require('./engine.js');
require('./ai.js');
module.exports = globalThis.BL;
