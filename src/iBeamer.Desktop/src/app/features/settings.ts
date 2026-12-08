import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { FileUploadOptions, GridData, IButton, ICard, IFileUpload, IInputText, IMessage, ISelect, ITable, ITag,
  PageLayoutComponent } from 'invensys-ng';
import { Adapter, Coverage, DefinitionKey, Settings } from '../core/contracts';
import { Workspace } from '../core/workspace';

@Component({
  imports: [FormsModule, IButton, ICard, IFileUpload, IInputText, IMessage, ISelect, ITable, ITag, PageLayoutComponent],
  template: `
    <i-page-layout headerText="Settings">
      <div class="page-flow">
        <div class="panel-grid">
          <i-card title="Appearance and connection">
            <div class="stack">
              <div class="row">
                <i-select label="Theme" optionLabel="label" [options]="themes" [filter]="false"
                  [ngModel]="selectedTheme()" (ngModelChange)="work.setTheme($event.value)" />
                <i-input-text label="UI scale (%)" type="number" [ngModel]="scale()" (ngModelChange)="scale.set($event)" />
                <i-select label="Default Ethernet adapter" optionLabel="label" [options]="options()" [showClear]="true"
                  [ngModel]="selected()" (ngModelChange)="adapter.set($event?.id ?? null)" />
              </div>
              <div class="row">
                <i-input-text label="Initial response (ms)" type="number" [ngModel]="p2()" (ngModelChange)="p2.set($event)" />
                <i-input-text label="Extended response (ms)" type="number" [ngModel]="p2Extended()" (ngModelChange)="p2Extended.set($event)" />
              </div>
              <p class="meta">Updated diagnostic timings apply to the next connection. An interrupted clear request is never automatically retried.</p>
              <div class="row">
                <i-button [disabled]="!!work.busy() || !work.version()" (clicked)="save()">Save settings</i-button>
                <i-button severity="secondary" [disabled]="!!work.busy()" (clicked)="load()">Refresh settings</i-button>
              </div>
            </div>
          </i-card>
          <i-card title="Local application">
            <dl>
              <dt>Version</dt><dd>{{ work.version()?.version ?? 'Host unavailable' }}</dd>
              <dt>Host protocol</dt><dd>{{ work.version()?.protocolVersion ?? 'Unavailable' }}</dd>
              <dt>Data directory</dt><dd class="mono">{{ work.version()?.storagePath ?? 'Unavailable' }}</dd>
            </dl>
            <p>Local databases store diagnostic history and definitions. Configure simulator scenarios on the Connection page.</p>
            <p>Runtime components include Electron, Angular, Invensys NG, SQLite, EF Core and Serilog. Project notices list third-party licenses and research sources.</p>
            <i-button severity="secondary" [disabled]="!!work.busy()" (clicked)="restart()">Restart diagnostic host</i-button>
          </i-card>
        </div>
        <i-card title="Coding definitions">
          <div class="stack">
            <p>Import a JSON definition with a matching CAFD, version, ECU variant and source. Use reference data you have permission to use.</p>
            <i-file-upload [files]="files()" [options]="uploadOptions" (filesChange)="readFile($event)"
              (validationError)="validation.set([$event.message])" dropLabel="Drop a coding definition" />
            @if (validation().length) {
              @for (issue of validation(); track $index) { <i-message severity="warning">{{ issue }}</i-message> }
            } @else if (checked()) { <i-tag value="Definition valid" severity="success" /> }
            <div class="row">
              <i-button [disabled]="!definition() || !!work.busy()" severity="secondary" (clicked)="validate()">Validate definition</i-button>
              <i-button [disabled]="!checked() || validation().length > 0 || !!work.busy()" (clicked)="importDefinition()">Import definition</i-button>
            </div>
            <i-table [grid]="grid()" [virtualScroll]="true" height="16rem" dataKey="id" />
            @if (nextDefinition()) {
              <i-button severity="secondary" [disabled]="!!work.busy()" (clicked)="loadMoreDefinitions()">Load more definitions</i-button>
            }
          </div>
        </i-card>
      </div>
    </i-page-layout>
  `,
})
export class SettingsPage {
  readonly work = inject(Workspace);
  readonly scale = signal<number | string>(100);
  readonly p2 = signal<number | string>(750);
  readonly p2Extended = signal<number | string>(5000);
  readonly adapter = signal<string | null>(null);
  readonly network = signal<Adapter[]>([]);
  readonly files = signal<File[]>([]);
  readonly definition = signal('');
  readonly checked = signal(false);
  readonly validation = signal<string[]>([]);
  readonly coverage = signal<Coverage[]>([]);
  readonly nextDefinition = signal<DefinitionKey | null>(null);
  readonly themes = [{ label: 'Light', value: 'light' as const }, { label: 'Dark', value: 'dark' as const }];
  readonly selectedTheme = computed(() => this.themes.find(theme => theme.value === this.work.theme()));
  readonly uploadOptions: FileUploadOptions = { multiple: false, fileTypes: ['.json'], maxFiles: 1, maxFileSize: 350000, maxTotalSize: 350000 };
  readonly options = computed(() => this.network().map(item => ({ ...item, label: `${item.name} · ${item.address}` })));
  readonly selected = computed(() => this.options().find(item => item.id === this.adapter()) ?? null);
  readonly grid = computed<GridData>(() => ({
    columns: [{ field: 'cafd', header: 'CAFD' }, { field: 'version', header: 'Version' }, { field: 'variant', header: 'Variant' },
      { field: 'mode', header: 'Mode' }, { field: 'parameterCount', header: 'Parameters' }, { field: 'source', header: 'Provenance' }],
    rows: this.coverage().map(item => ({ ...item, id: `${item.cafd}/${item.version}/${item.variant}/${item.mode}` })),
  }));

  constructor() {
    this.setFields(this.work.settings());
    if (this.work.version()) this.load();
  }

  load() {
    void this.work.perform('Loading local settings', async () => {
      this.setFields(await this.work.call('application.getSettings', {}));
      this.network.set(await this.work.call('connection.getAdapters', {}));
      await this.loadCoverage();
    });
  }

  loadMoreDefinitions() {
    const after = this.nextDefinition();
    if (after) void this.work.perform('Loading coding definitions', () => this.loadCoverage(after));
  }

  private async loadCoverage(after?: DefinitionKey) {
    const page = await this.work.call('catalogue.getCoverage', after ? { after } : {});
    this.coverage.set(after ? [...this.coverage(), ...page.items] : page.items);
    this.nextDefinition.set(page.next);
  }

  private setFields(value: Settings | null) {
    if (!value) return;
    this.scale.set(value.uiScalePercent);
    this.p2.set(value.p2Milliseconds);
    this.p2Extended.set(value.p2ExtendedMilliseconds);
    this.adapter.set(value.defaultAdapterId);
  }

  save() {
    void this.work.perform('Saving application settings', async () =>
      this.work.applySettings(await this.work.call('application.updateSettings', {
        uiScalePercent: Number(this.scale()), p2Milliseconds: Number(this.p2()),
        p2ExtendedMilliseconds: Number(this.p2Extended()), defaultAdapterId: this.adapter(),
      })));
  }

  restart() {
    void this.work.perform('Restarting diagnostic host', async () => {
      await this.work.applyRestart();
      this.setFields(this.work.settings());
      await this.loadCoverage();
    });
  }

  async readFile(files: File[]) {
    this.files.set(files.slice(-1));
    this.checked.set(false);
    this.validation.set([]);
    this.definition.set('');
    const file = files.at(-1);
    if (!file) return;
    if (file.size > 350000) {
      this.validation.set(['The definition file exceeds 350,000 bytes.']);
      return;
    }
    try {
      const text = await file.text();
      if (this.files()[0] === file) this.definition.set(text);
    } catch (error) { this.work.report(error); }
  }

  validate() {
    void this.work.perform('Validating coding definition', async () => {
      this.validation.set(await this.work.call('catalogue.validate', { json: this.definition() }));
      this.checked.set(true);
    });
  }

  importDefinition() {
    void this.work.perform('Importing coding definition', async () => {
      await this.work.call('catalogue.import', { json: this.definition() });
      await this.loadCoverage();
      this.files.set([]);
      this.definition.set('');
      this.checked.set(false);
    });
  }
}
