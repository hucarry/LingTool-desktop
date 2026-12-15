import { mount } from '@vue/test-utils';
import { createPinia, setActivePinia } from 'pinia';
import { it, expect } from 'vitest';
import ToolRunner from '../ToolRunner.vue';
import { useSettingsStore } from '../../stores/settings';
import type { ToolItem } from '../../types';
import {
  buildArgumentTokens,
  buildArgsSpecFromStructuredFields,
  extractStructuredArgFields,
} from '../../utils/argsSpec';
const tool: ToolItem = {
  id: 'args-test',
  name: 'Demo',
  type: 'python',
  path: 'demo.py',
  argsTemplate: '',
  tags: [],
  pathExists: true,
  valid: true,
  argsSpec: {
    version: 1,
    fields: [
      { name: 'advanced', kind: 'flag' },
      {
        name: 'output',
        kind: 'text',
        group: 'Output options',
        required: true,
        placeholder: 'File name',
        visibleWhen: { field: 'advanced', value: 'true' },
      },
      { name: 'token', kind: 'secret' },
    ],
    argv: [
      { kind: 'switch', field: 'advanced', whenTrue: '--advanced' },
      { kind: 'literal', value: '--output' },
      { kind: 'field', field: 'output' },
      { kind: 'field', field: 'token', prefix: '--token=' },
    ],
  },
};
it('preserves metadata across editing and suppresses hidden values', () => {
  const spec = buildArgsSpecFromStructuredFields(extractStructuredArgFields(tool).fields)!;
  expect(spec.fields[1]).toMatchObject({
    group: 'Output options',
    visibleWhen: { field: 'advanced', value: 'true' },
  });
  expect(buildArgumentTokens({ argsSpec: spec }, { output: 'old' })).toEqual([]);
  spec.argv = [];
  expect(
    buildArgumentTokens(
      { argsSpec: spec, argsTemplate: 'run --output {output}' },
      { output: 'old' }
    )
  ).toEqual(['run']);
});
it('groups visible parameters, keeps secrets out of presets and omits hidden fields on run', async () => {
  const pinia = createPinia();
  setActivePinia(pinia);
  useSettingsStore().setLocale('en-US');
  const wrapper = mount(ToolRunner, {
    props: { visible: true, tool },
    global: { plugins: [pinia], stubs: { teleport: true } },
  });
  const button = (label: string) => wrapper.findAll('button').find((b) => b.text() === label)!;
  const flag = wrapper.get('fieldset select');
  expect(wrapper.text()).not.toContain('Output options');
  await flag.setValue('true');
  expect(wrapper.text()).toContain('Output options');
  expect(button('Run In Terminal').attributes('disabled')).toBeDefined();
  await wrapper.get('input[placeholder="File name"]').setValue('doc');
  await wrapper.get('input[type=password]').setValue('password-test');
  expect(wrapper.text()).not.toContain('password-test');
  await wrapper.get('input[placeholder="Preset name"]').setValue('work');
  await button('Save').trigger('click');
  const saved = localStorage.getItem('toolhub.args.v1:args-test');
  expect(saved).toContain('doc');
  expect(saved).not.toContain('password-test');
  await flag.setValue('false');
  await button('Apply').trigger('click');
  expect(wrapper.text()).toContain('--output doc');
  await flag.setValue('false');
  await button('Run In Terminal').trigger('click');
  expect(wrapper.emitted('run')![0]![0]).toMatchObject({ args: { advanced: 'false', token: '' } });
  expect(wrapper.emitted('run')![0]![0]).not.toHaveProperty('args.output');
  await button('Delete').trigger('click');
  expect(localStorage.getItem('toolhub.args.v1:args-test')).toBe('[]');
});
