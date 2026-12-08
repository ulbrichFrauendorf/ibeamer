import { formatNumber } from '@angular/common';
import { Component, computed, DestroyRef, effect, inject, LOCALE_ID, signal, untracked } from '@angular/core';
import { GridData, IButton, ICard, IMessage, ITable, ITag, NoContentComponent,
  PageHeaderActionsDirective, PageLayoutComponent } from 'invensys-ng';
import { interval } from 'rxjs';
import { TemperatureSnapshot } from '../core/contracts';
import { time, title, Workspace } from '../core/workspace';

@Component({
  imports: [IButton, ICard, IMessage, ITable, ITag, NoContentComponent, PageHeaderActionsDirective, PageLayoutComponent],
  template: `
    <i-page-layout headerText="Component temperatures">
      <div iPageHeaderActions class="row">
        <i-button icon="pi pi-refresh" [disabled]="!work.connected() || !!work.busy()" (clicked)="refresh()">
          Refresh temperatures
        </i-button>
        <i-button severity="secondary" [disabled]="!work.connected() || !!work.busy()" (clicked)="toggleAutoRefresh()">
          {{ autoRefresh() ? 'Stop auto refresh' : 'Auto refresh every 5 seconds' }}
        </i-button>
      </div>
      <div class="page-flow">
        @if (snapshot(); as sample) {
          <div class="row">
            <i-tag [value]="sample.mode === 'simulator' ? 'Simulated temperatures' : 'Live vehicle'"
              [severity]="sample.mode === 'simulator' ? 'warning' : 'info'" />
            <span class="meta">Sampled at {{ time(sample.timestamp) }}</span>
            <span class="meta">{{ availableCount() }} of {{ sample.readings.length }} channels available</span>
          </div>
          @if (!work.connected()) {
            <i-message severity="warning">Connection lost. The table shows the last sample from this connection.</i-message>
          }
          @if (sample.coverageNote) { <i-message severity="info">{{ sample.coverageNote }}</i-message> }
          @if (sample.readings.length) {
            <div class="card-grid">
              @for (reading of featured(); track reading.id) {
                <i-card [title]="reading.name">
                  <span class="metric">{{ degrees(reading.celsius) }}</span>
                  <p class="meta">{{ reading.controlUnit }} · {{ title(reading.outcome) }}</p>
                </i-card>
              }
            </div>
            <i-card title="ECU temperature readings">
              <i-table [grid]="grid()" height="24rem" [virtualScroll]="true" dataKey="id" />
            </i-card>
          }
        } @else if (!work.connected()) {
          <i-no-content message="Connect through ENET or start the loopback simulator to see component temperatures." />
        } @else {
          <i-no-content message="Read temperatures from the connected vehicle." />
        }
      </div>
    </i-page-layout>
  `,
})
export class Temperatures {
  readonly work = inject(Workspace);
  private readonly locale = inject(LOCALE_ID);
  private readonly destroy = inject(DestroyRef);
  private readonly result = signal<TemperatureSnapshot | null>(null);
  readonly autoRefresh = signal(false);
  readonly time = time;
  readonly title = title;
  private readonly sessionId = computed(() => this.work.status().sessionId);
  readonly snapshot = computed(() => {
    const sample = this.result();
    return sample?.sessionId === this.sessionId() ? sample : null;
  });
  readonly availableCount = computed(() => this.snapshot()?.readings.filter(row => row.outcome === 'available').length ?? 0);
  readonly featured = computed(() => {
    const readings = this.snapshot()?.readings ?? [];
    return ['engine-coolant', 'engine-oil', 'gearbox-fluid']
      .flatMap(id => readings.filter(reading => reading.id === id));
  });
  readonly grid = computed<GridData>(() => ({
    columns: [{ field: 'name', header: 'Component' }, { field: 'controlUnit', header: 'Control unit' },
      { field: 'temperature', header: 'Temperature' }, { field: 'status', header: 'Status' },
      { field: 'detail', header: 'Detail' }],
    rows: (this.snapshot()?.readings ?? []).map(reading => ({
      ...reading, temperature: this.degrees(reading.celsius), status: title(reading.outcome),
    })),
  }));

  constructor() {
    effect(() => {
      const connected = this.work.connected();
      const session = this.sessionId();
      untracked(() => {
        this.autoRefresh.set(false);
        if (connected && this.result()?.sessionId !== session) this.refresh();
      });
    });
    effect(onCleanup => {
      if (!this.autoRefresh()) return;
      const timer = interval(5000).subscribe(() => this.refresh());
      onCleanup(() => timer.unsubscribe());
    });
  }

  degrees(value: number | null): string {
    return value === null ? '—' : formatNumber(value, this.locale, '1.0-1') + ' °C';
  }

  toggleAutoRefresh(): void {
    this.autoRefresh.update(enabled => !enabled);
    if (this.autoRefresh()) this.refresh();
  }

  refresh(): void {
    if (!this.work.connected() || this.work.busy()) return;
    void this.work.perform('Reading component temperatures', async () => {
      const sample = await this.work.call('vehicle.readTemperatures', {});
      if (!this.destroy.destroyed && sample.sessionId === this.sessionId())
        this.result.set(sample);
    });
  }
}
