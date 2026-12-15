<script setup lang="ts">
import { computed, ref } from 'vue';
import { storeToRefs } from 'pinia';

import UiButton from '../components/ui/UiButton.vue';
import UiInput from '../components/ui/UiInput.vue';
import UiPanel from '../components/ui/UiPanel.vue';
import { useI18n } from '../composables/useI18n';
import { useAiSettingsStore } from '../stores/aiSettings';
import type { AiProviderView } from '../types';

const { t } = useI18n();
const aiSettingsStore = useAiSettingsStore();
const {
  isCloudModelEnabled,
  activeProviderId,
  activeKeyId,
  activeKey,
  providers,
  activeProvider,
  model,
  saving,
  isTesting,
  isTestingModel,
  testResult,
  testModelMessage,
} = storeToRefs(aiSettingsStore);

async function fetchModelsForKey(keyId: string): Promise<void> {
  aiSettingsStore.selectApiKey(keyId);
  await aiSettingsStore.testConnection();
}

const modelDraft = ref('');
const isAddingModel = ref(false);
const editingModelName = ref('');
const editModelDraft = ref('');
const editingProviderId = ref('');
const editProviderNameDraft = ref('');
const showPasswordMap = ref<Record<string, boolean>>({});
const activatedModelsMap = ref<Record<string, string[]>>({});
const activatedKeysMap = ref<Record<string, string[]>>({});

function getActivatedKeyIds(providerId: string): string[] {
  if (!activatedKeysMap.value[providerId]) {
    const provider = providers.value.find((p) => p.id === providerId);
    if (provider) {
      const activeIds = provider.apiKeys.filter((k) => k.isEnabled !== false).map((k) => k.id);
      activatedKeysMap.value[providerId] = activeIds;
    } else {
      activatedKeysMap.value[providerId] = [];
    }
  }
  return activatedKeysMap.value[providerId];
}

function isKeyActivated(providerId: string, keyId: string): boolean {
  return getActivatedKeyIds(providerId).includes(keyId);
}

function toggleKeyActivation(providerId: string, keyId: string): void {
  const activeIds = getActivatedKeyIds(providerId);
  const idx = activeIds.indexOf(keyId);
  if (idx > -1) {
    activeIds.splice(idx, 1);
  } else {
    activeIds.push(keyId);
  }

  if (activeProvider.value) {
    const keyObj = activeProvider.value.apiKeys.find((k) => k.id === keyId);
    if (keyObj) {
      keyObj.isEnabled = idx === -1;
    }
  }

  aiSettingsStore.saveSettings();
}

function startEditProvider(provider: AiProviderView): void {
  editingProviderId.value = provider.id;
  editProviderNameDraft.value = provider.name;
}

function saveProviderName(providerId: string): void {
  if (!editingProviderId.value) return;
  const newName = editProviderNameDraft.value.trim();
  if (newName) {
    aiSettingsStore.renameProvider(providerId, newName);
  }
  editingProviderId.value = '';
}

function cancelEditProvider(): void {
  editingProviderId.value = '';
}

function getActivatedModels(providerId: string): string[] {
  if (!activatedModelsMap.value[providerId]) {
    const provider = providers.value.find((p) => p.id === providerId);
    activatedModelsMap.value[providerId] = provider ? [...provider.models] : [];
  }
  return activatedModelsMap.value[providerId];
}

function isModelActivated(providerId: string, modelName: string): boolean {
  return getActivatedModels(providerId).includes(modelName);
}

function toggleModelActivation(providerId: string, modelName: string): void {
  const list = getActivatedModels(providerId);
  const idx = list.indexOf(modelName);
  if (idx > -1) {
    list.splice(idx, 1);
    if (model.value === modelName) {
      model.value = list[0] ?? '';
    }
  } else {
    list.push(modelName);
    if (!model.value) {
      model.value = modelName;
    }
  }
  aiSettingsStore.saveSettings();
}

function selectPrimaryModel(modelName: string): void {
  if (activeProvider.value) {
    const list = getActivatedModels(activeProvider.value.id);
    if (!list.includes(modelName)) {
      list.push(modelName);
    }
  }
  aiSettingsStore.selectModel(modelName);
}

const currentKeyModels = computed<string[]>(() => {
  if (activeKey.value && activeKey.value.models !== undefined) {
    return activeKey.value.models;
  }
  return activeProvider.value?.models ?? [];
});

function handleAddNewModel(): void {
  const trimmed = modelDraft.value.trim();
  if (aiSettingsStore.addModel(trimmed)) {
    if (activeKey.value) {
      if (!activeKey.value.models) activeKey.value.models = [];
      if (!activeKey.value.models.includes(trimmed)) {
        activeKey.value.models.push(trimmed);
      }
    }
    if (activeProvider.value) {
      const list = getActivatedModels(activeProvider.value.id);
      if (!list.includes(trimmed)) {
        list.push(trimmed);
      }
    }
    modelDraft.value = '';
    isAddingModel.value = false;
    aiSettingsStore.saveSettings();
  }
}

function removeModel(modelName: string): void {
  if (activeKey.value && activeKey.value.models) {
    activeKey.value.models = activeKey.value.models.filter((m) => m !== modelName);
  }
  if (activeProvider.value) {
    activeProvider.value.models = activeProvider.value.models.filter((m) => m !== modelName);
  }
  aiSettingsStore.saveSettings();
}

function startEditModel(oldName: string): void {
  editingModelName.value = oldName;
  editModelDraft.value = oldName;
}

function saveModelName(oldName: string): void {
  const newName = editModelDraft.value.trim();
  if (!newName) return;
  if (newName !== oldName) {
    if (activeKey.value && activeKey.value.models) {
      const kIdx = activeKey.value.models.indexOf(oldName);
      if (kIdx !== -1) activeKey.value.models[kIdx] = newName;
    }
    if (activeProvider.value) {
      const idx = activeProvider.value.models.indexOf(oldName);
      if (idx !== -1) {
        activeProvider.value.models[idx] = newName;
        const list = getActivatedModels(activeProvider.value.id);
        const actIdx = list.indexOf(oldName);
        if (actIdx !== -1) {
          list[actIdx] = newName;
        }
        if (model.value === oldName) {
          aiSettingsStore.selectModel(newName);
        }
      }
    }
    aiSettingsStore.saveSettings();
  }
  editingModelName.value = '';
}

function isProviderReady(provider: AiProviderView): boolean {
  if (!provider.apiBase) return false;
  return provider.apiKeys.some(
    (k) => k.hasValue || Boolean(aiSettingsStore.getKeyDraft(provider.id, k.id))
  );
}

const hasActiveKey = computed(() => {
  if (!activeProvider.value) return false;
  return isProviderReady(activeProvider.value);
});

function getContextWindowBadge(modelName: string): string {
  const lower = modelName.toLowerCase();
  if (
    lower.includes('glm-5.2') ||
    lower.includes('glm-5.5') ||
    lower.includes('gemini-1.5') ||
    lower.includes('gemini-2')
  ) {
    return '1M';
  }
  if (
    lower.includes('glm-5-turbo') ||
    lower.includes('claude-3') ||
    lower.includes('claude-3-5') ||
    lower.includes('deepseek-r1')
  ) {
    return '204.8K';
  }
  if (
    lower.includes('gpt-4o') ||
    lower.includes('gpt-4-turbo') ||
    lower.includes('gpt-4') ||
    lower.includes('o1') ||
    lower.includes('o3')
  ) {
    return '128K';
  }
  if (lower.includes('deepseek') || lower.includes('qwen') || lower.includes('llama-3')) {
    return '128K';
  }
  if (lower.includes('gpt-3.5')) {
    return '16K';
  }
  return '128K';
}

function testTargetModel(targetModel: string): void {
  aiSettingsStore.selectModel(targetModel);
  aiSettingsStore.testSpecificModel();
}

function openApiKeyLink(): void {
  const apiBase = activeProvider.value?.apiBase || '';
  let url = 'https://platform.openai.com/api-keys';
  if (apiBase.includes('z.ai')) {
    url = 'https://z.ai';
  } else if (apiBase.includes('deepseek')) {
    url = 'https://platform.deepseek.com/api_keys';
  } else if (apiBase.includes('aliyun') || apiBase.includes('dashscope')) {
    url = 'https://dashscope.console.aliyun.com/';
  }
  window.open(url, '_blank');
}

function removeProvider(providerId: string): void {
  if (providers.value.length <= 1) {
    return;
  }

  if (window.confirm('删除此供应商及其密钥和模型配置？')) {
    aiSettingsStore.removeProvider(providerId);
  }
}

function removeKey(keyId: string): void {
  if (window.confirm('删除此 API Key？')) {
    aiSettingsStore.removeApiKey(keyId);
  }
}
</script>

<template>
  <section class="h-full overflow-auto p-3">
    <UiPanel class="flex min-h-full flex-col overflow-hidden p-0!">
      <header
        class="flex min-h-14 items-center justify-between gap-4 border-b border-border px-4 py-2.5"
      >
        <div class="min-w-0">
          <h2 class="text-base font-semibold text-foreground">{{ t('aiSettings.title') }}</h2>
          <p class="text-xs text-muted">
            {{
              saving ? '正在保存...' : '配置您用于驱动右下角悬浮 AI 助手的全局 API 密钥与模型参数'
            }}
          </p>
        </div>
        <label class="inline-flex shrink-0 items-center gap-2 text-xs text-muted cursor-pointer">
          <span>启用云端模型</span>
          <button
            type="button"
            role="switch"
            :aria-checked="isCloudModelEnabled"
            aria-label="启用云端模型"
            class="relative inline-flex h-5 w-9 shrink-0 items-center rounded-full p-0.5 transition-colors focus:outline-none cursor-pointer"
            :class="isCloudModelEnabled ? 'bg-accent' : 'bg-editor border border-border'"
            @click="isCloudModelEnabled = !isCloudModelEnabled"
          >
            <span
              class="inline-block h-4 w-4 rounded-full bg-white shadow-xs transition-transform"
              :class="isCloudModelEnabled ? 'translate-x-4' : 'translate-x-0'"
            />
          </button>
        </label>
      </header>

      <div class="grid min-h-0 flex-1 lg:grid-cols-[230px_minmax(0,1fr)]">
        <!-- Sidebar Provider List -->
        <aside class="flex flex-col border-b border-border bg-sidebar lg:border-r lg:border-b-0">
          <div class="flex h-10 items-center justify-between border-b border-border px-3">
            <h3 class="text-xs font-semibold text-muted tracking-wide">自定义供应商</h3>
          </div>

          <div class="flex-1 overflow-auto p-2 space-y-1">
            <div
              v-for="provider in providers"
              :key="provider.id"
              class="group flex items-center justify-between rounded px-2.5 py-2 text-xs transition-colors cursor-pointer"
              :class="
                provider.id === activeProviderId
                  ? 'bg-active text-foreground font-medium border border-accent/40 shadow-xs'
                  : 'text-muted hover:bg-hovered hover:text-foreground'
              "
              @click="aiSettingsStore.selectProvider(provider.id)"
            >
              <div class="flex items-center gap-2 min-w-0 flex-1">
                <!-- Provider Cube Icon -->
                <svg
                  class="h-4 w-4 shrink-0 text-muted group-hover:text-foreground"
                  fill="none"
                  viewBox="0 0 24 24"
                  stroke="currentColor"
                >
                  <path
                    stroke-linecap="round"
                    stroke-linejoin="round"
                    stroke-width="1.8"
                    d="M20 7l-8-4-8 4m16 0l-8 4m8-4v10l-8 4m0-10L4 7m8 4v10M4 7v10l8 4"
                  />
                </svg>

                <template v-if="editingProviderId === provider.id">
                  <input
                    v-model="editProviderNameDraft"
                    type="text"
                    class="w-full rounded border border-accent/60 bg-editor px-1.5 py-0.5 text-xs text-foreground outline-none focus:border-accent"
                    autofocus
                    @click.stop
                    @keyup.enter="saveProviderName(provider.id)"
                    @blur="saveProviderName(provider.id)"
                    @keyup.esc="cancelEditProvider"
                  />
                </template>
                <template v-else>
                  <span class="truncate" @dblclick.stop="startEditProvider(provider)">{{
                    provider.name
                  }}</span>
                </template>
              </div>

              <div class="flex items-center gap-1.5 shrink-0">
                <!-- Active Green Status Dot -->
                <span
                  class="h-2 w-2 rounded-full transition-colors"
                  :class="
                    isProviderReady(provider) && aiSettingsStore.isProviderEnabled(provider.id)
                      ? 'bg-emerald-500 shadow-[0_0_6px_rgba(16,185,129,0.5)]'
                      : 'bg-muted/40'
                  "
                  :title="
                    aiSettingsStore.isProviderEnabled(provider.id)
                      ? isProviderReady(provider)
                        ? '已激活并配置 API Key'
                        : '已激活，未配置 Key'
                      : '未激活此供应商'
                  "
                />

                <!-- Edit Provider Name Button -->
                <button
                  type="button"
                  class="inline-flex h-5 w-5 items-center justify-center rounded text-muted opacity-0 group-hover:opacity-100 hover:bg-hovered hover:text-foreground transition-opacity"
                  title="修改供应商名称"
                  @click.stop="startEditProvider(provider)"
                >
                  <svg class="h-3.5 w-3.5" fill="none" viewBox="0 0 24 24" stroke="currentColor">
                    <path
                      stroke-linecap="round"
                      stroke-linejoin="round"
                      stroke-width="2"
                      d="M15.232 5.232l3.536 3.536m-2.036-5.036a2.5 2.5 0 113.536 3.536L6.5 21.036H3v-3.572L16.732 3.732z"
                    />
                  </svg>
                </button>

                <!-- Delete Provider Button -->
                <button
                  v-if="providers.length > 1"
                  type="button"
                  class="inline-flex h-5 w-5 items-center justify-center rounded text-muted opacity-0 group-hover:opacity-100 hover:bg-danger/20 hover:text-danger transition-opacity"
                  title="删除供应商"
                  @click.stop="removeProvider(provider.id)"
                >
                  &times;
                </button>

                <!-- 切换激活该供应商开关 Toggle Switch (支持多选独立激活) -->
                <button
                  type="button"
                  role="switch"
                  :aria-checked="aiSettingsStore.isProviderEnabled(provider.id)"
                  class="relative inline-flex h-4 w-7 shrink-0 items-center rounded-full p-0.5 transition-colors cursor-pointer ml-1"
                  :class="
                    aiSettingsStore.isProviderEnabled(provider.id)
                      ? 'bg-accent'
                      : 'bg-editor border border-border'
                  "
                  :title="
                    aiSettingsStore.isProviderEnabled(provider.id)
                      ? '点击取消激活此供应商'
                      : '点击激活此供应商'
                  "
                  @click.stop="aiSettingsStore.toggleProviderEnabled(provider.id)"
                >
                  <span
                    class="inline-block h-3 w-3 rounded-full bg-white shadow-xs transition-transform"
                    :class="
                      aiSettingsStore.isProviderEnabled(provider.id)
                        ? 'translate-x-3'
                        : 'translate-x-0'
                    "
                  />
                </button>
              </div>
            </div>

            <p v-if="providers.length === 0" class="px-3 py-5 text-center text-xs text-muted">
              暂无供应商
            </p>
          </div>

          <div class="border-t border-border p-2">
            <button
              type="button"
              class="flex w-full items-center justify-center gap-1.5 rounded border border-dashed border-border px-3 py-2 text-xs text-muted hover:border-accent hover:text-foreground transition-colors"
              @click="aiSettingsStore.addProvider"
            >
              <span>+</span>
              <span>添加供应商</span>
            </button>
          </div>
        </aside>

        <!-- Right Main Form Area -->
        <main v-if="activeProvider" class="flex flex-col min-w-0 overflow-auto p-5 space-y-6">
          <!-- Status Banner Notice -->
          <div
            class="flex items-center gap-2 rounded border px-3.5 py-2.5 text-xs transition-colors"
            :class="
              hasActiveKey
                ? 'border-emerald-500/30 bg-emerald-500/10 text-emerald-400'
                : 'border-border bg-editor text-muted'
            "
          >
            <svg class="h-4 w-4 shrink-0" fill="none" viewBox="0 0 24 24" stroke="currentColor">
              <path
                stroke-linecap="round"
                stroke-linejoin="round"
                stroke-width="2"
                d="M13 16h-1v-4h-1m1-4h.01M21 12a9 9 0 11-18 0 9 9 0 0118 0z"
              />
            </svg>
            <span>{{
              hasActiveKey
                ? 'ⓘ API Key 设置成功，可正常使用网络服务。'
                : 'ⓘ 设置 API Key 后即可启用。'
            }}</span>
          </div>

          <!-- Base URL Input -->
          <div class="space-y-1.5">
            <div class="flex items-center justify-between">
              <span class="text-xs font-medium text-foreground">Base URL</span>
              <UiInput
                v-model="activeProvider.name"
                data-testid="provider-name"
                class="h-7 text-xs w-48 text-right bg-transparent border-none focus:ring-0"
              />
            </div>
            <UiInput
              v-model="activeProvider.apiBase"
              data-testid="provider-api-base"
              placeholder="https://api.example.com/v1"
              class="w-full font-mono text-xs"
            />
          </div>

          <!-- API Key Input List -->
          <div class="space-y-2.5">
            <div class="flex items-center justify-between">
              <div class="flex items-center gap-2">
                <span class="text-xs font-medium text-foreground">API Key 列表</span>
                <span class="text-[10px] text-muted"
                  >({{ activeProvider.apiKeys.length }} 个密钥)</span
                >
              </div>
              <div class="flex items-center gap-3">
                <button
                  type="button"
                  class="text-xs text-accent hover:underline flex items-center gap-1"
                  @click="openApiKeyLink"
                >
                  <span>获取 API Key</span>
                  <svg class="h-3 w-3" fill="none" viewBox="0 0 24 24" stroke="currentColor">
                    <path
                      stroke-linecap="round"
                      stroke-linejoin="round"
                      stroke-width="2"
                      d="M10 6H6a2 2 0 00-2 2v10a2 2 0 002 2h10a2 2 0 002-2v-4M14 4h6m0 0v6m0-6L10 14"
                    />
                  </svg>
                </button>
                <button
                  type="button"
                  class="flex items-center gap-1 rounded border border-border px-2 py-1 text-xs text-muted hover:border-accent hover:text-foreground transition-colors cursor-pointer"
                  @click="aiSettingsStore.addApiKey"
                >
                  <span>+ 添加 Key</span>
                </button>
              </div>
            </div>

            <div class="space-y-2">
              <div
                v-for="key in activeProvider.apiKeys"
                :key="key.id"
                class="group relative flex items-center gap-2 rounded-lg border p-2 transition-all cursor-pointer select-none"
                :class="[
                  key.id === activeKeyId
                    ? 'border-accent bg-accent/5 ring-1 ring-accent/30 shadow-xs'
                    : 'border-border/60 bg-editor/60 hover:border-border',
                ]"
                @click="aiSettingsStore.selectApiKey(key.id)"
              >
                <!-- Key 选中 Radio 点选标识 -->
                <div
                  class="h-4 w-4 shrink-0 rounded-full border flex items-center justify-center transition-colors ml-0.5"
                  :class="
                    key.id === activeKeyId
                      ? 'border-accent bg-accent text-white'
                      : 'border-border bg-editor/40'
                  "
                  :title="
                    key.id === activeKeyId
                      ? '当前拉取模型的选定 Key'
                      : '点击选中此 Key 用于测试与获取模型'
                  "
                >
                  <div v-if="key.id === activeKeyId" class="h-1.5 w-1.5 rounded-full bg-white" />
                </div>

                <!-- Key 名称输入框 -->
                <UiInput
                  v-model="key.name"
                  placeholder="Key 名称 (如: 主账号 / 测试Key)"
                  class="w-32 text-xs shrink-0 font-medium"
                  @click.stop
                />

                <!-- Key 密钥输入框 -->
                <div class="relative flex-1 min-w-0" @click.stop>
                  <UiInput
                    :type="showPasswordMap[key.id] ? 'text' : 'password'"
                    aria-label="API Key"
                    class="pr-9 w-full font-mono text-xs"
                    :model-value="aiSettingsStore.getKeyDraft(activeProvider.id, key.id)"
                    :placeholder="
                      key.hasValue ? key.maskedValue || '已安全保存' : 'sk-xxxxxxxxxxxxxxxx'
                    "
                    @update:model-value="
                      aiSettingsStore.setKeyDraft(activeProvider.id, key.id, String($event))
                    "
                  />
                  <!-- 密码显隐切换按钮 -->
                  <button
                    type="button"
                    class="absolute right-2.5 top-1/2 -translate-y-1/2 text-muted hover:text-foreground transition-colors p-0.5 cursor-pointer"
                    :title="showPasswordMap[key.id] ? '隐藏 API Key' : '显示 API Key'"
                    @click.stop="showPasswordMap[key.id] = !showPasswordMap[key.id]"
                  >
                    <svg
                      v-if="!showPasswordMap[key.id]"
                      class="h-4 w-4"
                      fill="none"
                      viewBox="0 0 24 24"
                      stroke="currentColor"
                    >
                      <path
                        stroke-linecap="round"
                        stroke-linejoin="round"
                        stroke-width="1.8"
                        d="M15 12a3 3 0 11-6 0 3 3 0 016 0z"
                      />
                      <path
                        stroke-linecap="round"
                        stroke-linejoin="round"
                        stroke-width="1.8"
                        d="M2.458 12C3.732 7.943 7.523 5 12 5c4.478 0 8.268 2.943 9.542 7-1.274 4.057-5.064 7-9.542 7-4.477 0-8.268-2.943-9.542-7z"
                      />
                    </svg>
                    <svg
                      v-else
                      class="h-4 w-4"
                      fill="none"
                      viewBox="0 0 24 24"
                      stroke="currentColor"
                    >
                      <path
                        stroke-linecap="round"
                        stroke-linejoin="round"
                        stroke-width="1.8"
                        d="M13.875 18.825A10.05 10.05 0 0112 19c-4.478 0-8.268-2.943-9.543-7a9.97 9.97 0 011.563-3.029m5.858-5.908a10.025 10.025 0 0110.122 3.937M15 12a3 3 0 11-6 0 3 3 0 016 0zm6 3l-18-18"
                      />
                    </svg>
                  </button>
                </div>

                <div class="flex items-center gap-1.5 shrink-0" @click.stop>
                  <!-- 快捷使用该 Key 测试&获取模型 -->
                  <button
                    type="button"
                    class="flex items-center gap-1 rounded border border-border/80 px-2 py-1 text-[11px] text-muted hover:border-accent hover:text-accent hover:bg-accent/10 transition-colors cursor-pointer"
                    :title="`使用【${key.name}】测试连接并获取可用模型`"
                    @click="fetchModelsForKey(key.id)"
                  >
                    <svg class="h-3 w-3" fill="none" viewBox="0 0 24 24" stroke="currentColor">
                      <path
                        stroke-linecap="round"
                        stroke-linejoin="round"
                        stroke-width="2"
                        d="M13 10V3L4 14h7v7l9-11h-7z"
                      />
                    </svg>
                    <span>获取模型</span>
                  </button>

                  <!-- 删除 Key 按钮 -->
                  <button
                    v-if="activeProvider.apiKeys.length > 1"
                    type="button"
                    class="inline-flex h-7 w-7 items-center justify-center rounded border border-border text-muted hover:border-danger hover:bg-danger/10 hover:text-danger transition-colors cursor-pointer"
                    title="删除此 Key"
                    @click="removeKey(key.id)"
                  >
                    &times;
                  </button>

                  <!-- 切换激活该 Key 开关 Toggle Switch (支持多选独立激活) -->
                  <button
                    type="button"
                    role="switch"
                    :aria-checked="isKeyActivated(activeProvider.id, key.id)"
                    class="relative inline-flex h-5 w-9 shrink-0 items-center rounded-full p-0.5 transition-colors cursor-pointer ml-1"
                    :class="
                      isKeyActivated(activeProvider.id, key.id)
                        ? 'bg-accent'
                        : 'bg-editor border border-border'
                    "
                    :title="
                      isKeyActivated(activeProvider.id, key.id)
                        ? '点击取消激活此 Key'
                        : '点击激活此 Key'
                    "
                    @click="toggleKeyActivation(activeProvider.id, key.id)"
                  >
                    <span
                      class="inline-block h-4 w-4 rounded-full bg-white shadow-xs transition-transform"
                      :class="
                        isKeyActivated(activeProvider.id, key.id)
                          ? 'translate-x-4'
                          : 'translate-x-0'
                      "
                    />
                  </button>
                </div>
              </div>

              <div
                v-if="activeProvider.apiKeys.length === 0"
                class="rounded border border-dashed border-border p-4 text-center"
              >
                <p class="text-xs text-muted mb-2">暂无 API Key</p>
                <button
                  type="button"
                  class="inline-flex items-center gap-1 rounded bg-accent px-3 py-1.5 text-xs text-white hover:bg-accent/90 cursor-pointer"
                  @click="aiSettingsStore.addApiKey"
                >
                  + 添加第一个 Key
                </button>
              </div>
            </div>
          </div>

          <!-- Model List -->
          <div class="space-y-3">
            <div class="flex items-center justify-between">
              <div class="flex items-center gap-2">
                <span class="text-xs font-medium text-foreground">模型列表</span>
                <span
                  v-if="activeKey"
                  class="text-[11px] text-accent/90 bg-accent/10 px-2 py-0.5 rounded border border-accent/20 font-medium"
                >
                  当前选中 Key: {{ activeKey.name }}
                </span>
              </div>
              <UiButton
                size="sm"
                variant="ghost"
                class="text-xs"
                :disabled="isTesting || !activeProvider.apiBase"
                @click="aiSettingsStore.testConnection"
              >
                {{ isTesting ? '正在拉取...' : '自动获取可用模型' }}
              </UiButton>
            </div>

            <div class="space-y-2">
              <!-- Model Card Row -->
              <div
                v-for="item in currentKeyModels"
                :key="item"
                class="group flex items-center justify-between rounded-lg border px-3.5 py-2.5 transition-all cursor-pointer"
                :class="
                  isModelActivated(activeProvider.id, item)
                    ? 'border-accent/60 bg-accent/10 shadow-xs'
                    : 'border-border bg-editor/30 opacity-75 hover:opacity-100 hover:border-accent/40'
                "
                @click="selectPrimaryModel(item)"
              >
                <div class="flex items-center gap-3 min-w-0 flex-1">
                  <!-- Radio Button for Primary Active Model -->
                  <input
                    type="radio"
                    name="active-model"
                    :checked="item === model"
                    class="h-3.5 w-3.5 text-accent border-border focus:ring-accent cursor-pointer"
                    @change="selectPrimaryModel(item)"
                  />

                  <!-- Inline Edit or Model Info -->
                  <div
                    v-if="editingModelName === item"
                    class="flex items-center gap-2 min-w-0 flex-1"
                    @click.stop
                  >
                    <UiInput
                      v-model="editModelDraft"
                      class="h-7 text-xs font-mono"
                      @keyup.enter="saveModelName(item)"
                    />
                    <UiButton size="sm" @click="saveModelName(item)">保存</UiButton>
                    <UiButton size="sm" variant="ghost" @click="editingModelName = ''"
                      >取消</UiButton
                    >
                  </div>

                  <div v-else class="flex items-center gap-2.5 min-w-0 flex-1">
                    <span
                      class="truncate font-mono text-xs font-medium transition-colors"
                      :class="
                        item === model
                          ? 'text-accent font-bold'
                          : isModelActivated(activeProvider.id, item)
                            ? 'text-foreground'
                            : 'text-muted'
                      "
                    >
                      {{ item }}
                    </span>
                    <!-- Context Badge -->
                    <span
                      class="shrink-0 rounded bg-border/60 px-1.5 py-0.5 font-mono text-[10px] text-muted"
                    >
                      {{ getContextWindowBadge(item) }}
                    </span>
                    <!-- Active Badge -->
                    <span
                      v-if="isModelActivated(activeProvider.id, item)"
                      class="shrink-0 rounded px-1.5 py-0.5 font-sans text-[10px] font-medium"
                      :class="
                        item === model
                          ? 'bg-accent text-white'
                          : 'bg-accent/20 border border-accent/40 text-accent'
                      "
                    >
                      {{ item === model ? '主模型' : '已激活' }}
                    </span>
                  </div>
                </div>

                <!-- Action Buttons: 1. 测试 2. 编辑 3. 删除 4. 激活 (独立开关) -->
                <div class="flex items-center gap-2.5 shrink-0 ml-2" @click.stop>
                  <!-- 1. 测试 (Test Icon Button) -->
                  <button
                    type="button"
                    class="inline-flex h-7 w-7 items-center justify-center rounded text-muted hover:bg-hovered hover:text-accent transition-colors"
                    :title="`测试 ${item} 连通性`"
                    :disabled="isTestingModel"
                    @click="testTargetModel(item)"
                  >
                    <svg class="h-4 w-4" fill="none" viewBox="0 0 24 24" stroke="currentColor">
                      <path
                        stroke-linecap="round"
                        stroke-linejoin="round"
                        stroke-width="1.8"
                        d="M13 10V3L4 14h7v7l9-11h-7z"
                      />
                    </svg>
                  </button>

                  <!-- 2. 编辑 (Edit Pencil Icon Button) -->
                  <button
                    type="button"
                    class="inline-flex h-7 w-7 items-center justify-center rounded text-muted hover:bg-hovered hover:text-foreground transition-colors"
                    title="修改模型名称"
                    @click="startEditModel(item)"
                  >
                    <svg class="h-4 w-4" fill="none" viewBox="0 0 24 24" stroke="currentColor">
                      <path
                        stroke-linecap="round"
                        stroke-linejoin="round"
                        stroke-width="1.8"
                        d="M15.232 5.232l3.536 3.536m-2.036-5.036a2.5 2.5 0 113.536 3.536L6.5 21.036H3v-3.572L16.732 3.732z"
                      />
                    </svg>
                  </button>

                  <!-- 3. 删除 (Delete Trash Icon Button) -->
                  <button
                    type="button"
                    class="inline-flex h-7 w-7 items-center justify-center rounded text-muted hover:bg-danger/20 hover:text-danger transition-colors"
                    title="删除模型"
                    @click="removeModel(item)"
                  >
                    <svg class="h-4 w-4" fill="none" viewBox="0 0 24 24" stroke="currentColor">
                      <path
                        stroke-linecap="round"
                        stroke-linejoin="round"
                        stroke-width="1.8"
                        d="M19 7l-.867 12.142A2 2 0 0116.138 21H7.862a2 2 0 01-1.995-1.858L5 7m5 4v6m4-6v6m1-10V4a1 1 0 00-1-1h-4a1 1 0 00-1 1v3M4 7h16"
                      />
                    </svg>
                  </button>

                  <!-- 4. 激活 (独立 Toggle Switch 开关) -->
                  <div class="flex items-center gap-1 pl-1">
                    <button
                      type="button"
                      role="switch"
                      :aria-checked="isModelActivated(activeProvider.id, item)"
                      :aria-label="`激活/禁用 ${item}`"
                      :title="
                        isModelActivated(activeProvider.id, item)
                          ? '已激活此模型 (点击禁用)'
                          : '点击激活此模型'
                      "
                      class="relative inline-flex h-5 w-9 shrink-0 items-center rounded-full p-0.5 transition-colors focus:outline-none cursor-pointer"
                      :class="
                        isModelActivated(activeProvider.id, item)
                          ? 'bg-accent'
                          : 'bg-editor border border-border hover:border-muted'
                      "
                      @click="toggleModelActivation(activeProvider.id, item)"
                    >
                      <span
                        class="inline-block h-4 w-4 rounded-full bg-white shadow-xs transition-transform"
                        :class="
                          isModelActivated(activeProvider.id, item)
                            ? 'translate-x-4'
                            : 'translate-x-0'
                        "
                      />
                    </button>
                  </div>
                </div>
              </div>

              <!-- Empty Model List state -->
              <div
                v-if="currentKeyModels.length === 0"
                class="rounded-lg border border-dashed border-border/80 bg-editor/20 p-5 text-center my-1"
              >
                <svg
                  class="mx-auto h-7 w-7 text-muted/50 mb-2"
                  fill="none"
                  viewBox="0 0 24 24"
                  stroke="currentColor"
                >
                  <path
                    stroke-linecap="round"
                    stroke-linejoin="round"
                    stroke-width="1.5"
                    d="M20 13V6a2 2 0 00-2-2H6a2 2 0 00-2 2v7m16 0v5a2 2 0 01-2 2H6a2 2 0 01-2-2v-5m16 0h-2.586a1 1 0 00-.707.293l-2.414 2.414a1 1 0 01-.707.293h-3.172a1 1 0 01-.707-.293l-2.414-2.414A1 1 0 006.586 13H4"
                  />
                </svg>
                <p class="text-xs font-medium text-foreground/80 mb-1">
                  {{
                    testResult && !testResult.success
                      ? '拉取失败，当前 Key 未获取到可用模型'
                      : '当前 Key 暂无模型'
                  }}
                </p>
                <p class="text-[11px] text-muted mb-3">
                  {{
                    testResult && !testResult.success
                      ? testResult.message
                      : '请检查 Key 权限后重新拉取，或手动添加模型'
                  }}
                </p>
              </div>

              <!-- Inline Add Model Form / Button -->
              <div v-if="isAddingModel" class="flex gap-2 rounded-lg border border-accent/50 p-2">
                <UiInput
                  v-model="modelDraft"
                  placeholder="输入模型名称 (如 GLM-5.2 / GLM-5-Turbo)"
                  class="min-w-0 flex-1 font-mono text-xs"
                  @keyup.enter="handleAddNewModel"
                />
                <UiButton
                  size="sm"
                  variant="primary"
                  :disabled="!modelDraft.trim()"
                  @click="handleAddNewModel"
                  >添加</UiButton
                >
                <UiButton size="sm" variant="ghost" @click="isAddingModel = false">取消</UiButton>
              </div>

              <button
                v-else
                type="button"
                class="flex w-full items-center justify-center gap-1.5 rounded-lg border border-dashed border-border py-2 text-xs text-muted hover:border-accent hover:text-foreground transition-colors"
                @click="isAddingModel = true"
              >
                <span>+</span>
                <span>添加模型</span>
              </button>
            </div>

            <!-- Model Test Result Banner -->
            <div
              v-if="testModelMessage || testResult"
              class="rounded-md border border-border p-3 text-xs"
            >
              <span
                v-if="testModelMessage"
                :class="
                  testModelMessage.success
                    ? 'text-emerald-400 font-medium'
                    : 'text-danger font-medium'
                "
              >
                {{ testModelMessage.text }}
              </span>
              <span
                v-else-if="testResult"
                :class="
                  testResult.success ? 'text-emerald-400 font-medium' : 'text-danger font-medium'
                "
              >
                {{ testResult.message }}
              </span>
            </div>
          </div>
        </main>

        <div v-else class="flex min-h-64 items-center justify-center text-sm text-muted">
          新增供应商后开始配置
        </div>
      </div>
    </UiPanel>
  </section>
</template>
