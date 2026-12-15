<script setup lang="ts">
import { watch, computed, onMounted, onUnmounted, ref } from 'vue';
import WorkflowLog from './WorkflowLog.vue';
import { request, useLanguage, type Run, type Summary } from './workflow';
const { t, status } = useLanguage();
const props = defineProps<{ scheduled: boolean }>();
const queue = ref<{ paused: boolean; items: Summary[] }>({ paused: false, items: [] });
const history = ref<Summary[]>([]);
const completed = computed(() => history.value.filter((row) => row.finishedAt));
const detail = ref<Run>();
const versions = computed(() => detail.value?.steps.filter((step) => step.pluginVersion) ?? []);
const error = ref('');
const busy = ref(false);
const selected = ref('');
let sequence = 0;
let timer: number | undefined;
let disposed = false;
async function refresh(runId = selected.value) {
  selected.value = runId;
  const ticket = ++sequence;
  window.clearTimeout(timer);
  try {
    const [state, rows] = await Promise.all([
      request<typeof queue.value>('queue'),
      request<Summary[]>('history'),
    ]);
    if (ticket !== sequence) return;
    queue.value = state;
    history.value = rows;
    if (!rows.some((r) => r.runId === selected.value))
      selected.value = state.items[0]?.runId ?? rows[0]?.runId ?? '';
    const snapshot = selected.value
      ? await request<Run>('status', { runId: selected.value })
      : undefined;
    if (ticket === sequence) {
      detail.value = snapshot;
      error.value = '';
    }
  } catch (e) {
    if (ticket === sequence) error.value = String(e);
  } finally {
    if (!disposed && ticket === sequence && (queue.value.items.length || props.scheduled))
      timer = window.setTimeout(() => refresh(), queue.value.items.length ? 800 : 10000);
  }
}
async function control(action: string, runId?: string) {
  if (busy.value) return;
  if (
    action === 'clearHistory' &&
    !window.confirm(t('清空所有已完成记录？', 'Clear all completed runs?'))
  )
    return;
  if (
    action === 'retry' &&
    !window.confirm(
      t(
        '将从头重跑整个工作流，已完成的步骤可能重复执行。继续？',
        'Retry the entire workflow? Completed steps may run again.'
      )
    )
  )
    return;
  if (
    action === 'recover' &&
    !window.confirm(
      t(
        '从此记录恢复执行？未完成的步骤可能再次运行。',
        'Recover this run? Unfinished steps may run again.'
      )
    )
  )
    return;
  busy.value = true;
  try {
    const result = await request<Run>(action, runId ? { runId } : {});
    await refresh(action === 'retry' || action === 'recover' ? result.runId : selected.value);
  } catch (e) {
    error.value = String(e);
  } finally {
    busy.value = false;
  }
}
watch(
  () => props.scheduled,
  () => refresh()
);
onMounted(() => refresh());
onUnmounted(() => {
  disposed = true;
  sequence++;
  window.clearTimeout(timer);
});
defineExpose({ refresh });
</script>
<template>
  <section class="min-w-0 space-y-3">
    <div class="row">
      <h3>{{ t('任务队列', 'Queue') }} · {{ queue.items.length }}</h3>
      <button class="ml-auto" @click="refresh()">{{ t('刷新', 'Refresh') }}</button>
      <button :disabled="busy" @click="control(queue.paused ? 'resume' : 'pause')">
        {{ queue.paused ? t('恢复队列', 'Resume queue') : t('暂停队列', 'Pause queue') }}
      </button>
    </div>
    <p v-if="error" role="alert" class="text-danger">{{ error }}</p>
    <p class="text-muted">
      {{
        queue.paused
          ? t('队列已暂停。当前步骤完成后等待恢复。', 'Queue paused. The current step can finish.')
          : queue.items.length
            ? t('暂停在步骤之间生效。', 'Pauses take effect between steps.')
            : t('队列为空', 'Queue empty')
      }}
    </p>
    <div class="max-h-72 space-y-1 overflow-auto">
      <div v-for="(job, i) in queue.items" :key="job.runId" class="row">
        <button
          class="flex-1 truncate text-left"
          :aria-pressed="selected === job.runId"
          @click="refresh(job.runId)"
        >
          {{ i + 1 }} · {{ job.name }} ·
          {{
            job.individuallyPaused && job.status === 'running'
              ? t('等待暂停', 'Pausing')
              : status(job.status)
          }}
        </button>
        <button
          :disabled="busy"
          @click="control(job.individuallyPaused ? 'resume' : 'pause', job.runId)"
        >
          {{ job.individuallyPaused ? t('恢复', 'Resume') : t('暂停', 'Pause') }}
        </button>
        <button :disabled="busy" @click="control('cancel', job.runId)">
          {{ t('取消', 'Cancel') }}
        </button>
      </div>
    </div>
    <section v-if="versions.length" class="space-y-1">
      <h3>{{ t('运行时插件版本', 'Plugin versions at execution') }}</h3>
      <div v-for="step in versions" :key="step.id" class="row break-all">
        <code>{{ step.id }} · {{ step.toolId }}</code
        ><span class="text-accent">{{ step.pluginVersion }}</span>
      </div>
    </section>
    <WorkflowLog v-if="detail" :key="detail.runId" :run="detail" />
    <div class="row">
      <h3>{{ t('运行历史', 'History') }} · {{ completed.length }}</h3>
      <button
        class="ml-auto"
        :disabled="busy || !completed.length"
        @click="control('clearHistory')"
      >
        {{ t('清空历史', 'Clear history') }}
      </button>
    </div>
    <div class="max-h-80 space-y-1 overflow-auto">
      <div v-for="row in completed" :key="row.runId" class="row">
        <button
          class="min-w-0 flex-1 text-left"
          :aria-pressed="selected === row.runId"
          @click="refresh(row.runId)"
        >
          <span class="block truncate">{{ row.name }} · {{ status(row.status) }}</span
          ><small class="text-muted">{{ new Date(row.startedAt).toLocaleString() }}</small>
        </button>
        <button
          v-if="['interrupted', 'failed', 'cancelled'].includes(row.status)"
          :disabled="busy"
          @click="control('recover', row.runId)"
        >
          {{ t('恢复执行', 'Recover') }}
        </button>
        <button
          v-if="row.status === 'failed'"
          :disabled="busy"
          @click="control('retry', row.runId)"
        >
          {{ t('重试', 'Retry') }}
        </button>
      </div>
    </div>
  </section>
</template>
