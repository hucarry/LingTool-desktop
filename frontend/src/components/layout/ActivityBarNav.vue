<script setup lang="ts">
interface MenuItem {
  path:
    | '/python'
    | '/tools'
    | '/tools/new'
    | '/settings'
    | '/ai-settings'
    | '/plugins'
    | '/runtimes'
    | '/workflows';
  glyph: string;
  title: string;
}

defineProps<{
  items: MenuItem[];
  activePath: MenuItem['path'];
  compact?: boolean;
}>();

const emit = defineEmits<{
  (e: 'navigate', path: MenuItem['path']): void;
}>();
</script>

<template>
  <nav
    aria-label="Activity Bar"
    :class="[
      'flex shrink-0 flex-col border-r border-border bg-activity',
      compact ? 'w-10' : 'w-12',
    ]"
  >
    <div class="h-[35px] w-full" />

    <button
      v-for="item in items"
      :key="item.path"
      type="button"
      :title="item.title"
      :aria-label="item.title"
      :class="[
        'relative flex h-[52px] w-full items-center justify-center text-muted transition-colors hover:text-foreground',
        activePath === item.path ? 'text-foreground' : '',
      ]"
      @click="emit('navigate', item.path)"
    >
      <span v-if="activePath === item.path" class="absolute inset-y-[8px] left-0 w-0.5 bg-accent" />
      <span
        :class="[
          'inline-flex items-center justify-center font-bold tracking-[0.08em]',
          compact ? 'min-w-4 text-[9px]' : 'min-w-5 text-[10px]',
        ]"
      >
        {{ item.glyph }}
      </span>
    </button>
  </nav>
</template>
