import { flushPromises, mount } from '@vue/test-utils';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import PluginRepository from '../PluginRepository.vue';
const api = vi.hoisted(() => vi.fn());
vi.mock('../../services/platform', () => ({ platform: api }));
vi.mock('../../composables/useI18n', () => ({ useI18n: () => ({ locale: { value: 'en-US' } }) }));
const source = 'https://example.test/index.json';
const demo = {
  id: 'demo',
  name: 'Demo',
  version: '2.0',
  author: 'Jane',
  category: 'Data',
  url: 'https://example.test/demo.zip',
  sha256: 'a'.repeat(64),
  compatible: true,
  favorite: false,
};
const other = {
  ...demo,
  id: 'other',
  name: 'Other',
  author: 'Sam',
  category: 'Text',
  compatible: false,
  minHubVersion: '8.0',
};
beforeEach(() => {
  api.mockReset();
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
  let active = false,
    favorite = false,
    update = false;
  api.mockImplementation(async (domain, action, input) => {
    expect(domain).toBe('repository');
    if (action === 'refresh') active = true;
    if (action === 'favorite') favorite = input.favorite;
    if (action === 'checkUpdates') update = true;
    return {
      source: active ? source : '',
      hubVersion: '1.7.0',
      warnings: [],
      items: active
        ? [
            { ...demo, favorite, updateAvailable: update, installedVersion: update ? '1.0' : null },
            other,
          ]
        : [],
    };
  });
  const wrapper = mount(PluginRepository);
  await flushPromises();
  expect(api).toHaveBeenCalledTimes(1);
  expect(api).toHaveBeenCalledWith('repository', 'list', {});
  await wrapper.get('input').setValue(source);
  await wrapper.get('form').trigger('submit');
  await flushPromises();
  expect(api).toHaveBeenCalledWith('repository', 'refresh', { source });
  async function click(label: string) {
    const button = wrapper.findAll('button').find((b) => b.text() === label);
    expect(button, label).toBeDefined();
    await button!.trigger('click');
    await flushPromises();
  }
  return { wrapper, click };
}
describe('PluginRepository', () => {
  it('combines search, category and favorite filters', async () => {
    const { wrapper, click } = await setup();
    await wrapper.get('[type=search]').setValue('JANE');
    expect(wrapper.findAll('article')).toHaveLength(1);
    await wrapper.get('select').setValue('Text');
    expect(wrapper.findAll('article')).toHaveLength(0);
    await wrapper.get('select').setValue('Data');
    await click('☆ Save');
    expect(api).toHaveBeenCalledWith('repository', 'favorite', { id: 'demo', favorite: true });
    await wrapper.get('[type=search]').setValue('');
    await wrapper.get('select').setValue('');
    await wrapper.get('[type=checkbox]').setValue(true);
    expect(wrapper.findAll('article')).toHaveLength(1);
    expect(wrapper.text()).toContain('★ Saved');
  });
  it('displays incompatibility and never installs on close', async () => {
    const { wrapper, click } = await setup();
    await wrapper.get('select').setValue('Text');
    await click('Details');
    expect(wrapper.get('dialog').text()).toContain('8.0');
    expect(wrapper.text()).not.toContain('Confirm install');
    await click('Close');
    expect(api).toHaveBeenCalledTimes(2);
  });
  it('binds confirmation to the entry and emits only on success', async () => {
    const { wrapper, click } = await setup();
    await click('Details');
    expect(wrapper.get('dialog').text()).toContain(demo.sha256);
    expect(api).toHaveBeenCalledTimes(2);
    api.mockRejectedValueOnce(new Error('digest mismatch'));
    await click('Confirm install');
    expect(wrapper.get('[role=alert]').text()).toContain('digest mismatch');
    expect(wrapper.emitted('installed')).toBeUndefined();
    await click('Confirm install');
    expect(api).toHaveBeenCalledWith('repository', 'install', {
      id: 'demo',
      version: '2.0',
      url: demo.url,
      sha256: demo.sha256,
      confirm: true,
    });
    expect(wrapper.emitted('installed')).toEqual([['demo']]);
  });
  it('checks updates without automatic installation', async () => {
    const { wrapper, click } = await setup();
    await click('Check for updates');
    await wrapper.findAll('[type=checkbox]')[1]!.setValue(true);
    expect(wrapper.findAll('article')).toHaveLength(1);
    await click('Details');
    expect(wrapper.text()).toContain('Confirm upgrade');
    expect(api).toHaveBeenCalledTimes(3);
  });
});
