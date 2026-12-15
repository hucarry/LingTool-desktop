import { expect, installMockBridge, test } from './fixtures';

test.describe('ToolHub workbench', () => {
  test('adds a tool through the catalog form', async ({ page, bridge }) => {
    await page.getByRole('button', { name: 'Add Tool', exact: true }).first().click();

    await page
      .locator('label')
      .filter({ hasText: 'Tool Type' })
      .locator('select')
      .selectOption('command');
    await page.locator('label').filter({ hasText: 'Tool ID' }).locator('input').fill('weather-cli');
    await page
      .locator('label')
      .filter({ hasText: 'Tool Name' })
      .locator('input')
      .fill('Weather CLI');
    await page.locator('label').filter({ hasText: 'Command' }).locator('input').fill('node');
    await page.getByRole('button', { name: 'Save Tool', exact: true }).click();

    await expect
      .poll(async () => (await bridge.requests()).some((request) => request.type === 'addTool'))
      .toBe(true);
    const addRequest = (await bridge.requests()).find((request) => request.type === 'addTool');
    expect((addRequest?.tool as { id: string }).id).toBe('weather-cli');

    await page.getByRole('button', { name: 'Tools', exact: true }).first().click();
    await expect(page.getByRole('article').filter({ hasText: 'Weather CLI' })).toBeVisible();
  });

  test('starts a tool in a terminal and stops the terminal', async ({ page, bridge }) => {
    const card = page.getByRole('article').filter({ hasText: 'Demo Tool' });
    await card.getByRole('button', { name: 'Run', exact: true }).click();

    await expect
      .poll(async () =>
        (await bridge.requests()).some((request) => request.type === 'runToolInTerminal')
      )
      .toBe(true);
    await expect(page.getByText('Demo Tool started')).toBeVisible();

    await page.getByRole('button', { name: 'Kill', exact: true }).click();
    await expect
      .poll(async () =>
        (await bridge.requests()).some((request) => request.type === 'stopTerminal')
      )
      .toBe(true);
    await expect(page.getByText('No terminal sessions', { exact: true }).first()).toBeVisible();
  });

  test('installs and uninstalls packages through the Python package manager', async ({
    page,
    bridge,
  }) => {
    await page.goto('/#/python');
    await page.reload();
    await expect(page).toHaveURL(/#\/python$/);
    await expect(page.getByText('requests', { exact: true })).toBeVisible();

    await page.getByPlaceholder('Package name, e.g. requests or pandas==2.2.3').fill('rich');
    await page.getByRole('button', { name: 'Install', exact: true }).click();

    await expect
      .poll(async () =>
        (await bridge.requests()).some((request) => request.type === 'installPythonPackage')
      )
      .toBe(true);
    await expect(page.getByText('Install succeeded: rich', { exact: true }).first()).toBeVisible();

    page.once('dialog', (dialog) => dialog.accept());
    await page.getByRole('button', { name: 'Uninstall', exact: true }).click();
    await expect
      .poll(async () =>
        (await bridge.requests()).some((request) => request.type === 'uninstallPythonPackage')
      )
      .toBe(true);
  });

  test('creates an AI provider with a key draft and model', async ({ page, bridge }) => {
    await page.goto('/#/ai-settings');
    await page.reload();
    await expect(page.getByText('Mock AI', { exact: true })).toBeVisible();

    await page.getByRole('button', { name: /添加供应商/ }).click();
    await page.getByTestId('provider-name').fill('Team Gateway');
    await page.getByTestId('provider-api-base').fill('https://gateway.example.com/v1');
    await page.getByRole('button', { name: /添加 Key/ }).click();
    await page.getByPlaceholder(/Key 名称/).fill('Production');
    await page.getByLabel('API Key', { exact: true }).fill('sk-browser-draft');
    await page.getByRole('button', { name: /添加模型/ }).click();
    await page.getByPlaceholder(/输入模型名称/).fill('team-model');
    await page.getByRole('button', { name: '添加', exact: true }).click();

    await expect
      .poll(async () => {
        const requests = await bridge.requests();
        return requests.filter((request) => request.type === 'saveAiSettings').at(-1);
      })
      .toMatchObject({
        activeProviderId: expect.stringMatching(/^provider-/),
        activeKeyId: expect.stringMatching(/^key-/),
        providers: expect.arrayContaining([
          expect.objectContaining({
            name: 'Team Gateway',
            apiBase: 'https://gateway.example.com/v1',
            models: ['team-model'],
            apiKeys: [expect.objectContaining({ name: 'Production', apiKey: 'sk-browser-draft' })],
          }),
        ]),
      });
  });

  test('closing with a background operation in flight completes promptly', async ({ browser }) => {
    const page = await browser.newPage();
    await installMockBridge(page, { deferPackageOperations: true });
    await page.goto('/#/python');
    await page
      .getByPlaceholder('Package name, e.g. requests or pandas==2.2.3')
      .fill('slow-package');
    await page.getByRole('button', { name: 'Install', exact: true }).click();
    await expect
      .poll(() =>
        page.evaluate(
          () =>
            (
              window as unknown as {
                __toolHubHarness: { pendingOperations: string[] };
              }
            ).__toolHubHarness.pendingOperations
        )
      )
      .toContain('install:slow-package');

    let closed = false;
    page.once('close', () => {
      closed = true;
    });
    await page.close({ runBeforeUnload: true });
    expect(closed).toBe(true);
  });
});
