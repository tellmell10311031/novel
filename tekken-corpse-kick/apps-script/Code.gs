/**
 * 鉄拳8 死体蹴り率記録 - 共有先（Google Apps Script）
 *
 * 利用者（アプリ）にできること:
 *   - 「死体蹴りされた／されなかった」を1件追記する（action=record）
 *   - 相手ごとの合計（対戦数・死体蹴り回数）を読む（action=stats）
 * 利用者はスプレッドシートを開けません。編集・削除・一覧の閲覧もできません。
 * シートを見られるのは、このスクリプトを作った管理者だけです（シートを他人に共有しないでください）。
 */

// ★ 必ず自分だけの長い合言葉に書き換えてください。アプリの設定「共有キー」と同じ値にします。
var SHARED_KEY = 'CHANGE-ME-to-a-long-random-string';

// 同じ端末が同じ相手を続けて記録できない秒数（アプリ側の既定と同じ 60 秒）
var COOLDOWN_SEC = 60;

var SHEET_NAME = 'records';
var HEADER = ['受信日時', '記録ID', '端末ID', '照合用ID', '相手ID', '死体蹴り(1=された/0=されなかった)', '試合日時'];

function json_(obj) {
  return ContentService.createTextOutput(JSON.stringify(obj))
    .setMimeType(ContentService.MimeType.JSON);
}

function sheet_() {
  var ss = SpreadsheetApp.getActiveSpreadsheet();
  var sh = ss.getSheetByName(SHEET_NAME);
  if (!sh) {
    sh = ss.insertSheet(SHEET_NAME);
    sh.appendRow(HEADER);
  }
  return sh;
}

function authOk_(p) {
  return SHARED_KEY !== 'CHANGE-ME-to-a-long-random-string' && p.key === SHARED_KEY;
}

function doPost(e) {
  var p = (e && e.parameter) || {};
  if (!authOk_(p)) return json_({ ok: false, error: '共有キーが違うか、スクリプトの SHARED_KEY が未設定です' });
  if (p.action !== 'record') return json_({ ok: false, error: '不明な操作です' });

  var uid = String(p.uid || '').slice(0, 64);
  var client = String(p.client || '').slice(0, 64);
  var idkey = String(p.idkey || '').slice(0, 80);
  var name = String(p.name || '').slice(0, 80);
  var kicked = p.kicked === '1' ? 1 : (p.kicked === '0' ? 0 : -1);
  if (!uid || !client || !idkey || kicked < 0) return json_({ ok: false, error: '送られた内容が足りません' });

  var played = new Date(p.ts);
  if (isNaN(played.getTime())) played = new Date();

  var lock = LockService.getScriptLock();
  lock.waitLock(20000);
  try {
    var sh = sheet_();
    var last = sh.getLastRow();
    var start = Math.max(2, last - 1999); // 直近2000件だけ調べる
    if (last >= start) {
      var rows = sh.getRange(start, 1, last - start + 1, 7).getValues();
      for (var i = rows.length - 1; i >= 0; i--) {
        if (rows[i][1] === uid) return json_({ ok: true, status: 'duplicate' });
      }
      for (var j = rows.length - 1; j >= 0; j--) {
        if (rows[j][2] === client && rows[j][3] === idkey) {
          var prev = new Date(rows[j][6]).getTime();
          if (Math.abs(played.getTime() - prev) < COOLDOWN_SEC * 1000) {
            return json_({ ok: true, status: 'limited' });
          }
        }
      }
    }
    sh.appendRow([new Date(), uid, client, idkey, name, kicked, played]);
  } finally {
    lock.releaseLock();
  }
  return json_({ ok: true, status: 'saved' });
}

function doGet(e) {
  var p = (e && e.parameter) || {};
  if (!authOk_(p)) return json_({ ok: false, error: '共有キーが違うか、スクリプトの SHARED_KEY が未設定です' });
  if (p.action !== 'stats') return json_({ ok: false, error: '不明な操作です' });

  var idkey = String(p.idkey || '');
  var games = 0, kicks = 0;
  var sh = sheet_();
  var last = sh.getLastRow();
  if (idkey && last >= 2) {
    var rows = sh.getRange(2, 4, last - 1, 3).getValues(); // 照合用ID, 相手ID, 死体蹴り
    for (var i = 0; i < rows.length; i++) {
      if (rows[i][0] === idkey) {
        games++;
        if (Number(rows[i][2]) === 1) kicks++;
      }
    }
  }
  return json_({ ok: true, games: games, kicks: kicks });
}
