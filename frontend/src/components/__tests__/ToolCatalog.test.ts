import { enableAutoUnmount, mount } from '@vue/test-utils';
import { createPinia, setActivePinia } from 'pinia';
import { nextTick } from 'vue';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import ToolList from '../ToolList.vue';
import ToolSearch from '../ToolSearch.vue';
import { useSettingsStore } from '../../stores/settings';
import { useToolsStore } from '../../stores/tools';
import { bridge } from '../../services/bridge';
import type { ToolItem } from '../../types';

const alpha: ToolItem = {
  id: 'alpha',
  name: 'Alpha',
  path: 'C:/demo.py',
  type: 'python',
  argsTemplate: '',
  valid: true,
  pathExists: true,
  tags: ['batch'],
  description: '整理文件',
};
const beta: ToolItem = {
  ...alpha,
  id: 'beta',
  name: 'Beta',
  type: 'url',
  path: 'https://example.org',
  tags: [],
  description: 'Site',
};
const tools = [alpha, beta];
function load() {
  const store = useToolsStore();
  store.handleToolsMessage({ type: 'tools', tools });
  return store;
}
function key(options: KeyboardEventInit) {
  const event = new KeyboardEvent('keydown', {
    key: 'k',
    cancelable: true,
    bubbles: true,
    ...options,
  });
  window.dispatchEvent(event);
  return event.defaultPrevented;
}
enableAutoUnmount(afterEach);
beforeEach(() => {
  localStorage.clear();
  setActivePinia(createPinia());
  vi.spyOn(bridge, 'send').mockReturnValue('test');
  useSettingsStore().setLocale('en-US');
});
afterEach(() => {
  vi.restoreAllMocks();
});

describe('Tool library', () => {
  it('persists favorites, view and launch metadata without saving tool arguments', () => {
    const store = load();
    store.toggleFavorite('alpha');
    store.setLayout('list');
    store.openTool(alpha);
    expect(store.usageById.size).toBe(0);
    store.runToolInTerminal({ toolId: 'alpha', args: { filename: 'private.txt' } });
    store.openUrlTool('beta');
    store.runToolInTerminal({ toolId: 'alpha', args: {} });
    expect(localStorage.getItem('toolhub.tools.library.v1')).not.toContain('private.txt');
    setActivePinia(createPinia());
    const restored = load();
    expect(restored.favoriteIds.has('alpha')).toBe(true);
    expect(restored.layout).toBe('list');
    expect(restored.usageById.get('alpha')?.count).toBe(2);
    expect(restored.recentTools(tools).map((t) => t.id)).toEqual(['alpha', 'beta']);
    restored.handleToolsMessage({ type: 'tools', tools: [beta] });
    expect(restored.favoriteIds.size).toBe(0);
    expect(restored.usageById.has('alpha')).toBe(false);
  });
  it('handles malformed storage and keeps working after write failures', () => {
    localStorage.setItem('toolhub.tools.library.v1', '{');
    const store = load();
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('quota');
    });
    store.toggleFavorite('alpha');
    expect(store.favoriteIds.has('alpha')).toBe(true);
    store.openUrlTool('beta');
    expect(store.usageById.get('beta')?.count).toBe(1);
  });
  it('filters favorites without opening the runner and switches to compact rows', async () => {
    load();
    const wrapper = mount(ToolList, { props: { tools } });
    await wrapper.get('[aria-label="Add to favorites Alpha"]').trigger('click');
    expect(wrapper.emitted('openTool')).toBeUndefined();
    await wrapper
      .findAll('button')
      .find((b) => b.text().startsWith('Favorites'))!
      .trigger('click');
    expect(wrapper.findAll('article')).toHaveLength(1);
    await wrapper
      .findAll('button')
      .find((b) => b.text() === 'List')!
      .trigger('click');
    expect(wrapper.get('article').classes()).toContain('compact');
    await wrapper.get('[aria-label="Remove from favorites Alpha"]').trigger('click');
    expect(wrapper.text()).toContain('No favorites yet');
    useSettingsStore().setLocale('zh-CN');
    await nextTick();
    expect(wrapper.text()).toContain('还没有收藏');
  });
  it('sorts by last launch or launch count and shows total requests', async () => {
    const store = load();
    store.openUrlTool('beta');
    store.openUrlTool('beta');
    store.runToolInTerminal({ toolId: 'alpha', args: {} });
    const wrapper = mount(ToolList, { props: { tools } });
    expect(wrapper.text()).toContain('Launch requests 3');
    await wrapper
      .findAll('button')
      .find((b) => b.text().startsWith('Recently used'))!
      .trigger('click');
    expect(wrapper.get('h3').text()).toBe('Alpha');
    await wrapper
      .findAll('button')
      .find((b) => b.text() === 'Most used')!
      .trigger('click');
    expect(wrapper.get('h3').text()).toBe('Beta');
  });
  it('separates loading, empty catalog and no results', async () => {
    const wrapper = mount(ToolList, { props: { tools: [], loading: true } });
    expect(wrapper.get('[role=status]').text()).toContain('Loading tools');
    await wrapper.setProps({ loading: false });
    expect(wrapper.text()).toContain('No tools yet');
    await wrapper.setProps({ tools });
    await wrapper.get('input[type=search]').setValue('missing');
    expect(wrapper.text()).toContain('No matching tools');
  });
});

describe('ToolSearch', () => {
  it('loads only once, restores focus on Escape and removes the shortcut on unmount', async () => {
    const button = document.createElement('button');
    document.body.append(button);
    button.focus();
    const wrapper = mount(ToolSearch);
    expect(key({ ctrlKey: true, isComposing: true })).toBe(false);
    expect(key({ ctrlKey: true })).toBe(true);
    await nextTick();
    await nextTick();
    expect(document.activeElement?.getAttribute('role')).toBe('combobox');
    expect(document.body.textContent).toContain('Loading tools');
    key({ metaKey: true });
    expect(
      vi.mocked(bridge.send).mock.calls.filter(([msg]) => msg.type === 'getTools')
    ).toHaveLength(1);
    document.activeElement?.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })
    );
    await nextTick();
    expect(document.activeElement).toBe(button);
    button.remove();
    expect(document.querySelector('[role=dialog]')).toBeNull();
    wrapper.unmount();
    expect(key({ ctrlKey: true })).toBe(false);
  });
  it('matches multiple fields and opens a selected result without launching', async () => {
    const store = load();
    const wrapper = mount(ToolSearch, { global: { stubs: { teleport: true } } });
    key({ metaKey: true });
    await nextTick();
    const input = wrapper.get('[role=combobox]');
    await input.setValue('BATCH 整理 demo.py');
    expect(wrapper.findAll('[role=option]')).toHaveLength(1);
    await input.setValue('');
    await input.trigger('keydown', { key: 'ArrowDown' });
    expect(wrapper.get('[aria-selected=true]').text()).toContain('Beta');
    await input.trigger('keydown', { key: 'Enter' });
    expect(store.activeTool?.id).toBe('beta');
    expect(store.runnerVisible).toBe(true);
    expect(store.usageById.size).toBe(0);
    expect(wrapper.find('[role=dialog]').exists()).toBe(false);
  });
});
