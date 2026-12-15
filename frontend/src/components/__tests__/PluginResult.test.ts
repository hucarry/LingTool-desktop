import { mount } from '@vue/test-utils';
import { describe, expect, it } from 'vitest';
import PluginResultPanel from '../plugins/PluginResultPanel.vue';
import { latestResult } from '../../utils/pluginResult';

describe('SDK result records', () => {
  const record = {
    title: '文本统计',
    summary: '共 3 个字',
    files: ['路径.txt'],
    data: { count: 3 },
  };
  const line = `TOOLHUB_RESULT:${JSON.stringify(record)}`;
  it('reads split colored output and skips incomplete records', () => {
    expect(
      latestResult(['log\n\x1b[32mTOOL', line.slice(4), '\x1b[0m\r\nTOOLHUB_RESULT:{'])
    ).toEqual(record);
  });
  it('ignores malformed and oversized output', () => {
    expect(latestResult([line.replace('路径.txt', 'x').replace('["x"]', '[42]')])).toBeUndefined();
    expect(latestResult([line, 'a'.repeat(70000)])).toBeUndefined();
  });
  it('displays result text without rendering HTML and clears on buffer reset', async () => {
    const wrapper = mount(PluginResultPanel, {
      props: { chunks: [line.replace('文本统计', '<b>test</b>')] },
    });
    expect(wrapper.text()).toContain('<b>test</b>');
    expect(wrapper.find('b').exists()).toBe(false);
    await wrapper.setProps({ chunks: [] });
    expect(wrapper.find('summary').exists()).toBe(false);
  });
});
