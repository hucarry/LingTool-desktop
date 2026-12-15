<script setup lang="ts">
import PluginResultPanel from '../plugins/PluginResultPanel.vue';
import { useLanguage, type Run } from './workflow';
defineProps<{ run: Run }>();
const { t, status } = useLanguage();
</script>
<template>
  <section class="space-y-2 rounded-field border border-border p-3" aria-live="polite">
    <div class="row">
      <h3>{{ run.name }}</h3>
      <span :data-status="run.status">{{ status(run.status) }}</span
      ><span class="text-muted">{{ new Date(run.startedAt).toLocaleString() }}</span>
    </div>
    <div v-if="run.variables" class="row text-muted">
      <code v-for="(value, key) in run.variables" :key="key" class="break-all"
        >{{ key }} = {{ value }}</code
      >
    </div>
    <p v-if="run.error" class="text-danger">{{ run.error }}</p>
    <details
      v-for="step in run.steps"
      :key="step.id"
      :open="!!step.error || step.status === 'failed' || step.status === 'timedOut'"
    >
      <summary class="cursor-pointer py-1">
        {{ step.id }} · {{ step.name || step.toolId }} ·
        <span :data-status="step.status">{{ status(step.status) }}</span> · {{ step.durationMs }} ms
        · {{ t('尝试', 'Attempts') }} {{ step.attempts }}
        <span v-if="step.exitCode != null">· {{ t('退出码', 'Exit') }} {{ step.exitCode }}</span>
      </summary>
      <p v-if="step.error" class="text-danger">{{ step.error }}</p>
      <PluginResultPanel v-if="step.stdout" :chunks="[step.stdout]" />
      <pre v-if="step.stdout">stdout&#10;{{ step.stdout }}</pre>
      <pre v-if="step.stderr" class="text-warning">stderr&#10;{{ step.stderr }}</pre>
      <p v-if="step.truncated">{{ t('输出已截断', 'Output truncated') }}</p>
    </details>
  </section>
</template>
<style scoped>
[data-status='succeeded'] {
  color: var(--status-success);
}
[data-status='failed'],
[data-status='timedOut'] {
  color: var(--status-danger);
}
[data-status='running'] {
  color: var(--accent-color);
}
pre {
  max-height: 14rem;
  overflow: auto;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
  background: var(--surface-workbench);
  padding: 0.65rem;
}
</style>
