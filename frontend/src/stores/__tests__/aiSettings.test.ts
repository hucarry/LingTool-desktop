import { beforeEach, describe, expect, it, vi } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';

import { useAiSettingsStore } from '../aiSettings';
import type { AiSettingsView } from '../../types';

function setExternalSender(spy: ReturnType<typeof vi.fn>): void {
  Object.defineProperty(window, 'external', {
    value: { sendMessage: spy },
    configurable: true,
    writable: true,
  });
}

function settings(overrides: Partial<AiSettingsView> = {}): AiSettingsView {
  return {
    isCloudModelEnabled: true,
    apiBase: 'https://api.example.com/v1',
    hasApiKey: true,
    model: 'model-a',
    savedApiBases: ['https://api.example.com/v1'],
    activeProviderId: 'provider-a',
    activeKeyId: 'key-a',
    providers: [
      {
        id: 'provider-a',
        name: 'Example AI',
        apiBase: 'https://api.example.com/v1',
        apiKeys: [
          {
            id: 'key-a',
            name: 'Primary',
            maskedValue: 'sk-****1234',
            hasValue: true,
          },
        ],
        models: ['model-a'],
      },
    ],
    ...overrides,
  };
}

describe('AI settings store', () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.useFakeTimers();
  });

  it('keeps encrypted keys omitted and sends only plaintext drafts', () => {
    const sendSpy = vi.fn();
    setExternalSender(sendSpy);
    const store = useAiSettingsStore();
    store.applySettings({ type: 'aiSettings', settings: settings() });

    store.addApiKey();
    const newKeyId = store.activeKeyId;
    store.setKeyDraft('provider-a', newKeyId, 'sk-new-secret');
    store.saveSettings();

    const request = JSON.parse(sendSpy.mock.calls.at(-1)![0]!);
    expect(request).toMatchObject({
      type: 'saveAiSettings',
      activeProviderId: 'provider-a',
      activeKeyId: newKeyId,
    });
    expect(request.providers[0].apiKeys[0]).toMatchObject({ id: 'key-a', name: 'Primary' });
    expect(request.providers[0].apiKeys[1]).toMatchObject({
      id: newKeyId,
      apiKey: 'sk-new-secret',
    });
  });

  it('merges fetched models into the active provider and persists them', () => {
    const sendSpy = vi.fn();
    setExternalSender(sendSpy);
    const store = useAiSettingsStore();
    store.applySettings({ type: 'aiSettings', settings: settings() });
    sendSpy.mockClear();

    store.handleConnectionTested({
      type: 'aiConnectionTested',
      result: {
        success: true,
        message: 'Connected',
        models: ['model-a', 'model-b'],
      },
    });

    expect(store.activeProvider?.models).toEqual(['model-a', 'model-b']);
    const request = JSON.parse(sendSpy.mock.calls.at(-1)![0]!);
    expect(request.type).toBe('saveAiSettings');
    expect(request.providers[0].models).toEqual(['model-a', 'model-b']);
  });

  it('normalizes legacy single-provider settings', () => {
    const sendSpy = vi.fn();
    setExternalSender(sendSpy);
    const store = useAiSettingsStore();
    const legacy = settings({
      activeProviderId: '',
      activeKeyId: '',
      providers: [],
    });

    store.applySettings({ type: 'aiSettings', settings: legacy });

    expect(store.providers).toHaveLength(1);
    expect(store.activeProvider?.apiBase).toBe(legacy.apiBase);
    expect(store.activeKey?.hasValue).toBe(true);
    expect(store.model).toBe(legacy.model);
  });
});
