// Electron メインプロセス：透明・最前面ウィンドウ、ドラッグ移動、クリック透過、セーブ保存、トレイ。
const { app, BrowserWindow, Tray, Menu, ipcMain, screen, globalShortcut, nativeImage } = require('electron');
const fs = require('fs');
const path = require('path');
const zlib = require('zlib');

const WIN_W = 300, WIN_H = 360;

// 動作確認用：--time-scale=1440 で「1分＝1日」のように時間を早送りできる。
// 通常のセーブとは別ファイルに保存して、本番データを壊さない。
const scaleArg = process.argv.find(a => a.startsWith('--time-scale='));
const TIME_SCALE = scaleArg ? Math.max(1, Number(scaleArg.split('=')[1]) || 1) : 1;
const SAVE_NAME = TIME_SCALE === 1 ? 'save.json' : 'save-debug.json';

let win = null, tray = null;
let clickThrough = false;
let alwaysOnTop = true;

const savePath = () => path.join(app.getPath('userData'), SAVE_NAME);

function loadSave() {
  for (const p of [savePath(), savePath() + '.bak']) {
    try { return JSON.parse(fs.readFileSync(p, 'utf8')); } catch (_) { /* 次へ */ }
  }
  return null;
}

// 書き込み途中で落ちても壊れないよう、一時ファイル→置き換えで保存する。
function writeSave(state) {
  const p = savePath();
  try {
    fs.mkdirSync(path.dirname(p), { recursive: true });
    if (fs.existsSync(p)) fs.copyFileSync(p, p + '.bak');
    fs.writeFileSync(p + '.tmp', JSON.stringify(state));
    fs.renameSync(p + '.tmp', p);
    return true;
  } catch (e) {
    console.error('セーブに失敗しました', e);
    return false;
  }
}

// トレイ用の単色 PNG をコードで生成（画像ファイルを持たなくて済むようにするため）。
// 本番ではアイコン画像に差し替える。
function makeTrayIcon() {
  const size = 16, raw = Buffer.alloc((size * 4 + 1) * size);
  for (let y = 0; y < size; y++) {
    raw[y * (size * 4 + 1)] = 0;
    for (let x = 0; x < size; x++) {
      const o = y * (size * 4 + 1) + 1 + x * 4;
      const inside = (x - 7.5) ** 2 + (y - 7.5) ** 2 <= 49;
      raw.set(inside ? [255, 170, 90, 255] : [0, 0, 0, 0], o);
    }
  }
  const crcTable = Array.from({ length: 256 }, (_, n) => {
    let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; return c >>> 0;
  });
  const crc = buf => { let c = 0xffffffff; for (const b of buf) c = crcTable[(c ^ b) & 255] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; };
  const chunk = (type, data) => {
    const len = Buffer.alloc(4); len.writeUInt32BE(data.length);
    const td = Buffer.concat([Buffer.from(type), data]);
    const c = Buffer.alloc(4); c.writeUInt32BE(crc(td));
    return Buffer.concat([len, td, c]);
  };
  const ihdr = Buffer.alloc(13); ihdr.writeUInt32BE(size, 0); ihdr.writeUInt32BE(size, 4); ihdr[8] = 8; ihdr[9] = 6;
  const png = Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]),
    chunk('IHDR', ihdr), chunk('IDAT', zlib.deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]);
  return nativeImage.createFromBuffer(png);
}

function applyClickThrough() {
  if (!win) return;
  if (clickThrough) win.setIgnoreMouseEvents(true); // 完全に透過（クリックは後ろのアプリへ）
  else win.setIgnoreMouseEvents(true, { forward: true }); // 通常：キャラ上だけ操作可（レンダラーが切替）
  win.webContents.send('pet:mode', { clickThrough, alwaysOnTop });
  refreshTray();
}

function setAlwaysOnTop(v) {
  alwaysOnTop = v;
  if (win) win.setAlwaysOnTop(v, 'floating');
  win && win.webContents.send('pet:mode', { clickThrough, alwaysOnTop });
  refreshTray();
}

function refreshTray() {
  if (!tray) return;
  tray.setContextMenu(Menu.buildFromTemplate([
    { label: 'クリック透過（Ctrl+Alt+P）', type: 'checkbox', checked: clickThrough,
      click: () => { clickThrough = !clickThrough; applyClickThrough(); } },
    { label: '常に最前面', type: 'checkbox', checked: alwaysOnTop, click: m => setAlwaysOnTop(m.checked) },
    { label: '画面の右下に戻す', click: resetPosition },
    { type: 'separator' },
    { label: '終了', click: () => app.quit() },
  ]));
}

function workAreaFor(bounds) {
  return screen.getDisplayMatching(bounds).workArea;
}

function resetPosition() {
  if (!win) return;
  const wa = screen.getPrimaryDisplay().workArea;
  win.setPosition(wa.x + wa.width - WIN_W - 40, wa.y + wa.height - WIN_H);
}

function createWindow() {
  win = new BrowserWindow({
    width: WIN_W, height: WIN_H,
    transparent: true, frame: false, resizable: false, hasShadow: false,
    skipTaskbar: true, alwaysOnTop: true, focusable: true, show: false,
    webPreferences: {
      preload: path.join(__dirname, 'preload.js'),
      contextIsolation: true, nodeIntegration: false, sandbox: true,
    },
  });
  win.setAlwaysOnTop(true, 'floating');
  win.loadFile(path.join(__dirname, 'renderer', 'index.html'));
  win.webContents.on('did-finish-load', () => {
    resetPosition();
    applyClickThrough();
    win.show();
  });
  win.on('closed', () => { win = null; });
}

// ---- IPC ----
ipcMain.handle('save:load', () => ({ state: loadSave(), timeScale: TIME_SCALE }));
ipcMain.handle('save:write', (_e, state) => writeSave(state));

// クリック透過の切替（レンダラーが「キャラの上にいるか」で呼ぶ）
ipcMain.on('pet:ignoreMouse', (_e, ignore) => {
  if (!win || clickThrough) return;
  if (ignore) win.setIgnoreMouseEvents(true, { forward: true });
  else win.setIgnoreMouseEvents(false);
});

// 歩く・走る：横方向に動かす。画面端に当たったら blocked を返す。
ipcMain.handle('pet:moveBy', (_e, dx) => {
  if (!win) return { blocked: true };
  const b = win.getBounds(), wa = workAreaFor(b);
  const minX = wa.x - 60, maxX = wa.x + wa.width - WIN_W + 60; // 透明な余白ぶん端まで行ける
  const nx = Math.max(minX, Math.min(maxX, b.x + Math.round(dx)));
  win.setPosition(nx, b.y);
  return { blocked: nx !== b.x + Math.round(dx) };
});

// ドラッグ移動
ipcMain.on('pet:dragBy', (_e, dx, dy) => {
  if (!win) return;
  const b = win.getBounds(), wa = workAreaFor(b);
  const nx = Math.max(wa.x - 60, Math.min(wa.x + wa.width - WIN_W + 60, b.x + Math.round(dx)));
  const ny = Math.max(wa.y, Math.min(wa.y + wa.height - WIN_H, b.y + Math.round(dy)));
  win.setPosition(nx, ny);
});

// カーソル位置（キャラの足元中央からの相対）。追いかけ用。
ipcMain.handle('pet:cursor', () => {
  if (!win) return null;
  const c = screen.getCursorScreenPoint(), b = win.getBounds();
  return { dx: c.x - (b.x + WIN_W / 2), dy: c.y - (b.y + WIN_H - 60) };
});

ipcMain.on('app:quit', () => app.quit());

app.whenReady().then(() => {
  createWindow();
  tray = new Tray(makeTrayIcon());
  tray.setToolTip('デスクトップペット');
  refreshTray();
  globalShortcut.register('Control+Alt+P', () => { clickThrough = !clickThrough; applyClickThrough(); });
});

app.on('will-quit', () => globalShortcut.unregisterAll());
app.on('window-all-closed', () => app.quit());
