import { useSettingsStore } from '../../stores/settings';
import { platform } from '../../services/platform';

export interface Tool {
  id: string;
  name: string;
  type: string;
  fields: string[];
}
export interface Step {
  id: string;
  toolId: string;
  name: string;
  args: Record<string, string>;
  when?: string;
  dependsOn: string[];
  timeoutSeconds: number;
  retries: number;
  continueOnError: boolean;
  enabled: boolean;
}
export interface Workflow {
  id: string;
  name: string;
  description: string;
  variables: Record<string, string>;
  maxParallel?: number;
  intervalMinutes?: number;
  steps: Step[];
}
export interface Summary {
  individuallyPaused?: boolean;
  runId: string;
  workflowId: string;
  name: string;
  status: string;
  startedAt: string;
  finishedAt: string | null;
}
export interface Run extends Summary {
  variables: Record<string, string>;
  error?: string;
  steps: {
    id: string;
    toolId: string;
    name: string;
    status: string;
    attempts: number;
    exitCode: number | null;
    pluginVersion?: string | null;
    stdout: string;
    stderr: string;
    truncated: boolean;
    error?: string;
    durationMs: number;
  }[];
}
export function request<T>(action: string, input: object = {}) {
  return platform<T>('workflows', action, input);
}
export function useLanguage() {
  const settings = useSettingsStore();
  const t = (zh: string, en: string) => (settings.locale === 'zh-CN' ? zh : en);
  function status(value: string) {
    const labels: Record<string, string> = {
      interrupted: t('已中断', 'Interrupted'),
      queued: t('排队中', 'Queued'),
      paused: t('已暂停', 'Paused'),
      pending: t('等待', 'Pending'),
      running: t('运行中', 'Running'),
      succeeded: t('成功', 'Succeeded'),
      failed: t('失败', 'Failed'),
      cancelled: t('已取消', 'Cancelled'),
      skipped: t('已跳过', 'Skipped'),
      timedOut: t('超时', 'Timed out'),
    };
    return labels[value] ?? value;
  }
  return { t, status };
}
