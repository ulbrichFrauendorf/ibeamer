import { Component, computed, inject } from '@angular/core';
import { GridData, IButton, ICard, ICardButton, IChart, IChartData, ITable, ITag, NoContentComponent,
  PageHeaderActionsDirective, PageLayoutComponent } from 'invensys-ng';
import { time, Workspace } from '../core/workspace';

interface RecentFault { id: string; ecu: string; code: string; description: string; status: string }

@Component({
  imports: [IButton, ICard, ICardButton, IChart, ITable, ITag, NoContentComponent, PageHeaderActionsDirective, PageLayoutComponent],
  template: `
    <i-page-layout headerText="Diagnostic dashboard">
      <div iPageHeaderActions>
        <i-button icon="pi pi-play" [disabled]="!work.connected() || !!work.busy()" (clicked)="work.scan()">Scan vehicle</i-button>
      </div>
      <div class="page-flow">
        <i-card title="Vehicle">
          @if (work.status().vehicle; as vehicle) {
            <div class="row">
              <h2>{{ vehicle.model ?? 'Model unavailable' }}</h2>
              <i-tag [value]="vehicle.mode === 'simulator' ? 'Simulated data' : 'Live vehicle'" [severity]="vehicle.mode === 'simulator' ? 'warning' : 'info'" />
            </div>
            <dl>
              <dt>VIN</dt><dd class="mono">{{ vehicle.vin }}</dd>
              <dt>Chassis</dt><dd>{{ vehicle.chassis ?? 'Unavailable' }}</dd>
              <dt>Connection</dt><dd>{{ work.connected() ? vehicle.protocol : 'Disconnected' }}</dd>
              <dt>Ignition</dt><dd>{{ vehicle.ignitionOn === null ? 'Unavailable' : vehicle.ignitionOn ? 'On' : 'Off' }}</dd>
              <dt>Supply voltage</dt><dd>{{ vehicle.voltage === null ? 'Unavailable' : vehicle.voltage + ' V' }}</dd>
            </dl>
          } @else {
            <i-no-content message="Connect to a BMW through ENET or start the loopback simulator." />
          }
        </i-card>
        <div class="card-grid">
          <i-card-button title="Connection" description="Discover or connect manually" icon="pi pi-link" routerLink="/connection" />
          <i-card-button title="Temperatures" description="Engine, gearbox and other ECU readings" icon="pi pi-gauge" routerLink="/temperatures" />
          <i-card-button title="Fault codes" description="Review fault memory and status flags" icon="pi pi-exclamation-circle" routerLink="/faults" />
          <i-card-button title="Coding explorer" description="Browse read-only configuration" icon="pi pi-sitemap" routerLink="/coding" />
          <i-card-button title="Scan history" description="Review or export local reports" icon="pi pi-history" routerLink="/history" />
        </div>
        @if (work.lastScan(); as scan) {
          <div class="row">
            <span class="meta">Last scan {{ time(scan.timestamp) }}</span>
            <i-tag [value]="scan.complete ? 'Complete scan' : 'Partial scan'" [severity]="scan.complete ? 'success' : 'warning'" />
          </div>
          <div class="card-grid">
            <i-card title="ECUs attempted"><span class="metric">{{ scan.results.length }}</span></i-card>
            <i-card title="Responsive ECUs"><span class="metric">{{ metrics().responsive }}</span></i-card>
            <i-card title="Unavailable ECUs"><span class="metric">{{ scan.results.length - metrics().responsive }}</span></i-card>
            <i-card title="Active faults"><span class="metric">{{ metrics().active }}</span></i-card>
            <i-card title="Pending faults"><span class="metric">{{ metrics().pending }}</span></i-card>
            <i-card title="Confirmed faults"><span class="metric">{{ metrics().confirmed }}</span></i-card>
          </div>
          <div class="panel-grid">
            <i-card title="Fault distribution">
              <i-chart [charts]="charts()" height="18rem" />
            </i-card>
            <i-card title="Recent faults">
              <i-table [grid]="grid()" [virtualScroll]="true" height="18rem" dataKey="id" />
            </i-card>
          </div>
        }
      </div>
    </i-page-layout>
  `,
})
export class Dashboard {
  readonly work = inject(Workspace);
  readonly time = time;
  readonly metrics = computed(() => {
    const units = this.work.lastScan()?.results ?? [];
    const faults = units.flatMap(unit => unit.faults);
    return { responsive: units.filter(unit => unit.outcome === 'available').length,
      active: faults.filter(fault => fault.status & 1).length,
      pending: faults.filter(fault => fault.status & 4).length, confirmed: faults.filter(fault => fault.status & 8).length };
  });
  readonly charts = computed<IChartData[]>(() => {
    const units = this.work.lastScan()?.results.filter(unit => unit.outcome === 'available') ?? [];
    return [{ chartType: 'bar', labels: units.map(unit => unit.target.name),
      dataSets: [{ label: 'Faults', data: units.map(unit => unit.faults.length), backgroundColors: ['--color-primary'] }] }];
  });
  readonly grid = computed<GridData<RecentFault>>(() => ({
    columns: [{ field: 'ecu', header: 'ECU' }, { field: 'code', header: 'Code' },
      { field: 'description', header: 'Description' }, { field: 'status', header: 'Status' }],
    rows: (this.work.lastScan()?.results ?? []).flatMap(unit => unit.faults.map(fault => ({
      id: `${unit.target.address}/${fault.code}`, ecu: unit.target.name, code: fault.code,
      description: fault.description ?? 'Unknown', status: fault.status & 1 ? 'Active' : 'Stored',
    }))),
  }));
}
