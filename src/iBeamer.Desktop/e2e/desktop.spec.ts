import { _electron as electron, ElectronApplication, expect, Page, test } from '@playwright/test';
import { mkdtemp, rm } from 'node:fs/promises';
import path from 'node:path';
import electronPath from 'electron';

let app: ElectronApplication;
let page: Page;
let data: string;

test.beforeEach(async ({}, info) => {
  const base = path.dirname(info.outputDir);
  await import('node:fs/promises').then(fs => fs.mkdir(base, { recursive: true }));
  data = await mkdtemp(path.join(base, 'bmw-'));
  const packaged = process.env['INVENSYS_BMW_PACKAGED_EXE'];
  app = await electron.launch({
    executablePath: packaged ?? electronPath,
    args: packaged ? [] : ['.'],
    cwd: process.cwd(),
    env: {
      ...process.env,
      INVENSYS_BMW_DATA_DIRECTORY: path.join(data, 'backend'),
      INVENSYS_BMW_ELECTRON_DIRECTORY: path.join(data, 'electron'),
    },
  });
  page = await app.firstWindow();
});

test.afterEach(async () => {
  await app?.close();
  if (data) await rm(data, { recursive: true, force: true, maxRetries: 10, retryDelay: 250 });
});

async function navigate(name: string) {
  await page.locator('i-menu').getByRole('link', { name, exact: true }).click();
}

async function connectSimulator() {
  await page.getByRole('button', { name: 'Discover vehicles' }).click();
  await expect(page.getByText('ZZZ00000000000001').first()).toBeVisible();
  await page.locator('i-table button').first().click();
  await expect(page.getByText('Vehicle identification', { exact: true })).toBeVisible();
}

async function stopTestChild(executable: string) {
  const stopped = await app.evaluate((_electron, childName) => {
    type Child = { spawnfile?: string; kill?: () => boolean };
    const main = process as NodeJS.Process & { _getActiveHandles(): Child[] };
    return main._getActiveHandles().find(handle => handle.spawnfile?.endsWith(childName))?.kill?.() ?? false;
  }, executable);
  expect(stopped).toBe(true);
}

test('runs a simulated diagnostic and coding workflow through the desktop', async () => {
  await expect(page.getByText('Diagnostic dashboard', { exact: true })).toBeVisible();
  await navigate('Connection');
  await connectSimulator();
  await expect(page.getByText('320i (simulated)', { exact: true })).toBeVisible();
  await navigate('Dashboard');
  await page.getByRole('button', { name: 'Scan vehicle' }).click();
  await expect(page.getByText('Complete scan', { exact: true })).toBeVisible();
  await expect(page.getByText('AA1001').first()).toBeVisible();
  await expect(page.locator('.card-grid').first()).toHaveCSS('display', 'grid');
  await page.screenshot({ path: test.info().outputPath('dashboard.png') });

  await navigate('Fault codes');
  await page.getByRole('textbox', { name: 'Search codes and descriptions' }).fill('AA1001');
  const row = page.locator('i-table tr').filter({ hasText: 'SIM FEM_BODY' }).first();
  await expect(row).toBeVisible();
  await row.getByRole('button', { name: 'Expand details' }).click();
  await expect(page.getByText('AA1001', { exact: true })).toBeVisible();
  await expect(page.getByText('AA1002', { exact: true })).toHaveCount(0);
  await page.getByRole('button', { name: 'Freeze-frame' }).click();
  await expect(page.getByText('Raw simulator UDS fault record.')).toBeVisible();
  await page.getByRole('button', { name: 'Clear supported fault memories' }).click();
  await expect(page.getByText('Freeze-frame and emissions readiness information may be lost.', { exact: false })).toBeVisible();
  await page.getByRole('button', { name: 'Confirm clear' }).click();
  await expect(page.getByText('Audit complete', { exact: true })).toBeVisible();

  await navigate('Vehicle order');
  await page.getByRole('button', { name: 'Read vehicle configuration' }).click();
  await expect(page.getByText('SIM-25-03', { exact: true })).toBeVisible();
  await navigate('Coding explorer');
  await page.getByRole('button', { name: 'Read coding' }).click();
  await expect(page.getByText('Welcome light', { exact: true })).toBeVisible();
  await page.getByRole('tab', { name: 'Raw data' }).click();
  await expect(page.getByText('0000 01 2A 00 64 FF', { exact: true })).toBeVisible();
  await page.getByRole('button', { name: 'Read coding' }).click();
  await page.getByRole('tab', { name: 'Snapshots and comparison' }).click();
  await page.getByRole('button', { name: 'Compare to current' }).filter({ visible: true }).last().click();
  await expect(page.getByText('Raw byte differences', { exact: true })).toBeVisible();
  await navigate('Scan history');
  await expect(page.getByText('Clear', { exact: true }).first()).toBeVisible();
  await expect(page.getByText('Coding', { exact: true }).first()).toBeVisible();
});

test('rejects arbitrary diagnostic commands and invalid privileged payloads', async () => {
  await expect(page.getByText('Diagnostic dashboard', { exact: true })).toBeVisible();
  const result = await page.evaluate(async () => {
    const bridge = Reflect.get(window, 'bmw');
    return {
      node: typeof Reflect.get(window, 'require'),
      version: await bridge.invoke(crypto.randomUUID(), 'application.getVersion', {}),
      arbitrary: await bridge.invoke(crypto.randomUUID(), 'executeDiagnosticCommand', {}),
      malformed: await bridge.invoke(crypto.randomUUID(), 'diagnostics.clear', { confirmed: true }),
      exportPath: await bridge.invoke(crypto.randomUUID(), 'history.export', { id: crypto.randomUUID(), format: 'json', path: 'file' }),
    };
  });
  expect(result.node).toBe('undefined');
  expect(result.version.ok).toBe(true);
  expect(result.arbitrary).toEqual({ ok: false, error: 'Invalid desktop request.' });
  expect(result.malformed.ok).toBe(false);
  expect(result.exportPath.ok).toBe(false);
});

test('restores the saved theme and recovers after the diagnostic host exits', async () => {
  await navigate('Settings');
  await expect(page.getByText('0.1.0', { exact: true })).toBeVisible();
  await page.getByRole('button', { name: 'Switch to dark theme' }).click();
  await page.reload();
  await expect(page.locator('body')).toHaveClass(/\bdark\b/);
  await expect(page.locator('body')).not.toHaveClass(/\blight\b/);
  await navigate('Connection');
  await connectSimulator();
  await navigate('Dashboard');
  await page.getByRole('button', { name: 'Scan vehicle' }).click();
  await expect(page.getByText('AA1001', { exact: true })).toBeVisible();
  await stopTestChild('iBeamer.Host.exe');
  await expect(page.getByText('The diagnostic host stopped.', { exact: false })).toBeVisible();
  await expect(page.getByText('Complete scan', { exact: true })).toHaveCount(0);
  await navigate('Settings');
  await page.getByRole('button', { name: 'Restart diagnostic host' }).click();
  await expect(page.getByText('0.1.0', { exact: true })).toBeVisible();
  await expect(page.getByText('The diagnostic host stopped.', { exact: false })).toHaveCount(0);
});

test('invalidates coding on ECU change and clears current scan when a simulator exits', async () => {
  await navigate('Connection');
  await connectSimulator();
  await navigate('Dashboard');
  await page.getByRole('button', { name: 'Scan vehicle' }).click();
  await expect(page.getByText('AA1001', { exact: true })).toBeVisible();
  await navigate('Coding explorer');
  await page.getByRole('button', { name: 'Read coding' }).click();
  await expect(page.getByRole('button', { name: 'Export raw' })).toBeVisible();
  await page.getByText('SIM DME · 0xA1', { exact: true }).click();
  await page.getByRole('button', { name: 'Read coding' }).click();
  await expect(page.getByText('A verified coding-read procedure is unavailable for this ECU.')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Export raw' })).toHaveCount(0);

  await stopTestChild('iBeamer.EcuSimulator.exe');
  await navigate('Dashboard');
  await expect(page.getByText('Complete scan', { exact: true })).toHaveCount(0);
  await navigate('Connection');
  await page.getByRole('button', { name: 'Simulator scenario: Multiple faults' }).click();
  await page.getByRole('listbox').getByRole('option', { name: 'Healthy vehicle' }).click();
  await connectSimulator();
  await navigate('Dashboard');
  await expect(page.getByText('AA1001', { exact: true })).toHaveCount(0);
  await page.getByRole('button', { name: 'Scan vehicle' }).click();
  await expect(page.getByText('Complete scan', { exact: true })).toBeVisible();
  await expect(page.getByText('AA1001', { exact: true })).toHaveCount(0);
});

test('shows simulated engine, gearbox and module temperatures and refreshes within the session', async () => {
  await navigate('Temperatures');
  await expect(page.getByRole('button', { name: 'Refresh temperatures' })).toBeDisabled();
  await navigate('Connection');
  await connectSimulator();
  await navigate('Temperatures');
  await expect(page.getByText('Simulated temperatures', { exact: true })).toBeVisible();
  await expect(page.getByText('8 of 8 channels available', { exact: true })).toBeVisible();
  const reading = (value: string) => page.locator('i-table').getByText(value, { exact: true });
  await expect(reading('89.5 °C')).toBeVisible();
  await expect(reading('73.8 °C')).toBeVisible();
  await expect(reading('41.2 °C')).toBeVisible();
  await page.getByRole('button', { name: 'Refresh temperatures' }).click();
  await expect(reading('89.6 °C')).toBeVisible();
  await page.getByRole('button', { name: 'Auto refresh every 5 seconds' }).click();
  await expect(reading('89.8 °C')).toBeVisible();
  await page.getByRole('button', { name: 'Stop auto refresh' }).click();
  await stopTestChild('iBeamer.EcuSimulator.exe');
  await expect(page.getByText('Simulated temperatures', { exact: true })).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Refresh temperatures' })).toBeDisabled();
});
