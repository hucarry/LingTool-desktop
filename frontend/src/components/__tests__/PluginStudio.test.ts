import { flushPromises, mount } from '@vue/test-utils';
import { describe, it, expect, vi } from 'vitest';
import PluginStudio from '../PluginStudio.vue';
const api = vi.hoisted(() => vi.fn());
vi.mock('../../services/platform', () => ({ platform: api }));
vi.mock('../../composables/useI18n', () => ({ useI18n: () => ({ locale: { value: 'en-US' } }) }));
const project = {
  name: 'Demo',
  id: 'demo',
  path: 'studio/projects/demo',
  version: '1.0.0',
  sample: 'Hi',
};
const examples = [{ id: 'hello', name: '问候语', english: 'Greeting', sample: 'Hi' }];

describe('Plugin Studio', () => {
  it('creates from an example, runs trusted code and shows the result and package', async () => {
    api
      .mockResolvedValueOnce({ projects: [], examples })
      .mockResolvedValueOnce(project)
      .mockResolvedValueOnce({
        exitCode: 0,
        stdout: 'log',
        stderr: 'warn',
        result: { title: 'Greetings', summary: 'Hello', files: ['file.txt'], data: { total: 2 } },
      })
      .mockResolvedValueOnce({ path: 'demo.toolhub' });
    const wrapper = mount(PluginStudio);
    const button = (label: string) =>
      wrapper.findAll('button').find((b) => b.text().includes(label))!;
    await flushPromises();
    expect(api).toHaveBeenCalledWith('studio', 'list');
    await button('Greeting').trigger('click');
    await wrapper.findAll('input')[0]!.setValue('demo');
    await wrapper.findAll('input')[1]!.setValue('Demo');
    await wrapper.get('form').trigger('submit');
    await flushPromises();
    expect(api).toHaveBeenCalledWith(
      'studio',
      'create',
      expect.objectContaining({ id: 'demo', name: 'Demo', template: 'hello' })
    );
    expect(button('Run debug').attributes('disabled')).toBeDefined();
    await wrapper.get('input[type=checkbox]').setValue(true);
    await wrapper.get('textarea').setValue('a b\nc');
    await button('Run debug').trigger('click');
    await flushPromises();
    expect(api).toHaveBeenCalledWith('studio', 'debug', {
      id: 'demo',
      args: ['a b', 'c'],
      confirm: true,
    });
    for (const item of ['Greetings', 'Hello', 'file.txt', '"total": 2', 'log', 'warn'])
      expect(wrapper.get('article').text()).toContain(item);
    await button('Build').trigger('click');
    await flushPromises();
    expect(wrapper.text()).toContain('demo.toolhub');
  });
  it('shows build errors and clears trust on project changes', async () => {
    api
      .mockResolvedValueOnce({ projects: [project, { ...project, id: 'second' }], examples })
      .mockRejectedValueOnce(new Error('Invalid manifest'));
    const wrapper = mount(PluginStudio);
    await flushPromises();
    await wrapper.get('input[type=checkbox]').setValue(true);
    await wrapper
      .findAll('button')
      .find((b) => b.text().includes('Build'))!
      .trigger('click');
    await flushPromises();
    expect(wrapper.get('[role=alert]').text()).toContain('Invalid manifest');
    await wrapper.get('select').setValue('second');
    expect(wrapper.find('[role=alert]').exists()).toBe(false);
    expect(wrapper.get<HTMLInputElement>('input[type=checkbox]').element.checked).toBe(false);
  });
});
