import { Component, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { GridData, IAccordion, IButton, ICard, IInputText, IMessage, ITable, ITabPanel, ITabs, ITag,
  ITreeNode, ITreeView, NoContentComponent, PageHeaderActionsDirective, PageLayoutComponent, PageLeftSidebarDirective } from 'invensys-ng';
import { CodingSnapshot, Comparison, Decode, Ecu, ExportFormat, HistoryCursor, HistorySummary, Parameter } from '../core/contracts';
import { hex, time, Workspace } from '../core/workspace';

@Component({
  imports: [FormsModule, IAccordion, IButton, ICard, IInputText, IMessage, ITable, ITabPanel, ITabs, ITag,
    ITreeView, NoContentComponent, PageHeaderActionsDirective, PageLayoutComponent, PageLeftSidebarDirective],
  template: `
    <i-page-layout headerText="Coding configuration">
      <aside iPageLeftSidebar label="Control units" class="sidebar-content">
        <i-tree-view [value]="tree()" [filter]="false" emptyMessage="Connect to list control units."
          (selectionChange)="select($event)" />
      </aside>
      <div iPageHeaderActions class="row">
        <i-button icon="pi pi-download" [disabled]="!work.connected() || address() === null || !!work.busy()"
          (clicked)="read()">Read coding</i-button>
        @if (snapshot()) {
          <i-button severity="secondary" (clicked)="export('raw')">Export raw</i-button>
          <i-button severity="secondary" (clicked)="export('json')">Export JSON</i-button>
          <i-button severity="secondary" [disabled]="decoded()?.outcome !== 'available'" (clicked)="export('csv')">Export CSV</i-button>
        }
      </div>
      <div class="page-flow">
        @if (limitation()) { <i-message severity="info">{{ limitation() }}</i-message> }
        @if (snapshot(); as value) {
          <i-card [title]="value.ecu.name + ' · ' + value.cafd">
            <div class="row">
              <i-tag [value]="value.vehicle.mode === 'simulator' ? 'Simulated snapshot' : 'Live snapshot'" [severity]="value.vehicle.mode === 'simulator' ? 'warning' : 'info'" />
              <i-tag value="Read only" severity="secondary" />
              @if (visibleResult()?.generation === null) { <i-tag value="Historical snapshot" severity="info" /> }
            </div>
            <dl>
              <dt>VIN</dt><dd>{{ value.vehicle.vin }}</dd>
              <dt>CAFD version</dt><dd>{{ value.version }}</dd><dt>ECU software</dt><dd>{{ value.software }}</dd>
              <dt>Recorded</dt><dd>{{ time(value.timestamp) }}</dd><dt>Definition</dt><dd>{{ decoded()?.source ?? 'Unavailable' }}</dd>
              <dt>Coverage</dt><dd>{{ decoded()?.parameters?.length ?? 0 }} parameters · {{ decoded()?.unmappedOffsets?.length ?? 0 }} unmapped bytes</dd>
            </dl>
          </i-card>
        }
        <i-tabs>
          <i-tab-panel header="Parameters">
            @if (snapshot() && decoded()?.outcome === 'available') {
              <div class="stack">
                <i-input-text label="Search parameters" [useFloatLabel]="false" [ngModel]="query()" (ngModelChange)="query.set($event)" />
                @for (group of groups(); track group.name) {
                  <i-accordion [header]="group.name" [expanded]="true">
                    <i-table [grid]="group.grid" [virtualScroll]="true" height="12rem" dataKey="id" />
                  </i-accordion>
                } @empty { <i-no-content message="No matching parameters." /> }
              </div>
            } @else { <i-no-content [message]="decoded()?.limitation ?? 'Read coding or open a saved snapshot.'" /> }
          </i-tab-panel>
          <i-tab-panel header="Raw data">
            @if (snapshot(); as value) {
              <p>{{ value.rawHex.length / 2 }} bytes</p>
              <pre>{{ rawLines() }}</pre>
            } @else { <i-no-content message="No raw coding data is loaded." /> }
          </i-tab-panel>
          <i-tab-panel header="Snapshots and comparison">
            <div class="stack">
              <i-table [grid]="historyGrid()" [virtualScroll]="true" height="18rem" dataKey="id" />
              @if (next()) {
                <i-button severity="secondary" [disabled]="!!work.busy()" (clicked)="loadOlder()">Load older snapshots</i-button>
              }
              @if (comparison(); as result) {
                @if (result.versionMismatch) { <i-message severity="warning">The ECU software or CAFD versions differ.</i-message> }
                <i-card title="Parameter differences">
                  @if (result.parameterLimitation) { <i-message severity="info">{{ result.parameterLimitation }}</i-message> }
                  @if (result.parameterOutcome === 'available') {
                    <i-table [grid]="parameterDifferences()" [virtualScroll]="true" height="14rem" dataKey="id" />
                  }
                </i-card>
                <i-card title="Raw byte differences">
                  @if (result.rawOutcome === 'available') {
                    <i-table [grid]="rawDifferences()" [virtualScroll]="true" height="14rem" dataKey="offset" />
                  } @else { <i-message severity="warning">Raw comparison unavailable because a snapshot is malformed.</i-message> }
                </i-card>
              }
            </div>
          </i-tab-panel>
        </i-tabs>
      </div>
    </i-page-layout>
  `,
})
export class Coding {
  readonly work = inject(Workspace);
  readonly time = time;
  readonly units = signal<Ecu[]>([]);
  readonly tree = computed<ITreeNode[]>(() => this.units().map(row => ({
    key: String(row.target.address), label: row.target.name + ' · 0x' + hex(row.target.address), icon: 'pi pi-microchip',
  })));
  readonly address = signal<number | null>(null);
  private readonly result = signal<{ snapshot: CodingSnapshot; decoded: Decode; generation: number | null } | null>(null);
  readonly visibleResult = computed(() => {
    const result = this.result();
    if (result?.generation === null) return result;
    return result && result.generation === this.work.connectionGeneration() &&
      result.snapshot.ecu.address === this.address() ? result : null;
  });
  readonly snapshot = computed(() => this.visibleResult()?.snapshot ?? null);
  readonly decoded = computed(() => this.visibleResult()?.decoded ?? null);
  readonly snapshots = signal<HistorySummary[]>([]);
  readonly next = signal<HistoryCursor | null>(null);
  private readonly compared = signal<{ id: string; value: Comparison } | null>(null);
  readonly comparison = computed(() => {
    const result = this.compared();
    return result?.id === this.snapshot()?.id ? result?.value ?? null : null;
  });
  readonly query = signal('');
  readonly limitation = signal('');
  readonly rawLines = computed(() => {
    const hexBytes = this.snapshot()?.rawHex.match(/.{1,2}/g) ?? [];
    const lines: string[] = [];
    for (let index = 0; index < hexBytes.length; index += 16)
      lines.push(hex(index, 4) + '  ' + hexBytes.slice(index, index + 16).join(' '));
    return lines.join('\n');
  });
  readonly groups = computed(() => {
    const groups = new Map<string, Parameter[]>();
    const query = this.query().trim().toLowerCase();
    for (const row of this.decoded()?.parameters ?? []) {
      if (![row.id, row.name, row.group, row.description].join(' ').toLowerCase().includes(query)) continue;
      const current = groups.get(row.group) ?? [];
      current.push(row);
      groups.set(row.group, current);
    }
    return Array.from(groups, ([name, rows]) => {
      const grid: GridData<Parameter> = {
        columns: [{ field: 'name', header: 'Setting' }, { field: 'id', header: 'Identifier' }, { field: 'value', header: 'Value' },
          { field: 'rawHex', header: 'Raw hex' }, { field: 'outcome', header: 'Decode status' }, { field: 'description', header: 'Description' }],
        rows,
      };
      return { name, grid };
    });
  });
  readonly historyGrid = computed<GridData<HistorySummary>>(() => ({
    columns: [{ field: 'timestamp', header: 'Recorded', type: 'date', format: 'yyyy-MM-dd HH:mm:ss' },
      { field: 'vin', header: 'VIN' }, { field: 'mode', header: 'Mode' }],
    rows: this.snapshots(),
    actions: [
      { id: 'open', label: 'Open snapshot', icon: 'pi pi-folder-open', handler: row => this.open(row.id) },
      { id: 'compare', label: 'Compare to current', icon: 'pi pi-arrow-right-arrow-left',
        disabled: row => !this.snapshot() || this.snapshot()?.id === row.id || !!this.work.busy(), handler: row => this.compare(row.id) },
    ],
  }));
  readonly parameterDifferences = computed<GridData>(() => ({
    columns: [{ field: 'id', header: 'Parameter' }, { field: 'before', header: 'Before' }, { field: 'after', header: 'After' }],
    rows: this.comparison()?.parameters ?? [],
  }));
  readonly rawDifferences = computed<GridData>(() => ({
    columns: [{ field: 'offset', header: 'Offset' }, { field: 'before', header: 'Before' }, { field: 'after', header: 'After' }],
    rows: this.comparison()?.bytes ?? [],
  }));

  constructor() {
    const query = inject(ActivatedRoute).snapshot.queryParamMap;
    const selected = query.get('address');
    const snapshot = query.get('snapshot');
    if (selected !== null) this.address.set(Number(selected));
    effect(() => {
      const generation = this.work.connectionGeneration();
      const connected = this.work.connected();
      this.units.set([]);
      this.limitation.set('');
      if (connected) void this.loadUnits(generation).catch(error => this.work.report(error));
    });
    void this.loadHistory().catch(error => this.work.report(error));
    if (snapshot) this.open(snapshot);
  }

  private async loadUnits(generation: number) {
    const units = await this.work.call('ecu.list', {}, false);
    if (generation !== this.work.connectionGeneration()) return;
    this.units.set(units);
    if (!units.some(row => row.target.address === this.address()))
      this.address.set(units.find(row => row.target.name.includes('FEM_BODY'))?.target.address ?? null);
  }

  select(value: ITreeNode | ITreeNode[]) {
    if (Array.isArray(value) || value.key === undefined || Number(value.key) === this.address()) return;
    this.address.set(Number(value.key));
    this.result.set(null);
    this.limitation.set('');
  }

  loadOlder() {
    const after = this.next();
    if (after) void this.work.perform('Loading older coding snapshots', () => this.loadHistory(after));
  }

  private async loadHistory(after?: HistoryCursor) {
    const page = await this.work.call('history.list', after ? { kind: 'coding', after } : { kind: 'coding' }, false);
    this.snapshots.set(after ? [...this.snapshots(), ...page.items] : page.items);
    this.next.set(page.next);
  }

  read() {
    const address = this.address();
    if (address === null) return;
    void this.work.perform('Reading ECU coding data', async () => {
      this.result.set(null);
      this.limitation.set('');
      const generation = this.work.connectionGeneration();
      const result = await this.work.call('coding.read', { address });
      if (generation !== this.work.connectionGeneration() || this.address() !== address) return;
      this.limitation.set(result.limitation ?? '');
      if (result.value) {
        await this.load(result.value, generation);
        await this.loadHistory();
      }
    });
  }

  private async load(value: CodingSnapshot, generation: number | null) {
    const decoded = await this.work.call('coding.decode', { id: value.id });
    if (generation !== null && (generation !== this.work.connectionGeneration() || value.ecu.address !== this.address())) return;
    this.result.set({ snapshot: value, decoded, generation });
    this.compared.set(null);
    this.limitation.set(decoded.limitation ?? '');
  }

  open(id: string) {
    void this.work.perform('Opening coding snapshot', async () => {
      const record = await this.work.call('history.get', { id });
      if (record.kind !== 'coding') throw new Error('Select a coding snapshot.');
      await this.load(record.data as CodingSnapshot, null);
    });
  }

  compare(before: string) {
    const after = this.snapshot()?.id;
    if (after)
      void this.work.perform('Comparing coding snapshots', async () =>
        this.compared.set({ id: after, value: await this.work.call('coding.compare', { before, after }) }));
  }

  export(format: ExportFormat) {
    const id = this.snapshot()?.id;
    if (id) void this.work.perform('Exporting coding snapshot', () => this.work.call('coding.export', { id, format }));
  }
}
