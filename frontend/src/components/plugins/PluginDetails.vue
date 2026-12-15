<script lang="ts">
export interface PluginInfo {
  id: string;
  name: string;
  version: string;
  author: string;
  description: string;
  category: string;
  enabled: boolean;
  canRollback?: boolean;
  root: string;
  icon?: string;
  minHubVersion?: string;
  maxHubVersion?: string;
  compatible?: boolean;
  runtime?: {
    environment?: string;
    pythonPath?: string;
    type: string;
    entry: string;
    dependencies?: unknown;
  };
}
</script>
<script setup lang="ts">
import { computed } from 'vue';
import { useI18n } from '../../composables/useI18n';
const props = defineProps<{ plugin: PluginInfo }>();
const { locale } = useI18n();
const text = (zh: string, en: string) => (locale.value === 'en-US' ? en : zh);
const rows = computed(() => {
  const p = props.plugin;
  const deps = p.runtime?.dependencies;
  return [
    ['ID', p.id],
    [text('作者', 'Author'), p.author],
    [text('分类', 'Category'), p.category],
    [text('目录', 'Directory'), p.root],
    [text('运行时', 'Runtime'), p.runtime?.type],
    [text('入口', 'Entry'), p.runtime?.entry],
    ...(p.runtime?.type === 'python'
      ? [
          [text('环境策略', 'Environment'), p.runtime.environment ?? 'auto'],
          ...(p.runtime.pythonPath ? [[text('解释器', 'Interpreter'), p.runtime.pythonPath]] : []),
        ]
      : []),
    ...(p.minHubVersion || p.maxHubVersion
      ? [['ToolHub', `${p.minHubVersion ?? '*'} – ${p.maxHubVersion ?? '*'}`]]
      : []),
    [
      text('依赖', 'Dependencies'),
      typeof deps === 'string' ? deps : deps ? JSON.stringify(deps, null, 2) : '',
    ],
  ];
});
</script>
<template>
  <h3 class="break-all text-lg font-semibold">{{ plugin.name }} · {{ plugin.version }}</h3>
  <p class="mb-4 break-words text-muted">{{ plugin.description }}</p>
  <p v-if="plugin.compatible === false" role="alert" class="mb-3 text-danger">
    {{ text('与当前 ToolHub 版本不兼容', 'Incompatible with this ToolHub version') }}
  </p>
  <dl class="grid grid-cols-[auto_1fr] gap-x-5 gap-y-2">
    <template v-for="[label, value] in rows" :key="label"
      ><dt class="text-muted">{{ label }}</dt>
      <dd class="min-w-0 whitespace-pre-wrap break-all">{{ value || '—' }}</dd></template
    >
  </dl>
</template>
