<script setup lang="ts">
import { useLanguage, type Step, type Tool } from './workflow';
const steps = defineModel<Step[]>({ required: true });
const props = defineProps<{ tools: Tool[] }>();
const { t } = useLanguage();
function add() {
  let n = steps.value.length + 1;
  while (steps.value.some((s) => s.id === `step${n}`)) n++;
  steps.value.push({
    id: `step${n}`,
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
  if (step) steps.value.splice(i + offset, 0, step);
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
    {{ t('按依赖顺序逐步运行。参数可引用', 'Steps run in dependency order. Use') }}
    <code>${vars.key}</code> {{ t('或', 'or') }} <code>${steps.step1.stdout}</code>
  </p>
  <article
    v-for="(step, i) in steps"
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
            v-if="!tools.some((tool) => tool.id === step.toolId)"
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
      ><label v-for="other in steps.filter((s) => s.id !== step.id)" :key="other.id"
        ><input v-model="step.dependsOn" type="checkbox" :value="other.id" /> {{ other.id }}</label
      >
    </div>
  </article>
</template>
