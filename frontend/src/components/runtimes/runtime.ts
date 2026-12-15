import { useI18n } from '../../composables/useI18n';

export interface Plugin {
  id: string;
  name: string;
  version: string;
  enabled: boolean;
  root: string;
  runtime: { type: string; entry: string; dependencies?: string };
}
export interface Status {
  exists: boolean;
  ready: boolean;
  missing: boolean;
  changed: boolean;
  python?: string;
  basePython?: string;
  version?: string;
  action: string;
  state: 'idle' | 'running' | 'failed' | 'succeeded' | 'cancelled';
  progress: number;
  logs: string[];
  error?: string;
}
export function useText() {
  const { locale } = useI18n();
  return (zh: string, en: string) => (locale.value === 'zh-CN' ? zh : en);
}
