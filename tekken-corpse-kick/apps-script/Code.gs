/**
 * 鉄拳8 死体蹴り率記録 - 共有先（Google Apps Script）
 *
 * このスクリプトは「管理者のスプレッドシート」に紐づけて使います。
 * 利用者はスプレッドシートを見ることも編集することもできません。
 * アプリができるのは次の2つだけです。
 *   add     ... 記録を1件、末尾に追加する
 *   summary ... 相手IDごとの対戦数・死体蹴り回数の合計を教えてもらう
 *
 * 使い方は README.md の「共有先の作り方」を見てください。
 */

// ★ 必ず自分だけが知っている長い文字列に書き換えてください（アプリの設定の「共有キー」と同じ値）
var SHARED_KEY = 'CHANGE-ME';

// 同じ端末が同じ相手へ続けて記録できない秒数（アプリ側の制限と同じ考え方。サーバー側でも守る）
var COOLDOWN_SEC = 60;

var SHEET_RECORDS = 'records';
var SHEET_SUMMARY = 'summary';
var SCAN_ROWS = 2000; // 重複・連打チェックのときに、末尾から何行を調べるか

function doGet(e) {
  return json_({ ok: true, app: 'tekken-corpse-kick' });
}

function doPost(e) {
  var p = (e && e.parameter) ? e.parameter : {};
  if (SHARED_KEY === 'CHANGE-ME' || !p.key || p.key !== SHARED_KEY) {
    return json_({ ok: false, error: 'auth' });
  }
  var lock = LockService.getScriptLock();
  try {
    lock.waitLock(20000);
  } catch (err) {
    return json_({ ok: false, error: 'busy' });
  }
  try {
    if (p.action === 'add') return json_(add_(p));
    if (p.action === 'summary') return json_(summary_(p));
    return json_({ ok: false, error: 'unknown action' });
  } catch (err2) {
    return json_({ ok: false, error: String(err2) });
  } finally {
    lock.releaseLock();
  }
}

function json_(obj) {
  return ContentService.createTextOutput(JSON.stringify(obj)).setMimeType(ContentService.MimeType.JSON);
}

function normKey_(id) {
  return String(id || '').replace(/\s/g, '').toLowerCase();
}

// スプレッドシートの数式として解釈されないようにする
function safeText_(s) {
  s = String(s || '');
  return /^[=+\-@]/.test(s) ? "'" + s : s;
}

function sheet_(name, header) {
  var ss = SpreadsheetApp.getActiveSpreadsheet();
  var sh = ss.getSheetByName(name);
  if (!sh) {
    sh = ss.insertSheet(name);
    sh.appendRow(header);
  }
  return sh;
}

function add_(p) {
  var rawId = String(p.id || '').replace(/\s/g, '');
  if (rawId.length === 0 || rawId.length > 64) return { ok: false, error: 'bad id' };
  if (p.kicked !== '0' && p.kicked !== '1') return { ok: false, error: 'bad kicked' };
  var rid = String(p.rid || '').slice(0, 64);
  var client = String(p.client || '').slice(0, 64);
  if (!rid || !client) return { ok: false, error: 'bad request' };

  var key = normKey_(rawId);
  var kicked = (p.kicked === '1') ? 1 : 0;
  var now = new Date();

  var rec = sheet_(SHEET_RECORDS, ['日時', '記録ID', '端末ID', '相手ID', '相手キー', '死体蹴りされた(1/0)']);
  var last = rec.getLastRow();
  if (last > 1) {
    var from = Math.max(2, last - SCAN_ROWS + 1);
    var rows = rec.getRange(from, 1, last - from + 1, 6).getValues();
    for (var i = rows.length - 1; i >= 0; i--) {
      if (String(rows[i][1]) === rid) {
        return { ok: true, duplicate: true }; // 再送による重複は何もしない
      }
    }
    for (var j = rows.length - 1; j >= 0; j--) {
      if (String(rows[j][2]) === client && String(rows[j][4]) === key) {
        var t = new Date(rows[j][0]).getTime();
        if (now.getTime() - t < COOLDOWN_SEC * 1000) {
          return { ok: true, ignored: 'rate' }; // 連打制限
        }
        break;
      }
    }
  }

  rec.appendRow([now, rid, client, safeText_(rawId), safeText_(key), kicked]);

  // 相手ごとの合計を更新
  var sum = sheet_(SHEET_SUMMARY, ['相手キー', '相手ID', '対戦数', '死体蹴り回数']);
  var n = sum.getLastRow();
  var row = -1;
  if (n > 1) {
    var keys = sum.getRange(2, 1, n - 1, 1).getValues();
    for (var k = 0; k < keys.length; k++) {
      if (String(keys[k][0]) === key) { row = k + 2; break; }
    }
  }
  if (row < 0) {
    sum.appendRow([safeText_(key), safeText_(rawId), 1, kicked]);
  } else {
    var cur = sum.getRange(row, 3, 1, 2).getValues()[0];
    sum.getRange(row, 3, 1, 2).setValues([[Number(cur[0]) + 1, Number(cur[1]) + kicked]]);
  }
  return { ok: true };
}

function summary_(p) {
  var key = normKey_(p.id);
  if (!key) return { ok: false, error: 'bad id' };
  var sum = sheet_(SHEET_SUMMARY, ['相手キー', '相手ID', '対戦数', '死体蹴り回数']);
  var n = sum.getLastRow();
  if (n > 1) {
    var rows = sum.getRange(2, 1, n - 1, 4).getValues();
    for (var i = 0; i < rows.length; i++) {
      if (String(rows[i][0]) === key) {
        return { ok: true, games: Number(rows[i][2]), kicks: Number(rows[i][3]) };
      }
    }
  }
  return { ok: true, games: 0, kicks: 0 };
}
