import { mount, flushPromises } from '@vue/test-utils';
import { createPinia, setActivePinia } from 'pinia';
import { beforeEach, afterEach, expect, it, vi } from 'vitest';
import { useAiSettingsStore } from '../../../stores/aiSettings';
import { useSettingsStore } from '../../../stores/settings';
import AiChatWidget from '../../AiChatWidget.vue';

beforeEach(() => {
  setActivePinia(createPinia());
  useSettingsStore().setLocale('en-US');
});
afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});
it('drags the bubble to the left, persists its position and removes listeners on unmount', async () => {
  const remove = vi.spyOn(window, 'removeEventListener');
  const wrapper = mount(AiChatWidget);
  await wrapper.get('.fixed').trigger('mousedown', { clientX: 900, clientY: 600 });
  window.dispatchEvent(new MouseEvent('mousemove', { clientX: 0, clientY: 300 }));
  window.dispatchEvent(new MouseEvent('mouseup'));
  expect(JSON.parse(localStorage.getItem('toolhub.ai_chat_bubble_position')!).x).toBe(16);
  expect(wrapper.find('textarea').exists()).toBe(false);
  await wrapper.get('.fixed').trigger('mousedown');
  wrapper.unmount();
  for (const event of ['resize', 'mousemove', 'mouseup'])
    expect(remove).toHaveBeenCalledWith(event, expect.any(Function));
});
it('opens, expands, streams a reply, copies, regenerates and clears chat', async () => {
  const settings = useAiSettingsStore();
  settings.hasApiKey = true;
  const send = vi.spyOn(settings, 'sendChat').mockImplementation((_messages, chunk, complete) => {
    chunk('Test ');
    chunk('reply');
    complete({ success: true });
    return true;
  });
  const writeText = vi.fn().mockResolvedValue(undefined);
  vi.stubGlobal('navigator', { clipboard: { writeText } });
  const wrapper = mount(AiChatWidget);
  await wrapper.get('.fixed').trigger('mousedown');
  window.dispatchEvent(new MouseEvent('mouseup'));
  await flushPromises();
  await wrapper.get('button[title^="展开宽屏"]').trigger('click');
  expect(wrapper.html()).toContain('w-[780px]');
  const input = wrapper.get('textarea');
  await input.setValue('Hello');
  await input.trigger('keyup', { key: 'Enter' });
  expect(wrapper.text()).toContain('Test reply');
  await wrapper.findAll('button[title="复制回答"]').at(-1)!.trigger('click');
  expect(writeText).toHaveBeenCalledWith('Test reply');
  await wrapper.get('button[title="重新生成"]').trigger('click');
  expect(send).toHaveBeenCalledTimes(2);
  await wrapper.get('button[title="清空当前对话记录"]').trigger('click');
  expect(wrapper.text()).not.toContain('Test reply');
  wrapper.unmount();
});
