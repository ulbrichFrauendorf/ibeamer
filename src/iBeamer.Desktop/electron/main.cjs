const { app, BrowserWindow, dialog, ipcMain, net, protocol, session } = require('electron');
const path = require('node:path');
const { pathToFileURL } = require('node:url');
const { writeFile } = require('node:fs/promises');
const { existsSync } = require('node:fs');
const { RpcHost, LoopbackSimulator, MAX_FRAME } = require('./processes.cjs');
const { validate, uuid } = require('./operations.cjs');

const renderer = path.join(__dirname, '../dist/ibeamer/browser/index.html');
const rendererDirectory = path.dirname(renderer);
const scheme = 'invensys-bmw';
const rendererUrl = `${scheme}://desktop/`;
protocol.registerSchemesAsPrivileged([{ scheme, privileges: { standard: true, secure: true, supportFetchAPI: true } }]);
let window;
let shuttingDown = false;
let childrenStopped = false;
const active = new Set();

if (process.env.INVENSYS_BMW_ELECTRON_DIRECTORY) {
  app.setPath('userData', path.resolve(process.env.INVENSYS_BMW_ELECTRON_DIRECTORY));
} else if (!existsSync(app.getPath('userData'))) {
  const legacy = ['invensys-bmw-diagnostics', 'Invensys BMW Diagnostics']
    .map(name => path.join(app.getPath('appData'), name)).find(existsSync);
  if (legacy) app.setPath('userData', legacy);
}

function notify(message) {
  if (window && !window.isDestroyed()) window.webContents.send('bmw:notification', message);
}

function executable(packagedFolder, projectFolder, executableName) {
  return app.isPackaged
    ? path.join(process.resourcesPath, packagedFolder, executableName + '.exe')
    : path.resolve(__dirname, '../../..', projectFolder, 'bin/Debug/net10.0', executableName + '.exe');
}

const host = new RpcHost(() => executable('host', 'src/iBeamer.Host', 'iBeamer.Host'), notify);
const simulator = new LoopbackSimulator(() => executable('simulator', 'tools/iBeamer.EcuSimulator', 'iBeamer.EcuSimulator'), notify);

function trusted(event) {
  const frame = event.senderFrame;
  if (!window || window.isDestroyed() || event.sender !== window.webContents || !frame ||
      frame !== event.sender.mainFrame) return false;
  const documentUrl = frame.url.split('#', 1)[0];
  return documentUrl === rendererUrl || documentUrl === rendererUrl + 'index.html';
}

async function saveExport(result) {
  if (!result || !/^[a-zA-Z0-9.-]{1,100}\.(json|csv|bin)$/.test(result.fileName) ||
      typeof result.base64 !== 'string' || result.base64.length > MAX_FRAME)
    throw new Error('The host returned an invalid export.');
  const extension = path.extname(result.fileName).slice(1);
  const save = await dialog.showSaveDialog(window, {
    title: 'Export diagnostic data',
    defaultPath: result.fileName,
    filters: [{ name: extension.toUpperCase(), extensions: [extension] }]
  });
  if (save.canceled || !save.filePath) return { saved: false };
  await writeFile(save.filePath, Buffer.from(result.base64, 'base64'));
  return { saved: true };
}

ipcMain.handle('bmw:invoke', async (event, id, method, params) => {
  if (!trusted(event) || !uuid(id) || !validate(method, params) || active.has(id) ||
      active.size >= 32 || Buffer.byteLength(JSON.stringify(params)) > MAX_FRAME - 4096)
    return { ok: false, error: 'Invalid desktop request.' };
  active.add(id);
  try {
    let result;
    switch (method) {
      case 'application.restartHost':
        await host.stop();
        result = await host.start();
        break;
      case 'simulator.start':
        result = await simulator.start(params.scenario);
        break;
      case 'simulator.stop':
        await simulator.stop();
        result = true;
        break;
      default:
        result = await host.request(method, params, id);
        if (method === 'history.export' || method === 'coding.export') result = await saveExport(result);
    }
    return { ok: true, result };
  } catch (error) {
    return { ok: false, error: error instanceof Error ? error.message : 'Desktop operation failed.' };
  } finally {
    active.delete(id);
  }
});

ipcMain.on('bmw:cancel', (event, id) => {
  if (trusted(event) && uuid(id) && active.has(id)) host.cancel(id);
});

app.whenReady().then(async () => {
  protocol.handle(scheme, request => {
    try {
      const url = new URL(request.url);
      if (url.host !== 'desktop' || request.method !== 'GET') return new Response(null, { status: 404 });
      const relativeName = decodeURIComponent(url.pathname.slice(1) || 'index.html');
      const candidate = path.resolve(rendererDirectory, relativeName);
      const relative = path.relative(rendererDirectory, candidate);
      if (relative.startsWith('..') || path.isAbsolute(relative) ||
          !/\.(html|js|css|png|ico|woff2?|ttf|svg)$/i.test(relative)) return new Response(null, { status: 404 });
      return net.fetch(pathToFileURL(candidate).href);
    } catch {
      return new Response(null, { status: 400 });
    }
  });
  session.defaultSession.setPermissionRequestHandler((_contents, _permission, callback) => callback(false));
  session.defaultSession.setPermissionCheckHandler(() => false);
  session.defaultSession.webRequest.onBeforeRequest((details, callback) => {
    callback({ cancel: !/^(invensys-bmw:|file:|data:|devtools:)/.test(details.url) });
  });
  window = new BrowserWindow({
    width: 1400, height: 920, minWidth: 900, minHeight: 620, autoHideMenuBar: true,
    icon: path.join(path.dirname(renderer), 'app-icon.png'),
    webPreferences: {
      preload: path.join(__dirname, 'preload.cjs'),
      contextIsolation: true,
      nodeIntegration: false,
      sandbox: true,
      webSecurity: true,
      devTools: !app.isPackaged
    }
  });
  window.webContents.setWindowOpenHandler(() => ({ action: 'deny' }));
  window.webContents.on('will-navigate', event => event.preventDefault());
  window.webContents.on('will-redirect', event => event.preventDefault());
  window.webContents.on('will-attach-webview', event => event.preventDefault());
  const startup = host.start();
  startup.catch(error => process.stderr.write('Diagnostic host startup failed: ' + error.message + '\n'));
  await window.loadURL(rendererUrl);
}).catch(error => {
  process.stderr.write('Desktop startup failed: ' + error.message + '\n');
  app.quit();
});

app.on('window-all-closed', () => app.quit());
app.on('before-quit', event => {
  if (childrenStopped) return;
  event.preventDefault();
  if (shuttingDown) return;
  shuttingDown = true;
  void Promise.allSettled([host.stop(), simulator.stop()]).finally(() => {
    childrenStopped = true;
    app.quit();
  });
});
