export type ToolType = 'python' | 'node' | 'command' | 'executable' | 'url';
export type RunState = 'running' | 'exited' | 'stopped' | 'failed';
export type TerminalState = 'running' | 'exited' | 'stopped' | 'failed';
export type ArgFieldKind = 'text' | 'path' | 'number' | 'flag' | 'select' | 'secret';
export type ArgEditorMode = 'legacy' | 'structured';

export interface ArgFieldOption {
  label: string;
  value: string;
}

export interface ArgFieldSpec {
  name: string;
  label?: string;
  description?: string;
  kind: ArgFieldKind;
  group?: string;
  visibleWhen?: { field: string; value: string };
  required?: boolean;
  defaultValue?: string;
  placeholder?: string;
  options?: ArgFieldOption[];
}

export type ArgTokenSpec =
  | { kind: 'literal'; value: string }
  | { kind: 'field'; field: string; prefix?: string; suffix?: string; omitWhenEmpty?: boolean }
  | { kind: 'switch'; field: string; whenTrue: string; whenFalse?: string };

export interface ArgsSpecV1 {
  version: 1;
  fields: ArgFieldSpec[];
  argv: ArgTokenSpec[];
}

export interface ToolItem {
  id: string;
  name: string;
  type: ToolType;
  path: string;
  runtimePath?: string;
  cwd?: string;
  argsTemplate: string;
  argsSpec?: ArgsSpecV1;
  tags: string[];
  description?: string;
  pathExists: boolean;
  valid: boolean;
  validationMessage?: string;
}

export interface RunInfo {
  runId: string;
  toolId: string;
  toolName: string;
  status: RunState;
  startTime: string;
  endTime?: string;
  exitCode?: number;
  pid?: number;
}

export interface LogEntry {
  runId: string;
  channel: 'stdout' | 'stderr';
  line: string;
  ts: string;
}

export interface AddToolPayload {
  id: string;
  name: string;
  type: ToolType;
  path: string;
  runtimePath?: string;
  cwd?: string;
  argsTemplate?: string;
  argsSpec?: ArgsSpecV1;
  tags?: string[];
  description?: string;
}

export interface PythonPackageItem {
  name: string;
  version: string;
}

export interface TerminalInfo {
  terminalId: string;
  title?: string;
  shell: string;
  cwd: string;
  status: TerminalState;
  startTime: string;
  endTime?: string;
  exitCode?: number;
  pid?: number;
}

export interface AiSettingsView {
  isCloudModelEnabled: boolean;
  apiBase: string;
  hasApiKey: boolean;
  model: string;
  savedApiBases: string[];
  activeProviderId: string;
  activeKeyId: string;
  providers: AiProviderView[];
}

export interface AiProviderView {
  id: string;
  name: string;
  apiBase: string;
  apiKeys: AiApiKeyView[];
  models: string[];
  isEnabled?: boolean;
}

export interface AiApiKeyView {
  id: string;
  name: string;
  maskedValue: string;
  hasValue: boolean;
  isEnabled?: boolean;
  models?: string[];
}

export interface AiChatMessage {
  role: 'system' | 'user' | 'assistant';
  content: string;
}

export interface AiConnectionTestResult {
  success: boolean;
  message: string;
  models: string[];
}

export interface AiModelTestResult {
  success: boolean;
  text: string;
}
