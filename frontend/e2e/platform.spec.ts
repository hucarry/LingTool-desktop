import type { Page } from '@playwright/test';
import { expect, test, type ToolHubTestBridge } from './fixtures';

async function inputs(bridge: ToolHubTestBridge, domain: string, action: string) {
  return (await bridge.requests())
    .filter((r) => r.type === 'platformRequest' && r.domain === domain && r.action === action)
    .map((r) => r.input);
}

async function navigate(page: Page, name: string) {
  await page
    .getByRole('navigation', { name: 'Activity Bar' })
    .getByRole('button', { name, exact: true })
    .click();
}

async function review(page: Page) {
  await navigate(page, 'Plugins');
  await page.getByRole('button', { name: /Import plugin/ }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog.getByRole('heading', { name: 'Report Builder' })).toBeVisible();
  await expect(dialog).toContainText('requirements.txt');
  return dialog;
}

async function install(page: Page) {
  const dialog = await review(page);
  await dialog.getByRole('button', { name: 'Install', exact: true }).click();
  const card = page.getByRole('article').filter({ hasText: 'Report Builder' });
  await expect(card.getByText('Enabled', { exact: true })).toBeVisible();
  return card;
}

test.describe('ToolHub platform', () => {
  test('preserves a studio draft while browsing the repository', async ({ page, bridge }) => {
    await navigate(page, 'Plugins');
    const tab = (name: string) => page.getByRole('button', { name, exact: true }).click();
    await tab('Studio');
    await page.getByRole('button', { name: /Greeting/ }).click();
    await page.getByPlaceholder('demo.hello').fill('demo.draft');
    await tab('Repository');
    await expect(page.getByRole('button', { name: 'Load repository' })).toBeDisabled();
    await tab('Studio');
    await expect(page.getByPlaceholder('demo.hello')).toHaveValue('demo.draft');
    expect(await inputs(bridge, 'studio', 'list')).toHaveLength(1);
    expect(await inputs(bridge, 'repository', 'list')).toHaveLength(1);
  });
  test('cancelling package review leaves the catalog unchanged', async ({ page, bridge }) => {
    const dialog = await review(page);
    await dialog.getByRole('button', { name: 'Cancel' }).click();
    await expect(dialog).not.toBeVisible();
    await expect(page.getByText('No plugins installed')).toBeVisible();
    expect(await inputs(bridge, 'plugins', 'inspect')).toEqual([
      { path: 'C:\\Imports\\report.toolhub' },
    ]);
    expect(await inputs(bridge, 'plugins', 'install')).toEqual([]);
  });

  test('install and disable synchronize the plugin card and tools catalog', async ({
    page,
    bridge,
  }) => {
    await install(page);
    expect(await inputs(bridge, 'plugins', 'install')).toEqual([
      { id: 'report', path: 'C:\\Imports\\report.toolhub', confirm: true },
    ]);
    const report = page.getByRole('article').filter({ hasText: 'Report Builder' });
    await navigate(page, 'Tools');
    await expect(report).toBeVisible();
    await navigate(page, 'Plugins');
    await report.getByRole('button', { name: 'Disable', exact: true }).click();
    await expect(report.getByText('Disabled', { exact: true })).toBeVisible();
    await expect(report.getByRole('button', { name: 'Enable', exact: true })).toBeEnabled();
    expect(await inputs(bridge, 'plugins', 'disable')).toEqual([{ id: 'report', confirm: true }]);
    await navigate(page, 'Tools');
    await expect(page.getByRole('article').filter({ hasText: 'Demo Tool' })).toBeVisible();
    await expect(report).toHaveCount(0);
  });

  test('runtime link selects the plugin and polls creation until packages are ready', async ({
    page,
    bridge,
  }) => {
    const card = await install(page);
    await card.getByRole('button', { name: 'Details' }).click();
    await page.getByRole('link', { name: 'Runtime', exact: true }).click();
    await expect(page).toHaveURL(/#\/runtimes\?id=report$/);
    await expect(page.getByLabel('Select plugin')).toHaveValue('report');
    await expect(page.getByText('Not created', { exact: true })).toBeVisible();
    await page.getByRole('button', { name: 'Create environment' }).click();
    await expect(page.getByText('Ready', { exact: true })).toBeVisible();
    await expect(page.getByText('reportlab · 4.2.0')).toBeVisible();
    expect(await inputs(bridge, 'runtimes', 'create')).toEqual([
      expect.objectContaining({ id: 'report', python: 'C:\\Python312\\python.exe' }),
    ]);
    expect((await inputs(bridge, 'runtimes', 'status')).length).toBeGreaterThanOrEqual(2);
    expect(await inputs(bridge, 'runtimes', 'packages')).toEqual([{ id: 'report' }]);
  });

  test('catalog restore requires confirmation and refreshes the saved tools', async ({
    page,
    bridge,
  }) => {
    await navigate(page, 'Settings');
    const list = page.getByRole('button', { name: 'List backups' });
    await list.click();
    await expect(page.getByText('No backups', { exact: true })).toBeVisible();
    await page.getByRole('button', { name: 'Create backup' }).click();
    await expect(page.getByText('Backup created', { exact: true })).toBeVisible();
    const file = await page.getByLabel('Backup time').inputValue();
    await install(page);
    await navigate(page, 'Settings');
    await list.click();
    await expect(page.getByLabel('Backup time')).toHaveValue(file);
    const restore = page.getByRole('button', { name: 'Restore', exact: true });
    page.once('dialog', (dialog) => dialog.dismiss());
    await restore.click();
    expect(await inputs(bridge, 'catalog', 'restore')).toEqual([]);
    page.once('dialog', (dialog) => dialog.accept());
    await restore.click();
    await expect(page.getByText('Restored', { exact: true })).toBeVisible();
    expect(await inputs(bridge, 'catalog', 'restore')).toEqual([{ file, confirm: true }]);
    await navigate(page, 'Tools');
    await expect(page.getByRole('article').filter({ hasText: 'Demo Tool' })).toBeVisible();
    await expect(page.getByRole('article').filter({ hasText: 'Report Builder' })).toHaveCount(0);
  });

  test('validates, saves and runs a workflow and displays step output', async ({
    page,
    bridge,
  }) => {
    await navigate(page, 'Workflows');
    await page.getByLabel('Workflow name').fill('Daily report');
    await page.getByRole('button', { name: /Add step/ }).click();
    await page.getByRole('button', { name: 'Validate', exact: true }).click();
    await expect(page.getByText('Order · step1')).toBeVisible();
    await page.getByRole('button', { name: /Save & run/ }).click();
    await expect(page.getByLabel('Select workflow')).toHaveValue('flow-1');
    await expect(page.getByText('Submitted 1 job(s)')).toBeVisible();
    const summary = page.locator('summary').filter({ hasText: 'step1' });
    await expect(summary).toContainText('Succeeded');
    await summary.click();
    await expect(page.getByText(/Sample report generated/)).toBeVisible();
    expect(await inputs(bridge, 'workflows', 'save')).toMatchObject([
      {
        workflow: {
          name: 'Daily report',
          steps: [{ id: 'step1', toolId: 'demo-tool', enabled: true }],
        },
      },
    ]);
    expect(await inputs(bridge, 'workflows', 'run')).toEqual([{ workflowId: 'flow-1' }]);
    expect(await inputs(bridge, 'workflows', 'status')).toContainEqual({ runId: 'run-1' });
  });

  test('invalid batch variables identify the bad row before submission', async ({
    page,
    bridge,
  }) => {
    await navigate(page, 'Workflows');
    await page.getByLabel('Batch variables').fill('{"key":"A"}\n{"key":2}');
    await page.getByRole('button', { name: /Enqueue batch/i }).click();
    await expect(page.getByRole('alert')).toContainText('Item 2');
    expect(await inputs(bridge, 'workflows', 'batch')).toEqual([]);
    expect(await inputs(bridge, 'workflows', 'save')).toEqual([]);
  });
});
