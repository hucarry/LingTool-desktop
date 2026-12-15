<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import UiButton from '../components/ui/UiButton.vue';
import PythonEnvironment from '../components/runtimes/PythonEnvironment.vue';
import { type Plugin, useText } from '../components/runtimes/runtime';
import { platform } from '../services/platform';

const text = useText();
const route = useRoute();
const router = useRouter();
type RuntimePlugin = Plugin & { runtime: { environment?: string; pythonPath?: string } };
const plugins = ref<RuntimePlugin[]>([]);
const loading = ref(true);
const error = ref('');
const selected = computed(() =>
  route.query.id
    ? plugins.value.find((p) => p.id === route.query.id)
    : (plugins.value.find((p) => p.runtime?.type?.toLowerCase() === 'python') ?? plugins.value[0])
);
async function refresh() {
  loading.value = true;
  error.value = '';
  try {
    plugins.value = await platform<RuntimePlugin[]>('plugins', 'list');
  } catch (e) {
    error.value = String(e);
  } finally {
    loading.value = false;
  }
}
onMounted(refresh);
</script>
<template>
  <section class="h-full overflow-auto p-4 text-[13px] text-foreground">
    <div class="mx-auto grid max-w-5xl gap-4">
      <header class="flex flex-wrap items-center gap-3">
        <h1 class="mr-auto text-lg font-semibold">{{ text('插件环境', 'Plugin environments') }}</h1>
        <select
          class="ui-field max-w-full sm:max-w-sm"
          :aria-label="text('选择插件', 'Select plugin')"
          :value="selected?.id ?? ''"
          :disabled="loading || !plugins.length"
          @change="
            router.replace({
              query: { ...route.query, id: ($event.target as HTMLSelectElement).value },
            })
          "
        >
          <option disabled value="">{{ text('选择插件', 'Select plugin') }}</option>
          <option v-for="plugin in plugins" :key="plugin.id" :value="plugin.id">
            {{ plugin.name }} · {{ plugin.runtime?.type }} · {{ plugin.id }}
          </option>
        </select>
        <UiButton :disabled="loading" @click="refresh">{{ text('刷新', 'Refresh') }}</UiButton>
      </header>
      <p v-if="error" role="alert" class="text-danger">{{ error }}</p>
      <p v-else-if="loading">{{ text('加载中…', 'Loading…') }}</p>
      <p v-else-if="!selected" class="text-muted">
        {{
          plugins.length
            ? text('找不到指定插件，请重新选择。', 'Plugin not found. Select a plugin.')
            : text('尚未安装插件。', 'No plugins installed.')
        }}
      </p>
      <template v-else>
        <article class="grid gap-1 rounded-panel border border-border bg-panel p-4 break-all">
          <h2 class="font-semibold">
            {{ selected.name }}
            <span class="ml-2 font-normal text-muted"
              >{{ selected.version }} ·
              {{ selected.enabled ? text('已启用', 'Enabled') : text('已禁用', 'Disabled') }}</span
            >
          </h2>
          <code>{{ selected.runtime?.type }} · {{ selected.runtime?.entry }}</code>
          <p class="text-muted">{{ selected.root }}</p>
          <p v-if="selected.runtime?.type?.toLowerCase() === 'python'">
            {{ text('运行策略', 'Run policy') }} · {{ selected.runtime.environment || 'auto' }}
            <code v-if="selected.runtime.pythonPath"> · {{ selected.runtime.pythonPath }}</code>
          </p>
        </article>
        <PythonEnvironment
          v-if="selected.runtime?.type?.toLowerCase() === 'python'"
          :key="selected.id"
          :plugin="selected"
        />
        <p v-else class="text-muted">
          {{
            text(
              '此运行时不使用 Python 虚拟环境。',
              'This runtime does not use a Python virtual environment.'
            )
          }}
        </p>
      </template>
    </div>
  </section>
</template>
