export type Mode = 'simulator' | 'live';
export type Outcome = 'available' | 'unsupported' | 'unavailable' | 'timedOut' | 'rejected' | 'invalid';
export interface Version { product: string; version: string; protocolVersion: number; storagePath: string }
export interface Settings { p2Milliseconds: number; p2ExtendedMilliseconds: number; defaultAdapterId: string | null; uiScalePercent: number }
export interface Adapter { id: string; name: string; address: string }
export interface DiscoveryRequest { mode: Mode; adapterId?: string; port?: number }
export interface ConnectRequest extends DiscoveryRequest { address: string; expectedVin?: string; platform?: 'F30' }
export interface Discovery { vin: string; address: string; mode: Mode; adapterId: string; gateway: number }
export interface Vehicle {
  vin: string; mode: Mode; chassis: string | null; model: string | null; protocol: string; gateway: number;
  address: string; ignitionOn: boolean | null; voltage: number | null; selectedPlatform: string | null;
}
export interface Status { connected: boolean; vehicle: Vehicle | null; sessionId: string }
export interface TemperatureReading {
  id: string; name: string; controlUnit: string; celsius: number | null; outcome: Outcome; detail: string | null;
}
export interface TemperatureSnapshot {
  sessionId: string; mode: Mode; timestamp: string; readings: TemperatureReading[]; coverageNote: string | null;
}
export interface Target { address: number; name: string; description: string }
export interface Ecu {
  target: Target; outcome: Outcome; vin: string | null; hardware: string | null;
  software: string | null; cafd: string | null; error: string | null; sparePart: string | null;
  serialNumber: string | null; bootSoftware: string | null; softwareVersion: string | null;
}
export interface Capabilities { readFaults: boolean; readDetails: boolean; clearFaults: boolean; readCoding: boolean; limitation: string | null }
export interface Fault { code: string; status: number; flags: string[]; description: string | null; severity: string | null; referenceVersion: string | null }
export interface EcuScan {
  target: Target; outcome: Outcome; availabilityMask: number | null; faults: Fault[]; error: string | null; canClearFaults: boolean;
}
export type ScanPurpose = 'unknown' | 'fullVehicle' | 'clearPreview' | 'clearRecheck' | 'clearVerification';
export interface Scan {
  id: string; timestamp: string; vehicle: Vehicle; complete: boolean; results: EcuScan[];
  purpose: ScanPurpose; requestedAddresses: number[] | null; scopeComplete: boolean;
}
export interface ScanProgress { completed: number; total: number; target: Target }
export interface FaultDetails { outcome: Outcome; rawHex: string | null; limitation: string | null }
export interface ClearPreparation { token: string; expires: string; beforeScanId: string; vin: string; targets: Target[]; warning: string }
export interface ClearResult {
  target: Target; status: 'cleared' | 'remaining' | 'returning' | 'rejected' | 'indeterminate' | 'notAttempted';
  cleared: string[]; remaining: string[]; returning: string[]; detail: string | null; immediateReadback: EcuScan | null;
}
export interface ClearAudit {
  id: string; timestamp: string; vehicle: Vehicle; beforeScanId: string;
  afterScanId: string | null; completed: boolean; results: ClearResult[]; recheckScanId: string | null;
}
export interface HistorySummary {
  id: string; kind: string; timestamp: string; vin: string; mode: Mode; complete: boolean; faultCount: number | null;
  purpose: ScanPurpose | null; targetSet: string | null; scopeComplete: boolean;
}
export interface HistoryCursor { id: string; timestamp: string }
export interface Page<T, C> { items: T[]; next: C | null }
export interface RecordDetails { id: string; kind: string; timestamp: string; vehicle: Vehicle; complete: boolean; faultCount: number | null; data: unknown }
export interface Feature<T> { outcome: Outcome; value: T | null; limitation: string | null }
export interface VehicleOrder { chassis: string; typeCode: string; productionDate: string; equipment: string[]; paint: string | null; upholstery: string | null }
export interface Integration { factory: string | null; current: string | null; last: string | null }
export interface CodingSnapshot { id: string; timestamp: string; vehicle: Vehicle; ecu: Target; variant: string; cafd: string; version: string; software: string; rawHex: string }
export interface Parameter { id: string; name: string; group: string; description: string | null; rawHex: string; value: string | null; outcome: Outcome }
export interface Decode { outcome: Outcome; source: string | null; limitation: string | null; parameters: Parameter[]; unmappedOffsets: number[] }
export interface ParameterDifference { id: string; before: string | null; after: string | null }
export interface ByteDifference { offset: number; before: string | null; after: string | null }
export interface Comparison {
  versionMismatch: boolean; parameters: ParameterDifference[]; bytes: ByteDifference[];
  parameterOutcome: Outcome; rawOutcome: Outcome; parameterLimitation: string | null;
}
export interface Coverage { cafd: string; variant: string; version: string; mode: Mode; source: string; parameterCount: number }
export type DefinitionKey = Pick<Coverage, 'cafd' | 'variant' | 'version' | 'mode'>;
export interface Definition extends Omit<Coverage, 'parameterCount'> { byteLength: number; parameters: unknown[] }
export interface Simulator { tcpPort: number; udpPort: number; scenario: string }
export type ExportFormat = 'json' | 'csv' | 'raw';
type Empty = Record<string, never>;
type Id = { id: string };
type Address = { address: number };
type Export = { id: string; format: ExportFormat };
export interface Operations {
  'application.getVersion': [Empty, Version];
  'application.getSettings': [Empty, Settings];
  'application.updateSettings': [Settings, Settings];
  'application.restartHost': [Empty, Version];
  'connection.getAdapters': [Empty, Adapter[]];
  'connection.discover': [DiscoveryRequest, Discovery[]];
  'connection.connect': [ConnectRequest, Status];
  'connection.disconnect': [Empty, Status];
  'connection.getStatus': [Empty, Status];
  'vehicle.identify': [Empty, Vehicle];
  'vehicle.readTemperatures': [Empty, TemperatureSnapshot];
  'vehicle.readOrder': [Empty, Feature<VehicleOrder>];
  'vehicle.readIntegrationLevel': [Empty, Feature<Integration>];
  'ecu.scan': [Empty, Ecu[]];
  'ecu.list': [Empty, Ecu[]];
  'ecu.identify': [Address, Ecu];
  'ecu.getCapabilities': [Address, Capabilities];
  'diagnostics.readAll': [Empty, Scan];
  'diagnostics.read': [Address & { statusMask?: number }, EcuScan];
  'diagnostics.readDetails': [Address & { code: string; kind: 'snapshot' | 'extended'; record: number }, FaultDetails];
  'diagnostics.previewClear': [{ address?: number }, ClearPreparation];
  'diagnostics.clear': [{ token: string; confirmed: true }, ClearAudit];
  'coding.read': [Address, Feature<CodingSnapshot>];
  'coding.decode': [Id, Decode];
  'coding.compare': [{ before: string; after: string }, Comparison];
  'coding.export': [Export, { saved: boolean }];
  'history.list': [{ kind?: string; after?: HistoryCursor }, Page<HistorySummary, HistoryCursor>];
  'history.get': [Id, RecordDetails];
  'history.export': [Export, { saved: boolean }];
  'history.delete': [Id, boolean];
  'catalogue.list': [{ after?: DefinitionKey }, Page<Coverage, DefinitionKey>];
  'catalogue.get': [DefinitionKey, Definition];
  'catalogue.import': [{ json: string }, Definition];
  'catalogue.validate': [{ json: string }, string[]];
  'catalogue.getCoverage': [{ after?: DefinitionKey }, Page<Coverage, DefinitionKey>];
  'simulator.start': [{ scenario: string }, Simulator];
  'simulator.stop': [Empty, boolean];
}
export type Notification =
  | { method: 'backend.failure' | 'simulator.stopped'; params: Record<string, never> }
  | { method: 'connection.changed'; params: Status }
  | { method: 'diagnostics.progress'; params: ScanProgress }
  | { method: 'diagnostics.completed'; params: Scan };
export type Reply<T> = { ok: true; result: T } | { ok: false; error: string };

declare global {
  interface Window {
    readonly bmw?: {
      invoke<M extends keyof Operations>(id: string, method: M, params: Operations[M][0]): Promise<Reply<Operations[M][1]>>;
      cancel(id: string): void;
      subscribe(listener: (value: Notification) => void): () => void;
    };
  }
}
