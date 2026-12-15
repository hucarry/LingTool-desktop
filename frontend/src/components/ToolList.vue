<script setup lang="ts">
import { computed, defineAsyncComponent, ref, watch } from 'vue';

import { useToolsStore } from '../stores/tools';
import { searchTools, useCatalogText } from './tools/toolCatalog';
import ToolCard from './tools/ToolCard.vue';
import ToolListToolbar from './tools/ToolListToolbar.vue';
import UiButton from './ui/UiButton.vue';
import { useI18n } from '../composables/useI18n';
import type { AddToolPayload, ToolItem } from '../types';

const ToolEditDialog = defineAsyncComponent(() => import('./ToolEditDialog.vue'));

const props = defineProps<{
  tools: ToolItem[];
  loading?: boolean;
  updating?: boolean;
  deleting?: boolean;
  editToolPathSelection?: string;
  editToolRuntimeSelection?: string;
}>();

const emit = defineEmits<{
  (e: 'openTool', tool: ToolItem): void;
  (e: 'runTool', tool: ToolItem): void;
  (e: 'createTool'): void;
  (e: 'refresh'): void;
  (e: 'updateTool', payload: AddToolPayload): void;
  (e: 'deleteTools', toolIds: string[]): void;
  (e: 'pickEditToolPath', payload: { defaultPath?: string; toolType?: string }): void;
  (e: 'pickEditToolRuntime', payload: { defaultPath?: string; toolType?: string }): void;
}>();

const keyword = ref('');
const selectedIds = ref<string[]>([]);
const editVisible = ref(false);
const editingToolId = ref('');
const filterMode = ref<'all' | 'ready' | 'invalid' | 'favorites' | 'recent' | 'popular'>('all');
const pendingSelectionFallbackId = ref('');

const { t } = useI18n();

const store = useToolsStore();
const text = useCatalogText();
const searchedTools = computed(() => searchTools(props.tools, keyword.value));
const favorites = computed(() => props.tools.filter((tool) => store.favoriteIds.has(tool.id)));
const recent = computed(() => store.recentTools(props.tools));
const launches = computed(() =>
  props.tools.reduce((sum, tool) => sum + (store.usageById.get(tool.id)?.count ?? 0), 0)
);
const visibleTools = computed(() => {
  if (filterMode.value === 'favorites') return searchTools(favorites.value, keyword.value);
  if (filterMode.value === 'recent') return searchTools(recent.value, keyword.value);
  if (filterMode.value === 'popular')
    return [...searchTools(recent.value, keyword.value)].sort(
      (a, b) => (store.usageById.get(b.id)?.count ?? 0) - (store.usageById.get(a.id)?.count ?? 0)
    );
  if (filterMode.value === 'invalid') {
    return searchedTools.value.filter((tool) => !tool.valid);
  }

  if (filterMode.value === 'ready') {
    return searchedTools.value.filter((tool) => tool.valid);
  }

  return searchedTools.value;
});

const emptyState = computed(() => {
  if (!props.tools.length) return [t('tools.emptyTitle'), text.value.empty];
  if (hasActiveSearch.value) return [t('tools.noMatch'), text.value.clear];
  if (filterMode.value === 'favorites') return [text.value.emptyFavorites, text.value.starHint];
  if (filterMode.value === 'recent' || filterMode.value === 'popular')
    return [text.value.emptyRecent, text.value.recentHint];
  return [
    t('tools.noMatch'),
    t(filterMode.value === 'ready' ? 'tools.emptyReadyHint' : 'tools.emptyInvalidHint'),
  ];
});

const selectedCount = computed(() => selectedIds.value.length);
const selectedSet = computed(() => new Set(selectedIds.value));
const hasActiveSearch = computed(() => keyword.value.trim().length > 0);
const invalidTotalCount = computed(() => props.tools.filter((tool) => !tool.valid).length);
const readyTotalCount = computed(() => props.tools.filter((tool) => tool.valid).length);
const allVisibleSelected = computed(() => {
  return (
    visibleTools.value.length > 0 &&
    visibleTools.value.every((tool) => selectedSet.value.has(tool.id))
  );
});
const editingTool = computed(() => {
  return editingToolId.value
    ? (props.tools.find((tool) => tool.id === editingToolId.value) ?? null)
    : null;
});

watch(
  () => props.tools,
  (nextTools) => {
    const liveIds = new Set(nextTools.map((item) => item.id));
    selectedIds.value = selectedIds.value.filter((id) => liveIds.has(id));

    if (pendingSelectionFallbackId.value) {
      if (liveIds.has(pendingSelectionFallbackId.value)) {
        selectedIds.value = [pendingSelectionFallbackId.value];
      }
      pendingSelectionFallbackId.value = '';
    }

    if (editingToolId.value && !liveIds.has(editingToolId.value)) {
      editingToolId.value = '';
      editVisible.value = false;
    }
  }
);

function toggleSelect(toolId: string, checked: boolean): void {
  const next = new Set(selectedIds.value);
  if (checked) {
    next.add(toolId);
  } else {
    next.delete(toolId);
  }

  selectedIds.value = Array.from(next);
}

function toggleSelectAllVisible(checked: boolean): void {
  if (!checked) {
    const visibleIds = new Set(visibleTools.value.map((tool) => tool.id));
    selectedIds.value = selectedIds.value.filter((id) => !visibleIds.has(id));
    return;
  }

  const next = new Set(selectedIds.value);
  visibleTools.value.forEach((tool) => next.add(tool.id));
  selectedIds.value = Array.from(next);
}

function openEdit(tool: ToolItem): void {
  editingToolId.value = tool.id;
  editVisible.value = true;
}

function openEditSelected(): void {
  if (selectedIds.value.length !== 1) {
    return;
  }

  const target = props.tools.find((tool) => tool.id === selectedIds.value[0]);
  if (target) {
    openEdit(target);
  }
}

function deleteSingleTool(tool: ToolItem): void {
  if (typeof window !== 'undefined' && !window.confirm(t('tools.confirmDeleteMessage'))) {
    return;
  }
  emit('deleteTools', [tool.id]);
}

function deleteSelected(): void {
  if (selectedIds.value.length === 0) {
    return;
  }

  if (typeof window !== 'undefined' && !window.confirm(t('tools.confirmDeleteMessage'))) {
    return;
  }

  const deletingIds = new Set(selectedIds.value);
  pendingSelectionFallbackId.value =
    visibleTools.value.find((tool) => !deletingIds.has(tool.id))?.id ?? '';
  emit('deleteTools', [...selectedIds.value]);
  selectedIds.value = [];
}
</script>

<template>
  <section class="ui-panel flex h-full min-h-0 flex-col gap-2 overflow-hidden bg-editor p-3">
    <ToolListToolbar
      :keyword="keyword"
      :favorites="favorites.length"
      :recent="recent.length"
      :launches="launches"
      :layout="store.layout"
      :selected-count="selectedCount"
      :all-visible-selected="allVisibleSelected"
      :visible-count="visibleTools.length"
      :total-count="tools.length"
      :ready-count="readyTotalCount"
      :invalid-count="invalidTotalCount"
      :filter-mode="filterMode"
      :has-active-search="hasActiveSearch"
      :can-edit-selection="selectedCount === 1"
      :deleting="deleting"
      @layout="store.setLayout"
      @update:keyword="keyword = $event"
      @toggle-select-all="toggleSelectAllVisible"
      @set-filter-mode="filterMode = $event"
      @create-tool="emit('createTool')"
      @refresh="emit('refresh')"
      @edit-selected="openEditSelected"
      @delete-selected="deleteSelected"
      @clear-search="keyword = ''"
    />

    <div class="relative min-h-0 flex-1 overflow-auto" :aria-busy="loading">
      <TransitionGroup
        name="list"
        tag="div"
        class="relative grid items-stretch p-1"
        :class="store.layout === 'cards' ? 'catalog-grid gap-3' : 'grid-cols-1 gap-1.5'"
      >
        <ToolCard
          v-for="tool in visibleTools"
          :key="tool.id"
          :compact="store.layout === 'list'"
          :favorite="store.favoriteIds.has(tool.id)"
          :usage="store.usageById.get(tool.id)"
          :tool="tool"
          :selected="selectedSet.has(tool.id)"
          :busy="updating && editingToolId === tool.id"
          @favorite="store.toggleFavorite(tool.id)"
          @open="emit('openTool', tool)"
          @toggle-select="toggleSelect(tool.id, $event)"
          @edit="openEdit(tool)"
          @delete="deleteSingleTool(tool)"
          @run="emit('runTool', tool)"
        />

        <div
          v-if="visibleTools.length === 0 && !loading"
          key="__empty__"
          role="status"
          class="col-span-full flex min-h-56 items-center justify-center rounded-panel border border-dashed border-border bg-empty p-6"
        >
          <div class="flex max-w-md flex-col items-center gap-3 text-center">
            <p class="text-sm font-semibold text-foreground">
              {{ emptyState[0] }}
            </p>
            <p class="text-sm leading-6 text-muted">{{ emptyState[1] }}</p>
            <div class="flex flex-wrap justify-center gap-2">
              <UiButton v-if="hasActiveSearch" @click="keyword = ''">{{
                t('tools.clearSearch')
              }}</UiButton>
              <UiButton v-if="filterMode !== 'all'" @click="filterMode = 'all'">{{
                t('tools.showAll')
              }}</UiButton>
              <UiButton @click="emit('refresh')">{{ t('python.refresh') }}</UiButton>
              <UiButton variant="primary" @click="emit('createTool')">{{
                t('app.menu.addTool')
              }}</UiButton>
            </div>
          </div>
        </div>
      </TransitionGroup>

      <div
        v-if="loading"
        role="status"
        class="sticky bottom-0 flex items-center justify-center gap-2 rounded-panel bg-editor p-3 text-sm text-muted"
      >
        <span
          class="h-4 w-4 motion-safe:animate-spin rounded-full border-2 border-border-soft border-t-accent"
        />
        {{ tools.length ? text.refresh : text.loading }}
      </div>
      <div
        v-if="loading && !tools.length"
        aria-hidden="true"
        class="grid gap-3 p-1 motion-safe:animate-pulse"
        :class="store.layout === 'cards' ? 'catalog-grid' : 'grid-cols-1'"
      >
        <div
          v-for="i in 6"
          :key="i"
          class="rounded-panel border border-border bg-sidebar p-3"
          :class="store.layout === 'cards' ? 'h-28' : 'h-14'"
        >
          <div class="mb-2 h-3 w-1/3 rounded bg-border" />
          <div class="h-2 w-2/3 rounded bg-border" />
        </div>
      </div>
    </div>

    <ToolEditDialog
      v-if="editVisible"
      v-model:visible="editVisible"
      :tool="editingTool"
      :updating="updating"
      :edit-tool-path-selection="editToolPathSelection"
      :edit-tool-runtime-selection="editToolRuntimeSelection"
      @save="(payload: AddToolPayload) => emit('updateTool', payload)"
      @pick-tool-path="(payload) => emit('pickEditToolPath', payload)"
      @pick-tool-runtime="(payload) => emit('pickEditToolRuntime', payload)"
    />
  </section>
</template>

<style scoped>
.catalog-grid {
  grid-template-columns: repeat(auto-fill, minmax(min(100%, 245px), 1fr));
}
.list-move,
.list-enter-active,
.list-leave-active {
  transition: all 0.3s ease;
}
.list-enter-from,
.list-leave-to {
  opacity: 0;
  transform: translateY(15px);
}
.list-leave-active {
  position: absolute;
  z-index: -1;
}
</style>
