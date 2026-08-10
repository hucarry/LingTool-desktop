import { computed, ref, watch } from 'vue';
import { defineStore } from 'pinia';

import { bridge } from '../services/bridge';
import type {
  AiApiKeyView,
  AiChatCompletedMessage,
  AiChatChunkMessage,
  AiChatMessage,
  AiConnectionTestedMessage,
  AiModelTestedMessage,
  AiProviderView,
  AiSettingsMessage,
  AiSettingsSavedMessage,
} from '../types';

const defaultApiBase = 'https://api.openai.com/v1';
const defaultModel = 'gpt-3.5-turbo';

const defaultPresets = [
  defaultApiBase,
  'https://api.deepseek.com/v1',
  'https://dashscope.aliyuncs.com/compatible-mode/v1',
];

type ChatCallbacks = {
  onChunk: (content: string) => void;
  onComplete: (result: { success: boolean; message?: string }) => void;
};

function createRequestId(prefix = 'ai'): string {
  if (typeof crypto !== 'undefined' && 'randomUUID' in crypto) {
    return `${prefix}-${crypto.randomUUID()}`;
  }

  return `${prefix}-${Date.now()}-${Math.random().toString(16).slice(2)}`;
}

function uniqueValues(values: string[]): string[] {
  return values
    .map((value) => value.trim())
    .filter((value, index, all) => value && all.indexOf(value) === index);
}

function normalizeKey(key: AiApiKeyView): AiApiKeyView {
  return {
    id: key.id.trim() || createRequestId('key'),
    name: key.name.trim() || 'API Key',
    maskedValue: key.maskedValue ?? '',
    hasValue: key.hasValue,
    isEnabled: key.isEnabled ?? true,
    models: uniqueValues(key.models ?? []),
  };
}

function normalizeProvider(provider: AiProviderView): AiProviderView {
  return {
    id: provider.id.trim() || createRequestId('provider'),
    name: provider.name.trim() || '未命名供应商',
    apiBase: provider.apiBase?.trim() ?? '',
    apiKeys: (provider.apiKeys ?? []).map(normalizeKey),
    models: uniqueValues(provider.models ?? []),
    isEnabled: provider.isEnabled ?? true,
  };
}

export const useAiSettingsStore = defineStore('aiSettings', () => {
  const isCloudModelEnabled = ref(false);
  const apiBase = ref(defaultApiBase);
  const apiKey = ref('');
  const hasApiKey = ref(false);
  const model = ref(defaultModel);
  const savedApiBases = ref<string[]>([...defaultPresets]);
  const activeProviderId = ref('');
  const activeKeyId = ref('');
  const providers = ref<AiProviderView[]>([]);
  const keyDrafts = ref<Record<string, string>>({});
  const initialized = ref(false);
  const saving = ref(false);
  const isTesting = ref(false);
  const isTestingModel = ref(false);
  const testResult = ref<{ success: boolean; message: string; models: string[] } | null>(null);
  const testModelMessage = ref<{ success: boolean; text: string } | null>(null);

  const activeProvider = computed(
    () => providers.value.find((provider) => provider.id === activeProviderId.value) ?? null
  );
  const activeKey = computed(
    () => activeProvider.value?.apiKeys.find((key) => key.id === activeKeyId.value) ?? null
  );

  const chatCallbacks = new Map<string, ChatCallbacks>();
  const dirtyKeyDrafts = new Set<string>();

  let suppressSave = false;
  let saveTimer: ReturnType<typeof setTimeout> | undefined;

  function draftId(providerId: string, keyId: string): string {
    return `${providerId}:${keyId}`;
  }

  function getKeyDraft(providerId: string, keyId: string): string {
    return keyDrafts.value[draftId(providerId, keyId)] ?? '';
  }

  function syncLegacySelection(): void {
    const provider = activeProvider.value;
    const key = activeKey.value;

    apiBase.value = provider?.apiBase ?? '';
    model.value = provider?.models.includes(model.value)
      ? model.value
      : (provider?.models[0] ?? '');
    hasApiKey.value = key?.hasValue ?? false;
    apiKey.value = provider && key ? getKeyDraft(provider.id, key.id) : '';
  }

  function ensureActiveSelection(): void {
    const provider = activeProvider.value;

    if (!provider) {
      if (activeProviderId.value === '' && providers.value.length > 0) {
        activeKeyId.value = '';
        syncLegacySelection();
        return;
      }
      const fallback = providers.value[0] ?? null;
      activeProviderId.value = fallback?.id ?? '';
    }

    const currentProvider = activeProvider.value;
    if (!currentProvider) {
      activeKeyId.value = '';
      syncLegacySelection();
      return;
    }

    if (!currentProvider.apiKeys.some((key) => key.id === activeKeyId.value)) {
      activeKeyId.value = currentProvider.apiKeys[0]?.id ?? '';
    }

    syncLegacySelection();
  }

  function legacyProvider(settings: AiSettingsMessage['settings']): AiProviderView {
    const keyId = settings.hasApiKey ? 'default-key' : '';
    return {
      id: 'default-provider',
      name: '默认供应商',
      apiBase: settings.apiBase || defaultApiBase,
      apiKeys: keyId
        ? [{ id: keyId, name: 'Default Key', maskedValue: '********', hasValue: true }]
        : [],
      models: settings.model ? [settings.model] : [],
    };
  }

  function fetchSettings(): void {
    bridge.send({ type: 'getAiSettings' });
  }

  function applySettings(message: AiSettingsMessage | AiSettingsSavedMessage): void {
    suppressSave = true;
    const settings = message.settings;
    const nextProviders =
      settings.providers?.length > 0
        ? settings.providers.map(normalizeProvider)
        : [legacyProvider(settings)];

    isCloudModelEnabled.value = settings.isCloudModelEnabled;
    savedApiBases.value =
      settings.savedApiBases.length > 0 ? [...settings.savedApiBases] : [...defaultPresets];
    providers.value = nextProviders;
    activeProviderId.value = settings.activeProviderId || nextProviders[0]?.id || '';
    activeKeyId.value = settings.activeKeyId || '';
    model.value = settings.model;
    keyDrafts.value = {};
    dirtyKeyDrafts.clear();
    ensureActiveSelection();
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

    if (saveTimer) {
      clearTimeout(saveTimer);
      saveTimer = undefined;
    }

    syncLegacySelection();
    saving.value = true;
    const provider = activeProvider.value;
    const key = activeKey.value;
    const activeDraftKey = provider && key ? draftId(provider.id, key.id) : '';
    const activeDraft = activeDraftKey ? keyDrafts.value[activeDraftKey]?.trim() : '';

    bridge.send({
      type: 'saveAiSettings',
      isCloudModelEnabled: isCloudModelEnabled.value,
      apiBase: apiBase.value,
      apiKey:
        activeDraftKey && dirtyKeyDrafts.has(activeDraftKey) && activeDraft
          ? activeDraft
          : undefined,
      clearApiKey: false,
      model: model.value,
      savedApiBases: savedApiBases.value,
      activeProviderId: activeProviderId.value,
      activeKeyId: activeKeyId.value,
      providers: providers.value.map((item) => ({
        id: item.id,
        name: item.name.trim(),
        apiBase: item.apiBase.trim(),
        models: uniqueValues(item.models),
        isEnabled: item.isEnabled ?? true,
        apiKeys: item.apiKeys.map((itemKey) => {
          const id = draftId(item.id, itemKey.id);
          const draft = keyDrafts.value[id]?.trim();
          return {
            id: itemKey.id,
            name: itemKey.name.trim(),
            isEnabled: itemKey.isEnabled ?? true,
            models: uniqueValues(itemKey.models ?? []),
            apiKey: dirtyKeyDrafts.has(id) && draft ? draft : undefined,
          };
        }),
      })),
    });
  }

  function handleSettingsSaved(message: AiSettingsSavedMessage): void {
    applySettings(message);
  }

  function addProvider(): void {
    const id = createRequestId('provider');
    providers.value.push({
      id,
      name: `供应商 ${providers.value.length + 1}`,
      apiBase: defaultApiBase,
      apiKeys: [],
      models: [],
    });
    activeProviderId.value = id;
    activeKeyId.value = '';
    testResult.value = null;
    syncLegacySelection();
  }

  function removeProvider(providerId: string): void {
    providers.value = providers.value.filter((provider) => provider.id !== providerId);
    Object.keys(keyDrafts.value)
      .filter((id) => id.startsWith(`${providerId}:`))
      .forEach((id) => {
        delete keyDrafts.value[id];
        dirtyKeyDrafts.delete(id);
      });
    ensureActiveSelection();
  }

  function renameProvider(providerId: string, newName: string): void {
    const provider = providers.value.find((p) => p.id === providerId);
    if (!provider) return;
    const trimmed = newName.trim();
    if (trimmed && provider.name !== trimmed) {
      provider.name = trimmed;
      saveSettings();
    }
  }

  function selectProvider(providerId: string): void {
    if (activeProviderId.value === providerId) {
      return;
    }

    const provider = providers.value.find((item) => item.id === providerId);
    if (!provider) {
      return;
    }

    activeProviderId.value = providerId;
    activeKeyId.value = provider.apiKeys[0]?.id ?? '';
    model.value = provider.models[0] ?? '';
    testResult.value = null;
    testModelMessage.value = null;
    syncLegacySelection();
  }

  function toggleProvider(providerId: string): void {
    if (activeProviderId.value === providerId) {
      activeProviderId.value = '';
      activeKeyId.value = '';
      model.value = '';
      testResult.value = null;
      testModelMessage.value = null;
      syncLegacySelection();
      scheduleSave();
    } else {
      selectProvider(providerId);
    }
  }

  function toggleProviderEnabled(providerId: string): void {
    const provider = providers.value.find((p) => p.id === providerId);
    if (!provider) return;
    provider.isEnabled = provider.isEnabled === false ? true : false;
    saveSettings();
  }

  function isProviderEnabled(providerId: string): boolean {
    const provider = providers.value.find((p) => p.id === providerId);
    return provider ? provider.isEnabled !== false : false;
  }

  function addApiKey(): void {
    const provider = activeProvider.value;
    if (!provider) {
      return;
    }

    const id = createRequestId('key');
    provider.apiKeys.push({
      id,
      name: `API Key ${provider.apiKeys.length + 1}`,
      maskedValue: '',
      hasValue: false,
    });
    activeKeyId.value = id;
    syncLegacySelection();
  }

  function removeApiKey(keyId: string): void {
    const provider = activeProvider.value;
    if (!provider) {
      return;
    }

    provider.apiKeys = provider.apiKeys.filter((key) => key.id !== keyId);
    const id = draftId(provider.id, keyId);
    delete keyDrafts.value[id];
    dirtyKeyDrafts.delete(id);
    ensureActiveSelection();
  }

  function selectApiKey(keyId: string): void {
    if (!activeProvider.value?.apiKeys.some((key) => key.id === keyId)) {
      return;
    }

    activeKeyId.value = keyId;
    syncLegacySelection();
  }

  function setKeyDraft(providerId: string, keyId: string, value: string): void {
    const id = draftId(providerId, keyId);
    keyDrafts.value[id] = value;
    dirtyKeyDrafts.add(id);
    if (providerId === activeProviderId.value && keyId === activeKeyId.value) {
      apiKey.value = value;
    }
    scheduleSave();
  }

  function addModel(value: string): boolean {
    const provider = activeProvider.value;
    const normalized = value.trim();
    if (!provider || !normalized) {
      return false;
    }

    if (!provider.models.includes(normalized)) {
      provider.models.push(normalized);
    }
    model.value = normalized;
    return true;
  }

  function removeModel(value: string): void {
    const provider = activeProvider.value;
    if (!provider) {
      return;
    }

    provider.models = provider.models.filter((item) => item !== value);
    if (model.value === value) {
      model.value = provider.models[0] ?? '';
    }
  }

  function selectModel(value: string): void {
    if (!activeProvider.value?.models.includes(value)) {
      return;
    }

    model.value = value;
  }

  function testConnection(): void {
    if (!activeProvider.value) {
      return;
    }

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

    const provider = activeProvider.value;
    const key = activeKey.value;

    if (!message.result.success) {
      if (key) {
        key.models = [];
      }
      saveSettings();
      return;
    }

    if (!provider) return;

    const fetchedModels = uniqueValues(message.result.models);
    if (key) {
      key.models = fetchedModels;
    }
    provider.models = uniqueValues([...provider.models, ...fetchedModels]);
    if (!model.value && fetchedModels.length > 0) {
      model.value = fetchedModels[0] ?? '';
    }
    saveSettings();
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

  watch(isCloudModelEnabled, scheduleSave, { flush: 'sync' });
  watch([activeProviderId, activeKeyId, model], scheduleSave, { flush: 'sync' });
  watch(providers, scheduleSave, { deep: true, flush: 'sync' });

  return {
    isCloudModelEnabled,
    apiBase,
    apiKey,
    hasApiKey,
    model,
    savedApiBases,
    activeProviderId,
    activeKeyId,
    providers,
    keyDrafts,
    activeProvider,
    activeKey,
    initialized,
    saving,
    isTesting,
    isTestingModel,
    testResult,
    testModelMessage,
    fetchSettings,
    applySettings,
    saveSettings,
    handleSettingsSaved,
    addProvider,
    removeProvider,
    renameProvider,
    selectProvider,
    toggleProvider,
    toggleProviderEnabled,
    isProviderEnabled,
    addApiKey,
    removeApiKey,
    selectApiKey,
    getKeyDraft,
    setKeyDraft,
    addModel,
    removeModel,
    selectModel,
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
