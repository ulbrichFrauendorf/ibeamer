import { Component, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { GridData, IButton, ICard, IDialog, IDialogActions, ITable, ITag, NoContentComponent, PageHeaderActionsDirective, PageLayoutComponent } from 'invensys-ng';
import { ClearAudit, HistoryCursor, HistorySummary, Scan } from '../core/contracts';
import { RecordDetails } from '../core/contracts';
import { time, title, Workspace } from '../core/workspace';

@Component({
  imports: [IButton, ICard, IDialog, IDialogActions, ITable, ITag, NoContentComponent, PageHeaderActionsDirective, PageLayoutComponent],
  template: `
    <i-page-layout headerText="Scan history">
      <div iPageHeaderActions>
        <i-button severity="secondary" icon="pi pi-refresh" [disabled]="!!work.busy()" (clicked)="refresh()">Refresh history</i-button>
      </div>
      <div class="page-flow">
        @if (entries().length) {
          <i-table [grid]="grid()" [virtualScroll]="true" height="24rem" dataKey="id" />
          @if (next()) {
            <i-button severity="secondary" [disabled]="!!work.busy()" (clicked)="loadOlder()">Load older records</i-button>
          }
        } @else { <i-no-content message="Diagnostic scans, clear audits and configuration snapshots are stored here." /> }
        @if (selected(); as record) {
          <i-card [title]="title(record.kind) + ' · ' + time(record.timestamp)">
            <div class="row">
              <i-tag [value]="record.vehicle.mode === 'simulator' ? 'Simulated' : 'Live'" [severity]="record.vehicle.mode === 'simulator' ? 'warning' : 'info'" />
              <i-tag [value]="recordState(record)" [severity]="record.complete ? 'success' : 'warning'" />
              <code>{{ record.vehicle.vin }}</code>
              @if (record.kind === 'scan') {
                <i-button severity="secondary" (clicked)="export(record.id, 'csv')">Export scan CSV</i-button>
              }
            </div>
            @if (record.kind === 'scan') {
              <i-table [grid]="scanGrid()" [virtualScroll]="true" height="16rem" dataKey="id" />
            } @else if (record.kind === 'clear') {
              <i-table [grid]="auditGrid()" [virtualScroll]="true" height="16rem" dataKey="id" />
            } @else {
              <pre>{{ summary() }}</pre>
            }
          </i-card>
        }
      </div>
      <i-dialog header="Delete local snapshot" width="30rem" [visible]="!!deletion()"
        (visibleChange)="close($event)">
        @if (deletion(); as entry) {
          <p>Delete the {{ title(entry.kind).toLowerCase() }} from {{ time(entry.timestamp) }} for <code>{{ entry.vin }}</code>?</p>
        }
        <i-dialog-actions slot="footer" submitLabel="Delete snapshot" severity="danger" (submitEvent)="delete()" (cancelEvent)="close(false)" />
      </i-dialog>
    </i-page-layout>
  `,
})
export class History {
  readonly work = inject(Workspace);
  private readonly router = inject(Router);
  readonly title = title;
  readonly time = time;
  readonly entries = signal<HistorySummary[]>([]);
  readonly next = signal<HistoryCursor | null>(null);
  readonly selected = signal<RecordDetails | null>(null);
  readonly deletion = signal<HistorySummary | null>(null);
  readonly summary = computed(() => JSON.stringify(this.selected()?.data, null, 2));

  readonly grid = computed<GridData<HistorySummary>>(() => {
    const history = this.entries();
    const rows = history.map((row, index) => {
      const previous = row.purpose === 'fullVehicle' && row.complete && row.targetSet ? history.slice(index + 1)
        .find(other => other.purpose === 'fullVehicle' && other.complete && other.vin === row.vin &&
          other.mode === row.mode && other.targetSet === row.targetSet) : undefined;
      const change = row.faultCount !== null && previous?.faultCount != null ? row.faultCount - previous.faultCount : null;
      const scoped = row.purpose && row.purpose !== 'unknown' && row.purpose !== 'fullVehicle';
      return { ...row, timeLabel: time(row.timestamp), category: row.purpose ? title(row.purpose) : title(row.kind),
        state: row.purpose === 'unknown' ? 'Scope unknown' : scoped ?
          (row.scopeComplete ? 'Scope complete' : 'Scope incomplete') : row.complete ? 'Complete' : 'Partial',
        faultChange: change === null ? '—' : change > 0 ? '+' + change : String(change) };
    });
    return {
      columns: [{ field: 'timeLabel', header: 'Recorded' }, { field: 'category', header: 'Record' }, { field: 'vin', header: 'VIN' },
        { field: 'mode', header: 'Source' }, { field: 'state', header: 'Completeness' },
        { field: 'faultCount', header: 'Faults' }, { field: 'faultChange', header: 'Change' }],
      rows,
      actions: [
        { id: 'open', label: 'Open record', icon: 'pi pi-folder-open', handler: row => this.open(row) },
        { id: 'export', label: 'Export JSON', icon: 'pi pi-download', handler: row => this.export(row.id, 'json') },
        { id: 'delete', label: 'Delete snapshot', icon: 'pi pi-trash', severity: 'danger',
          visible: row => row.kind !== 'clear', handler: row => this.deletion.set(row) },
      ],
    };
  });
  readonly scanGrid = computed<GridData>(() => ({
    columns: [{ field: 'name', header: 'ECU' }, { field: 'state', header: 'Result' }, { field: 'faults', header: 'BMW codes', type: 'list' },
      { field: 'error', header: 'Detail' }],
    rows: this.selected()?.kind === 'scan' ? (this.selected()?.data as Scan).results.map(row => ({
      id: row.target.address, name: row.target.name, state: title(row.outcome), faults: row.faults.map(fault => fault.code), error: row.error,
    })) : [],
  }));
  readonly auditGrid = computed<GridData>(() => ({
    columns: [{ field: 'name', header: 'ECU' }, { field: 'state', header: 'Result' }, { field: 'cleared', header: 'Cleared', type: 'list' },
      { field: 'remaining', header: 'Remaining', type: 'list' }, { field: 'returning', header: 'Returning', type: 'list' },
      { field: 'detail', header: 'Detail' }],
    rows: this.selected()?.kind === 'clear' ? (this.selected()?.data as ClearAudit).results.map(row => ({
      ...row, id: row.target.address, name: row.target.name, state: title(row.status),
    })) : [],
  }));

  constructor() {
    void this.load().catch(error => this.work.report(error));
  }
  refresh() {
    void this.work.perform('Loading scan history', () => this.load());
  }
  loadOlder() {
    const after = this.next();
    if (after) void this.work.perform('Loading older records', () => this.load(after));
  }
  private async load(after?: HistoryCursor) {
    const page = await this.work.call('history.list', after ? { after } : {}, !!after);
    this.entries.set(after ? [...this.entries(), ...page.items] : page.items);
    this.next.set(page.next);
  }
  recordState(record: RecordDetails): string {
    if (record.kind !== 'scan') return record.complete ? 'Complete' : 'Partial';
    const scan = record.data as Scan;
    if (!scan.purpose || scan.purpose === 'unknown') return 'Scope unknown';
    if (scan.purpose === 'fullVehicle') return scan.complete ? 'Complete' : 'Partial';
    return title(scan.purpose) + (scan.scopeComplete ? ' complete' : ' incomplete');
  }
  open(row: HistorySummary) {
    if (row.kind === 'coding') {
      void this.router.navigate(['/coding'], { queryParams: { snapshot: row.id } });
      return;
    }
    void this.work.perform('Opening history record', async () => this.selected.set(await this.work.call('history.get', { id: row.id })));
  }
  export(id: string, format: 'json' | 'csv') {
    void this.work.perform('Exporting history record', () => this.work.call('history.export', { id, format }));
  }
  close(visible: boolean) {
    if (!visible) this.deletion.set(null);
  }
  delete() {
    const entry = this.deletion();
    if (!entry) return;
    this.deletion.set(null);
    void this.work.perform('Deleting local snapshot', async () => {
      await this.work.call('history.delete', { id: entry.id });
      if (entry.id === this.selected()?.id) this.selected.set(null);
      this.entries.update(rows => rows.filter(row => row.id !== entry.id));
    });
  }
}
