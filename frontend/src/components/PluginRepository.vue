<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import {
  repositoryApi,
  type Catalog,
  type Entry,
  type RepositoryQuery,
} from '../services/pluginApi';
import { useI18n } from '../composables/useI18n';
import UiButton from './ui/UiButton.vue';
import UiInput from './ui/UiInput.vue';
import UiSelect from './ui/UiSelect.vue';

const emit = defineEmits<{ installed: [id: string] }>();
const { locale } = useI18n();
const t = (zh: string, en: string) => (locale.value === 'en-US' ? en : zh);
const catalog = ref<Catalog>({ source: '', items: [], warnings: [], hubVersion: '' });
const source = ref('');
const query = ref('');
const category = ref('');
const favorites = ref(false);
const updates = ref(false);
const busy = ref(false);
const error = ref('');
const notice = ref('');
const selected = ref<Entry>();
const modal = ref<HTMLDialogElement>();
const categories = computed(() =>
  [...new Set(catalog.value.items.map((p) => p.category).filter(Boolean))].sort()
);
const filtered = computed(() =>
  catalog.value.items.filter(
    (p) =>
      (!category.value || category.value === p.category) &&
      (!favorites.value || p.favorite) &&
      (!updates.value || p.updateAvailable) &&
      [p.id, p.name, p.category, p.author, p.description]
        .join(' ')
        .toLowerCase()
        .includes(query.value.trim().toLowerCase())
  )
);
async function run(work: () => Promise<void>) {
  if (busy.value) return;
  busy.value = true;
  error.value = notice.value = '';
  try {
    await work();
  } catch (e) {
    error.value = e instanceof Error ? e.message : String(e);
  } finally {
    busy.value = false;
  }
}
async function load(...query: RepositoryQuery) {
  const [action] = query;
  const data = await repositoryApi.query(...query);
  catalog.value = data;
  if (action !== 'favorite') source.value = data.source;
  if (!categories.value.includes(category.value)) category.value = '';
  if (action === 'checkUpdates') {
    const count = new Set(data.items.filter((p) => p.updateAvailable).map((p) => p.id)).size;
    notice.value = t(`有 ${count} 个插件可升级`, `${count} plugins with updates`);
  }
}
onMounted(() => run(() => load('list')));
function show(p: Entry) {
  error.value = '';
  selected.value = p;
  modal.value?.showModal();
}
function close() {
  modal.value?.close();
  selected.value = undefined;
  error.value = '';
}
function install(p: Entry) {
  return run(async () => {
    const { id, version, sha256, url } = p;
    await repositoryApi.install({ id, version, sha256, url, confirm: true });
    close();
    emit('installed', id);
    notice.value = t('安装成功', 'Installed') + ` · ${p.name} ${version}`;
    await load('list');
  });
}
</script>
<template>
  <section class="space-y-3 text-sm" :aria-busy="busy">
    <fieldset :disabled="busy" class="min-w-0 space-y-3">
      <form
        class="flex flex-wrap items-center gap-2"
        @submit.prevent="run(() => load('refresh', { source: source.trim() }))"
      >
        <UiInput
          v-model="source"
          class="min-w-48 flex-1"
          :aria-label="t('仓库地址', 'Repository source')"
          :placeholder="
            t('本地仓库绝对目录或 HTTPS 索引地址', 'Absolute folder path or HTTPS index URL')
          "
        />
        <UiButton type="submit" variant="primary" :disabled="!source.trim()">{{
          t('加载仓库', 'Load repository')
        }}</UiButton>
        <UiButton
          :disabled="!catalog.source || source.trim() !== catalog.source"
          @click="run(() => load('checkUpdates'))"
          >{{ t('检查更新', 'Check for updates') }}</UiButton
        >
      </form>
      <template v-if="catalog.source">
        <p class="break-all text-xs text-muted">
          {{ t('当前仓库', 'Active repository') }} · {{ catalog.source }}
        </p>
        <div class="flex flex-wrap items-center gap-3">
          <UiInput
            v-model="query"
            type="search"
            class="flex-1"
            :placeholder="t('搜索插件、作者或描述', 'Search plugins, authors or descriptions')"
            :aria-label="t('搜索插件', 'Search plugins')"
          />
          <UiSelect v-model="category" :aria-label="t('分类', 'Category')"
            ><option value="">{{ t('全部分类', 'All categories') }}</option>
            <option v-for="c in categories" :key="c" :value="c">{{ c }}</option></UiSelect
          >
          <label
            ><input v-model="favorites" type="checkbox" /> {{ t('只看收藏', 'Favorites') }}</label
          >
          <label><input v-model="updates" type="checkbox" /> {{ t('可升级', 'Updates') }}</label>
        </div>
      </template>
    </fieldset>
    <p v-if="busy" role="status">{{ t('处理中…', 'Working…') }}</p>
    <p v-if="error && !selected" class="text-danger" role="alert">{{ error }}</p>
    <p v-if="notice" role="status">{{ notice }}</p>
    <details v-if="catalog.warnings.length" class="break-all text-muted">
      <summary>
        {{ t('已跳过无效条目', 'Skipped invalid entries') }} ({{ catalog.warnings.length }})
      </summary>
      <p v-for="warning in catalog.warnings" :key="warning">{{ warning }}</p>
    </details>
    <p v-if="!catalog.source && !busy" class="text-muted">
      {{
        t(
          '选择包含插件子目录、.toolhub 或 .zip 包的目录，或输入可信的 HTTPS 索引地址。',
          'Enter a folder containing plugin folders, .toolhub or .zip files, or a trusted HTTPS index URL.'
        )
      }}
    </p>
    <p v-else-if="!filtered.length && !busy" class="text-muted">
      {{ t('没有匹配的插件', 'No matching plugins') }}
    </p>
    <div class="grid grid-cols-[repeat(auto-fill,minmax(min(100%,300px),1fr))] gap-3">
      <article
        v-for="p in filtered"
        :key="p.url + p.id"
        class="flex min-w-0 flex-col gap-2 rounded-panel border border-border p-4"
      >
        <header class="flex items-center justify-between gap-2">
          <strong class="break-all">{{ p.name }} · {{ p.version }}</strong>
          <UiButton
            size="sm"
            :disabled="busy"
            :aria-pressed="p.favorite"
            @click="run(() => load('favorite', { id: p.id, favorite: !p.favorite }))"
            >{{ p.favorite ? t('★ 已收藏', '★ Saved') : t('☆ 收藏', '☆ Save') }}</UiButton
          >
        </header>
        <p class="truncate text-xs text-muted">
          {{ [p.category, p.author, p.id].filter(Boolean).join(' · ') }}
        </p>
        <p class="line-clamp-2 break-words">{{ p.description }}</p>
        <footer class="mt-auto flex items-center justify-between gap-2">
          <span :class="p.compatible ? 'text-accent' : 'text-danger'">{{
            !p.compatible
              ? t('不兼容', 'Incompatible')
              : p.updateAvailable
                ? t('可升级', 'Update available')
                : p.installedVersion
                  ? t('已安装', 'Installed') + ' ' + p.installedVersion
                  : ''
          }}</span>
          <UiButton :disabled="busy" size="sm" @click="show(p)">{{
            t('详情', 'Details')
          }}</UiButton>
        </footer>
      </article>
    </div>
    <dialog
      ref="modal"
      class="m-auto max-h-[90vh] w-[min(540px,92vw)] space-y-3 overflow-auto rounded-panel border border-border bg-sidebar p-5 break-all text-foreground backdrop:bg-black/40"
      @cancel.prevent="!busy && close()"
      @drop.prevent.stop
      @dragover.prevent
    >
      <template v-if="selected">
        <h3 class="text-lg font-semibold">{{ selected.name }} · {{ selected.version }}</h3>
        <p>{{ [selected.id, selected.author, selected.category].filter(Boolean).join(' · ') }}</p>
        <p>{{ selected.description }}</p>
        <p :class="{ 'text-danger': !selected.compatible }">
          ToolHub {{ catalog.hubVersion }} · {{ selected.minHubVersion || '*' }} –
          {{ selected.maxHubVersion || '*' }} ·
          {{ selected.compatible ? t('兼容', 'Compatible') : t('不兼容', 'Incompatible') }}
        </p>
        <p v-if="selected.installedVersion">
          {{ t('已安装', 'Installed') }} {{ selected.installedVersion }}
        </p>
        <p class="text-xs text-muted">{{ selected.url }}</p>
        <p class="font-mono text-xs">SHA-256 · {{ selected.sha256 }}</p>
        <p v-if="selected.compatible && (!selected.installedVersion || selected.updateAvailable)">
          {{
            t(
              '插件可在本机执行代码。请核对来源和校验值，仅安装可信插件。',
              'Plugins can run code on this device. Check the source and digest before installing.'
            )
          }}
        </p>
        <p v-if="error" role="alert" class="text-danger">{{ error }}</p>
        <div class="flex justify-end gap-2">
          <UiButton :disabled="busy" @click="close">{{ t('关闭', 'Close') }}</UiButton>
          <UiButton
            v-if="selected.compatible && (!selected.installedVersion || selected.updateAvailable)"
            variant="primary"
            :disabled="busy"
            @click="install(selected)"
            >{{
              selected.updateAvailable
                ? t('确认升级', 'Confirm upgrade')
                : t('确认安装', 'Confirm install')
            }}</UiButton
          >
        </div>
      </template>
    </dialog>
  </section>
</template>
