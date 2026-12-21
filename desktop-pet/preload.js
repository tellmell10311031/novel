const { contextBridge, ipcRenderer } = require('electron');

contextBridge.exposeInMainWorld('petApi', {
  load: () => ipcRenderer.invoke('save:load'),
  save: state => ipcRenderer.invoke('save:write', state),
  setIgnoreMouse: ignore => ipcRenderer.send('pet:ignoreMouse', ignore),
  moveBy: dx => ipcRenderer.invoke('pet:moveBy', dx),
  dragBy: (dx, dy) => ipcRenderer.send('pet:dragBy', dx, dy),
  cursor: () => ipcRenderer.invoke('pet:cursor'),
  quit: () => ipcRenderer.send('app:quit'),
  onMode: cb => ipcRenderer.on('pet:mode', (_e, m) => cb(m)),
});
