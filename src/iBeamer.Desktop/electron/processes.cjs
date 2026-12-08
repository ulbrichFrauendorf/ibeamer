const { spawn } = require('node:child_process');
const { randomUUID } = require('node:crypto');

const MAX_FRAME = 1024 * 1024;
const notificationNames = new Set(['diagnostics.progress', 'diagnostics.completed', 'connection.changed']);

function consumeLines(stream, onLine, onInvalid, max = MAX_FRAME) {
  let parts = [];
  let size = 0;
  stream.on('data', chunk => {
    for (let offset = 0; offset < chunk.length;) {
      const end = chunk.indexOf(10, offset);
      const part = chunk.subarray(offset, end === -1 ? chunk.length : end);
      size += part.length;
      if (size > max) {
        onInvalid();
        stream.destroy();
        return;
      }
      parts.push(part);
      if (end < 0) return;
      const line = Buffer.concat(parts, size).toString('utf8');
      parts = [];
      size = 0;
      onLine(line);
      offset = end + 1;
    }
  });
}

function childProcess(file, args) {
  const child = spawn(file, args, { stdio: ['pipe', 'pipe', 'pipe'], windowsHide: true });
  child.stdin.on('error', () => { /* A child may exit while its stdin is closing. */ });
  child.stdout.on('error', () => child.kill());
  child.stderr.on('data', data => process.stderr.write(data));
  return child;
}

async function stopChild(child) {
  if (!child || child.exitCode !== null || child.signalCode !== null) return;
  await new Promise(resolve => {
    const timer = setTimeout(() => child.kill(), 3000);
    child.once('close', () => { clearTimeout(timer); resolve(); });
    child.stdin.end();
  });
}

class RpcHost {
  #child;
  #handshake;
  #pending = new Map();
  #requestedStop;

  constructor(resolveFile, notify) {
    this.resolveFile = resolveFile;
    this.notify = notify;
  }

  async start() {
    if (this.#handshake) return this.#handshake;
    const child = childProcess(this.resolveFile(), []);
    this.#child = child;
    const failed = () => {
      if (this.#child !== child) return;
      this.#child = undefined;
      this.#handshake = undefined;
      for (const task of this.#pending.values()) {
        clearTimeout(task.timer);
        task.reject(new Error('The diagnostic host stopped. Restart it from Settings.'));
      }
      this.#pending.clear();
      if (this.#requestedStop !== child) this.notify({ method: 'backend.failure', params: {} });
    };
    child.once('error', failed);
    child.once('exit', failed);
    consumeLines(child.stdout, line => {
      if (this.#child !== child) return;
      try {
        const message = JSON.parse(line);
        if (!message || typeof message !== 'object' || message.jsonrpc !== '2.0') throw new Error('Invalid frame');
        if (typeof message.id === 'string') {
          const task = this.#pending.get(message.id);
          if (!task) return;
          if (!Object.hasOwn(message, 'result') && typeof message.error?.message !== 'string')
            throw new Error('Invalid response');
          this.#pending.delete(message.id);
          clearTimeout(task.timer);
          if (message.error) task.reject(new Error(message.error.message));
          else task.resolve(message.result);
        } else if (notificationNames.has(message.method)) {
          this.notify({ method: message.method, params: message.params });
        }
      } catch {
        child.kill();
      }
    }, () => child.kill());
    this.#handshake = this.#request('application.getVersion', {}, randomUUID(), 15000)
      .then(version => {
        if (version?.protocolVersion !== 3) throw new Error('The diagnostic host protocol is incompatible.');
        return version;
      })
      .catch(error => {
        child.kill();
        throw error;
      });
    return this.#handshake;
  }

  async request(method, params, id) {
    if (!this.#handshake) throw new Error('The diagnostic host is unavailable. Restart it from Settings.');
    await this.#handshake;
    return this.#request(method, params, id, 120000);
  }

  #request(method, params, id, timeout) {
    return new Promise((resolve, reject) => {
      if (!this.#child || this.#pending.has(id)) {
        reject(new Error('The diagnostic host is unavailable or the request ID is already in use.'));
        return;
      }
      const timer = setTimeout(() => {
        this.cancel(id);
        this.#pending.delete(id);
        reject(new Error('The host request timed out.'));
      }, timeout);
      this.#pending.set(id, { resolve, reject, timer });
      this.#child.stdin.write(JSON.stringify({ jsonrpc: '2.0', id, method, params }) + '\n', error => {
        if (error) this.#child?.kill();
      });
    });
  }

  cancel(id) {
    if (this.#pending.has(id))
      this.#child?.stdin.write(JSON.stringify({ jsonrpc: '2.0', method: '$/cancelRequest', params: { id } }) + '\n');
  }

  async stop() {
    const child = this.#child;
    this.#requestedStop = child;
    await stopChild(child);
    this.#requestedStop = undefined;
  }
}

class LoopbackSimulator {
  #child;
  #ready;

  constructor(resolveFile, notify) {
    this.resolveFile = resolveFile;
    this.notify = notify;
  }

  start(scenario) {
    if (this.#ready) return this.#ready;
    const child = childProcess(this.resolveFile(), ['0', '0', scenario]);
    this.#child = child;
    this.#ready = new Promise((resolve, reject) => {
      const timer = setTimeout(() => child.kill(), 10000);
      const exited = () => {
        clearTimeout(timer);
        if (this.#child === child) {
          this.#child = undefined;
          this.#ready = undefined;
          this.notify({ method: 'simulator.stopped', params: {} });
        }
        reject(new Error('The loopback simulator stopped or could not start.'));
      };
      child.once('error', exited);
      child.once('exit', exited);
      consumeLines(child.stdout, line => {
        const match = /^SIMULATOR (\d{1,5}) (\d{1,5}) /.exec(line);
        if (!match) return;
        clearTimeout(timer);
        resolve({ tcpPort: Number(match[1]), udpPort: Number(match[2]), scenario });
      }, () => child.kill(), 4096);
    });
    return this.#ready;
  }

  async stop() {
    await stopChild(this.#child);
  }
}

module.exports = { RpcHost, LoopbackSimulator, MAX_FRAME };
