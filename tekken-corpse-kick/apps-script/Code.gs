// 鉄拳8 死体蹴り率記録アプリ 共有用 Apps Script（スプレッドシートに紐付けて使う）
// 下の SECRET_KEY を、仲間内で決めた合言葉に変えてください（アプリの「共有キー」と同じにする）。
var SECRET_KEY = 'change-me';
var SHEET_NAME = 'records';

function doGet(e) {
  var p = e.parameter || {};
  if (p.key !== SECRET_KEY) return out('ERROR\tbad key');
  var lock = LockService.getScriptLock();
  lock.waitLock(10000);
  try {
    var sheet = getSheet();
    var id = String(p.id || '').trim().toLowerCase();
    if (!id || id.length > 64) return out('ERROR\tbad id');
    if (p.action === 'stats') return stats(sheet, id);
    if (p.action === 'add') return add(sheet, id, p);
    return out('ERROR\tbad action');
  } finally {
    lock.releaseLock();
  }
}

function getSheet() {
  var ss = SpreadsheetApp.getActiveSpreadsheet();
  var sh = ss.getSheetByName(SHEET_NAME);
  if (!sh) {
    sh = ss.insertSheet(SHEET_NAME);
    sh.appendRow(['日時', '相手ID', '死体蹴り(1/0)', '記録者']);
  }
  return sh;
}

// A:日時 B:相手ID C:死体蹴り(1/0) D:記録者
function stats(sheet, id) {
  var last = sheet.getLastRow();
  var total = 0, kicked = 0;
  if (last >= 2) {
    var v = sheet.getRange(2, 1, last - 1, 4).getValues();
    for (var i = 0; i < v.length; i++) {
      if (String(v[i][1]).toLowerCase() === id) {
        total++;
        if (Number(v[i][2]) === 1) kicked++;
      }
    }
  }
  return out('OK\t' + total + '\t' + kicked);
}

function add(sheet, id, p) {
  var user = String(p.user || '').slice(0, 64);
  var limit = Math.max(0, Number(p.limit) || 0);
  var now = new Date();
  var last = sheet.getLastRow();
  if (limit > 0 && last >= 2) {
    // 同じ記録者が同じ相手を短時間に連続記録するのを制限（直近 200 行を確認）
    var start = Math.max(2, last - 199);
    var v = sheet.getRange(start, 1, last - start + 1, 4).getValues();
    for (var i = v.length - 1; i >= 0; i--) {
      if (String(v[i][1]).toLowerCase() === id && String(v[i][3]) === user &&
          (now - new Date(v[i][0])) / 1000 < limit) {
        return out('SKIP\ttoo fast');
      }
    }
  }
  sheet.appendRow([now, id, p.kicked === '1' ? 1 : 0, user]);
  return out('OK');
}

function out(text) {
  return ContentService.createTextOutput(text).setMimeType(ContentService.MimeType.TEXT);
}
