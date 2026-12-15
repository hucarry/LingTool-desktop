<script setup lang="ts">
import { useCatalogText } from './toolCatalog';
import ToolTypeIcon from '../icons/ToolTypeIcon.vue';
import UiBadge from '../ui/UiBadge.vue';
import UiButton from '../ui/UiButton.vue';
import { useI18n } from '../../composables/useI18n';
import type { ToolItem } from '../../types';

defineProps<{
  tool: ToolItem;
  selected: boolean;
  busy?: boolean;
  compact?: boolean;
  favorite?: boolean;
  usage?: { count: number; lastUsed: number };
}>();

const emit = defineEmits<{
  (e: 'favorite'): void;
  (e: 'open'): void;
  (e: 'toggleSelect', checked: boolean): void;
  (e: 'edit'): void;
  (e: 'run'): void;
  (e: 'delete'): void;
}>();

const text = useCatalogText();
const { t, locale } = useI18n();
</script>

<template>
  <article
    :class="compact ? 'compact' : 'min-h-[96px] hover:-translate-y-0.5'"
    class="flex h-full min-w-0 cursor-pointer flex-col justify-between rounded-panel border border-border bg-sidebar p-2.5 transition hover:border-accent"
    @click="emit('open')"
  >
    <header class="flex items-start justify-between gap-2">
      <div class="flex min-w-0 items-center gap-1.5">
        <input
          type="checkbox"
          :aria-label="`${text.select} ${tool.name}`"
          :checked="selected"
          @click.stop
          @change="emit('toggleSelect', ($event.target as HTMLInputElement).checked)"
        />
        <h3 class="truncate text-[13px] font-semibold text-foreground">
          <button
            class="max-w-full truncate align-middle"
            :title="tool.name"
            @click.stop="emit('open')"
          >
            {{ tool.name }}
          </button>
        </h3>
      </div>

      <div class="flex shrink-0 items-center justify-end gap-1.5">
        <button
          type="button"
          class="h-6 w-6 text-lg leading-none hover:text-accent"
          :class="favorite ? 'text-accent' : 'text-muted'"
          :aria-pressed="!!favorite"
          :aria-label="`${favorite ? text.unstar : text.star} ${tool.name}`"
          :title="favorite ? text.unstar : text.star"
          @click.stop="emit('favorite')"
        >
          {{ favorite ? '★' : '☆' }}
        </button>
        <span
          class="inline-flex h-6 w-6 items-center justify-center rounded-chip border border-border bg-editor text-muted"
          :title="tool.type"
          :aria-label="tool.type"
        >
          <ToolTypeIcon :type="tool.type" />
        </span>

        <span
          class="inline-flex h-2 w-2 rounded-full"
          :class="tool.valid ? 'bg-success' : 'bg-danger'"
          :title="tool.valid ? t('tools.ready') : t('tools.invalidPath')"
          :aria-label="tool.valid ? t('tools.ready') : t('tools.invalidPath')"
        />
      </div>
    </header>

    <div class="mt-1.5 flex flex-1 flex-col justify-center min-w-0">
      <p class="truncate text-xs text-muted" :title="tool.description || tool.path">
        {{ tool.description || tool.path }}
      </p>
      <p
        v-if="usage"
        class="mt-1 truncate text-[11px] text-muted"
        :title="`${text.last} ${new Date(usage.lastUsed).toLocaleString(locale)}`"
      >
        {{ text.launches }} {{ usage.count }} · {{ text.last }}
        {{ new Date(usage.lastUsed).toLocaleDateString(locale) }}
      </p>
      <div
        v-if="!tool.valid"
        class="mt-1.5 rounded-field border border-warning/40 bg-warning-soft p-2"
      >
        <UiBadge tone="warning">{{ t('tools.invalidPath') }}</UiBadge>
        <p class="mt-1.5 text-[11px] leading-4 text-foreground">{{ t('tools.invalidHint') }}</p>
      </div>
    </div>

    <footer class="mt-2.5 flex flex-wrap items-end justify-between gap-2" @click.stop>
      <div class="flex min-w-0 flex-wrap gap-1">
        <UiBadge
          v-for="tag in tool.tags"
          :key="tag"
          tone="accent"
          class="min-h-5! px-1.5 py-0 text-[10px] leading-none"
          >{{ tag }}</UiBadge
        >
      </div>

      <div class="ml-auto flex flex-wrap gap-1">
        <UiButton
          size="sm"
          class="min-h-6! px-2! text-[11px]!"
          :disabled="busy"
          @click="emit('edit')"
          >{{ t('tools.edit') }}</UiButton
        >
        <UiButton
          size="sm"
          variant="danger"
          class="min-h-6! px-1.5! text-[11px]!"
          :disabled="busy"
          :title="t('tools.delete')"
          @click="emit('delete')"
          >{{ t('tools.delete') }}</UiButton
        >
        <UiButton
          size="sm"
          class="min-h-6! px-2! text-[11px]!"
          :variant="tool.valid ? 'primary' : 'default'"
          :disabled="busy"
          @click="tool.valid ? emit('run') : emit('edit')"
        >
          {{
            tool.valid
              ? tool.type === 'url'
                ? t('runner.openLink')
                : t('tools.run')
              : t('tools.fixPath')
          }}
        </UiButton>
      </div>
    </footer>
  </article>
</template>

<style scoped>
@media (min-width: 800px) {
  .compact {
    display: grid;
    grid-template-columns: minmax(0, 1fr) minmax(0, 1fr) minmax(190px, 1fr);
    align-items: center;
    gap: 1rem;
  }
  .compact > * {
    margin-top: 0;
    min-width: 0;
  }
  .compact header {
    align-items: center;
  }
}
</style>
