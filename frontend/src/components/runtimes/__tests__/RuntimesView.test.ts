import { mount, flushPromises } from '@vue/test-utils';
import { createPinia } from 'pinia';
import { createMemoryHistory, createRouter } from 'vue-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { platform } from '../../../services/platform';
import RuntimesView from '../../../views/RuntimesView.vue';
import { useSettingsStore } from '../../../stores/settings';
vi.mock('../../../services/platform', () => ({ platform: vi.fn() }));
const plugins = ['node', 'python'].map((type) => ({
  id: type,
  name: type + ' demo',
  version: '1.0',
  enabled: true,
  runtime: { type, entry: 'app', dependencies: 'requirements.txt' },
}));
const idle = { state: 'idle', logs: [], exists: false, ready: false };
async function render(id: string, status: object = idle) {
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [{ path: '/runtimes', component: RuntimesView }],
  });
  await router.push({ path: '/runtimes', query: { id } });
  const pinia = createPinia();
  useSettingsStore(pinia).setLocale('en-US');
  vi.mocked(platform).mockImplementation(async (_domain, action) => {
    switch (action) {
      case 'list':
        return plugins;
      case 'interpreters':
        return ['C:/python.exe'];
      case 'create':
        return { ...idle, state: 'running', progress: 5, action: 'create' };
      case 'cancel':
        return { ...idle, state: 'cancelled', action: 'create' };
      case 'packages':
        return [
          { name: 'pip', version: '25' },
          { name: 'wheel', version: '1' },
        ];
      default:
        return status;
    }
  });
  const wrapper = mount(RuntimesView, { global: { plugins: [router, pinia] } });
  await flushPromises();
  return { wrapper, router, pinia };
}
afterEach(() => {
  vi.useRealTimers();
  vi.restoreAllMocks();
  vi.clearAllMocks();
});
describe('plugin environments', () => {
  it('follows the route and locale without running Python for other plugins', async () => {
    const { wrapper, router, pinia } = await render('node');
    expect(wrapper.text()).toContain('does not use');
    expect(platform).toHaveBeenCalledTimes(1);
    useSettingsStore(pinia).setLocale('zh-CN');
    await router.replace('/runtimes?id=python');
    await flushPromises();
    expect(wrapper.text()).toContain('创建环境');
    expect(platform).toHaveBeenCalledWith(
      'runtimes',
      'status',
      expect.objectContaining({ id: 'python' })
    );
    await router.replace('/runtimes?id=unknown');
    await flushPromises();
    expect(wrapper.text()).toContain('找不到指定插件');
    wrapper.unmount();
  });
  it('cancels and stops polling', async () => {
    const { wrapper } = await render('python');
    vi.useFakeTimers();
    await wrapper.get('fieldset button').trigger('click');
    await flushPromises();
    expect(wrapper.get('progress').attributes('value')).toBe('5');
    await wrapper.get('[role=status] button').trigger('click');
    await flushPromises();
    expect(wrapper.text()).toContain('Cancelled');
    const calls = vi.mocked(platform).mock.calls.length;
    await vi.advanceTimersByTimeAsync(2000);
    expect(platform).toHaveBeenCalledTimes(calls);
    wrapper.unmount();
  });
  it('polls to completion and loads packages', async () => {
    const { wrapper } = await render('python');
    vi.useFakeTimers();
    await wrapper.get('fieldset button').trigger('click');
    await flushPromises();
    vi.mocked(platform).mockResolvedValueOnce({
      ...idle,
      state: 'succeeded',
      action: 'create',
      ready: true,
      exists: true,
    });
    await vi.advanceTimersByTimeAsync(750);
    await flushPromises();
    expect(wrapper.text()).toContain('Completed');
    expect(wrapper.text()).toContain('wheel');
    await wrapper.get('input[type=search]').setValue('PIP');
    expect(wrapper.text()).not.toContain('wheel');
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
    await wrapper
      .findAll('fieldset button')
      .find((b) => b.text() === 'Delete environment')!
      .trigger('click');
    expect(confirm).toHaveBeenCalled();
    expect(platform).not.toHaveBeenCalledWith('runtimes', 'delete', expect.anything());
    wrapper.unmount();
  });
  it('disables creation for missing requirements', async () => {
    const { wrapper } = await render('python', { ...idle, missing: true });
    expect(wrapper.text()).toContain('File missing');
    expect(wrapper.get('fieldset button').attributes('disabled')).toBeDefined();
    wrapper.unmount();
  });
  it('confirms before repairing a stale environment with the selected base interpreter', async () => {
    const { wrapper } = await render('python', {
      ...idle,
      exists: true,
      ready: true,
      changed: true,
      issue: 'changed',
      canRepair: true,
    });
    expect(wrapper.get('[role=alert]').text()).toContain('before running');
    const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValue(true);
    const repair = wrapper.get('fieldset button');
    expect(repair.text()).toBe('Repair environment');
    await repair.trigger('click');
    expect(platform).not.toHaveBeenCalledWith('runtimes', 'repair', expect.anything());
    await repair.trigger('click');
    await flushPromises();
    expect(confirm).toHaveBeenCalledTimes(2);
    expect(platform).toHaveBeenCalledWith(
      'runtimes',
      'repair',
      expect.objectContaining({ id: 'python', python: 'C:/python.exe' })
    );
    wrapper.unmount();
  });
  it('directs users to fix custom paths instead of offering a venv repair', async () => {
    const { wrapper } = await render('python', { ...idle, issue: 'custom', canRepair: false });
    expect(wrapper.get('[role=alert]').text()).toContain('runtime.pythonPath');
    expect(wrapper.text()).not.toContain('Repair environment');
    wrapper.unmount();
  });
});
