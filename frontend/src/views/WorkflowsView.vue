<script setup lang="ts">
import { ref, computed, onMounted } from 'vue';
import { onBeforeRouteLeave } from 'vue-router';
import WorkflowSteps from '../components/workflows/WorkflowSteps.vue';
import WorkflowQueue from '../components/workflows/WorkflowQueue.vue';
import {
  request,
  useLanguage,
  type Workflow,
  type Run,
  type Tool,
} from '../components/workflows/workflow';
const { t } = useLanguage();
const empty = (): Workflow => ({ id: '', name: '', description: '', variables: {}, steps: [] });
const list = ref<Workflow[]>([]);
const tools = ref<Tool[]>([]);
const flow = ref(empty());
const queue = ref<InstanceType<typeof WorkflowQueue>>();
const variables = ref<[string, string][]>([]);
const batch = ref('');
const example = '{"key":"A"}\n{"key":"B"}';
const transfer = ref('');
const error = ref('');
const notice = ref('');
const busy = ref(false);
const snapshot = () => JSON.stringify([flow.value, variables.value]);
const saved = ref(snapshot());
const dirty = computed(() => snapshot() !== saved.value);
function discard() {
  return !dirty.value || window.confirm(t('放弃未保存的更改？', 'Discard unsaved changes?'));
}
onBeforeRouteLeave(() => discard());
function edit(item: Workflow, reset = true) {
  flow.value = JSON.parse(JSON.stringify(item));
  variables.value = Object.entries(item.variables);
  saved.value = snapshot();
  notice.value = '';
  error.value = '';
  if (reset) {
    batch.value = '';
    transfer.value = '';
  }
}
function select(event: Event) {
  const el = event.target as HTMLSelectElement;
  if (discard()) edit(list.value.find((f) => f.id === el.value) ?? empty());
  else el.value = flow.value.id;
}
async function perform(fn: () => Promise<void>) {
  if (busy.value) return;
  busy.value = true;
  error.value = '';
  notice.value = '';
  try {
    await fn();
  } catch (e) {
    error.value = String(e);
  } finally {
    busy.value = false;
  }
}
function payload() {
  const values = Object.fromEntries(variables.value);
  if (Object.keys(values).length !== variables.value.length)
    throw Error(t('变量名重复', 'Duplicate variable name'));
  return { ...flow.value, variables: values };
}
function parseBatch() {
  return batch.value
    .split(/\r?\n/)
    .filter((line) => line.trim())
    .map((line, i) => {
      try {
        const row = JSON.parse(line);
        if (
          row &&
          typeof row === 'object' &&
          !Array.isArray(row) &&
          Object.values(row).every((v) => typeof v === 'string')
        )
          return { variables: row };
      } catch {
        /* report the row below */
      }
      throw Error(
        t(
          `第 ${i + 1} 项应为 JSON 字符串字典`,
          `Item ${i + 1} must be a JSON object with string values`
        )
      );
    });
}
async function save(mode: 'save' | 'run' | 'batch') {
  const items = mode === 'batch' ? parseBatch() : [];
  if (mode === 'batch' && (items.length < 1 || items.length > 100))
    throw Error(t('请填写 1–100 项', 'Enter 1–100 items'));
  let item = flow.value;
  if (dirty.value || !item.id || mode === 'save') {
    item = await request<Workflow>('save', { workflow: payload() });
    list.value = [item, ...list.value.filter((row) => row.id !== item.id)];
    edit(item, false);
  }
  if (mode === 'save') {
    notice.value = t('已保存', 'Saved');
    return;
  }
  const run =
    mode === 'batch'
      ? (await request<Run[]>('batch', { workflowId: item.id, items }))[0]
      : await request<Run>('run', { workflowId: item.id });
  await queue.value?.refresh(run?.runId);
  notice.value = t(`已提交 ${items.length || 1} 项`, `Submitted ${items.length || 1} job(s)`);
}
async function validate() {
  const result = await request<{ order: string[] }>('validate', { workflow: payload() });
  notice.value = t('执行顺序', 'Order') + ' · ' + result.order.join(' → ');
}
async function remove() {
  if (
    !window.confirm(
      t('删除此工作流？运行历史会保留。', 'Delete this workflow and keep its history?')
    )
  )
    return;
  await request('delete', { id: flow.value.id });
  list.value = list.value.filter((f) => f.id !== flow.value.id);
  edit(list.value[0] ?? empty());
}
async function importFlow() {
  if (!discard()) return;
  const item = await request<Workflow>('import', { workflow: JSON.parse(transfer.value) });
  list.value.unshift(item);
  edit(item);
}
async function load() {
  const [items, available] = await Promise.all([
    request<Workflow[]>('list'),
    request<Tool[]>('tools'),
  ]);
  list.value = items;
  tools.value = available;
  edit(items.find((f) => f.id === flow.value.id) ?? items[0] ?? empty());
}
onMounted(() => perform(load));
</script>
<template>
  <section class="flows h-full overflow-auto bg-editor p-4 text-sm text-foreground">
    <div class="mx-auto max-w-7xl space-y-4">
      <header class="row">
        <h2 class="text-lg font-semibold">{{ t('工作流', 'Workflows') }}</h2>
        <select
          class="max-w-60"
          :aria-label="t('选择工作流', 'Select workflow')"
          :value="flow.id"
          :disabled="busy"
          @change="select"
        >
          <option value="">{{ t('新工作流', 'New workflow') }}</option>
          <option v-for="f in list" :key="f.id" :value="f.id">{{ f.name }}</option>
        </select>
        <button :disabled="busy" @click="discard() && edit(empty())">
          ＋ {{ t('新建', 'New') }}
        </button>
        <button :disabled="busy" @click="discard() && perform(load)">
          {{ t('重新加载', 'Reload') }}
        </button>
        <button class="ml-auto text-danger" :disabled="busy || !flow.id" @click="perform(remove)">
          {{ t('删除', 'Delete') }}
        </button>
      </header>
      <div class="grid items-start gap-5 lg:grid-cols-[minmax(0,1.5fr)_minmax(20rem,1fr)]">
        <fieldset class="min-w-0 space-y-3" :disabled="busy">
          <div class="row">
            <h3>{{ t('编辑工作流', 'Editor') }}{{ dirty ? ' *' : '' }}</h3>
            <button class="ml-auto" @click="perform(validate)">{{ t('校验', 'Validate') }}</button>
            <button @click="perform(() => save('save'))">{{ t('保存', 'Save') }}</button>
            <button class="primary" @click="perform(() => save('run'))">
              ▶ {{ dirty ? t('保存并运行', 'Save & run') : t('运行', 'Run') }}
            </button>
          </div>
          <p v-if="error" role="alert" class="break-words text-danger">{{ error }}</p>
          <p v-if="notice" role="status" class="text-success">{{ notice }}</p>
          <label
            >{{ t('工作流名称', 'Workflow name')
            }}<input
              v-model.trim="flow.name"
              maxlength="128"
              :placeholder="t('例如：整理报告', 'e.g. Prepare report')"
          /></label>
          <label>{{ t('描述', 'Description') }}<input v-model="flow.description" /></label>
          <div class="row">
            <h3>{{ t('变量', 'Variables') }}</h3>
            <button class="ml-auto" @click="variables.push(['', ''])">
              ＋ {{ t('添加变量', 'Add variable') }}
            </button>
          </div>
          <div v-for="(row, i) in variables" :key="i" class="row">
            <input
              v-model.trim="row[0]"
              class="flex-1"
              :aria-label="t('变量名', 'Variable name')"
              placeholder="key"
            /><input
              v-model="row[1]"
              class="flex-1"
              :aria-label="t('默认值', 'Default value')"
              :placeholder="t('默认值', 'Default value')"
            /><button
              :aria-label="t('删除变量', 'Remove variable')"
              @click="variables.splice(i, 1)"
            >
              ×
            </button>
          </div>
          <WorkflowSteps v-model="flow.steps" :tools="tools" />
          <details>
            <summary>{{ t('导入与导出', 'Import & export') }} · JSON</summary>
            <textarea v-model="transfer" rows="6" aria-label="JSON"></textarea>
            <div class="row">
              <button
                @click="
                  perform(async () => {
                    transfer = JSON.stringify(payload(), null, 2);
                  })
                "
              >
                {{ t('生成 JSON', 'Generate JSON') }}</button
              ><button @click="perform(importFlow)">{{ t('导入为副本', 'Import as copy') }}</button>
            </div>
          </details>
        </fieldset>
        <div class="min-w-0 space-y-5 rounded-panel border border-border bg-sidebar p-4">
          <section class="space-y-2">
            <h3>{{ t('批量运行', 'Batch run') }}</h3>
            <p class="text-muted">
              {{
                t(
                  '每行一个 JSON 对象，覆盖本次任务变量。变量和日志会保存到本机。',
                  'One JSON object per job overrides defaults. Variables and logs are saved locally.'
                )
              }}
            </p>
            <textarea
              v-model="batch"
              :disabled="busy"
              rows="3"
              :aria-label="t('批量变量', 'Batch variables')"
              :placeholder="example"
            ></textarea>
            <button :disabled="busy || !batch.trim()" @click="perform(() => save('batch'))">
              {{
                dirty ? t('保存并批量入队', 'Save & enqueue batch') : t('批量入队', 'Enqueue batch')
              }}
            </button>
          </section>
          <WorkflowQueue ref="queue" />
        </div>
      </div>
    </div>
  </section>
</template>
<style scoped>
.flows :deep(.row) {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  flex-wrap: wrap;
}
.flows :deep(h3) {
  font-weight: 600;
}
.flows :deep(:is(button, input:not([type='checkbox']), select, textarea)) {
  border: 1px solid var(--border-default);
  border-radius: 0.4rem;
  background: var(--surface-editor);
  padding: 0.38rem 0.6rem;
  min-width: 0;
}
.flows :deep(button) {
  cursor: pointer;
}
.flows :deep(button:hover:enabled),
.flows :deep(button[aria-pressed='true']) {
  background: var(--surface-hover);
  border-color: var(--accent-color);
}
.flows :deep(button:disabled) {
  opacity: 0.45;
  cursor: default;
}
.flows :deep(button.primary) {
  background: var(--accent-color);
  color: var(--statusbar-fg);
}
.flows :deep(button.primary:hover:enabled) {
  background: var(--accent-color);
  filter: brightness(1.1);
}
.flows :deep(label) {
  min-width: 0;
}
.flows :deep(label > input:not([type])),
.flows :deep(label > select),
textarea {
  display: block;
  width: 100%;
  margin-top: 0.3rem;
}
.flows :deep(input[type='number']) {
  width: 5.5rem;
}
.flows :deep(input[type='checkbox']) {
  accent-color: var(--accent-color);
}
textarea {
  font-family: var(--font-mono-stack);
  resize: vertical;
}
summary {
  cursor: pointer;
}
</style>
