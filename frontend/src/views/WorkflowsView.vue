<script setup lang="ts">
import { ref, computed, onMounted } from 'vue';
import { onBeforeRouteLeave } from 'vue-router';
import WorkflowStepEditor, {
  type EditorStep,
} from '../components/workflows/WorkflowStepEditor.vue';
import WorkflowRunPanel from '../components/workflows/WorkflowRunPanel.vue';
import {
  request,
  useLanguage,
  type Workflow,
  type Run,
  type Tool,
} from '../components/workflows/workflow';
const { t } = useLanguage();
type Definition = Workflow;
type Draft = Omit<Workflow, 'steps'> & {
  maxParallel: number;
  intervalMinutes: number;
  steps: EditorStep[];
};
const empty = (): Draft => ({
  id: '',
  name: '',
  description: '',
  variables: {},
  maxParallel: 1,
  intervalMinutes: 0,
  steps: [],
});
const list = ref<Definition[]>([]);
const tools = ref<Tool[]>([]);
const flow = ref(empty());
const queue = ref<InstanceType<typeof WorkflowRunPanel>>();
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
function edit(item: Definition, reset = true) {
  const copy: Definition = JSON.parse(JSON.stringify(item));
  flow.value = {
    ...copy,
    maxParallel: copy.maxParallel ?? 1,
    intervalMinutes: copy.intervalMinutes ?? 0,
    steps: copy.steps.map((step) => ({ when: '', ...step })),
  };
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
  const { maxParallel, intervalMinutes, steps } = flow.value;
  if (!Number.isInteger(maxParallel) || maxParallel < 1 || maxParallel > 64)
    throw Error(t('最大并行数应为 1–64 的整数', 'Max parallel must be an integer from 1 to 64'));
  if (!Number.isInteger(intervalMinutes) || intervalMinutes < 0 || intervalMinutes > 2147483647)
    throw Error(
      t('间隔应为非负整数（分钟）', 'Interval must be a non-negative integer in minutes')
    );
  for (const step of steps) {
    if (
      !Number.isInteger(step.retries) ||
      step.retries < 0 ||
      step.retries > 5 ||
      !Number.isInteger(step.timeoutSeconds) ||
      step.timeoutSeconds < 1 ||
      step.timeoutSeconds > 86400
    )
      throw Error(
        step.id +
          t(
            '：检查重试次数（0–5）和超时（1–86400 秒）',
            ': Check retries (0–5) and timeout (1–86400 s)'
          )
      );
  }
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
  let item: Definition = flow.value;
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
function exportTemplate(download = false) {
  transfer.value = JSON.stringify({ ...payload(), id: '' }, null, 2);
  if (!download) return;
  const link = document.createElement('a');
  link.href = URL.createObjectURL(new Blob([transfer.value], { type: 'application/json' }));
  link.download = (flow.value.name || 'workflow') + '.json';
  link.click();
  window.setTimeout(() => URL.revokeObjectURL(link.href), 1000);
}
function readTemplate(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  input.value = '';
  if (file)
    perform(async () => {
      transfer.value = await file.text();
    });
}
async function importFlow() {
  let workflow;
  try {
    workflow = JSON.parse(transfer.value);
  } catch {
    throw Error(t('模板 JSON 格式无效', 'Invalid template JSON'));
  }
  if (!Array.isArray(workflow?.steps)) throw Error(t('模板缺少步骤', 'Missing template steps'));
  if (
    Object.entries(workflow).some(
      ([key, value]) => key.toLowerCase() === 'intervalminutes' && Number(value) > 0
    ) &&
    !window.confirm(
      t(
        '此模板会启用定时运行，请确认工具和参数可信。继续导入？',
        'This template enables scheduled runs. Trust its tools and arguments and continue importing?'
      )
    )
  )
    return;
  if (!discard()) return;
  const item = await request<Workflow>('import', { workflow });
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
          <div class="row">
            <label
              >{{ t('最大并行数', 'Max parallel') }}
              <input v-model.number="flow.maxParallel" type="number" min="1" max="64"
            /></label>
            <label
              >{{ t('间隔（分钟）', 'Interval (minutes)') }}
              <input v-model.number="flow.intervalMinutes" type="number" min="0"
            /></label>
            <small class="text-muted">{{
              t('0 关闭定时，保存后生效', '0 disables scheduling. Save to apply.')
            }}</small>
          </div>
          <WorkflowStepEditor :key="flow.id" v-model="flow.steps" :tools="tools" />
          <details>
            <summary>{{ t('模板导入与导出', 'Import & export templates') }} · JSON</summary>
            <p class="text-muted">
              {{
                t(
                  '模板包含变量和参数，分享前请检查敏感内容。',
                  'Templates include variables and arguments. Review sensitive values before sharing.'
                )
              }}
            </p>
            <input
              type="file"
              accept=".json,application/json"
              :aria-label="t('读取模板', 'Load template')"
              @change="readTemplate"
            />
            <textarea v-model="transfer" rows="6" aria-label="JSON"></textarea>
            <div class="row">
              <button @click="perform(async () => exportTemplate())">
                {{ t('生成 JSON', 'Generate JSON') }}
              </button>
              <button @click="perform(async () => exportTemplate(true))">
                {{ t('下载模板', 'Download template') }}
              </button>
              <button :disabled="!transfer.trim()" @click="perform(importFlow)">
                {{ t('导入为副本', 'Import as copy') }}
              </button>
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
          <WorkflowRunPanel
            ref="queue"
            :scheduled="list.some((item) => (item.intervalMinutes ?? 0) > 0)"
          />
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
