import { mount, flushPromises } from '@vue/test-utils';
import { createPinia } from 'pinia';
import { createMemoryHistory, createRouter, RouterView } from 'vue-router';
import { afterEach, expect, it, vi } from 'vitest';
import WorkflowsView from '../../views/WorkflowsView.vue';
import { useSettingsStore } from '../../stores/settings';
import type { Workflow } from './workflow';
const send = vi.hoisted(() => vi.fn());
vi.mock('../../services/platform', () => ({ platform: send }));
afterEach(() => {
  send.mockReset();
  vi.restoreAllMocks();
});
async function setup(active = false) {
  let paused = false;
  let job = active;
  const row = {
    name: 'Demo',
    runId: 'r',
    workflowId: 'x',
    startedAt: '2026-01-01T00:00:00Z',
    steps: [],
  };
  const flow: Workflow = { id: 'x', name: 'Demo', description: '', variables: {}, steps: [] };
  send.mockImplementation(
    async (domain: string, action: string, input: { workflow?: Workflow; runId?: string }) => {
      expect(domain).toBe('workflows');
      const state = {
        ...row,
        finishedAt: job ? null : row.startedAt,
        status: job ? 'running' : 'failed',
      };
      switch (action) {
        case 'tools':
          return [{ id: 'echo', name: 'Echo', type: 'command', fields: ['text'] }];
        case 'list':
          return [flow];
        case 'save':
          return input.workflow;
        case 'queue':
          return { paused, items: job ? [state] : [] };
        case 'history':
          return [state];
        case 'status':
          return state;
        case 'pause':
          paused = true;
          return {};
        case 'resume':
          paused = false;
          return {};
        case 'cancel':
          job = false;
          return {};
        case 'retry':
          job = true;
          return row;
        case 'batch':
          return [row];
        default:
          throw Error(action);
      }
    }
  );
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [{ path: '/workflows', component: WorkflowsView }],
  });
  await router.push('/workflows');
  await router.isReady();
  const pinia = createPinia();
  const wrapper = mount(RouterView, { global: { plugins: [router, pinia] } });
  await flushPromises();
  async function click(text: string) {
    const button = wrapper.findAll('button').find((b) => b.text() === text);
    expect(button, text).toBeDefined();
    await button!.trigger('click');
    await flushPromises();
  }
  return { wrapper, click, settings: useSettingsStore(pinia) };
}
it('edits registered steps and submits distinct batch variables', async () => {
  const { wrapper, click } = await setup();
  await click('＋ 添加步骤');
  await click('＋ 添加步骤');
  await wrapper.get('input[placeholder="参数值或变量"]').setValue('${key}');
  await wrapper.get('textarea[aria-label="批量变量"]').setValue('{"key":"A"}\n{"key":"B"}');
  await click('保存并批量入队');
  expect(send).toHaveBeenCalledWith('workflows', 'save', {
    workflow: expect.objectContaining({
      steps: [
        expect.objectContaining({ toolId: 'echo', args: { text: '${key}' } }),
        expect.objectContaining({ id: 'step2' }),
      ],
    }),
  });
  expect(send).toHaveBeenCalledWith('workflows', 'batch', {
    workflowId: 'x',
    items: [{ variables: { key: 'A' } }, { variables: { key: 'B' } }],
  });
  wrapper.unmount();
});
it('rejects malformed rows before submission and updates language', async () => {
  const { wrapper, click, settings } = await setup();
  settings.setLocale('en-US');
  await flushPromises();
  await wrapper.get('textarea[aria-label="Batch variables"]').setValue('{}\n{"key":5}');
  await click('Enqueue batch');
  expect(wrapper.get('[role="alert"]').text()).toContain('Item 2');
  expect(send.mock.calls.some((c) => c[1] === 'batch')).toBe(false);
  wrapper.unmount();
});
it('controls the queue and retries a failed history entry', async () => {
  const { wrapper, click } = await setup(true);
  await click('暂停队列');
  await click('恢复队列');
  await click('取消');
  expect(send).toHaveBeenCalledWith('workflows', 'cancel', { runId: 'r' });
  vi.spyOn(window, 'confirm').mockReturnValue(true);
  await click('重试');
  expect(send).toHaveBeenCalledWith('workflows', 'retry', { runId: 'r' });
  wrapper.unmount();
});
