const str = (max, pattern) => value => typeof value === 'string' && value.length > 0 && value.length <= max && (!pattern || pattern.test(value));
const int = (min, max) => value => Number.isInteger(value) && value >= min && value <= max;
const oneOf = (...choices) => value => choices.includes(value);
const optional = check => value => value === undefined || value === null || check(value);
const matches = (schema, value) => !!value && typeof value === 'object' && !Array.isArray(value) &&
  Object.keys(value).every(key => Object.hasOwn(schema, key)) &&
  Object.entries(schema).every(([key, check]) => check(Object.hasOwn(value, key) ? value[key] : undefined));
const uuid = str(36, /^[a-f\d]{8}(?:-[a-f\d]{4}){3}-[a-f\d]{12}$/i);
const mode = oneOf('live', 'simulator');
const address = int(0, 255);
const port = int(1, 65535);
const adapterId = str(256);
const formats = oneOf('json', 'csv', 'raw');
const definitionKey = { cafd: str(80), version: str(80), variant: str(80), mode };
const historyCursor = { id: uuid, timestamp: str(40) };
const scenarios = [
  'Healthy', 'Faults', 'Faults, ReturningFaults', 'Faults, Partial', 'Faults, Unsupported',
  'Faults, Fragmented, Pending', 'Faults, Delayed', 'Faults, DisconnectOnClear', 'Faults, Unsafe',
  'Faults, VersionMismatch', 'Faults, MissingDefinition', 'Faults, MalformedCoding', 'Faults, DisconnectedModule',
  'Faults, IgnitionOff', 'Faults, LowVoltage', 'Faults, TemperatureGaps'
];
const args = new Map([
  ...['application.getVersion', 'application.getSettings', 'application.restartHost', 'connection.getAdapters',
    'connection.getStatus', 'connection.disconnect', 'vehicle.identify', 'vehicle.readOrder', 'vehicle.readIntegrationLevel', 'vehicle.readTemperatures',
    'ecu.scan', 'ecu.list', 'diagnostics.readAll', 'simulator.stop']
    .map(method => [method, {}]),
  ['application.updateSettings', { p2Milliseconds: int(50, 5000), p2ExtendedMilliseconds: int(100, 30000),
    defaultAdapterId: optional(adapterId), uiScalePercent: int(80, 160) }],
  ['connection.discover', { mode, adapterId: optional(adapterId), port: optional(port) }],
  ['connection.connect', { mode, address: str(15, /^\d{1,3}(?:\.\d{1,3}){3}$/), adapterId: optional(adapterId),
    port: optional(port), expectedVin: optional(str(17, /^[A-HJ-NPR-Z0-9]{17}$/)), platform: optional(oneOf('F30')) }],
  ...['ecu.identify', 'ecu.getCapabilities', 'coding.read'].map(method => [method, { address }]),
  ['diagnostics.read', { address, statusMask: optional(address) }],
  ['diagnostics.readDetails', { address, code: str(6, /^[A-F\d]{6}$/i), record: int(0, 255), kind: oneOf('snapshot', 'extended') }],
  ['diagnostics.previewClear', { address: optional(address) }],
  ['diagnostics.clear', { token: uuid, confirmed: value => value === true }],
  ...['coding.decode', 'history.get', 'history.delete'].map(method => [method, { id: uuid }]),
  ['history.list', { kind: optional(oneOf('scan', 'clear', 'coding', 'vehicleOrder', 'integrationLevel')),
    after: optional(value => matches(historyCursor, value)) }],
  ...['catalogue.list', 'catalogue.getCoverage'].map(method => [method, { after: optional(value => matches(definitionKey, value)) }]),
  ['catalogue.get', definitionKey],
  ['coding.compare', { before: uuid, after: uuid }],
  ...['coding.export', 'history.export'].map(method => [method, { id: uuid, format: formats }]),
  ...['catalogue.validate', 'catalogue.import'].map(method => [method, { json: str(350000) }]),
  ['simulator.start', { scenario: oneOf(...scenarios) }]
]);

function validate(method, params) {
  const schema = args.get(method);
  return !!schema && matches(schema, params);
}

module.exports = { validate, uuid };
