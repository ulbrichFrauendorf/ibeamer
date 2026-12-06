import { computed, DestroyRef, inject, Injectable, signal } from '@angular/core';
import { LayoutService } from 'invensys-ng';
import { interval, Observable } from 'rxjs';
import { Notification, Operations, Scan, ScanProgress, Settings, Simulator, Status, Version } from './contracts';

const disconnected: Status = { connected: false, vehicle: null, sessionId: '' };

@Injectable({ providedIn: 'root' })
export class Workspace {
  private readonly destroy = inject(DestroyRef);
  private readonly layout = inject(LayoutService);
  private readonly bridge = window.bmw;
  private runningId?: string;
  readonly version = signal<Version | null>(null);
  private readonly connectionStatus = signal<Status>(disconnected);
  readonly status = this.connectionStatus.asReadonly();
  private readonly generation = signal(0);
  readonly connectionGeneration = this.generation.asReadonly();
  readonly simulator = signal<Simulator | null>(null);
  readonly settings = signal<Settings | null>(null);
  readonly lastScan = signal<Scan | null>(null);
  readonly progress = signal<ScanProgress | null>(null);
  readonly error = signal('');
  readonly busy = signal('');
  readonly theme = signal<'light' | 'dark'>(document.body.classList.contains('dark') ? 'dark' : 'light');
  readonly connected = computed(() => this.status().connected);

  constructor() {
    const subscription = new Observable<Notification>(observer =>
      this.bridge?.subscribe(value => observer.next(value))).subscribe(value => {
      switch (value.method) {
        case 'connection.changed':
          this.setStatus(value.params);
          break;
        case 'diagnostics.progress':
          if (this.busy() && this.connected()) this.progress.set(value.params);
          break;
        case 'backend.failure':
          this.setStatus(disconnected);
          this.version.set(null);
          this.error.set('The diagnostic host stopped. Restart it from Settings.');
          break;
        case 'simulator.stopped':
          this.simulator.set(null);
          if (this.status().vehicle?.mode === 'simulator') this.setStatus(disconnected);
          break;
      }
    });
    this.destroy.onDestroy(() => subscription.unsubscribe());
    const health = interval(3500).subscribe(() => {
      if (this.version() && this.connected() && !this.busy())
        void this.refreshStatus().catch(error => this.report(error));
    });
    this.destroy.onDestroy(() => health.unsubscribe());
    void this.initialize();
  }

  private setStatus(status: Status): void {
    const previous = this.status();
    if (previous.connected !== status.connected || previous.sessionId !== status.sessionId) {
      this.generation.update(value => value + 1);
      this.lastScan.set(null);
      this.progress.set(null);
    }
    this.connectionStatus.set(status);
  }

  private async refreshStatus(): Promise<boolean> {
    const generation = this.connectionGeneration();
    const status = await this.call('connection.getStatus', {}, false);
    if (generation !== this.connectionGeneration()) return false;
    this.setStatus(status);
    return status.connected;
  }

  private async initialize() {
    try {
      this.version.set(await this.call('application.getVersion', {}));
      const settings = await this.call('application.getSettings', {});
      this.applySettings(settings);
    } catch (error) {
      this.report(error);
    }
  }

  async call<M extends keyof Operations>(method: M, params: Operations[M][0], trackCancellation = true): Promise<Operations[M][1]> {
    if (!this.bridge) throw new Error('Open this workspace in the Invensys BMW desktop application.');
    const id = crypto.randomUUID();
    if (trackCancellation && this.busy()) this.runningId = id;
    const reply = await this.bridge.invoke(id, method, params);
    if (!reply.ok) throw new Error(reply.error);
    return reply.result;
  }

  async perform<T>(label: string, work: () => Promise<T>): Promise<T | undefined> {
    if (this.busy()) return undefined;
    this.busy.set(label);
    this.error.set('');
    this.progress.set(null);
    try { return await work(); }
    catch (error) { this.report(error); return undefined; }
    finally {
      this.busy.set('');
      this.runningId = undefined;
    }
  }

  report(error: unknown): void {
    this.error.set(error instanceof Error ? error.message : 'The operation failed.');
  }

  cancel(): void {
    if (this.runningId) this.bridge?.cancel(this.runningId);
  }

  scan(): void {
    void this.perform('Reading fault memory', () => this.refreshScan());
  }

  async refreshScan(): Promise<void> {
    const generation = this.connectionGeneration();
    const scan = await this.call('diagnostics.readAll', {});
    if (generation === this.connectionGeneration() && await this.refreshStatus())
      this.lastScan.set(scan);
  }

  async applyRestart(): Promise<void> {
    this.setStatus(disconnected);
    this.version.set(await this.call('application.restartHost', {}));
    await this.refreshStatus();
    this.applySettings(await this.call('application.getSettings', {}));
  }

  applySettings(settings: Settings): void {
    this.settings.set(settings);
    localStorage.setItem('bmwUiScale', String(settings.uiScalePercent));
    document.documentElement.style.setProperty('--i-ui-scale', String(settings.uiScalePercent / 100));
  }

  setTheme(theme: 'light' | 'dark'): void {
    document.body.classList.remove('light', 'dark');
    document.body.classList.add(theme);
    localStorage.setItem('viewModeColorScheme', theme);
    this.layout.config.update(config => ({ ...config, colorScheme: theme }));
    this.theme.set(theme);
  }
}

export const hex = (value: number, width = 2) => value.toString(16).toUpperCase().padStart(width, '0');
export const time = (value: string) => new Date(value).toLocaleString();
export const title = (value: string) => value.replace(/([a-z])([A-Z])/g, '$1 $2').replace(/^./, first => first.toUpperCase());
