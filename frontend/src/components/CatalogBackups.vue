<script setup lang="ts">
import { computed, ref } from 'vue';
import { platform } from '../services/platform';
import { useToolsStore } from '../stores/tools';
import { useI18n } from '../composables/useI18n';
import UiButton from './ui/UiButton.vue';
import UiPanel from './ui/UiPanel.vue';
const { locale } = useI18n();
const zh = computed(() => locale.value === 'zh-CN');
const tools = useToolsStore();
const files = ref<string[]>([]);
const selected = ref('');
const busy = ref(false);
const status = ref('');
async function run(action: 'list' | 'create' | 'restore') {
  if (busy.value) return;
  const restore = action === 'restore';
  if (
    restore &&
    !window.confirm(
      zh.value
        ? '恢复将替换工具列表。将先备份当前列表，保留运行历史。继续？'
        : 'Replace the catalog? The current catalog will be backed up first. Run history is retained.'
    )
  )
    return;
  busy.value = true;
  status.value = '';
  try {
    files.value = await platform<string[]>('catalog', action, {
      file: selected.value,
      confirm: restore,
    });
    selected.value = files.value[0] || '';
    if (restore) tools.fetchTools();
    status.value = restore
      ? zh.value
        ? '已恢复'
        : 'Restored'
      : action === 'create'
        ? zh.value
          ? '已备份'
          : 'Backup created'
        : files.value.length
          ? ''
          : zh.value
            ? '暂无备份'
            : 'No backups';
  } catch (error) {
    status.value = String(error);
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <UiPanel class="flex flex-col gap-3">
    <h3 class="text-sm font-semibold text-foreground">
      {{ zh ? '工具列表备份' : 'Catalog backups' }}
    </h3>
    <p class="text-xs text-muted">
      {{
        zh
          ? '备份位于 .toolhub/backups。恢复只替换工具定义，不包含插件文件、环境和工作流。'
          : 'Snapshots are stored under .toolhub/backups. Restore replaces only tool definitions. Plugin files, environments and workflows are separate.'
      }}
    </p>
    <div class="flex flex-wrap items-center gap-2">
      <UiButton :disabled="busy" @click="run('create')">{{
        zh ? '新建备份' : 'Create backup'
      }}</UiButton
      ><UiButton :disabled="busy" @click="run('list')">{{
        zh ? '查看备份' : 'List backups'
      }}</UiButton>
      <select
        v-if="files.length"
        v-model="selected"
        class="min-w-0 max-w-full rounded-field bg-editor p-2 text-xs"
        :aria-label="zh ? '备份时间' : 'Backup time'"
      >
        <option v-for="file in files" :key="file" :value="file">{{ file.slice(8, 27) }} UTC</option>
      </select>
      <UiButton v-if="selected" variant="danger" :disabled="busy" @click="run('restore')">{{
        zh ? '恢复' : 'Restore'
      }}</UiButton
      ><span role="status" class="text-xs">{{ status }}</span>
    </div>
  </UiPanel>
</template>
