import { flushPromises, mount, RouterLinkStub } from '@vue/test-utils';
import { createPinia, setActivePinia } from 'pinia';
import { beforeEach, describe, it, expect, vi } from 'vitest';
import PluginsView from '../../views/PluginsView.vue';
import { useSettingsStore } from '../../stores/settings';
const { api, fetchTools } = vi.hoisted(() => ({ api: vi.fn(), fetchTools: vi.fn() }));
vi.mock('../../services/platform', () => ({ platform: api }));
vi.mock('../../stores/tools', () => ({ useToolsStore: () => ({ fetchTools }) }));
const plugin = {
  id: 'sample',
  name: 'Demo',
  version: '1',
  enabled: true,
  category: 'Data',
  runtime: { type: 'python', entry: 'demo.py', dependencies: ['pandas'] },
};
beforeEach(() => {
  vi.clearAllMocks();
  api.mockImplementation(async (_domain, action) => {
    if (action === 'list')
      return [plugin, { ...plugin, id: 'second', name: 'Other', category: 'Text', enabled: false }];
    if (action === 'inspect') return { ...plugin, version: '2' };
    return 'test.toolhub';
  });
  Object.assign(HTMLDialogElement.prototype, {
    showModal(this: HTMLDialogElement) {
      this.open = true;
    },
    close(this: HTMLDialogElement) {
      this.open = false;
    },
  });
});
async function setup() {
  const pinia = createPinia();
  setActivePinia(pinia);
  useSettingsStore().setLocale('en-US');
  const wrapper = mount(PluginsView, {
    global: { plugins: [pinia], stubs: { RouterLink: RouterLinkStub } },
  });
  await flushPromises();
  async function click(label: string) {
    const button = wrapper.findAll('button').find((b) => b.text() === label);
    expect(button, label).toBeDefined();
    await button!.trigger('click');
    await flushPromises();
  }
  return { wrapper, click };
}
describe('PluginsView', () => {
  it('installs a new package after review in Chinese', async () => {
    api.mockResolvedValueOnce([]);
    const { wrapper, click } = await setup();
    useSettingsStore().setLocale('zh-CN');
    await flushPromises();
    await click('＋ 导入插件');
    expect(wrapper.text()).toContain('核对安装包');
    expect(fetchTools).not.toHaveBeenCalled();
    await click('安装');
    expect(api).toHaveBeenCalledWith('plugins', 'install', {
      id: 'sample',
      path: 'test.toolhub',
      confirm: true,
    });
    expect(fetchTools).toHaveBeenCalledOnce();
  });
  it('disables rollback when no previous version exists', async () => {
    api.mockResolvedValueOnce([{ ...plugin, canRollback: false }]);
    const { wrapper, click } = await setup();
    await click('Details');
    expect(wrapper.get('button[title="No previous version"]').attributes('disabled')).toBeDefined();
  });
  it('filters, opens details, links to runtime and exports', async () => {
    const { wrapper, click } = await setup();
    await click('Data');
    expect(wrapper.findAll('article')).toHaveLength(1);
    await click('Details');
    expect(wrapper.text()).toContain('pandas');
    expect(wrapper.getComponent(RouterLinkStub).props('to')).toEqual({
      path: '/runtimes',
      query: { id: 'sample' },
    });
    await click('Export');
    expect(api).toHaveBeenCalledWith('plugins', 'export', { id: 'sample', path: 'test.toolhub' });
    expect(fetchTools).not.toHaveBeenCalled();
  });
  it('inspects before replacing and refreshes both lists', async () => {
    const { wrapper, click } = await setup();
    await click('Details');
    await click('Upgrade');
    expect(wrapper.text()).toContain('1 → 2');
    expect(fetchTools).not.toHaveBeenCalled();
    await click('Upgrade');
    expect(api).toHaveBeenCalledWith('plugins', 'install', {
      id: 'sample',
      path: 'test.toolhub',
      confirm: true,
    });
    expect(fetchTools).toHaveBeenCalledOnce();
    expect(api).toHaveBeenLastCalledWith('plugins', 'list');
  });
  it('rejects mismatched upgrades and cancelled dialogs', async () => {
    const { wrapper, click } = await setup();
    await click('Details');
    api.mockResolvedValueOnce('');
    await click('Upgrade');
    expect(api).toHaveBeenLastCalledWith('dialog', 'open');
    api.mockResolvedValueOnce('bad.toolhub').mockResolvedValueOnce({ id: 'wrong' });
    await click('Upgrade');
    expect(wrapper.get('[role=alert]').text()).toContain('mismatched');
    expect(fetchTools).not.toHaveBeenCalled();
  });
  it.each([
    ['Roll back', 'rollback'],
    ['Uninstall', 'uninstall'],
  ])('confirms %s', async (label, action) => {
    const { click } = await setup();
    await click('Details');
    await click(label);
    expect(fetchTools).not.toHaveBeenCalled();
    await click('Confirm');
    expect(api).toHaveBeenCalledWith('plugins', action, { id: 'sample', confirm: true });
    expect(fetchTools).toHaveBeenCalledOnce();
  });
  it.each([
    ['Enable', 'enable', 'second'],
    ['Disable', 'disable', 'sample'],
  ])('%s refreshes tools', async (label, action, id) => {
    const { click } = await setup();
    await click(label);
    expect(api).toHaveBeenCalledWith('plugins', action, { id, confirm: true });
    expect(fetchTools).toHaveBeenCalledOnce();
  });
  it('stages a single dropped package and waits for confirmation', async () => {
    const { wrapper } = await setup();
    await wrapper.trigger('drop', { dataTransfer: { files: [new File(['abc'], 'bad.txt')] } });
    expect(api).toHaveBeenCalledTimes(1);
    await wrapper.trigger('drop', { dataTransfer: { files: [new File(['abc'], 'ok.toolhub')] } });
    await vi.waitFor(() =>
      expect(api).toHaveBeenCalledWith('plugins', 'inspect', { path: 'test.toolhub' })
    );
    expect(api).toHaveBeenCalledWith('dialog', 'stage', { base64: 'YWJj' });
    expect(fetchTools).not.toHaveBeenCalled();
  });
});
