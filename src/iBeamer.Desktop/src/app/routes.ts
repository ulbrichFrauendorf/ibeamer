import { Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
  { path: 'dashboard', title: 'Dashboard', loadComponent: () => import('./features/dashboard').then(m => m.Dashboard) },
  { path: 'temperatures', title: 'Temperatures', loadComponent: () => import('./features/temperatures').then(m => m.Temperatures) },
  { path: 'connection', title: 'Connection', loadComponent: () => import('./features/connection').then(m => m.Connection) },
  { path: 'faults', title: 'Fault codes', loadComponent: () => import('./features/faults').then(m => m.Faults) },
  { path: 'control-units', title: 'Control units', loadComponent: () => import('./features/control-units').then(m => m.ControlUnits) },
  { path: 'coding', title: 'Coding configuration', loadComponent: () => import('./features/coding').then(m => m.Coding) },
  { path: 'vehicle-order', title: 'Vehicle order', loadComponent: () => import('./features/vehicle-order').then(m => m.VehicleOrderPage) },
  { path: 'history', title: 'History', loadComponent: () => import('./features/history').then(m => m.History) },
  { path: 'settings', title: 'Settings', loadComponent: () => import('./features/settings').then(m => m.SettingsPage) },
  { path: '**', redirectTo: 'dashboard' },
];
