const { contextBridge, ipcRenderer } = require('electron');

contextBridge.exposeInMainWorld('bmw', {
  invoke: (id, method, params) => ipcRenderer.invoke('bmw:invoke', id, method, params),
  cancel: id => ipcRenderer.send('bmw:cancel', id),
  subscribe: listener => {
    const handle = (_event, message) => listener(message);
    ipcRenderer.on('bmw:notification', handle);
    return () => ipcRenderer.removeListener('bmw:notification', handle);
  }
});
