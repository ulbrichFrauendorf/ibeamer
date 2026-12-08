import { Component, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { GridData, IButton, ICard, IMessage, ITable, NoContentComponent, PageHeaderActionsDirective, PageLayoutComponent, PageRightSidebarDirective } from 'invensys-ng';
import { Capabilities, Ecu } from '../core/contracts';
import { hex, title, Workspace } from '../core/workspace';

@Component({
  imports: [IButton, ICard, IMessage, ITable, NoContentComponent, PageHeaderActionsDirective, PageLayoutComponent, PageRightSidebarDirective],
  template: `
    <i-page-layout headerText="Control units">
      <div iPageHeaderActions>
        <i-button icon="pi pi-search" [disabled]="!work.connected() || !!work.busy()" (clicked)="scan()">Identify control units</i-button>
      </div>
      @if (selected(); as selection) {
        <section iPageRightSidebar label="ECU capabilities" class="sidebar-content">
          <h2>{{ selection.ecu.target.name }}</h2>
          <p>{{ selection.ecu.target.description }}</p>
          <dl>
            <dt>Read faults</dt><dd>{{ selection.capabilities.readFaults ? 'Available to request' : 'Unsupported' }}</dd>
            <dt>Fault records</dt><dd>{{ selection.capabilities.readDetails ? 'Available' : 'Unsupported' }}</dd>
            <dt>Clear group</dt><dd>{{ selection.capabilities.clearFaults ? 'Supported with confirmation' : 'Unsupported' }}</dd>
            <dt>Coding</dt><dd>{{ selection.capabilities.readCoding ? 'Read-only' : 'Unsupported' }}</dd>
            <dt>Spare part</dt><dd class="mono">{{ selection.ecu.sparePart ?? 'Unavailable' }}</dd>
            <dt>Serial number</dt><dd class="mono">{{ selection.ecu.serialNumber ?? 'Unavailable' }}</dd>
            <dt>Boot software</dt><dd class="mono">{{ selection.ecu.bootSoftware ?? 'Unavailable' }}</dd>
            <dt>Software version</dt><dd class="mono">{{ selection.ecu.softwareVersion ?? 'Unavailable' }}</dd>
          </dl>
          @if (selection.capabilities.limitation) { <i-message severity="info">{{ selection.capabilities.limitation }}</i-message> }
        </section>
      }
      <div class="page-flow">
        @if (work.status().vehicle?.mode === 'live') {
          <i-message severity="info">Live coverage is limited to the verified gateway candidate. Installed ECU inventory is unavailable.</i-message>
        }
        @if (units().length) {
          <i-card title="ECU identification">
            <i-table [grid]="grid()" [virtualScroll]="true" height="30rem" dataKey="id" />
          </i-card>
        } @else {
          <i-no-content message="Connect to a vehicle to identify control units." />
        }
      </div>
    </i-page-layout>
  `,
})
export class ControlUnits {
  readonly work = inject(Workspace);
  private readonly router = inject(Router);
  readonly units = signal<Ecu[]>([]);
  readonly selected = signal<{ ecu: Ecu; capabilities: Capabilities } | null>(null);
  readonly grid = computed<GridData<Ecu & { id: number }>>(() => ({
    columns: [{ field: 'target.name', header: 'ECU' }, { field: 'addressLabel', header: 'Address' },
      { field: 'state', header: 'Communication' }, { field: 'hardware', header: 'Hardware' },
      { field: 'software', header: 'Software' }, { field: 'cafd', header: 'CAFD' }, { field: 'faultCount', header: 'Faults' },
      { field: 'error', header: 'Detail' }],
    rows: this.units().map(row => ({ ...row, id: row.target.address, addressLabel: '0x' + hex(row.target.address),
      state: title(row.outcome), hardware: row.hardware ?? 'Unavailable', software: row.software ?? 'Unavailable',
      cafd: row.cafd ?? 'Unavailable', faultCount: this.work.lastScan()?.results.find(unit => unit.target.address === row.target.address)?.faults.length ?? '—' })),
    actions: [
      { id: 'capabilities', label: 'Capabilities', icon: 'pi pi-info-circle', handler: row => this.getCapabilities(row) },
      { id: 'faults', label: 'Faults', icon: 'pi pi-exclamation-circle', handler: row =>
        void this.router.navigate(['/faults'], { queryParams: { address: row.target.address } }) },
      { id: 'coding', label: 'Coding', icon: 'pi pi-sitemap', handler: row =>
        void this.router.navigate(['/coding'], { queryParams: { address: row.target.address } }) },
    ],
  }));
  constructor() {
    if (this.work.connected())
      void this.work.call('ecu.list', {}).then(value => this.units.set(value)).catch(error => this.work.report(error));
  }
  scan() {
    void this.work.perform('Identifying control units', async () => this.units.set(await this.work.call('ecu.scan', {})));
  }
  getCapabilities(ecu: Ecu) {
    void this.work.perform('Reading ECU capabilities', async () => this.selected.set({
      ecu, capabilities: await this.work.call('ecu.getCapabilities', { address: ecu.target.address }),
    }));
  }
}
