<script setup lang="ts">
import { computed, onMounted, onBeforeUnmount, ref } from 'vue';
import UiButton from '../ui/UiButton.vue';
import UiInput from '../ui/UiInput.vue';
import { platform } from '../../services/platform';
import { type Plugin, type Status, useText } from './runtime';

const props = defineProps<{ plugin: Plugin }>();
const text = useText();
type EnvironmentStatus = Status & { issue?: string; canRepair?: boolean };
const status = ref<EnvironmentStatus>();
const issues = computed<Record<string, string>>(() => ({
  required: text('运行前需要创建独立环境。', 'Create an isolated environment before running.'),
  broken: text(
    '独立解释器不可用，运行已暂停。请选择可用的基础解释器并修复环境。',
    'The isolated interpreter is unavailable. Select a working base interpreter and repair the environment before running.'
  ),
  changed: text(
    '依赖声明已变化，请在运行前修复环境。',
    'Dependencies changed. Repair the environment before running.'
  ),
  missing: text(
    '请先恢复插件的依赖文件，再刷新检查。',
    'Restore the requirements file and refresh before running.'
  ),
  custom: text(
    '自定义解释器不可用。请检查插件的 runtime.pythonPath 是否为有效的 Python 绝对路径。',
    'Set runtime.pythonPath to the absolute path of a working Python interpreter.'
  ),
  policy: text(
    '请检查插件的 runtime.environment 设置。',
    'Check the plugin’s runtime.environment setting.'
  ),
}));
const interpreters = ref<string[]>([]);
const python = ref('');
const packages = ref<{ name: string; version: string }[]>([]);
const spec = ref('');
const search = ref('');
const filtered = computed(() =>
  packages.value.filter((p) => p.name.toLowerCase().includes(search.value.trim().toLowerCase()))
);
const busy = ref(false);
const running = computed(() => status.value?.state === 'running');
const error = ref('');
const labels = computed<Record<string, string>>(() => ({
  create: text('创建环境', 'Create environment'),
  repair: text('修复环境', 'Repair environment'),
  rebuild: text('重建环境', 'Rebuild'),
  delete: text('删除环境', 'Delete environment'),
  install: text('安装依赖', 'Install dependencies'),
  check: text('检查依赖', 'Check dependencies'),
  add: text('安装包', 'Install package'),
  upgrade: text('升级', 'Upgrade'),
  uninstall: text('卸载', 'Uninstall'),
  running: text('执行中', 'Running'),
  succeeded: text('已完成', 'Completed'),
  failed: text('失败', 'Failed'),
  cancelled: text('已取消', 'Cancelled'),
}));
let timer: number | undefined;
let disposed = false;
onBeforeUnmount(() => {
  disposed = true;
  window.clearTimeout(timer);
});
onMounted(async () => {
  try {
    interpreters.value = await platform<string[]>('runtimes', 'interpreters');
  } catch (e) {
    error.value = String(e);
    return;
  }
  if (!disposed) await request();
});
async function request(action = 'status', pkg = '') {
  if (busy.value || disposed) return;
  if (
    (['delete', 'rebuild', 'uninstall'].includes(action) ||
      (action === 'repair' && status.value?.exists)) &&
    !window.confirm(
      `${props.plugin.name} · ${labels.value[action]} ${pkg}\n${text('此操作将移除已安装的包，是否继续？', 'This will remove installed packages. Continue?')}`
    )
  )
    return;
  window.clearTimeout(timer);
  busy.value = true;
  error.value = '';
  const id = props.plugin.id;
  try {
    const result = await platform<EnvironmentStatus>('runtimes', action, {
      id,
      python: python.value,
      package: pkg,
    });
    if (disposed) return;
    status.value = result;
    if (!python.value) python.value = result.basePython || interpreters.value[0] || '';
    if (result.state === 'running') timer = window.setTimeout(() => request(), 700);
    else {
      packages.value = [];
      if (result.ready)
        packages.value = await platform<typeof packages.value>('runtimes', 'packages', { id });
    }
  } catch (e) {
    error.value = String(e);
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <p v-if="error" class="break-all text-danger" role="alert">
    {{ error }} <UiButton :disabled="busy" @click="request()">{{ text('重试', 'Retry') }}</UiButton>
  </p>
  <p v-if="!status && busy">{{ text('正在检查环境…', 'Checking environment…') }}</p>
  <template v-if="status">
    <article class="grid gap-3 rounded-panel border border-border bg-panel p-4">
      <div class="flex flex-wrap items-center gap-2">
        <h2 class="mr-auto font-semibold">{{ status.version || 'Python' }} · venv</h2>
        <span :class="status.ready ? 'text-success' : 'text-warning'">{{
          status.ready
            ? text('可用', 'Ready')
            : status.exists
              ? text('需重建', 'Needs rebuild')
              : text('未创建', 'Not created')
        }}</span>
      </div>
      <code v-if="status.python" class="break-all">{{ status.python }}</code>
      <label class="grid gap-1"
        >{{
          text(
            '基础解释器（选择或输入绝对路径）',
            'Base interpreter (select or enter absolute path)'
          )
        }}
        <UiInput
          v-model="python"
          list="python-paths"
          :disabled="running || busy"
          placeholder="python.exe"
        />
      </label>
      <datalist id="python-paths">
        <option v-for="path in interpreters" :key="path" :value="path" />
      </datalist>
      <p class="break-all">
        {{ text('依赖文件', 'Requirements') }} ·
        {{ plugin.runtime.dependencies || text('未声明', 'None') }}
        <span v-if="status.missing" class="text-danger">{{
          text('文件不存在', 'File missing')
        }}</span>
        <span v-else-if="status.changed" class="text-warning">{{
          text('依赖已变化', 'Dependencies changed')
        }}</span>
      </p>
      <p class="text-muted">
        {{
          text(
            '创建或重建时将自动安装声明的依赖。仅安装可信插件和包。',
            'Creating or rebuilding installs declared dependencies. Install only trusted plugins and packages.'
          )
        }}
      </p>
      <p v-if="status.issue && !running" role="alert" class="text-warning">
        {{ issues[status.issue] }}
      </p>
      <fieldset :disabled="busy || running" class="flex flex-wrap gap-2">
        <UiButton
          v-if="status.canRepair"
          variant="primary"
          :disabled="status.missing || !python.trim()"
          @click="request('repair')"
          >{{ labels.repair }}</UiButton
        >
        <UiButton
          v-else
          variant="primary"
          :disabled="status.missing || !python.trim()"
          @click="request(status.exists ? 'rebuild' : 'create')"
          >{{ labels[status.exists ? 'rebuild' : 'create'] }}</UiButton
        >
        <UiButton
          v-if="status.ready && plugin.runtime.dependencies"
          :disabled="status.missing"
          @click="request('install')"
          >{{ labels.install }}</UiButton
        >
        <UiButton v-if="status.ready" @click="request('check')">{{ labels.check }}</UiButton>
        <UiButton v-if="status.exists" variant="danger" @click="request('delete')">{{
          labels.delete
        }}</UiButton>
      </fieldset>
    </article>
    <section v-if="status.state !== 'idle'" class="grid gap-2 rounded-panel bg-soft p-3">
      <div class="flex items-center gap-2" role="status">
        <strong>{{ labels[status.action] }}</strong> {{ labels[status.state] }}
        <template v-if="running"
          ><progress class="min-w-0 flex-1" max="100" :value="status.progress" />{{
            status.progress
          }}%
          <UiButton :disabled="busy" @click="request('cancel')">{{
            text('取消', 'Cancel')
          }}</UiButton></template
        >
      </div>
      <p v-if="status.error" class="break-all text-danger" role="alert">{{ status.error }}</p>
      <pre
        v-if="status.logs.length"
        class="max-h-48 overflow-auto rounded-field bg-editor p-2 text-xs whitespace-pre-wrap break-all"
        >{{ status.logs.join('\n') }}</pre>
    </section>
    <article v-if="status.ready" class="grid gap-3 rounded-panel border border-border bg-panel p-4">
      <h2 class="font-semibold">
        {{ text('已安装的包', 'Installed packages') }} · {{ packages.length }}
      </h2>
      <form class="flex gap-2" @submit.prevent="request('add', spec.trim())">
        <UiInput
          v-model="spec"
          :aria-label="text('包名', 'Package name')"
          placeholder="requests / requests==2.32.3"
        />
        <UiButton type="submit" :disabled="busy || running || !spec.trim()">{{
          labels.add
        }}</UiButton>
      </form>
      <UiInput
        v-model="search"
        type="search"
        :placeholder="text('筛选已安装的包', 'Filter installed packages')"
      />
      <div
        v-for="pkg in filtered"
        :key="pkg.name"
        class="flex flex-wrap items-center gap-2 border-t border-border-soft pt-2"
      >
        <code class="mr-auto break-all">{{ pkg.name }} · {{ pkg.version }}</code>
        <UiButton size="sm" :disabled="busy || running" @click="request('upgrade', pkg.name)">{{
          labels.upgrade
        }}</UiButton>
        <UiButton
          v-if="pkg.name.toLowerCase() !== 'pip'"
          size="sm"
          :disabled="busy || running"
          @click="request('uninstall', pkg.name)"
          >{{ labels.uninstall }}</UiButton
        >
      </div>
    </article>
  </template>
</template>
