import { Component, inject } from '@angular/core';
import { IButton, IMessage, IProgressSpinner } from 'invensys-ng';
import { Workspace } from '../core/workspace';

@Component({
  selector: 'app-activity',
  imports: [IButton, IMessage, IProgressSpinner],
  template: `
    @if (work.error(); as error) {
      <i-message severity="danger">{{ error }}</i-message>
    }
    @if (work.busy(); as label) {
      <div class="row activity" role="status">
        <i-progress-spinner size="small" [ariaLabel]="label" />
        <span>{{ label }} @if (work.progress(); as progress) { · {{ progress.completed }} of {{ progress.total }} · {{ progress.target.name }} }</span>
        <i-button size="small" severity="secondary" [text]="true" (clicked)="work.cancel()">Cancel</i-button>
      </div>
    }
  `,
})
export class Activity {
  readonly work = inject(Workspace);
}
