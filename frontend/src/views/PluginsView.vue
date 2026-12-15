<script setup lang="ts">
import { computed, defineAsyncComponent, onMounted, ref } from 'vue';
import { RouterLink } from 'vue-router';
import { platform } from '../services/platform';
import { useToolsStore } from '../stores/tools';
import { useI18n } from '../composables/useI18n';
import UiButton from '../components/ui/UiButton.vue';
import UiBadge from '../components/ui/UiBadge.vue';
import UiInput from '../components/ui/UiInput.vue';
import UiSelect from '../components/ui/UiSelect.vue';
import PluginDetails from '../components/plugins/PluginDetails.vue';
import type { PluginInfo } from '../components/plugins/PluginDetails.vue';

const PluginStudio = defineAsyncComponent(() => import('../components/PluginStudio.vue'));
const PluginRepository = defineAsyncComponent(() => import('../components/PluginRepository.vue'));
const tab = ref<'installed' | 'repository' | 'studio'>('installed');
function installed() {
  tools.fetchTools();
  void perform(refresh);
}
const { locale } = useI18n();
const text = (zh: string, en: string) => (locale.value === 'en-US' ? en : zh);
const tools = useToolsStore();
const items = ref<PluginInfo[]>([]);
const query = ref('');
const category = ref<string | null>(null);
const status = ref('');
const busy = ref(false);
const error = ref('');
const notice = ref('');
const dragging = ref(false);
const categories = computed(() => [...new Set(items.value.map((p) => p.category || ''))].sort());
const filtered = computed(() =>
  items.value.filter(
    (p) =>
      (category.value === null || (p.category || '') === category.value) &&
      (!status.value || p.enabled === (status.value === 'on')) &&
      [p.id, p.name, p.description, p.author, p.category]
        .join(' ')
        .toLowerCase()
        .includes(query.value.trim().toLowerCase())
  )
);
const modal = ref<HTMLDialogElement>();
const current = ref<PluginInfo>();
const step = ref<'details' | 'install' | 'rollback' | 'uninstall'>('details');
const path = ref('');
const previous = computed(() => items.value.find((p) => p.id === current.value?.id));
const installLabel = computed(() =>
  previous.value ? text('升级', 'Upgrade') : text('安装', 'Install')
);
async function perform(task: () => Promise<void>) {
  if (busy.value) return;
  error.value = notice.value = '';
  busy.value = true;
  try {
    await task();
  } catch (e) {
    error.value = e instanceof Error ? e.message : String(e);
  } finally {
    busy.value = false;
  }
}
async function refresh() {
  items.value = await platform<PluginInfo[]>('plugins', 'list');
  if (category.value !== null && !categories.value.includes(category.value)) category.value = null;
}
onMounted(() => perform(refresh));
function show(p: PluginInfo, mode: typeof step.value) {
  current.value = p;
  step.value = mode;
  error.value = '';
  if (!modal.value?.open) modal.value?.showModal();
}
function close() {
  modal.value?.close();
  current.value = undefined;
  error.value = '';
  path.value = '';
}
function stage(file: File) {
  return new Promise<string>((resolve, reject) => {
    const reader = new FileReader();
    reader.onerror = () => reject(reader.error);
    reader.onload = () => resolve(String(reader.result).split(',')[1] ?? '');
    reader.readAsDataURL(file);
  }).then((base64) => platform<string>('dialog', 'stage', { base64 }));
}
function choose(expected?: string, file?: File) {
  return perform(async () => {
    const selected = file ? await stage(file) : await platform<string>('dialog', 'open');
    if (!selected) return;
    const plugin = await platform<PluginInfo>('plugins', 'inspect', { path: selected });
    if (!plugin?.id || (expected && plugin.id !== expected))
      throw new Error(text('插件 ID 无效或不匹配', 'Invalid or mismatched plugin ID'));
    path.value = selected;
    show(plugin, 'install');
  });
}
function drop(event: DragEvent) {
  dragging.value = false;
  if (tab.value !== 'installed') return;
  if (busy.value || current.value) return;
  const files = event.dataTransfer?.files;
  if (files?.length !== 1 || !files[0]?.name.toLowerCase().endsWith('.toolhub')) {
    error.value = text('请拖入单个 .toolhub 文件', 'Drop one .toolhub file');
    return;
  }
  if (files[0].size > 36 * 1024 * 1024) {
    error.value = text(
      '超过拖放大小限制，请点击导入插件选择文件',
      'File too large for drag and drop. Use Import plugin instead.'
    );
    return;
  }
  void choose(undefined, files[0]);
}
function exportPlugin(id: string) {
  return perform(async () => {
    const target = await platform<string>('dialog', 'save');
    if (!target) return;
    await platform('plugins', 'export', { id, path: target });
    close();
    notice.value = text('已导出至 ', 'Exported to ') + target;
  });
}
function change(
  p: PluginInfo,
  action: 'enable' | 'disable' | 'rollback' | 'uninstall' | 'install'
) {
  return perform(async () => {
    await platform(
      'plugins',
      action,
      action === 'install'
        ? { id: p.id, path: path.value, confirm: true }
        : { id: p.id, confirm: true }
    );
    close();
    notice.value = `${p.name} · ${text('操作成功', 'Done')}`;
    tools.fetchTools();
    await refresh();
  });
}
</script>
<template>
  <section
    class="h-full overflow-auto p-5 text-sm text-foreground"
    :class="{ 'bg-accent-soft': dragging && tab === 'installed' }"
    @dragover.prevent="dragging = true"
    @dragleave.self="dragging = false"
    @drop.prevent="drop"
  >
    <header class="flex flex-wrap items-center gap-3">
      <h1 class="mr-auto text-xl font-semibold">
        {{ text('插件管理', 'Plugins') }}
        <span class="text-sm text-muted">{{ filtered.length }} / {{ items.length }}</span>
      </h1>
      <UiButton v-if="tab === 'installed'" :disabled="busy" @click="perform(refresh)">{{
        text('刷新', 'Refresh')
      }}</UiButton>
      <UiButton v-if="tab === 'installed'" variant="primary" :disabled="busy" @click="choose()"
        >＋ {{ text('导入插件', 'Import plugin') }}</UiButton
      >
    </header>
    <nav
      class="my-4 flex flex-wrap gap-2 border-b border-border pb-3"
      :aria-label="text('插件页面', 'Plugin sections')"
    >
      <button
        v-for="item in ['installed', 'repository', 'studio'] as const"
        :key="item"
        type="button"
        :disabled="busy"
        :aria-pressed="tab === item"
        class="rounded-field px-3 py-1.5 font-medium hover:bg-accent-soft"
        :class="tab === item ? 'bg-accent-soft text-accent' : 'text-muted'"
        @click="tab = item"
      >
        {{
          item === 'installed'
            ? text('已安装', 'Installed')
            : item === 'repository'
              ? text('插件仓库', 'Repository')
              : text('开发工作台', 'Studio')
        }}
      </button>
    </nav>
    <KeepAlive>
      <PluginRepository v-if="tab === 'repository'" @installed="installed" />
      <PluginStudio v-else-if="tab === 'studio'" />
    </KeepAlive>
    <template v-if="tab === 'installed'">
      <button
        type="button"
        class="my-4 w-full rounded-panel border border-dashed border-accent/50 bg-accent-soft p-4 text-accent"
        :disabled="busy"
        @click="choose()"
      >
        {{
          text(
            '1/2 选择安装包 · 拖入 .toolhub 文件或点击浏览',
            '1/2 Choose package · Drop a .toolhub file or click to browse'
          )
        }}
      </button>
      <div class="flex flex-wrap items-center gap-2">
        <div class="min-w-48 flex-1">
          <UiInput
            v-model="query"
            type="search"
            :placeholder="
              text('搜索名称、作者、描述或 ID', 'Search name, author, description or ID')
            "
          />
        </div>
        <div>
          <UiSelect v-model="status" :aria-label="text('状态', 'Status')"
            ><option value="">{{ text('全部状态', 'All statuses') }}</option>
            <option value="on">{{ text('已启用', 'Enabled') }}</option>
            <option value="off">{{ text('已停用', 'Disabled') }}</option></UiSelect
          >
        </div>
      </div>
      <nav class="my-4 flex flex-wrap gap-2" :aria-label="text('分类', 'Categories')">
        <UiButton
          size="sm"
          :variant="category === null ? 'primary' : 'default'"
          @click="category = null"
          >{{ text('全部', 'All') }}</UiButton
        ><UiButton
          v-for="c in categories"
          :key="c"
          size="sm"
          :variant="category === c ? 'primary' : 'default'"
          @click="category = c"
          >{{ c || text('未分类', 'Uncategorized') }}</UiButton
        >
      </nav>
      <p v-if="notice" role="status" class="mb-3 break-all text-accent">{{ notice }}</p>
      <p v-if="error && !current" role="alert" class="mb-3 text-danger">{{ error }}</p>
      <p v-if="busy && !current" role="status">{{ text('处理中…', 'Working…') }}</p>
      <p v-else-if="!filtered.length && !error" class="py-12 text-center text-muted">
        {{
          items.length
            ? text('没有匹配的插件', 'No matching plugins')
            : text('还没有安装插件', 'No plugins installed')
        }}
      </p>
      <div class="grid grid-cols-[repeat(auto-fill,minmax(min(100%,320px),1fr))] gap-3">
        <article
          v-for="p in filtered"
          :key="p.id"
          class="flex min-w-0 flex-col gap-3 rounded-panel border border-border bg-sidebar p-4"
        >
          <div class="flex items-center gap-3">
            <img
              v-if="p.icon?.startsWith('data:image/')"
              :src="p.icon"
              alt=""
              class="h-10 w-10 rounded-field object-contain"
            />
            <span
              v-else
              class="grid h-10 w-10 shrink-0 place-items-center rounded-field bg-accent-soft font-bold text-accent"
              >{{ p.name?.slice(0, 2) }}</span
            >
            <div class="min-w-0 flex-1">
              <h2 class="truncate font-semibold">{{ p.name }}</h2>
              <p class="truncate text-xs text-muted">{{ p.version }} · {{ p.author || p.id }}</p>
            </div>
            <UiBadge :tone="p.enabled ? 'success' : 'default'">{{
              p.enabled ? text('已启用', 'Enabled') : text('已停用', 'Disabled')
            }}</UiBadge>
          </div>
          <p class="line-clamp-2 flex-1 break-words text-muted">{{ p.description || p.id }}</p>
          <div class="flex flex-wrap items-center gap-2">
            <span class="mr-auto text-xs text-muted"
              >{{ p.category || text('未分类', 'Uncategorized') }} · {{ p.runtime?.type }}</span
            >
            <UiButton
              size="sm"
              :disabled="busy || (!p.enabled && p.compatible === false)"
              @click="change(p, p.enabled ? 'disable' : 'enable')"
              >{{ p.enabled ? text('停用', 'Disable') : text('启用', 'Enable') }}</UiButton
            >
            <UiButton size="sm" :disabled="busy" @click="show(p, 'details')">{{
              text('详情', 'Details')
            }}</UiButton>
          </div>
        </article>
      </div>
      <dialog
        ref="modal"
        class="m-auto max-h-[90vh] w-[min(540px,92vw)] overflow-auto rounded-panel border border-border bg-sidebar p-5 text-foreground backdrop:bg-black/40"
        @cancel.prevent="!busy && close()"
        @drop.prevent.stop
        @dragover.prevent
      >
        <template v-if="current">
          <header class="mb-4 flex items-center justify-between">
            <h2 class="font-semibold">
              {{
                step === 'install'
                  ? text('安装向导 · 2/2 核对安装包', 'Setup · 2/2 Review package')
                  : text('插件详情', 'Plugin details')
              }}
            </h2>
            <UiButton :disabled="busy" size="sm" @click="close">{{
              text('关闭', 'Close')
            }}</UiButton>
          </header>
          <PluginDetails :plugin="current" />
          <p v-if="error" role="alert" class="my-3 text-danger">{{ error }}</p>
          <fieldset
            :disabled="busy"
            class="mt-4 flex flex-wrap items-center justify-end gap-2 border-t border-border pt-4"
          >
            <template v-if="step === 'details'">
              <RouterLink
                v-if="!busy"
                class="mr-auto text-accent"
                :to="{ path: '/runtimes', query: { id: current.id } }"
                >{{ text('运行环境', 'Runtime') }}</RouterLink
              >
              <UiButton @click="exportPlugin(current.id)">{{ text('导出', 'Export') }}</UiButton>
              <UiButton @click="choose(current.id)">{{ text('升级', 'Upgrade') }}</UiButton>
              <UiButton
                :disabled="current.canRollback === false"
                :title="
                  current.canRollback === false
                    ? text('没有历史版本', 'No previous version')
                    : undefined
                "
                @click="step = 'rollback'"
                >{{ text('回滚', 'Roll back') }}</UiButton
              >
              <UiButton variant="danger" @click="step = 'uninstall'">{{
                text('卸载', 'Uninstall')
              }}</UiButton>
            </template>
            <template v-else-if="step === 'install'">
              <p class="w-full break-all text-xs text-muted">{{ path }}</p>
              <strong v-if="previous" class="w-full"
                >{{ text('替换现有版本', 'Replace installed version') }} · {{ previous.version }} →
                {{ current.version }}</strong
              >
              <p class="w-full">
                {{
                  text(
                    '插件可以在本机执行代码。请确认你信任此来源。',
                    'Plugins can run code on this device. Confirm that you trust this source.'
                  )
                }}
              </p>
              <UiButton @click="close">{{ text('取消', 'Cancel') }}</UiButton
              ><UiButton
                variant="primary"
                :disabled="current.compatible === false"
                @click="change(current, 'install')"
                >{{ installLabel }}</UiButton
              >
            </template>
            <template v-else>
              <p class="w-full">
                {{
                  step === 'rollback'
                    ? text('恢复上一个版本？', 'Restore the previous version?')
                    : text('从本机卸载此插件？', 'Uninstall this plugin from this device?')
                }}
              </p>
              <UiButton @click="step = 'details'">{{ text('取消', 'Cancel') }}</UiButton
              ><UiButton variant="danger" @click="change(current, step)">{{
                text('确认', 'Confirm')
              }}</UiButton>
            </template>
          </fieldset>
        </template>
      </dialog>
    </template>
  </section>
</template>
