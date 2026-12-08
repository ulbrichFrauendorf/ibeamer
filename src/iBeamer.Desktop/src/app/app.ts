import { Component, inject } from '@angular/core';
import { IButton, ITag, LayoutComponent, LayoutConfig, MenuModel } from 'invensys-ng';
import { Workspace } from './core/workspace';
import { Activity } from './shared/activity';

@Component({
  selector: 'app-root',
  imports: [LayoutComponent, IButton, ITag, Activity],
  template: `
    <i-layout [config]="config" [menuModel]="menu">
      <div topbarActions class="topbar-status">
        <app-activity />
        @if (work.connected() && work.status().vehicle?.mode === 'live') {
          <i-tag value="Live vehicle" severity="success" icon="pi pi-bolt" />
        } @else if (work.status().vehicle?.mode === 'simulator' || work.simulator()) {
          <i-tag value="Simulator" severity="warning" icon="pi pi-box" />
        } @else {
          <i-tag value="Offline" severity="secondary" icon="pi pi-link" />
        }
        <i-button severity="secondary" [text]="true" [icon]="work.theme() === 'light' ? 'pi pi-moon' : 'pi pi-sun'"
          [ariaLabel]="work.theme() === 'light' ? 'Switch to dark theme' : 'Switch to light theme'"
          (clicked)="work.setTheme(work.theme() === 'light' ? 'dark' : 'light')" />
      </div>
    </i-layout>
  `,
})
export class App {
  readonly work = inject(Workspace);
  readonly config: LayoutConfig = {
    websiteName: 'iBeamer', logoLight: './app-icon.png', logoDark: './app-icon.png', showThemeToggle: false,
  };
  readonly menu: MenuModel[] = [
    { label: 'Vehicle', items: [
      { label: 'Dashboard', routerLink: ['/dashboard'] },
      { label: 'Temperatures', routerLink: ['/temperatures'] },
      { label: 'Connection', routerLink: ['/connection'] },
      { label: 'Fault codes', routerLink: ['/faults'] },
      { label: 'Control units', routerLink: ['/control-units'] },
    ] },
    { label: 'Configuration', items: [
      { label: 'Vehicle order', routerLink: ['/vehicle-order'] },
      { label: 'Coding explorer', routerLink: ['/coding'] },
    ] },
    { label: 'Workspace', items: [
      { label: 'Scan history', routerLink: ['/history'] },
      { label: 'Settings', routerLink: ['/settings'] },
    ] },
  ];
}
