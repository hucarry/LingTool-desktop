<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue';
import { studioApi, type Project, type Example, type Run } from '../services/pluginApi';
import { useI18n } from '../composables/useI18n';
import UiButton from './ui/UiButton.vue';
import UiInput from './ui/UiInput.vue';
import UiSelect from './ui/UiSelect.vue';

const { locale } = useI18n();
const t = (zh: string, en: string) => (locale.value === 'en-US' ? en : zh);
const projects = ref<Project[]>([]);
const examples = ref<Example[]>([]);
const selected = ref('');
const current = computed(() => projects.value.find((p) => p.id === selected.value));
const form = reactive({
  template: 'hello',
  id: '',
  name: '',
  version: '1.0.0',
  author: '',
  description: '',
});
const busy = ref(false);
const error = ref('');
const step = ref(0);
const trusted = ref(false);
const args = ref('');
const run = ref<Run>();
const archive = ref('');
async function perform(task: () => Promise<void>) {
  if (busy.value) return;
  busy.value = true;
  error.value = '';
  try {
    await task();
  } catch (e) {
    error.value = e instanceof Error ? e.message : String(e);
  } finally {
    busy.value = false;
  }
}
function select(id: string) {
  selected.value = id;
  step.value = id ? 0 : 1;
  args.value = current.value?.sample ?? '';
  trusted.value = false;
  run.value = undefined;
  archive.value = error.value = '';
}
function refresh() {
  return perform(async () => {
    const list = await studioApi.list();
    projects.value = list.projects;
    examples.value = list.examples;
    select(current.value?.id ?? list.projects[0]?.id ?? '');
  });
}
function create() {
  return perform(async () => {
    const project = await studioApi.create({ ...form });
    projects.value.unshift(project);
    select(project.id);
    form.name = form.id = '';
  });
}
function debug() {
  return perform(async () => {
    run.value = undefined;
    run.value = await studioApi.debug({
      id: selected.value,
      args: args.value ? args.value.split('\n') : [],
      confirm: trusted.value,
    });
  });
}
function pack() {
  return perform(async () => {
    archive.value = '';
    archive.value = (await studioApi.pack({ id: selected.value })).path;
  });
}
onMounted(refresh);
</script>
<template>
  <section class="my-3 rounded-panel border border-border p-3 text-sm">
    <h2 class="font-semibold text-accent">{{ t('插件工作室', 'Plugin Studio') }} · Python</h2>
    <fieldset class="mt-3 min-w-0 space-y-3" :disabled="busy" :aria-busy="busy">
      <div class="flex flex-wrap items-center gap-2">
        <div v-if="projects.length" class="min-w-40 flex-1">
          <UiSelect
            :model-value="step ? '' : selected"
            :aria-label="t('项目', 'Project')"
            @update:model-value="select"
          >
            <option value="">{{ t('新建项目', 'New project') }}</option>
            <option v-for="p in projects" :key="p.id" :value="p.id">
              {{ p.name }} · {{ p.id }} · {{ p.version }}
            </option>
          </UiSelect>
        </div>
        <UiButton v-if="!step && projects.length" @click="select('')"
          >＋ {{ t('新建项目', 'New project') }}</UiButton
        >
        <UiButton @click="refresh">{{ t('刷新项目', 'Refresh projects') }}</UiButton>
        <span v-if="busy" role="status">{{ t('处理中…', 'Working…') }}</span>
      </div>
      <p v-if="error" class="break-all text-danger" role="alert">{{ error }}</p>
      <template v-if="step === 1">
        <h3>1 / 2 · {{ t('从示例库选择模板', 'Choose an example') }}</h3>
        <div class="grid gap-2 sm:grid-cols-3">
          <button
            v-for="e in examples"
            :key="e.id"
            type="button"
            class="cursor-pointer rounded-panel border border-border p-3 text-left hover:bg-accent-soft"
            @click="
              form.template = e.id;
              step = 2;
            "
          >
            <strong>{{ t(e.name, e.english) }}</strong
            ><span class="block text-xs text-muted">{{ e.id }}.py · {{ e.sample }}</span>
          </button>
        </div>
      </template>
      <form v-else-if="step === 2" class="space-y-3" @submit.prevent="create">
        <h3>2 / 2 · {{ t('填写插件信息', 'Plugin details') }} · {{ form.template }}.py</h3>
        <div class="grid gap-3 sm:grid-cols-2">
          <label
            >{{ t('插件 ID', 'Plugin ID')
            }}<UiInput v-model="form.id" required maxlength="100" placeholder="demo.hello"
          /></label>
          <label
            >{{ t('名称', 'Name') }}<UiInput v-model="form.name" required maxlength="200"
          /></label>
          <label>{{ t('版本', 'Version') }}<UiInput v-model="form.version" required /></label>
          <label>{{ t('作者', 'Author') }}<UiInput v-model="form.author" /></label>
          <label class="sm:col-span-2"
            >{{ t('描述', 'Description') }}<UiInput v-model="form.description"
          /></label>
        </div>
        <div class="flex gap-2">
          <UiButton
            @click="
              step = 1;
              error = '';
            "
            >{{ t('上一步', 'Back') }}</UiButton
          ><UiButton variant="primary" type="submit">{{
            t('创建项目', 'Create project')
          }}</UiButton>
        </div>
      </form>
      <template v-else-if="current">
        <p class="break-all select-text">{{ current.path }}</p>
        <p class="text-xs text-muted">
          {{
            t(
              '在此目录编辑 main.py 和 plugin.json。toolhub.py 提供标准库 SDK。',
              'Edit main.py and plugin.json here. toolhub.py contains the standard-library SDK.'
            )
          }}
        </p>
        <label class="block"
          >{{ t('调试参数（每行一个）', 'Debug arguments (one per line)')
          }}<textarea v-model="args" rows="2" class="ui-field font-mono" />
        </label>
        <label class="flex items-center gap-2"
          ><input v-model="trusted" type="checkbox" />{{
            t('我信任此项目，允许在本机运行代码', 'I trust this project to run code on this device')
          }}</label
        >
        <div class="flex flex-wrap gap-2">
          <UiButton variant="primary" :disabled="!trusted" @click="debug">{{
            t('调试运行', 'Run debug')
          }}</UiButton
          ><UiButton @click="pack">{{ t('打包', 'Build') }} .toolhub</UiButton>
        </div>
        <p v-if="archive" role="status" class="break-all select-text text-accent">
          {{ t('已打包', 'Package ready') }} · {{ archive }}
        </p>
        <article
          v-if="run"
          class="max-h-96 space-y-2 overflow-auto rounded-panel bg-accent-soft p-3 break-all select-text"
          aria-live="polite"
        >
          <p :class="run.exitCode ? 'text-danger' : 'text-muted'">
            {{ t('退出码', 'Exit code') }} {{ run.exitCode }}
          </p>
          <template v-if="run.result">
            <h3 class="font-semibold">{{ run.result.title }}</h3>
            <p class="whitespace-pre-wrap">{{ run.result.summary }}</p>
            <ul>
              <li v-for="(file, i) in run.result.files" :key="i">{{ file }}</li>
            </ul>
            <pre class="whitespace-pre-wrap">{{ JSON.stringify(run.result.data, null, 2) }}</pre>
          </template>
          <p v-else>
            {{ t('未检测到有效的 TOOLHUB_RESULT 行', 'No valid TOOLHUB_RESULT line found') }}
          </p>
          <pre v-if="run.stdout" class="whitespace-pre-wrap">{{ run.stdout }}</pre>
          <pre v-if="run.stderr" class="whitespace-pre-wrap text-danger">{{ run.stderr }}</pre>
        </article>
      </template>
    </fieldset>
  </section>
</template>
