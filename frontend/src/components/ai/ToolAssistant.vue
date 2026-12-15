<script setup lang="ts">
import { computed, ref, shallowRef, watch } from 'vue';
import type { ToolItem } from '../../types';
import { useI18n } from '../../composables/useI18n';
import { platform } from '../../services/platform';
import { useAiSettingsStore } from '../../stores/aiSettings';
import { makePreview, parseSuggestions, type Action } from './assistant';

import { useAiClipboard } from './useAiClipboard';

const props = defineProps<{ tool: ToolItem; logs: string }>();
const emit = defineEmits<{ apply: [Record<string, string>] }>();
const settings = useAiSettingsStore();
const { locale } = useI18n();
const zh = computed(() => locale.value === 'zh-CN');
const goal = ref('');
const preview = shallowRef<{ action: Action; input: ReturnType<typeof makePreview> }>();
const busy = ref(false);
const reply = ref('');
const error = ref('');
const suggestions = ref<Record<string, string>>();
const isDocument = ref(false);
const { copy, copied, failed, reset } = useAiClipboard();
let generation = 0;

function clear() {
  generation++;
  reset();
  isDocument.value = false;
  preview.value = undefined;
  busy.value = false;
  reply.value = error.value = '';
  suggestions.value = undefined;
}
watch(
  [
    () => props.tool,
    locale,
    () => settings.isCloudModelEnabled,
    () => settings.activeProviderId,
    () => settings.apiBase,
    () => settings.model,
  ],
  () => {
    clear();
    goal.value = '';
  },
  { deep: true }
);

function prepare(action: Action) {
  clear();
  const input = makePreview(props.tool, action, goal.value, props.logs, locale.value);
  if (action === 'suggest' && !input.fields.length) {
    error.value = zh.value ? '没有可回填的非敏感参数。' : 'No non-sensitive fields to fill.';
    return;
  }
  preview.value = { action, input };
}

async function send() {
  if (!preview.value || busy.value || !settings.isCloudModelEnabled) return;
  const { action, input } = preview.value;
  preview.value = undefined;
  busy.value = true;
  const current = generation;
  try {
    const { text } = await platform<{ text: string }>('ai', action, { ...input, confirmed: true });
    if (current !== generation) return;
    if (action === 'suggest') {
      const values = parseSuggestions(text, input.fields);
      if (!Object.keys(values).length) throw new Error();
      suggestions.value = values;
    } else {
      isDocument.value = action === 'document';
      reply.value = isDocument.value
        ? text.trim().replace(/^```(?:markdown|md)?[ \t]*\r?\n([\s\S]*?)\r?\n```$/i, '$1')
        : text;
      if (!reply.value.trim()) throw new Error();
    }
  } catch {
    if (current === generation)
      error.value = zh.value
        ? '未获得可用回复，请检查 AI 设置或调整请求后重试。'
        : 'No usable response. Check AI settings or revise your request.';
  } finally {
    if (current === generation) busy.value = false;
  }
}
function apply() {
  if (suggestions.value) emit('apply', suggestions.value);
  clear();
}
</script>

<template>
  <details class="rounded-md border border-border p-3 text-xs text-foreground">
    <summary class="cursor-pointer font-semibold">
      {{ zh ? 'AI 工具助手' : 'AI tool assistant' }}
    </summary>
    <p v-if="!settings.isCloudModelEnabled" class="mt-2 text-muted">
      {{ zh ? '请先在 AI 设置中启用云端模型。' : 'Enable the cloud model in AI settings first.' }}
    </p>
    <div v-else class="mt-3 grid min-w-0 gap-2" aria-live="polite">
      <p v-if="busy">{{ zh ? '正在等待回复…' : 'Waiting for a response…' }}</p>
      <template v-else-if="preview">
        <p>
          {{
            zh
              ? '以下内容将发送给当前 AI 服务。请检查是否含敏感信息。'
              : 'Review the data for sensitive information before sending it to the configured AI service.'
          }}
          {{ settings.model }}
        </p>
        <p v-if="preview.action === 'diagnose'">
          {{
            zh
              ? '仅包含日志末尾最多 6000 个字符。'
              : 'Includes up to the last 6,000 log characters.'
          }}
        </p>
        <pre dir="auto">{{ JSON.stringify(preview.input, null, 2) }}</pre>
        <div class="flex flex-wrap gap-2">
          <button type="button" @click="clear">{{ zh ? '取消' : 'Cancel' }}</button>
          <button type="button" @click="send">{{ zh ? '确认发送' : 'Confirm and send' }}</button>
        </div>
      </template>
      <template v-else>
        <input
          v-model="goal"
          class="rounded border border-border bg-editor p-2"
          maxlength="1000"
          :aria-label="zh ? '运行目标' : 'Run goal'"
          :placeholder="
            zh ? '希望完成什么？用于参数建议（可选）' : 'Optional goal for parameter suggestions'
          "
          @keydown.enter.stop.prevent
        />
        <div class="flex flex-wrap gap-2">
          <button type="button" @click="prepare('explain')">
            {{ zh ? '解释工具' : 'Explain tool' }}
          </button>
          <button type="button" @click="prepare('suggest')">
            {{ zh ? '建议参数' : 'Suggest parameters' }}
          </button>
          <button type="button" @click="prepare('document')">
            {{ zh ? '生成插件说明文档' : 'Generate plugin README' }}
          </button>
          <button type="button" :disabled="!logs.trim()" @click="prepare('diagnose')">
            {{ zh ? '诊断日志' : 'Diagnose logs' }}
          </button>
        </div>
        <p v-if="error" role="alert">{{ error }}</p>
        <div v-if="isDocument && reply" class="flex flex-wrap items-center justify-between gap-2">
          <strong>README.md</strong>
          <button type="button" @click="copy(reply)">
            {{ copied ? (zh ? '已复制' : 'Copied') : zh ? '复制 Markdown' : 'Copy Markdown' }}
          </button>
          <p v-if="failed" role="alert">
            {{
              zh
                ? '无法写入剪贴板，请手动选择并复制下方文档。'
                : 'Clipboard unavailable. Select and copy the document below.'
            }}
          </p>
        </div>
        <pre v-if="reply" class="select-text">{{ reply }}</pre>
        <template v-if="suggestions">
          <pre>{{ JSON.stringify(suggestions, null, 2) }}</pre>
          <button type="button" @click="apply">
            {{ zh ? '回填以上参数（不运行）' : 'Apply these values without running' }}
          </button>
        </template>
      </template>
    </div>
  </details>
</template>

<style scoped>
button {
  padding: 0.35rem 0.6rem;
  border: 1px solid var(--color-border);
  border-radius: 0.35rem;
  cursor: pointer;
}
button:hover:enabled {
  color: var(--color-accent);
  border-color: currentColor;
}
button:disabled {
  opacity: 0.5;
  cursor: default;
}
pre {
  max-height: 14rem;
  overflow: auto;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
  background: var(--color-editor);
  padding: 0.6rem;
}
</style>
