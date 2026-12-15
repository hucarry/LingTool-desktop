<script setup lang="ts">
import { computed, nextTick, onMounted, onUnmounted, ref, useId, watch } from 'vue';
import { useToolsStore } from '../stores/tools';
import { useI18n } from '../composables/useI18n';
import { searchTools, useCatalogText } from './tools/toolCatalog';
import ToolTypeIcon from './icons/ToolTypeIcon.vue';
import UiOverlay from './ui/UiOverlay.vue';
import type { ToolItem } from '../types';

const store = useToolsStore();
const text = useCatalogText();
const { t } = useI18n();
const visible = ref(false);
const input = ref<HTMLInputElement>();
const dismiss = ref<HTMLButtonElement>();
const query = ref('');
const index = ref(0);
const listId = useId();
let previous: HTMLElement | null = null;
const results = computed(() => {
  const tools = searchTools(store.tools, query.value);
  if (query.value.trim()) return tools;
  const recent = store.recentTools(tools);
  const rest = tools.filter((tool) => !store.usageById.has(tool.id));
  return [
    ...recent,
    ...rest.filter((tool) => store.favoriteIds.has(tool.id)),
    ...rest.filter((tool) => !store.favoriteIds.has(tool.id)),
  ];
});
watch(results, () => {
  index.value = 0;
});

function open() {
  if (!visible.value) {
    previous = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    query.value = '';
    index.value = 0;
    visible.value = true;
    if (!store.loadingTools && !store.toolsLoaded && !store.tools.length) store.fetchTools();
  }
  void nextTick(() => {
    if (!visible.value) return;
    input.value?.focus();
    input.value?.select();
  });
}
function close() {
  visible.value = false;
  previous?.focus();
  previous = null;
}
function choose(tool?: ToolItem) {
  if (!tool) return;
  close();
  store.openTool(tool);
}
function shortcut(event: KeyboardEvent) {
  if (event.isComposing || event.defaultPrevented || event.altKey || event.shiftKey) return;
  if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') {
    event.preventDefault();
    if (!event.repeat) open();
  }
}
function navigate(event: KeyboardEvent) {
  if (event.isComposing) return;
  if (event.key === 'Escape') close();
  else if (event.key === 'Tab') {
    if (document.activeElement === input.value) dismiss.value?.focus();
    else input.value?.focus();
  } else if (event.key === 'Enter' && event.target === input.value)
    choose(results.value[index.value]);
  else if (event.key === 'ArrowUp' || event.key === 'ArrowDown') {
    const count = results.value.length;
    if (!count) return;
    index.value = (index.value + (event.key === 'ArrowDown' ? 1 : -1) + count) % count;
    document.getElementById(`${listId}-${index.value}`)?.scrollIntoView?.({ block: 'nearest' });
  } else return;
  event.preventDefault();
  event.stopPropagation();
}
onMounted(() => window.addEventListener('keydown', shortcut));
onUnmounted(() => window.removeEventListener('keydown', shortcut));
defineExpose({ open, close });
</script>

<template>
  <Teleport to="body">
    <UiOverlay v-if="visible" @click.self="close" @keydown="navigate">
      <section
        role="dialog"
        aria-modal="true"
        :aria-label="text.global"
        class="ui-panel mx-4 flex max-h-[75vh] w-full max-w-xl flex-col overflow-hidden bg-editor text-foreground shadow-xl"
      >
        <header class="flex items-center gap-3 border-b border-border px-4 py-3">
          <svg
            aria-hidden="true"
            viewBox="0 0 24 24"
            class="h-5 w-5 shrink-0 text-accent"
            fill="none"
            stroke="currentColor"
            stroke-width="2"
          >
            <circle cx="10" cy="10" r="7" />
            <path d="m15 15 6 6" />
          </svg>
          <input
            ref="input"
            v-model="query"
            role="combobox"
            aria-autocomplete="list"
            aria-expanded="true"
            :aria-controls="listId"
            :aria-activedescendant="results.length ? `${listId}-${index}` : undefined"
            :aria-label="text.global"
            :placeholder="text.search"
            class="min-w-0 flex-1 bg-transparent text-sm outline-none"
          />
          <button
            ref="dismiss"
            class="rounded-chip border border-border px-2 py-1 text-xs text-muted"
            :aria-label="text.close"
            @click="close"
          >
            Esc
          </button>
        </header>
        <div v-if="!results.length" role="status" class="p-8 text-center text-sm text-muted">
          {{
            store.loadingTools
              ? text.loading
              : store.tools.length
                ? t('tools.noMatch')
                : t('tools.emptyTitle')
          }}
        </div>
        <ul :id="listId" role="listbox" :aria-label="text.global" class="min-h-0 overflow-auto p-2">
          <li
            v-for="(tool, i) in results"
            :id="`${listId}-${i}`"
            :key="tool.id"
            role="option"
            :aria-selected="index === i"
            class="flex cursor-pointer items-center gap-3 rounded-field border px-3 py-2"
            :class="index === i ? 'border-accent bg-sidebar' : 'border-transparent'"
            @mousemove="index = i"
            @mousedown.prevent
            @click="choose(tool)"
          >
            <ToolTypeIcon :type="tool.type" />
            <div class="min-w-0 flex-1">
              <div class="truncate text-sm font-semibold">{{ tool.name }}</div>
              <div class="truncate text-xs text-muted">{{ tool.id }} · {{ tool.path }}</div>
            </div>
            <span v-if="!tool.valid" class="text-xs text-warning">{{
              t('tools.invalidPath')
            }}</span>
            <span
              v-if="store.favoriteIds.has(tool.id)"
              class="text-accent"
              :aria-label="text.favorites"
              >★</span
            >
          </li>
        </ul>
        <footer class="border-t border-border px-4 py-2 text-xs text-muted">{{ text.keys }}</footer>
      </section>
    </UiOverlay>
  </Teleport>
</template>
