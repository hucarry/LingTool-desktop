import { test as base, expect, type Page } from '@playwright/test';

export interface MockBridgeOptions {
  deferPackageOperations?: boolean;
}

interface MockBridgeState {
  requests: Array<{ type: string; [key: string]: unknown }>;
  pendingOperations: string[];
  tools: Array<Record<string, unknown>>;
}

export interface ToolHubTestBridge {
  requests: () => Promise<MockBridgeState['requests']>;
  pendingOperations: () => Promise<string[]>;
}

const initialTools = [
  {
    id: 'demo-tool',
    name: 'Demo Tool',
    type: 'command',
    path: 'node',
    argsTemplate: '--version',
    tags: ['demo'],
    description: 'Deterministic test tool',
    pathExists: true,
    valid: true,
  },
];

export async function installMockBridge(
  page: Page,
  options: MockBridgeOptions = {}
): Promise<void> {
  await page.addInitScript(
    ({ initialTools: seededTools, deferPackageOperations }) => {
      window.localStorage.setItem('toolhub.locale', 'en-US');

      const tools = structuredClone(seededTools) as Array<Record<string, unknown>>;
      const requests: Array<{ type: string; [key: string]: unknown }> = [];
      const pendingOperations: string[] = [];
      let receiver: ((message: string) => void) | undefined;

      const send = (message: Record<string, unknown>, requestId?: string): void => {
        window.setTimeout(() => receiver?.(JSON.stringify({ ...message, requestId })), 0);
      };

      const terminal = {
        terminalId: 'terminal-1',
        title: 'Mock Terminal',
        shell: 'powershell.exe',
        cwd: 'C:\\ToolHub',
        status: 'running',
        startTime: '2026-01-01T00:00:00.000Z',
        pid: 1001,
      };

      const external = {
        sendMessage(raw: string): void {
          const request = JSON.parse(raw) as {
            type: string;
            requestId?: string;
            [key: string]: unknown;
          };
          requests.push(request);
          const requestId = request.requestId;

          switch (request.type) {
            case 'getAppDefaults':
              send(
                {
                  type: 'appDefaults',
                  pythonPath: '',
                  appRootPath: 'C:\\ToolHub',
                  desktopPath: 'C:\\Users\\Test\\Desktop',
                },
                requestId
              );
              break;
            case 'getAiSettings':
              send(
                {
                  type: 'aiSettings',
                  settings: {
                    isCloudModelEnabled: false,
                    apiBase: 'https://api.example.com/v1',
                    hasApiKey: true,
                    model: 'mock-model',
                    savedApiBases: ['https://api.example.com/v1'],
                    activeProviderId: 'mock-provider',
                    activeKeyId: 'mock-key',
                    providers: [
                      {
                        id: 'mock-provider',
                        name: 'Mock AI',
                        apiBase: 'https://api.example.com/v1',
                        apiKeys: [
                          {
                            id: 'mock-key',
                            name: 'Test Key',
                            maskedValue: 'sk-****test',
                            hasValue: true,
                          },
                        ],
                        models: ['mock-model'],
                      },
                    ],
                  },
                },
                requestId
              );
              break;
            case 'getTerminals':
              send({ type: 'terminals', terminals: [terminal] }, requestId);
              break;
            case 'getTools':
              send({ type: 'tools', tools: structuredClone(tools) }, requestId);
              break;
            case 'addTool': {
              const tool = request.tool as Record<string, unknown>;
              tools.push({
                ...tool,
                tags: Array.isArray(tool.tags) ? tool.tags : [],
                argsTemplate: tool.argsTemplate ?? '',
                pathExists: true,
                valid: true,
              });
              send({ type: 'toolAdded', toolId: String(tool.id) }, requestId);
              send({ type: 'tools', tools: structuredClone(tools) }, requestId);
              break;
            }
            case 'runToolInTerminal':
              send(
                {
                  type: 'terminalOutput',
                  terminalId: terminal.terminalId,
                  data: 'Demo Tool started\r\n',
                  channel: 'stdout',
                  ts: new Date().toISOString(),
                },
                requestId
              );
              break;
            case 'stopTerminal':
              if (request.terminalId === terminal.terminalId) {
                send(
                  {
                    type: 'terminalStatus',
                    terminal: { ...terminal, status: 'stopped', endTime: new Date().toISOString() },
                  },
                  requestId
                );
              }
              break;
            case 'getPythonPackages':
              send(
                {
                  type: 'pythonPackages',
                  pythonPath: 'python',
                  packages: [{ name: 'requests', version: '2.32.3' }],
                },
                requestId
              );
              break;
            case 'installPythonPackage': {
              const packageName = String(request.packageName);
              const operation = `install:${packageName}`;
              pendingOperations.push(operation);
              send(
                {
                  type: 'pythonPackageInstallStatus',
                  action: 'install',
                  status: 'running',
                  packageName,
                  pythonPath: 'python',
                },
                requestId
              );
              if (!deferPackageOperations) {
                window.setTimeout(() => {
                  const index = pendingOperations.indexOf(operation);
                  if (index >= 0) pendingOperations.splice(index, 1);
                  send(
                    {
                      type: 'pythonPackageInstallStatus',
                      action: 'install',
                      status: 'succeeded',
                      packageName,
                      pythonPath: 'python',
                    },
                    requestId
                  );
                }, 35);
              }
              break;
            }
            case 'uninstallPythonPackage':
              send(
                {
                  type: 'pythonPackageInstallStatus',
                  action: 'uninstall',
                  status: 'succeeded',
                  packageName: String(request.packageName),
                  pythonPath: 'python',
                },
                requestId
              );
              break;
            default:
              break;
          }
        },
        receiveMessage(callback: (message: string) => void): void {
          receiver = callback;
        },
      };

      Object.defineProperty(window, 'external', { configurable: true, value: external });
      Object.defineProperty(window, '__toolHubHarness', {
        configurable: true,
        value: { requests, pendingOperations, tools },
      });
    },
    { initialTools, deferPackageOperations: options.deferPackageOperations ?? false }
  );
}

export const test = base.extend<{ bridge: ToolHubTestBridge }>({
  bridge: async ({ page }, use) => {
    await installMockBridge(page);
    await page.goto('/#/tools');
    await page.waitForLoadState('domcontentloaded');
    await use({
      requests: () =>
        page.evaluate(
          () =>
            (window as unknown as { __toolHubHarness: MockBridgeState }).__toolHubHarness.requests
        ),
      pendingOperations: () =>
        page.evaluate(
          () =>
            (window as unknown as { __toolHubHarness: MockBridgeState }).__toolHubHarness
              .pendingOperations
        ),
    });
  },
});

export { expect };
