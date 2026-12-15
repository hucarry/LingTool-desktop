import type { Run, Workflow } from '../src/components/workflows/workflow';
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

      // Per-document state survives hash navigation but never crosses browser contexts.
      const packagePath = 'C:\\Imports\\report.toolhub';
      const plugin = {
        id: 'report',
        name: 'Report Builder',
        author: 'Test Lab',
        version: '1.2.0',
        category: 'Reports',
        description: 'Build a sample report',
        enabled: false,
        root: 'C:\\ToolHub\\plugins\\report\\current',
        canRollback: false,
        runtime: { type: 'python', entry: 'main.py', dependencies: 'requirements.txt' },
      };
      let installed = false;
      const interpreter = 'C:\\Python312\\python.exe';
      let environment: 'idle' | 'running' | 'succeeded' = 'idle';
      const backups = new Map<string, typeof tools>();
      let workflow: Workflow | undefined;
      let run: Run | undefined;
      const platform = (operation: string, input: Record<string, unknown>) => {
        switch (operation) {
          case 'dialog.open':
            return packagePath;
          case 'studio.list':
            return {
              projects: [],
              examples: [{ id: 'hello', name: '问候语', english: 'Greeting', sample: 'ToolHub' }],
            };
          case 'repository.list':
            return { source: '', hubVersion: '1.8.0', items: [], warnings: [] };
          case 'plugins.list':
            return installed ? [plugin] : [];
          case 'plugins.inspect':
            if (input.path !== packagePath) throw new Error('Unknown package');
            return plugin;
          case 'plugins.install':
            if (input.path !== packagePath || input.confirm !== true)
              throw new Error('Review required');
            installed = true;
            plugin.enabled = true;
            tools.push({
              id: plugin.id,
              name: plugin.name,
              type: 'python',
              path: plugin.root + '\\main.py',
              argsTemplate: '',
              tags: [plugin.category],
              valid: true,
              pathExists: true,
            });
            return plugin;
          case 'plugins.disable': {
            const index = tools.findIndex((tool) => tool.id === input.id);
            if (index < 0 || input.id !== plugin.id) throw new Error('Unknown plugin');
            tools.splice(index, 1);
            plugin.enabled = false;
            return plugin;
          }
          case 'runtimes.interpreters':
            return [interpreter];
          case 'runtimes.create':
          case 'runtimes.status': {
            if (!installed || input.id !== plugin.id) throw new Error('Unknown plugin');
            if (operation === 'runtimes.create') environment = 'running';
            else if (environment === 'running') environment = 'succeeded';
            const ready = environment === 'succeeded';
            return {
              exists: ready,
              ready,
              missing: false,
              changed: false,
              basePython: interpreter,
              python: ready ? 'C:\\Envs\\report\\Scripts\\python.exe' : '',
              state: environment,
              action: environment === 'idle' ? '' : 'create',
              progress: ready ? 100 : 0,
              logs: ready ? ['Installed requirements.txt'] : [],
            };
          }
          case 'runtimes.packages':
            if (environment !== 'succeeded' || input.id !== plugin.id)
              throw new Error('Environment not ready');
            return [{ name: 'reportlab', version: '4.2.0' }];
          case 'catalog.create':
            backups.set('catalog-20260101-090000-000-e2e.db', structuredClone(tools));
            return [...backups.keys()];
          case 'catalog.list':
            return [...backups.keys()];
          case 'catalog.restore': {
            const snapshot = backups.get(String(input.file));
            if (!snapshot || input.confirm !== true) throw new Error('Invalid restore');
            tools.splice(0, tools.length, ...structuredClone(snapshot));
            return [...backups.keys()];
          }
          case 'workflows.tools':
            return tools.map(({ id, name, type }) => ({ id, name, type, fields: [] }));
          case 'workflows.list':
            return workflow ? [workflow] : [];
          case 'workflows.validate':
            return {
              valid: true,
              order: (input.workflow as Workflow).steps.map((step) => step.id),
            };
          case 'workflows.save':
            workflow = { ...(input.workflow as Workflow), id: 'flow-1' };
            return workflow;
          case 'workflows.run':
            if (!workflow || input.workflowId !== workflow.id) throw new Error('Unknown workflow');
            run = {
              runId: 'run-1',
              workflowId: workflow.id,
              name: workflow.name,
              variables: workflow.variables,
              status: 'succeeded',
              startedAt: '2026-01-01T00:00:00Z',
              finishedAt: '2026-01-01T00:00:01Z',
              steps: workflow.steps.map(({ id, name, toolId }) => ({
                id,
                name,
                toolId,
                status: 'succeeded',
                attempts: 1,
                exitCode: 0,
                stdout: 'Sample report generated',
                stderr: '',
                truncated: false,
                durationMs: 42,
              })),
            };
            return run;
          case 'workflows.queue':
            return { paused: false, items: [] };
          case 'workflows.history':
            return run ? [run] : [];
          case 'workflows.status':
            if (!run || input.runId !== run.runId) throw new Error('Unknown run');
            return run;
          default:
            throw new Error(`Unhandled mock request: ${operation}`);
        }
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
            case 'platformRequest': {
              try {
                const result = platform(
                  `${request.domain}.${request.action}`,
                  request.input as Record<string, unknown>
                );
                send({ type: 'platformResult', result: structuredClone(result) }, requestId);
              } catch (error) {
                send({ type: 'platformResult', error: String(error) }, requestId);
              }
              break;
            }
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
