import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IButton, ICard, IInputText, IMessage, ISelect, IStep, IStepper, ITable, ITag,
  PageHeaderActionsDirective, PageLayoutComponent, GridData, NoContentComponent } from 'invensys-ng';
import { ConnectRequest, Adapter, Discovery, Mode } from '../core/contracts';
import { hex, Workspace } from '../core/workspace';

@Component({
  imports: [FormsModule, IButton, ICard, IInputText, IMessage, ISelect, IStep, IStepper, ITable, ITag, PageHeaderActionsDirective, PageLayoutComponent, NoContentComponent],
  template: `
    <i-page-layout headerText="Vehicle connection">
      <div iPageHeaderActions class="row">
        @if (work.connected()) {
          <i-button severity="secondary" icon="pi pi-sign-out" [disabled]="!!work.busy()" (clicked)="disconnect()">Disconnect</i-button>
        }
      </div>
      <div class="page-flow">
        <i-stepper ariaLabel="Connection setup" [activeIndex]="step()" (activeIndexChange)="step.set($event)">
          <i-step label="Select connection" [completed]="step() > 0">
            <div class="stack">
              <div class="row">
                <i-select label="Connection mode" optionLabel="label" [options]="modes"
                  [ngModel]="modeOption()" (ngModelChange)="selectMode($event)" [filter]="false" [disabled]="!!work.busy() || work.connected()" />
                @if (mode() === 'simulator') {
                  <i-select label="Simulator scenario" optionLabel="label" [options]="scenarios"
                    [ngModel]="scenario()" (ngModelChange)="scenario.set($event)" [filter]="false" [disabled]="!!work.simulator() || !!work.busy()" />
                  @if (work.simulator()) {
                    <i-button severity="secondary" (clicked)="stop()">Stop simulator</i-button>
                  }
                } @else {
                  <i-select label="Ethernet interface" optionLabel="label" [options]="adapterOptions()"
                    [ngModel]="adapter()" (ngModelChange)="adapter.set($event)" [disabled]="work.connected()" />
                  <i-select label="BMW platform" optionLabel="label" [options]="platforms"
                    [ngModel]="platform()" (ngModelChange)="platform.set($event)" [filter]="false" [disabled]="work.connected()" />
                  <i-button severity="secondary" (clicked)="loadAdapters()">Refresh adapters</i-button>
                }
              </div>
              @if (mode() === 'simulator') {
                <i-message severity="info">The simulator uses loopback TCP and UDP. All vehicle data in this mode is synthetic.</i-message>
              } @else {
                <i-message severity="info">Plug in the ENET cable and select the wired IPv4 adapter. If discovery returns no gateway, check the link and enter the gateway IPv4 address manually.</i-message>
              }
              <div class="row">
                <i-button icon="pi pi-search" [disabled]="!!work.busy() || work.connected() || (mode() === 'live' && !adapter())"
                  (clicked)="discover()">Discover vehicles</i-button>
                @if (mode() === 'live') {
                  <i-button severity="secondary" [disabled]="!adapter() || work.connected()" (clicked)="step.set(1)">Enter IP manually</i-button>
                }
              </div>
            </div>
          </i-step>
          <i-step label="Connect and identify" [disabled]="step() === 0 && !discovered().length && !work.connected()">
            <div class="stack">
              @if (discovered().length) {
                <i-table [grid]="grid()" [virtualScroll]="true" height="12rem" dataKey="id" />
              } @else if (!work.connected()) {
                <i-no-content message="Discovery returned no supported gateway." />
              }
              @if (mode() === 'live' && !work.connected()) {
                <div class="row">
                  <i-input-text label="Gateway IPv4 address" [ngModel]="ip()" (ngModelChange)="ip.set($event)" />
                  <i-input-text label="Expected VIN (optional)" [ngModel]="vin()" (ngModelChange)="vin.set($event)" />
                  <i-button [disabled]="!adapter() || !ip() || !!work.busy()" (clicked)="connectManual()">Connect manually</i-button>
                </div>
              }
            </div>
          </i-step>
        </i-stepper>
        @if (work.status().vehicle; as vehicle) {
          <i-card title="Vehicle identification">
            <div class="row">
              <i-tag [value]="work.connected() ? 'Connected' : 'Disconnected'" [severity]="work.connected() ? 'success' : 'warning'" />
              <i-tag [value]="vehicle.mode === 'simulator' ? 'Simulated vehicle' : 'Live vehicle'" [severity]="vehicle.mode === 'simulator' ? 'warning' : 'info'" />
            </div>
            <dl>
              <dt>VIN</dt><dd class="mono">{{ vehicle.vin }}</dd>
              <dt>Model</dt><dd>{{ vehicle.model ?? 'Unavailable' }}</dd>
              <dt>Chassis</dt><dd>{{ vehicle.chassis ?? 'Unavailable' }}</dd>
              @if (vehicle.selectedPlatform) { <dt>Selected platform</dt><dd>{{ vehicle.selectedPlatform }}</dd> }
              <dt>Gateway</dt><dd class="mono">{{ vehicle.address }} · 0x{{ hex(vehicle.gateway) }}</dd>
              <dt>Protocol</dt><dd>{{ vehicle.protocol }}</dd>
            </dl>
          </i-card>
        }
      </div>
    </i-page-layout>
  `,
})
export class Connection {
  readonly work = inject(Workspace);
  readonly hex = hex;
  readonly step = signal(0);
  readonly modes: { label: string; mode: Mode }[] = [
    { label: 'Loopback simulator', mode: 'simulator' }, { label: 'Live BMW ENET', mode: 'live' },
  ];
  readonly modeOption = signal(this.modes[0]!);
  readonly mode = computed(() => this.modeOption().mode);
  readonly scenarios = [
    { label: 'Multiple faults', value: 'Faults' }, { label: 'Healthy vehicle', value: 'Healthy' },
    { label: 'Returning fault', value: 'Faults, ReturningFaults' }, { label: 'ECU timeout', value: 'Faults, Partial' },
    { label: 'Unsupported DTC service', value: 'Faults, Unsupported' }, { label: 'Fragmentation and pending', value: 'Faults, Fragmented, Pending' },
    { label: 'Delayed response', value: 'Faults, Delayed' }, { label: 'Clear disconnect', value: 'Faults, DisconnectOnClear' },
    { label: 'Unsafe conditions', value: 'Faults, Unsafe' }, { label: 'Coding version mismatch', value: 'Faults, VersionMismatch' },
    { label: 'Missing definition', value: 'Faults, MissingDefinition' }, { label: 'Malformed coding', value: 'Faults, MalformedCoding' },
    { label: 'Disconnected module', value: 'Faults, DisconnectedModule' },
    { label: 'Missing temperature readings', value: 'Faults, TemperatureGaps' },
  ];
  readonly scenario = signal(this.scenarios[0]!);
  readonly adapters = signal<Adapter[]>([]);
  readonly platforms = [{ label: 'Gateway detection' }, { label: 'BMW F30', value: 'F30' as const }];
  readonly platform = signal(this.platforms[0]!);
  readonly adapterOptions = computed(() => this.adapters().map(item => ({ ...item, label: `${item.name} · ${item.address}` })));
  readonly adapter = signal<(Adapter & { label: string }) | null>(null);
  readonly discovered = signal<Discovery[]>([]);
  readonly ip = signal('');
  readonly vin = signal('');
  readonly grid = computed<GridData<Discovery & { id: string }>>(() => ({
    columns: [{ field: 'vin', header: 'VIN' }, { field: 'address', header: 'Gateway IP' }, { field: 'mode', header: 'Source' }],
    rows: this.discovered().map(row => ({ ...row, id: `${row.address}/${row.vin}` })),
    actions: [{ id: 'connect', label: 'Connect', icon: 'pi pi-link', tooltip: row => `Connect to ${row.address}`,
      disabled: () => this.work.connected() || !!this.work.busy(),
      handler: row => this.connect({ mode: row.mode, address: row.address, expectedVin: row.vin,
        ...(row.mode === 'live' ? { adapterId: row.adapterId, platform: this.platform()?.value } : { port: this.work.simulator()?.tcpPort }) }) }],
  }));

  constructor() {
    if (this.work.connected()) {
      this.step.set(1);
      if (this.work.status().vehicle?.mode === 'live') this.modeOption.set(this.modes[1]!);
    }
  }

  selectMode(option: { label: string; mode: Mode } | null) {
    if (!option) return;
    this.modeOption.set(option);
    this.discovered.set([]);
    this.step.set(0);
    if (option.mode === 'live') this.loadAdapters();
  }

  loadAdapters() {
    void this.work.perform('Loading Ethernet interfaces', async () => {
      this.adapters.set(await this.work.call('connection.getAdapters', {}));
      const previous = this.adapter()?.id ?? this.work.settings()?.defaultAdapterId;
      this.adapter.set(this.adapterOptions().find(item => item.id === previous) ?? this.adapterOptions()[0] ?? null);
    });
  }

  discover() {
    void this.work.perform('Discovering gateways', async () => {
      const mode = this.mode();
      if (mode === 'simulator' && !this.work.simulator())
        this.work.simulator.set(await this.work.call('simulator.start', { scenario: this.scenario().value }));
      const options = mode === 'simulator' ? { port: this.work.simulator()?.udpPort } : { adapterId: this.adapter()?.id };
      this.discovered.set(await this.work.call('connection.discover', { mode, ...options }));
      this.step.set(1);
    });
  }

  connectManual() {
    this.connect({ mode: 'live', address: this.ip().trim(), adapterId: this.adapter()?.id,
      expectedVin: this.vin().trim().toUpperCase() || undefined, platform: this.platform()?.value });
  }

  connect(request: ConnectRequest) {
    void this.work.perform('Identifying vehicle', async () => {
      await this.work.call('connection.connect', request);
      this.step.set(1);
    });
  }

  disconnect() {
    void this.work.perform('Disconnecting', () => this.work.call('connection.disconnect', {}));
  }

  stop() {
    void this.work.perform('Stopping simulator', async () => {
      if (this.work.status().vehicle?.mode === 'simulator') await this.work.call('connection.disconnect', {});
      await this.work.call('simulator.stop', {});
      this.discovered.set([]);
      this.step.set(0);
    });
  }
}
