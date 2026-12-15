import { mount, flushPromises } from '@vue/test-utils';
import { createPinia } from 'pinia';
import { createMemoryHistory, createRouter, RouterView } from 'vue-router';
import { afterEach, expect, it, vi } from 'vitest';
import WorkflowsView from '../../views/WorkflowsView.vue';
import { useSettingsStore } from '../../stores/settings';
const send = vi.hoisted(() => vi.fn());
vi.mock('../../services/platform', () => ({ platform: send }));
let unmount: () => void;
afterEach(() => {
  unmount();
  send.mockReset();
  vi.restoreAllMocks();
});
async function setup(status = 'interrupted') {
  const step = {
    id: 'step1',
    name: '',
    toolId: 'echo',
    args: {},
    dependsOn: [],
    enabled: true,
    continueOnError: false,
    retries: 0,
    timeoutSeconds: 300,
  };
  const flow = {
    id: 'demo',
    name: 'Demo',
    description: '',
    variables: { key: 'A' },
    steps: [step],
  };
  const row = {
    runId: 'old',
    workflowId: 'demo',
    name: 'Demo',
    startedAt: '2026-01-01',
    finishedAt: '2026-01-02',
    status,
    steps: [{ ...step, status, pluginVersion: '1.7.9' }],
  };
  let recovered = false;
  send.mockImplementation(async (_, action, input) => {
    switch (action) {
      case 'list':
        return [flow];
      case 'tools':
        return [{ id: 'echo', name: 'Echo', type: 'command', fields: ['text'] }];
      case 'queue':
        return { paused: false, items: [] };
      case 'history':
        return recovered ? [{ ...row, runId: 'new' }, row] : [row];
      case 'status':
        return { ...row, runId: input.runId };
      case 'recover':
        recovered = true;
        return { runId: 'new' };
      case 'save':
        return input.workflow;
      case 'import':
        return { ...input.workflow, id: 'copy' };
      default:
        throw Error(action);
    }
  });
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [{ path: '/', component: WorkflowsView }],
  });
  await router.push('/');
  const pinia = createPinia();
  const view = mount(RouterView, { global: { plugins: [router, pinia] } });
  unmount = () => view.unmount();
  await flushPromises();
  async function click(label: string) {
    const button = view.findAll('button').find((el) => el.text() === label);
    expect(button, label).toBeDefined();
    await button!.trigger('click');
    await flushPromises();
  }
  const number = (label: string) =>
    view
      .findAll('label')
      .find((el) => el.text() === label)!
      .get('input');
  return { view, click, number, settings: useSettingsStore(pinia) };
}
it('exports legacy defaults and imports a new template copy', async () => {
  const { view, click } = await setup();
  await click('生成 JSON');
  const template = JSON.parse(
    view.get<HTMLTextAreaElement>('textarea[aria-label="JSON"]').element.value
  );
  expect(template).toMatchObject({
    id: '',
    maxParallel: 1,
    intervalMinutes: 0,
    steps: [{ when: '' }],
  });
  await click('导入为副本');
  expect(send).toHaveBeenCalledWith('workflows', 'import', { workflow: template });
  expect(view.get<HTMLSelectElement>('select').element.value).toBe('copy');
});
it('keeps inferred edges separate and prevents reverse dependencies', async () => {
  const { view, click, number } = await setup();
  await click('＋ 添加步骤');
  await view.findAll('.node')[1]!.trigger('click');
  const when = '${steps.step1.status} == succeeded';
  await view.get('input[placeholder="留空始终执行"]').setValue(when);
  expect(view.text()).toContain('自动依赖');
  await number('重试次数').setValue(2);
  await number('最大并行数').setValue(3);
  await number('间隔（分钟）').setValue(15);
  await view.findAll('.node')[0]!.trigger('click');
  expect(view.get('input[value="step2"]').attributes('disabled')).toBeDefined();
  await click('保存');
  expect(send).toHaveBeenCalledWith('workflows', 'save', {
    workflow: expect.objectContaining({
      maxParallel: 3,
      intervalMinutes: 15,
      steps: [expect.anything(), expect.objectContaining({ when, retries: 2, dependsOn: [] })],
    }),
  });
});
it('removes explicit edges with the deleted step', async () => {
  const { view, click } = await setup();
  await click('＋ 添加步骤');
  await view.get('input[value="step2"]').setValue(true);
  expect(view.text()).toContain('← step2');
  await view
    .findAll('.node')
    .find((n) => n.text().includes('step2'))!
    .trigger('click');
  await click('移除');
  await click('保存');
  expect(send).toHaveBeenCalledWith('workflows', 'save', {
    workflow: expect.objectContaining({
      steps: [expect.objectContaining({ id: 'step1', dependsOn: [] })],
    }),
  });
});
it('rejects invalid numeric settings before saving', async () => {
  const { view, click, number } = await setup();
  await number('最大并行数').setValue(65);
  await click('保存');
  expect(view.get('[role="alert"]').text()).toContain('1–64');
  await number('最大并行数').setValue(1);
  await number('间隔（分钟）').setValue(-1);
  await click('保存');
  expect(view.get('[role="alert"]').text()).toContain('间隔');
  expect(send.mock.calls.some((c) => c[1] === 'save')).toBe(false);
});
it.each(['interrupted', 'failed', 'cancelled'])(
  'recovers %s with the original ID and selects the new run',
  async (status) => {
    const { view, click, settings } = await setup(status);
    expect(view.text()).toContain('1.7.9');
    settings.setLocale('en-US');
    await flushPromises();
    if (status === 'interrupted') expect(view.text()).toContain('Interrupted');
    vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValue(true);
    await click('Recover');
    expect(send.mock.calls.some((c) => c[1] === 'recover')).toBe(false);
    await click('Recover');
    expect(send).toHaveBeenCalledWith('workflows', 'recover', { runId: 'old' });
    expect(send).toHaveBeenLastCalledWith('workflows', 'status', { runId: 'new' });
  }
);
it('hides recovery on success', async () => {
  const { view } = await setup('succeeded');
  expect(view.text()).not.toContain('恢复执行');
});
it('requires confirmation before importing a scheduled template', async () => {
  const { view, click } = await setup();
  await click('生成 JSON');
  const json = view.get<HTMLTextAreaElement>('textarea[aria-label="JSON"]');
  const workflow = { ...JSON.parse(json.element.value), intervalMinutes: 10 };
  await json.setValue(JSON.stringify(workflow));
  vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValue(true);
  await click('导入为副本');
  expect(send.mock.calls.some((c) => c[1] === 'import')).toBe(false);
  await click('导入为副本');
  expect(send).toHaveBeenCalledWith('workflows', 'import', { workflow });
});
