<script setup lang="ts">
import { computed, ref } from 'vue';
import { useLanguage, type Step, type Tool } from './workflow';
export type EditorStep = Step & { when: string };
const steps = defineModel<EditorStep[]>({ required: true });
const props = defineProps<{ tools: Tool[] }>();
const { t } = useLanguage();
const selected = ref('');
const step = computed(() => steps.value.find((s) => s.id === selected.value) ?? steps.value[0]);
const i = computed(() => steps.value.findIndex((s) => s === step.value));
// References create runtime edges, but should not become persistent checkboxes.
function references(node: EditorStep) {
  const ids = new Set<string>();
  if (node.enabled)
    for (const text of [...Object.values(node.args), node.when.trim().split(/==|!=/)[0] ?? '']) {
      for (const match of text.matchAll(
        /\$\{(?:steps\.)?([\w-]+)\.(?:stdout|stderr|exitCode|status)\}/g
      ))
        if (match[1]) ids.add(match[1]);
    }
  return ids;
}
const automatic = computed(() => step.value && references(step.value));
const graph = computed(() => {
  const levels: EditorStep[][] = [];
  const edges = new Map(
    steps.value.map((s) => [s.id, [...new Set([...s.dependsOn, ...references(s)])]])
  );
  const seen = new Set<string>();
  let remaining = steps.value;
  while (remaining.length) {
    const level = remaining.filter((s) => edges.get(s.id)?.every((id) => seen.has(id)));
    if (!level.length) break;
    levels.push(level);
    level.forEach((s) => seen.add(s.id));
    remaining = remaining.filter((s) => !seen.has(s.id));
  }
  if (remaining.length) levels.push(remaining);
  return { levels, edges, invalid: !!remaining.length };
});
const blocked = computed(() => {
  const ids = new Set([step.value?.id]);
  for (const level of graph.value.levels)
    for (const node of level) {
      if (graph.value.edges.get(node.id)?.some((id) => ids.has(id))) ids.add(node.id);
    }
  return ids;
});
function add() {
  let n = steps.value.length + 1;
  while (steps.value.some((s) => s.id === `step${n}`)) n++;

  steps.value.push({
    id: `step${n}`,
    when: '',
    name: '',
    toolId: props.tools[0]?.id ?? '',
    args: {},
    dependsOn: [],
    timeoutSeconds: 300,
    retries: 0,
    continueOnError: false,
    enabled: true,
  });
}
function remove(id: string) {
  steps.value = steps.value
    .filter((s) => s.id !== id)
    .map((s) => ({ ...s, dependsOn: s.dependsOn.filter((k) => k !== id) }));
}
function move(i: number, offset: number) {
  const step = steps.value.splice(i, 1)[0];
  if (step) {
    selected.value = step.id;
    steps.value.splice(i + offset, 0, step);
  }
}
function fields(step: Step) {
  return Array.from(
    new Set([
      ...(props.tools.find((tool) => tool.id === step.toolId)?.fields ?? []),
      ...Object.keys(step.args),
    ])
  );
}
</script>
<template>
  <div class="row">
    <h3>{{ t('执行步骤', 'Steps') }} · {{ steps.length }}</h3>
    <button class="ml-auto" :disabled="!tools.length || steps.length >= 64" @click="add">
      ＋ {{ t('添加步骤', 'Add step') }}
    </button>
  </div>
  <p v-if="!tools.length" class="text-warning">
    {{ t('请先注册可执行工具。', 'Register a runnable tool first.') }}
  </p>
  <p v-else class="text-muted">
    {{
      t(
        '点击节点编辑。引用会自动添加依赖，例如',
        'Select a node to edit. References add dependencies automatically. Use'
      )
    }}
    <code>${vars.key}</code> {{ t('或', 'or') }} <code>${steps.step1.stdout}</code>
  </p>
  <div
    v-if="steps.length"
    class="flex gap-2 overflow-auto rounded-field border border-border bg-sidebar p-2"
    :aria-label="t('依赖图', 'Dependency graph')"
    role="group"
  >
    <template v-for="(level, depth) in graph.levels" :key="depth">
      <span v-if="depth" aria-hidden="true" class="self-center text-muted">→</span>
      <div class="flex shrink-0 flex-col justify-center gap-2">
        <button
          v-for="node in level"
          :key="node.id"
          class="node text-left"
          :aria-pressed="node === step"
          @click="selected = node.id"
        >
          <code class="block truncate text-accent">{{ node.id }}</code>
          <span class="block truncate">{{
            node.name || tools.find((tool) => tool.id === node.toolId)?.name || node.toolId
          }}</span>
          <small class="block truncate text-muted" :title="graph.edges.get(node.id)?.join(', ')">{{
            graph.edges.get(node.id)?.length
              ? '← ' + graph.edges.get(node.id)?.join(', ')
              : t('起点', 'Start')
          }}</small>
          <small v-if="!node.enabled" class="text-warning">{{ t('已禁用', 'Disabled') }}</small>
          <small v-else class="text-muted"
            >{{ node.when ? t('条件执行 ', 'Conditional ') : ''
            }}{{ node.retries ? '↻ ' + node.retries : '' }}</small
          >
        </button>
      </div>
    </template>
  </div>
  <p v-if="graph.invalid" role="alert" class="text-danger">
    {{ t('存在循环或缺失的依赖', 'Circular or missing dependency') }}
  </p>
  <article
    v-if="step"
    :key="step.id"
    class="space-y-3 rounded-field border border-border bg-panel p-3"
  >
    <div class="row">
      <code class="text-accent">{{ step.id }}</code>
      <label><input v-model="step.enabled" type="checkbox" /> {{ t('启用', 'Enabled') }}</label>
      <button
        class="ml-auto"
        :aria-label="t('上移', 'Move up')"
        :disabled="!i"
        @click="move(i, -1)"
      >
        ↑
      </button>
      <button
        :aria-label="t('下移', 'Move down')"
        :disabled="i === steps.length - 1"
        @click="move(i, 1)"
      >
        ↓
      </button>
      <button @click="remove(step.id)">{{ t('移除', 'Remove') }}</button>
    </div>
    <div class="grid gap-3 md:grid-cols-2">
      <label
        >{{ t('注册工具', 'Registered tool')
        }}<select v-model="step.toolId" @change="step.args = {}">
          <option
            v-if="!tools.some((tool) => tool.id === step?.toolId)"
            :value="step.toolId"
            disabled
          >
            {{ t('不可用', 'Unavailable') }} · {{ step.toolId }}
          </option>
          <option v-for="tool in tools" :key="tool.id" :value="tool.id">
            {{ tool.name }} · {{ tool.type }}
          </option>
        </select></label
      >
      <label
        >{{ t('步骤名称', 'Step name') }}<input v-model="step.name" :placeholder="step.id"
      /></label>
      <label v-for="field in fields(step)" :key="field"
        >{{ field
        }}<input v-model="step.args[field]" :placeholder="t('参数值或变量', 'Value or variable')"
      /></label>
    </div>
    <label class="block"
      >{{ t('执行条件', 'Run when') }}
      <input v-model="step.when" :placeholder="t('留空始终执行', 'Leave blank to always run')" />
    </label>
    <p class="text-muted break-words">
      true / false · <code>${vars.key} == "A"</code> · <code>${steps.step1.status} != failed</code>
    </p>
    <div class="row">
      <label
        >{{ t('超时（秒）', 'Timeout (s)') }}
        <input v-model.number="step.timeoutSeconds" type="number" min="1" max="86400"
      /></label>
      <label
        >{{ t('重试次数', 'Retries') }}
        <input v-model.number="step.retries" type="number" min="0" max="5"
      /></label>
      <label
        ><input v-model="step.continueOnError" type="checkbox" />
        {{ t('失败后继续', 'Continue on error') }}</label
      >
    </div>
    <div v-if="steps.length > 1" class="row">
      <span class="text-muted">{{ t('依赖', 'Depends on') }}</span
      ><label v-for="other in steps.filter((s) => s.id !== step?.id)" :key="other.id"
        ><input
          v-model="step.dependsOn"
          type="checkbox"
          :value="other.id"
          :disabled="blocked.has(other.id) && !step.dependsOn.includes(other.id)"
        />
        {{ other.id }} {{ other.name }}
        <small v-if="automatic?.has(other.id)" class="text-accent">{{
          t('自动依赖', 'Auto')
        }}</small></label
      >
    </div>
  </article>
</template>
<style scoped>
.node {
  width: 9rem;
}
.node[aria-pressed='true'] {
  box-shadow: inset 3px 0 var(--accent-color);
}
</style>
