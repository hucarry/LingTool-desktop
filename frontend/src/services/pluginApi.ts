import { platform } from './platform';
import type { PluginInfo } from '../components/plugins/PluginDetails.vue';
import type { PluginResult } from '../utils/pluginResult';
export interface Project {
  id: string;
  name: string;
  version: string;
  path: string;
  sample: string;
}
export interface Example {
  id: string;
  name: string;
  english: string;
  sample: string;
}
export interface Run {
  exitCode: number;
  stdout: string;
  stderr: string;
  result?: PluginResult;
}
export interface Entry {
  id: string;
  name: string;
  version: string;
  url: string;
  sha256: string;
  category?: string;
  author?: string;
  description?: string;
  minHubVersion?: string;
  maxHubVersion?: string;
  compatible: boolean;
  installedVersion?: string;
  updateAvailable: boolean;
  favorite: boolean;
}
export interface Catalog {
  source: string;
  items: Entry[];
  warnings: string[];
  hubVersion: string;
}

type ProjectInput = Pick<Project, 'id' | 'version' | 'name'> & {
  template: string;
  author?: string;
  category?: string;
  description?: string;
};
export const studioApi = {
  list: () => platform<{ projects: Project[]; examples: Example[] }>('studio', 'list'),
  create: (input: ProjectInput) => platform<Project>('studio', 'create', input),
  debug: (input: { id: string; args: string[]; confirm: boolean }) =>
    platform<Run>('studio', 'debug', input),
  pack: (input: { id: string }) =>
    platform<{ path: string; size: number }>('studio', 'pack', input),
};
export type RepositoryQuery =
  | ['list' | 'checkUpdates']
  | ['refresh', { source: string }]
  | ['favorite', { id: string; favorite: boolean }];
export const repositoryApi = {
  query: (...[action, input]: RepositoryQuery) =>
    platform<Catalog>('repository', action, input ?? {}),
  install: (input: Pick<Entry, 'id' | 'version' | 'url' | 'sha256'> & { confirm: true }) =>
    platform<PluginInfo>('repository', 'install', input),
};
