<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { useI18n } from '../../composables/useI18n';
import type { RunnerArgField } from '../../utils/argsSpec';
import UiButton from '../ui/UiButton.vue';
import UiInput from '../ui/UiInput.vue';
import UiSelect from '../ui/UiSelect.vue';

const props = defineProps<{
  toolId: string;
  fields: RunnerArgField[];
  values: Record<string, string>;
}>();
const emit = defineEmits<{ apply: [values: Record<string, string>] }>();
const { locale } = useI18n();
const text = (zh: string, en: string) => (locale.value === 'en-US' ? en : zh);
type Preset = { name: string; values: Record<string, string> };
const presets = ref<Preset[]>([]);
const name = ref('');
const selected = ref('');
const key = computed(() => `toolhub.args.v1:${props.toolId}`);
const failed = ref(false);
watch(
  key,
  () => {
    failed.value = false;
    name.value = selected.value = '';
    presets.value = [];
    try {
      const data: unknown = JSON.parse(localStorage.getItem(key.value) ?? '[]');
      if (Array.isArray(data))
        presets.value = data.filter(
          (p) => typeof p?.name === 'string' && p.values && typeof p.values === 'object'
        );
    } catch {
      failed.value = true;
    }
  },
  { immediate: true }
);
function commit(next: Preset[]) {
  try {
    localStorage.setItem(key.value, JSON.stringify(next));
    presets.value = next;
    failed.value = false;
    return true;
  } catch {
    failed.value = true;
    return false;
  }
}
function save() {
  const label = name.value.trim();
  const values = Object.fromEntries(
    props.fields
      .filter((f) => f.kind !== 'secret' && Object.hasOwn(props.values, f.name))
      .map((f) => [f.name, props.values[f.name]!])
  );
  if (
    label &&
    commit([...presets.value.filter((p) => p.name !== label), { name: label, values }])
  ) {
    selected.value = label;
    name.value = '';
  }
}
function apply() {
  const saved = presets.value.find((p) => p.name === selected.value)?.values;
  emit(
    'apply',
    Object.fromEntries(
      props.fields.map((f) => {
        const value = saved?.[f.name];
        const valid =
          f.kind !== 'secret' &&
          typeof value === 'string' &&
          (!f.options.length || f.options.some((o) => o.value === value));
        return [f.name, valid ? value : f.defaultValue];
      })
    )
  );
}
function remove() {
  if (commit(presets.value.filter((p) => p.name !== selected.value))) selected.value = '';
}
</script>
<template>
  <section class="space-y-2 rounded-panel border border-border p-3">
    <strong class="text-sm">{{ text('参数预设', 'Argument presets') }}</strong>
    <div class="flex gap-2">
      <UiSelect v-model="selected" :aria-label="text('预设', 'Preset')"
        ><option value="">{{ text('默认值', 'Defaults') }}</option>
        <option v-for="p in presets" :key="p.name" :value="p.name">{{ p.name }}</option></UiSelect
      >
      <UiButton @click="apply">{{ text('应用', 'Apply') }}</UiButton
      ><UiButton :disabled="!selected" @click="remove">{{ text('删除', 'Delete') }}</UiButton>
    </div>
    <div class="flex gap-2">
      <UiInput
        v-model="name"
        :placeholder="text('预设名称', 'Preset name')"
        maxlength="80"
      /><UiButton :disabled="!name.trim()" @click="save">{{
        presets.some((p) => p.name === name.trim())
          ? text('覆盖', 'Overwrite')
          : text('保存', 'Save')
      }}</UiButton>
    </div>
    <p class="text-xs text-muted">
      {{
        text(
          '仅保存在本机，不含秘密字段和隐藏参数。',
          'Saved locally without secret or hidden fields.'
        )
      }}
    </p>
    <p v-if="failed" role="alert" class="text-danger">
      {{ text('无法读写预设', 'Cannot access presets') }}
    </p>
  </section>
</template>
