<script setup lang="ts">
import ToolTypeIcon from '../icons/ToolTypeIcon.vue';
import UiBadge from '../ui/UiBadge.vue';
import UiButton from '../ui/UiButton.vue';
import { useI18n } from '../../composables/useI18n';
import type { ToolItem } from '../../types';

defineProps<{
  tool: ToolItem;
  selected: boolean;
  busy?: boolean;
}>();

const emit = defineEmits<{
  (e: 'open'): void;
  (e: 'toggleSelect', checked: boolean): void;
  (e: 'edit'): void;
  (e: 'run'): void;
  (e: 'delete'): void;
}>();

const { t } = useI18n();
</script>

<template>
  <article
    class="flex h-full min-h-[96px] cursor-pointer flex-col justify-between rounded-panel border border-border bg-sidebar p-2.5 transition hover:-translate-y-0.5 hover:border-accent"
    @click="emit('open')"
  >
    <header class="flex items-start justify-between gap-2">
      <div class="flex min-w-0 items-center gap-1.5">
        <input
          type="checkbox"
          :checked="selected"
          @click.stop
          @change="emit('toggleSelect', ($event.target as HTMLInputElement).checked)"
        />
        <h3 class="truncate text-[13px] font-semibold text-foreground">{{ tool.name }}</h3>
      </div>

      <div class="flex shrink-0 items-center justify-end gap-1.5">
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
      <p
        v-if="tool.description"
        class="truncate text-[10px] leading-tight text-muted/70"
        :title="tool.description"
      >
        {{ tool.description }}
      </p>
      <p v-else class="text-[10px] leading-tight text-transparent select-none">
        &nbsp;
      </p>

      <div v-if="!tool.valid" class="mt-1.5 rounded-field border border-warning/40 bg-warning-soft p-2">
        <UiBadge tone="warning">{{ t('tools.invalidPath') }}</UiBadge>
        <p class="mt-1.5 text-[11px] leading-4 text-foreground">{{ t('tools.invalidHint') }}</p>
      </div>
    </div>

    <footer class="mt-2.5 flex items-end justify-between gap-2" @click.stop>
      <div class="flex min-w-0 flex-wrap gap-1">
        <UiBadge
          v-for="tag in tool.tags"
          :key="tag"
          tone="accent"
          class="min-h-5! px-1.5 py-0 text-[10px] leading-none"
          >{{ tag }}</UiBadge
        >
      </div>

      <div class="flex shrink-0 gap-1">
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
