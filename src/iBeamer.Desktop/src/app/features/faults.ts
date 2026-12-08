import { Component, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { GridData, IButton, ICard, IDialog, IDialogActions, IInputText, IMessage, ISelect, ITable,
  ITag, NoContentComponent, PageHeaderActionsDirective, PageLayoutComponent } from 'invensys-ng';
import { ClearAudit, ClearPreparation, EcuScan, FaultDetails } from '../core/contracts';
import { hex, time, title, Workspace } from '../core/workspace';

interface Group { id: number; ecu: string; result: string; count: number; error: string; detail: FaultRow[]; canClearFaults: boolean }
interface FaultRow { id: string; address: number; code: string; description: string; status: string; flags: string[]; severity: string }
interface FilterOption { label: string; value: number }

@Component({
  imports: [FormsModule, IButton, ICard, IDialog, IDialogActions, IInputText, IMessage, ISelect, ITable, ITag, NoContentComponent, PageHeaderActionsDirective, PageLayoutComponent],
  template: `
    <i-page-layout headerText="Fault codes">
      <div iPageHeaderActions class="row">
        <i-button icon="pi pi-play" [disabled]="!work.connected() || !!work.busy()" (clicked)="work.scan()">Scan vehicle</i-button>
        @if (work.lastScan(); as scan) {
          <i-button severity="secondary" icon="pi pi-download" (clicked)="exportScan(scan.id)">Export scan</i-button>
        }
      </div>
      <div class="page-flow">
        @if (work.lastScan(); as scan) {
          <div class="row">
            <i-tag [value]="scan.vehicle.mode === 'simulator' ? 'Simulated scan' : 'Live scan'" [severity]="scan.vehicle.mode === 'simulator' ? 'warning' : 'info'" />
            <i-tag [value]="scan.complete ? 'Complete' : 'Partial'" [severity]="scan.complete ? 'success' : 'warning'" />
            <span class="meta">{{ time(scan.timestamp) }}</span>
          </div>
          <div class="row">
            <i-input-text label="Search codes and descriptions" [useFloatLabel]="false" [ngModel]="query()" (ngModelChange)="query.set($event)" />
            <i-select label="Fault status" optionLabel="label" [options]="filters" [ngModel]="filter()"
              (ngModelChange)="filter.set($event)" [filter]="false" />
            <i-select label="Control unit" optionLabel="label" [options]="ecuOptions()"
              [ngModel]="selectedEcu()" (ngModelChange)="address.set($event?.value ?? -1)" [filter]="false" />
            @if (work.status().vehicle?.mode === 'simulator') {
              <i-button severity="danger" [disabled]="!work.connected() || !!work.busy()"
                (clicked)="preview()">Clear supported fault memories</i-button>
            }
          </div>
          <i-table [grid]="grid()" height="28rem" dataKey="id" />
          @if (work.status().vehicle?.mode === 'live') {
            <i-message severity="info">Live fault-memory clearing and ECU-specific records require validation on the target vehicle.</i-message>
          }
        } @else {
          <i-no-content message="Run a diagnostic scan to see fault memory and ECU outcomes." />
        }
        @if (detail(); as current) {
          <i-card [title]="'Fault ' + current.code">
            <p>{{ current.details.limitation ?? title(current.details.outcome) }}</p>
            @if (current.details.rawHex) { <pre>{{ current.details.rawHex }}</pre> }
          </i-card>
        }
        @if (audit(); as result) {
          <i-card title="Fault-clear results">
            <div class="row">
              <i-tag [value]="result.completed ? 'Audit complete' : 'Outcome incomplete'" [severity]="result.completed ? 'success' : 'warning'" />
              <i-tag value="Simulated audit" severity="warning" />
              <span>{{ result.vehicle.vin }}</span>
              <span>{{ time(result.timestamp) }}</span>
            </div>
            <i-table [grid]="clearGrid()" [virtualScroll]="true" height="14rem" dataKey="id" />
          </i-card>
        }
      </div>
      <i-dialog header="Confirm fault-memory clear" width="36rem" [visible]="!!preparation()"
        (visibleChange)="closePreview($event)">
        @if (preparation(); as clear) {
          <i-message severity="warning">{{ clear.warning }}</i-message>
          <p>Vehicle <code>{{ clear.vin }}</code></p>
          <ul>@for (target of clear.targets; track target.address) { <li>{{ target.name }} · 0x{{ hex(target.address) }}</li> }</ul>
        }
        <i-dialog-actions slot="footer" submitLabel="Confirm clear" severity="danger"
          (cancelEvent)="closePreview(false)" (submitEvent)="confirm()" />
      </i-dialog>
    </i-page-layout>
  `,
})
export class Faults {
  readonly work = inject(Workspace);
  readonly hex = hex;
  readonly time = time;
  readonly title = title;
  readonly filters: FilterOption[] = [
    { label: 'All statuses', value: 0 }, { label: 'Active', value: 1 }, { label: 'Pending', value: 4 },
    { label: 'Confirmed', value: 8 }, { label: 'Previously failed', value: 32 }, { label: 'Warning requested', value: 128 },
    { label: 'Stored, currently inactive', value: -1 },
  ];
  readonly query = signal('');
  readonly filter = signal<FilterOption | null>(this.filters[0]!);
  readonly address = signal(-1);
  readonly preparation = signal<ClearPreparation | null>(null);
  readonly audit = signal<ClearAudit | null>(null);
  readonly detail = signal<{ code: string; details: FaultDetails } | null>(null);
  readonly ecuOptions = computed<FilterOption[]>(() => [
    { label: 'All control units', value: -1 }, ...(this.work.lastScan()?.results ?? []).map(row => ({ label: row.target.name, value: row.target.address })),
  ]);
  readonly selectedEcu = computed(() => this.ecuOptions().find(option => option.value === this.address()) ?? this.ecuOptions()[0]);
  readonly grid = computed<GridData<Group, FaultRow>>(() => ({
    columns: [{ field: 'ecu', header: 'Control unit' }, { field: 'result', header: 'Result' },
      { field: 'count', header: 'Matching faults', type: 'number' }, { field: 'error', header: 'Detail' }],
    rows: (this.work.lastScan()?.results ?? []).filter(row => this.address() < 0 || row.target.address === this.address())
      .map(row => this.group(row)),
    actions: [{ id: 'clear', icon: 'pi pi-eraser', label: 'Clear ECU', severity: 'danger',
      visible: row => this.work.status().vehicle?.mode === 'simulator' && row.canClearFaults,
      disabled: row => !this.work.connected() || !!this.work.busy() || row.result !== 'Available',
      handler: row => this.preview(row.id) }],
    details: {
      columns: [{ field: 'code', header: 'BMW code' }, { field: 'description', header: 'Description' },
        { field: 'status', header: 'Status byte' }, { field: 'flags', header: 'Flags', type: 'list' }, { field: 'severity', header: 'Severity' }],
      rows: row => row.detail,
      actions: [
        { id: 'snapshot', icon: 'pi pi-camera', label: 'Freeze-frame', disabled: () => !!this.work.busy() || !this.work.connected(),
          handler: row => this.readDetail(row, 'snapshot') },
        { id: 'extended', icon: 'pi pi-info-circle', label: 'Extended data', disabled: () => !!this.work.busy() || !this.work.connected(),
          handler: row => this.readDetail(row, 'extended') },
      ],
    },
  }));
  readonly clearGrid = computed<GridData>(() => ({
    columns: [{ field: 'ecu', header: 'ECU' }, { field: 'status', header: 'Outcome' },
      { field: 'cleared', header: 'Cleared' }, { field: 'remaining', header: 'Remaining' },
      { field: 'returning', header: 'Returning' }, { field: 'detail', header: 'Detail' }],
    rows: (this.audit()?.results ?? []).map(row => ({ ...row, id: row.target.address, ecu: row.target.name, status: title(row.status),
      cleared: row.cleared.join(', '), remaining: row.remaining.join(', '), returning: row.returning.join(', ') })),
  }));

  constructor() {
    const value = inject(ActivatedRoute).snapshot.queryParamMap.get('address');
    if (value !== null) this.address.set(Number(value));
    effect(() => {
      this.work.connectionGeneration();
      this.preparation.set(null);
      this.detail.set(null);
    });
  }

  private group(row: EcuScan): Group {
    const text = this.query().trim().toLowerCase();
    const mask = this.filter()?.value ?? 0;
    const detail = row.faults.filter(fault => (mask === 0 || (mask === -1 ? !(fault.status & 1) : !!(fault.status & mask))) &&
      `${fault.code} ${fault.description ?? ''}`.toLowerCase().includes(text)).map(fault => ({
      id: `${row.target.address}/${fault.code}`, address: row.target.address, code: fault.code,
      description: fault.description ?? 'Unknown code', severity: fault.severity ?? 'Unknown', status: '0x' + hex(fault.status),
      flags: fault.flags.map(title),
    }));
    return { id: row.target.address, ecu: row.target.name, result: title(row.outcome), count: detail.length,
      error: row.error ?? '', detail, canClearFaults: row.canClearFaults };
  }

  preview(address?: number) {
    void this.work.perform('Preparing fault-clear scope', async () => {
      const generation = this.work.connectionGeneration();
      const preview = await this.work.call('diagnostics.previewClear', address === undefined ? {} : { address });
      if (generation === this.work.connectionGeneration()) this.preparation.set(preview);
    });
  }

  closePreview(visible: boolean) {
    if (!visible) this.preparation.set(null);
  }

  confirm() {
    const clear = this.preparation();
    if (!clear) return;
    this.preparation.set(null);
    void this.work.perform('Clearing and re-reading fault memory', async () => {
      this.work.lastScan.set(null);
      this.detail.set(null);
      this.audit.set(null);
      const audit = await this.work.call('diagnostics.clear', { token: clear.token, confirmed: true });
      this.audit.set(audit);
      if (audit.afterScanId && this.work.connected()) await this.work.refreshScan();
    });
  }

  readDetail(row: FaultRow, kind: 'snapshot' | 'extended') {
    void this.work.perform('Reading fault details', async () => {
      const generation = this.work.connectionGeneration();
      const details = await this.work.call('diagnostics.readDetails', { address: row.address, code: row.code, kind, record: 1 });
      if (generation === this.work.connectionGeneration()) this.detail.set({ code: row.code, details });
    });
  }

  exportScan(id: string) {
    void this.work.perform('Exporting diagnostic scan', () => this.work.call('history.export', { id, format: 'json' }));
  }
}
