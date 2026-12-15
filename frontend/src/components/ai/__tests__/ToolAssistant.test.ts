import { mount, flushPromises } from '@vue/test-utils';
import { createPinia, setActivePinia } from 'pinia';
import { beforeEach, expect, it, vi } from 'vitest';
import { platform } from '../../../services/platform';
import { useSettingsStore } from '../../../stores/settings';
import { useAiSettingsStore } from '../../../stores/aiSettings';
import type { ToolItem } from '../../../types';
import ToolAssistant from '../ToolAssistant.vue';

vi.mock('../../../services/platform', () => ({ platform: vi.fn() }));
const tool: ToolItem = {
  id: '1',
  type: 'node',
  name: 'Demo',
  path: 'PRIVATE',
  argsTemplate: '',
  tags: [],
  valid: true,
  pathExists: true,
  argsSpec: {
    version: 1,
    fields: [
      { name: 'count', kind: 'number', defaultValue: 'PRIVATE' },
      { name: 'key', kind: 'secret' },
      { name: 'debug', kind: 'flag' },
      { name: 'mode', kind: 'select', options: [{ label: 'One', value: 'one' }] },
    ],
    argv: [{ kind: 'field', field: 'count' }],
  },
};
function setup(logs = 'LOG') {
  const wrapper = mount(ToolAssistant, { props: { tool, logs } });
  const click = (label: string) =>
    wrapper
      .findAll('button')
      .find((b) => b.text() === label)!
      .trigger('click');
  return { wrapper, click };
}
beforeEach(() => {
  vi.resetAllMocks();
  setActivePinia(createPinia());
  useSettingsStore().setLocale('en-US');
  useAiSettingsStore().isCloudModelEnabled = true;
});
it('does not send on preview or cancel, then applies only reviewed valid fields', async () => {
  vi.mocked(platform).mockResolvedValue({
    text: '```json\n{"count":"3","debug":"yes","mode":"bad","key":"secret","extra":"x"}\n```',
  });
  const { wrapper, click } = setup();
  await click('Suggest parameters');
  await click('Cancel');
  await click('Suggest parameters');
  expect(platform).not.toHaveBeenCalled();
  await click('Confirm and send');
  await flushPromises();
  expect(platform).toHaveBeenCalledWith(
    'ai',
    'suggest',
    expect.objectContaining({ confirmed: true })
  );
  expect(JSON.stringify(vi.mocked(platform).mock.calls)).not.toMatch(/PRIVATE|LOG|secret/);
  expect(wrapper.emitted('apply')).toBeUndefined();
  await click('Apply these values without running');
  expect(wrapper.emitted('apply')).toEqual([[{ count: '3' }]]);
});
it('sends the reviewed log snapshot only, in Chinese', async () => {
  useSettingsStore().setLocale('zh-CN');
  vi.mocked(platform).mockResolvedValue({ text: '检查文件' });
  const { wrapper, click } = setup('skip' + ' '.repeat(6000) + 'error\npassword=PRIVATE');
  await click('诊断日志');
  expect(wrapper.text()).not.toMatch(/PRIVATE|skip/);
  await wrapper.setProps({ logs: 'changed' });
  await click('确认发送');
  await flushPromises();
  expect(platform).toHaveBeenCalledWith(
    'ai',
    'diagnose',
    expect.objectContaining({
      locale: 'zh-CN',
      logs: expect.stringMatching(/error\npassword=\[redacted\]$/),
    })
  );
  expect(wrapper.text()).toContain('检查文件');
});
it('ignores a late reply after switching tools', async () => {
  let finish!: (value: unknown) => void;
  vi.mocked(platform).mockReturnValue(
    new Promise((resolve) => {
      finish = resolve;
    })
  );
  const { wrapper, click } = setup();
  await click('Explain tool');
  await click('Confirm and send');
  await wrapper.setProps({ tool: { ...tool, id: '2' } });
  finish({ text: 'STALE' });
  await flushPromises();
  expect(wrapper.text()).not.toContain('STALE');
});
it('disables requests when the model is off', () => {
  useAiSettingsStore().isCloudModelEnabled = false;
  expect(setup().wrapper.find('button').exists()).toBe(false);
  expect(platform).not.toHaveBeenCalled();
});
it('rejects malformed suggestions without applying', async () => {
  vi.mocked(platform).mockResolvedValue({ text: 'not JSON' });
  const { wrapper, click } = setup();
  await click('Suggest parameters');
  await click('Confirm and send');
  await flushPromises();
  expect(wrapper.find('[role=alert]').exists()).toBe(true);
  expect(wrapper.emitted('apply')).toBeUndefined();
});
it('confirms a log-free README request and copies Markdown only on demand', async () => {
  const writeText = vi.fn().mockRejectedValueOnce(new Error('Denied')).mockResolvedValue(undefined);
  vi.stubGlobal('navigator', { clipboard: { writeText } });
  try {
    const markdown = '# Demo\n\n```text\nExample\n```';
    vi.mocked(platform).mockResolvedValue({ text: '```markdown\n' + markdown + '\n```' });
    const { wrapper, click } = setup();
    await wrapper.get('input').setValue('PRIVATE');
    await click('Generate plugin README');
    expect(platform).not.toHaveBeenCalled();
    await click('Confirm and send');
    await flushPromises();
    expect(platform).toHaveBeenCalledWith(
      'ai',
      'document',
      expect.objectContaining({ confirmed: true })
    );
    expect(JSON.stringify(vi.mocked(platform).mock.calls)).not.toMatch(/PRIVATE|LOG|secret/);
    expect(wrapper.get('pre').text()).toBe(markdown);
    expect(writeText).not.toHaveBeenCalled();
    await click('Copy Markdown');
    await flushPromises();
    expect(wrapper.get('[role=alert]').text()).toContain('Clipboard unavailable');
    await click('Copy Markdown');
    await flushPromises();
    expect(writeText).toHaveBeenLastCalledWith(markdown);
    expect(wrapper.text()).toContain('Copied');
    expect(wrapper.emitted('apply')).toBeUndefined();
    wrapper.unmount();
  } finally {
    vi.unstubAllGlobals();
  }
});
