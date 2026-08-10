<script setup lang="ts">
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
}>();

const { t } = useI18n();
</script>

<template>
  <article
    class="flex min-h-20 cursor-pointer flex-col rounded-panel border border-border bg-sidebar p-2.5 transition hover:-translate-y-0.5 hover:border-accent"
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
          <!-- 1. Python -->
          <svg
            v-if="tool.type === 'python'"
            viewBox="0 0 24 24"
            class="h-3.5 w-3.5"
            aria-hidden="true"
          >
            <path
              fill="#3776AB"
              d="M11.914 1c-5.82 0-5.714 2.52-5.714 5.25v2.73h5.82v.82H3.87S0 9.38 0 15.12c0 5.74 3.38 5.53 3.38 5.53h2.01v-2.66s-.11-3.15 3.38-3.15h5.71s3.26.08 3.26-2.95V6.25S18.12 1 11.91 1zm-3.08 1.71a.97.97 0 1 1 0 1.95.97.97 0 0 1 0-1.95z"
            />
            <path
              fill="#FFD43B"
              d="M12.09 23c5.82 0 5.71-2.52 5.71-5.25v-2.73h-5.82v-.82h8.15S24 14.62 24 8.88c0-5.74-3.38-5.53-3.38-5.53h-2.01v2.66s.11 3.15-3.38 3.15h-5.71s-3.26-.08-3.26 2.95v5.25S5.88 23 12.09 23zm3.08-1.71a.97.97 0 1 1 0-1.95.97.97 0 0 1 0 1.95z"
            />
          </svg>

          <!-- 2. Node.js -->
          <svg
            v-else-if="tool.type === 'node'"
            viewBox="0 0 24 24"
            class="h-3.5 w-3.5"
            aria-hidden="true"
          >
            <path
              fill="#5FA04E"
              d="M12 1.75L2.5 7.23v10.54L12 23.25l9.5-5.48V7.23L12 1.75zm-1.5 13.5l-3.5-2.02v-3.96l3.5 2.02v3.96zm.75-5.19L7.75 8.16l4.25-2.45 4.25 2.45-4.25 2.45zm4.25 5.19l-3.5 2.02v-3.96l3.5-2.02v3.96z"
            />
          </svg>

          <!-- 3. Command -->
          <svg
            v-else-if="tool.type === 'command'"
            viewBox="0 0 24 24"
            class="h-3.5 w-3.5"
            fill="none"
            stroke="currentColor"
            stroke-linecap="round"
            stroke-linejoin="round"
            stroke-width="1.8"
            aria-hidden="true"
          >
            <rect x="2" y="4" width="20" height="16" rx="3" class="fill-slate-700/60 stroke-slate-500" />
            <path d="M7 9l3 3-3 3" class="stroke-emerald-400" stroke-width="2" />
            <path d="M13 15h4" class="stroke-slate-300" stroke-width="2" />
          </svg>

          <!-- 4. Executable -->
          <svg
            v-else-if="tool.type === 'executable'"
            viewBox="0 0 24 24"
            class="h-3.5 w-3.5"
            fill="none"
            aria-hidden="true"
          >
            <rect x="2" y="3" width="20" height="18" rx="3.5" class="fill-blue-600/90" />
            <path d="M10 8.5L16 12L10 15.5V8.5Z" fill="#FFFFFF" />
          </svg>

          <!-- 5. URL -->
          <svg
            v-else-if="tool.type === 'url'"
            viewBox="0 0 24 24"
            class="h-3.5 w-3.5 text-sky-400"
            fill="none"
            stroke="currentColor"
            stroke-linecap="round"
            stroke-linejoin="round"
            stroke-width="1.8"
            aria-hidden="true"
          >
            <circle cx="12" cy="12" r="9" />
            <path d="M3.6 9h16.8M3.6 15h16.8" />
            <path d="M11.5 3a17 17 0 0 0 0 18M12.5 3a17 17 0 0 1 0 18" />
          </svg>

          <!-- Fallback -->
          <svg
            v-else
            viewBox="0 0 24 24"
            class="h-3.5 w-3.5 text-muted"
            fill="none"
            stroke="currentColor"
            stroke-linecap="round"
            stroke-linejoin="round"
            stroke-width="1.8"
            aria-hidden="true"
          >
            <rect x="4" y="5" width="16" height="14" rx="2" />
            <path d="M8 10l2 2-2 2M13 14h3" />
          </svg>
        </span>

        <span
          class="inline-flex h-2 w-2 rounded-full"
          :class="tool.valid ? 'bg-success' : 'bg-danger'"
          :title="tool.valid ? t('tools.ready') : t('tools.invalidPath')"
          :aria-label="tool.valid ? t('tools.ready') : t('tools.invalidPath')"
        />
      </div>
    </header>

    <div class="mt-2 flex flex-1 flex-col gap-2">
      <div v-if="!tool.valid" class="rounded-field border border-warning/40 bg-warning-soft p-2">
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
