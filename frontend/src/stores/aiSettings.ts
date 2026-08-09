import { defineStore } from 'pinia';
import { ref, watch } from 'vue';

import { bridge } from '../services/bridge';
import type {
  AiChatCompletedMessage,
  AiChatChunkMessage,
  AiChatMessage,
  AiConnectionTestedMessage,
  AiModelTestedMessage,
  AiSettingsMessage,
  AiSettingsSavedMessage,
} from '../types';

const defaultApiBase = 'https://api.openai.com/v1';

const defaultPresets = [
  defaultApiBase,
  'https://api.deepseek.com/v1',
  'https://dashscope.aliyuncs.com/compatible-mode/v1',
];

type ChatCallbacks = {
  onChunk: (content: string) => void;
  onComplete: (result: { success: boolean; message?: string }) => void;
};

function createRequestId(): string {
  if (typeof crypto !== 'undefined' && 'randomUUID' in crypto) {
    return crypto.randomUUID();
  }

  return `ai-${Date.now()}-${Math.random().toString(16).slice(2)}`;
}

export const useAiSettingsStore = defineStore('aiSettings', () => {
  const isCloudModelEnabled = ref(false);
  const apiBase = ref(defaultApiBase);
  const apiKey = ref('');
  const hasApiKey = ref(false);
  const model = ref('gpt-3.5-turbo');
  const savedApiBases = ref<string[]>([...defaultPresets]);
  const initialized = ref(false);
  const saving = ref(false);
  const isTesting = ref(false);
  const isTestingModel = ref(false);
  const testResult = ref<{ success: boolean; message: string; models: string[] } | null>(null);
  const testModelMessage = ref<{ success: boolean; text: string } | null>(null);

  const chatCallbacks = new Map<string, ChatCallbacks>();

  let suppressSave = false;
  let apiKeyDirty = false;
  let saveTimer: ReturnType<typeof setTimeout> | undefined;

  function fetchSettings(): void {
    bridge.send({ type: 'getAiSettings' });
  }

  function applySettings(
    message: AiSettingsMessage | AiSettingsSavedMessage,
    keepApiKeyDraft = false
  ): void {
    suppressSave = true;
    const settings = message.settings;
    isCloudModelEnabled.value = settings.isCloudModelEnabled;
    apiBase.value = settings.apiBase;
    hasApiKey.value = settings.hasApiKey;
    model.value = settings.model;
    savedApiBases.value =
      settings.savedApiBases.length > 0 ? [...settings.savedApiBases] : [...defaultPresets];
    if (!keepApiKeyDraft) {
      apiKey.value = '';
    }
    apiKeyDirty = false;
    initialized.value = true;
    saving.value = false;
    suppressSave = false;
  }

  function scheduleSave(): void {
    if (!initialized.value || suppressSave) {
      return;
    }

    if (saveTimer) {
      clearTimeout(saveTimer);
    }

    saveTimer = setTimeout(saveSettings, 350);
  }

  function saveSettings(): void {
    if (!initialized.value) {
      return;
    }

    saving.value = true;
    const trimmedApiKey = apiKey.value.trim();
    bridge.send({
      type: 'saveAiSettings',
      isCloudModelEnabled: isCloudModelEnabled.value,
      apiBase: apiBase.value,
      apiKey: apiKeyDirty && trimmedApiKey ? trimmedApiKey : undefined,
      clearApiKey: apiKeyDirty && !trimmedApiKey,
      model: model.value,
      savedApiBases: savedApiBases.value,
    });
  }

  function handleSettingsSaved(message: AiSettingsSavedMessage): void {
    applySettings(message, apiKey.value.trim().length > 0);
  }

  function testConnection(): void {
    isTesting.value = true;
    testResult.value = null;
    saveSettings();
    bridge.send({ type: 'testAiConnection' });
  }

  function testSpecificModel(): void {
    if (!model.value.trim()) {
      return;
    }

    isTestingModel.value = true;
    testModelMessage.value = null;
    saveSettings();
    bridge.send({
      type: 'testAiModel',
      model: model.value,
    });
  }

  function handleConnectionTested(message: AiConnectionTestedMessage): void {
    isTesting.value = false;
    testResult.value = message.result;
  }

  function handleModelTested(message: AiModelTestedMessage): void {
    isTestingModel.value = false;
    testModelMessage.value = message.result;
  }

  function handleOperationError(): void {
    saving.value = false;
    isTesting.value = false;
    isTestingModel.value = false;
  }

  function sendChat(
    messages: AiChatMessage[],
    onChunk: ChatCallbacks['onChunk'],
    onComplete: ChatCallbacks['onComplete']
  ): boolean {
    const requestId = createRequestId();
    chatCallbacks.set(requestId, { onChunk, onComplete });
    bridge.send({
      type: 'sendAiChat',
      requestId,
      messages,
    });
    return true;
  }

  function handleChatChunk(message: AiChatChunkMessage): void {
    chatCallbacks.get(message.requestId)?.onChunk(message.content);
  }

  function handleChatCompleted(message: AiChatCompletedMessage): void {
    const callbacks = chatCallbacks.get(message.requestId);
    if (!callbacks) {
      return;
    }

    chatCallbacks.delete(message.requestId);
    callbacks.onComplete({
      success: message.success,
      message: message.message,
    });
  }

  watch([isCloudModelEnabled, apiBase, model], scheduleSave);
  watch(savedApiBases, scheduleSave, { deep: true });
  watch(apiKey, () => {
    if (!suppressSave) {
      apiKeyDirty = true;
      scheduleSave();
    }
  });

  return {
    isCloudModelEnabled,
    apiBase,
    apiKey,
    hasApiKey,
    model,
    savedApiBases,
    initialized,
    saving,
    isTesting,
    isTestingModel,
    testResult,
    testModelMessage,
    fetchSettings,
    applySettings,
    handleSettingsSaved,
    testConnection,
    testSpecificModel,
    handleConnectionTested,
    handleModelTested,
    handleOperationError,
    sendChat,
    handleChatChunk,
    handleChatCompleted,
  };
});
