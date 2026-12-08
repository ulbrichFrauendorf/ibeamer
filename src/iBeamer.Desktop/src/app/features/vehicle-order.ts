import { Component, inject, signal } from '@angular/core';
import { IButton, ICard, IMessage, ITag, NoContentComponent, PageHeaderActionsDirective, PageLayoutComponent } from 'invensys-ng';
import { Feature, Integration, VehicleOrder } from '../core/contracts';
import { Workspace } from '../core/workspace';

@Component({
  imports: [IButton, ICard, IMessage, ITag, NoContentComponent, PageHeaderActionsDirective, PageLayoutComponent],
  template: `
    <i-page-layout headerText="Vehicle order">
      <div iPageHeaderActions>
        <i-button icon="pi pi-download" [disabled]="!work.connected() || !!work.busy()" (clicked)="read()">Read vehicle configuration</i-button>
      </div>
      <div class="page-flow">
        @if (work.status().vehicle; as vehicle) {
          <i-card title="Vehicle identification">
            <i-tag [value]="vehicle.mode === 'simulator' ? 'Simulated configuration' : 'Live vehicle'" [severity]="vehicle.mode === 'simulator' ? 'warning' : 'info'" />
            <dl><dt>VIN</dt><dd class="mono">{{ vehicle.vin }}</dd><dt>Model</dt><dd>{{ vehicle.model ?? 'Unavailable' }}</dd></dl>
          </i-card>
        }
        @if (order(); as result) {
          <div class="panel-grid">
          <i-card title="Factory equipment">
            @if (result.value; as value) {
              <dl>
                <dt>Chassis</dt><dd>{{ value.chassis }}</dd><dt>Type code</dt><dd>{{ value.typeCode }}</dd>
                <dt>Production date</dt><dd>{{ value.productionDate }}</dd><dt>Paint</dt><dd>{{ value.paint ?? 'Unavailable' }}</dd>
                <dt>Upholstery</dt><dd>{{ value.upholstery ?? 'Unavailable' }}</dd>
                <dt>Equipment codes</dt><dd>{{ value.equipment.join(', ') }}</dd>
              </dl>
            } @else { <i-message severity="info">{{ result.limitation }}</i-message> }
          </i-card>
          <i-card title="Software integration levels">
            @if (levels()?.value; as value) {
              <dl>
                <dt>Factory</dt><dd>{{ value.factory ?? 'Unavailable' }}</dd><dt>Current</dt><dd>{{ value.current ?? 'Unavailable' }}</dd>
                <dt>Last</dt><dd>{{ value.last ?? 'Unavailable' }}</dd>
              </dl>
            } @else { <i-message severity="info">{{ levels()?.limitation ?? 'Unavailable' }}</i-message> }
          </i-card>
          </div>
        } @else { <i-no-content message="Read vehicle configuration to see factory equipment and software integration levels." /> }
      </div>
    </i-page-layout>
  `,
})
export class VehicleOrderPage {
  readonly work = inject(Workspace);
  readonly order = signal<Feature<VehicleOrder> | null>(null);
  readonly levels = signal<Feature<Integration> | null>(null);
  read() {
    void this.work.perform('Reading vehicle configuration', async () => {
      this.order.set(await this.work.call('vehicle.readOrder', {}));
      this.levels.set(await this.work.call('vehicle.readIntegrationLevel', {}));
    });
  }
}
