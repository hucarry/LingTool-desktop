import type { ToolItem } from '../../types';
import { extractArgumentFields } from '../../utils/argsSpec';

export type Action = 'explain' | 'suggest' | 'diagnose' | 'document';

function redact(text: string) {
  return text
    .replace(/\b(?:bearer|basic)\s+\S+|\bsk-[\w-]{10,}/gi, '[redacted]')
    .replace(
      /((?:authorization|cookie|api[_-]?key|token|secret|password|passwd)["']?\s*[:=]\s*).*/gi,
      '$1[redacted]'
    );
}

export function makePreview(
  tool: ToolItem,
  action: Action,
  goal: string,
  logs: string,
  locale: string
) {
  const fields = extractArgumentFields(tool)
    .filter(
      ({ kind, name }) =>
        kind !== 'secret' &&
        !(name in Object.prototype) &&
        !/(password|passwd|secret|token|api[_-]?key)/i.test(name)
    )
    .map(({ name, kind, required, options }) => ({
      name,
      kind,
      required,
      options: options.map((o) => o.value),
    }));
  return {
    locale,
    name: redact(tool.name),
    type: tool.type,
    description: redact(tool.description ?? ''),
    fields,
    ...(action === 'suggest' && { goal: redact(goal.trim()) }),
    ...(action === 'diagnose' && { logs: redact(logs).slice(-6000) }),
  };
}

export function parseSuggestions(text: string, fields: ReturnType<typeof makePreview>['fields']) {
  const data: unknown = JSON.parse(text.trim().replace(/^```(?:json)?\s*([\s\S]*?)\s*```$/i, '$1'));
  if (!data || typeof data !== 'object' || Array.isArray(data)) return {};
  const accepted: Record<string, string> = {};
  for (const { name, kind, options } of fields) {
    const value: unknown = Object.hasOwn(data, name) ? Reflect.get(data, name) : undefined;
    if (typeof value !== 'string' || !value.trim() || value.length > 2048 || /[\r\n\0]/.test(value))
      continue;
    if ((kind === 'select' || kind === 'flag') && !options.includes(value)) continue;
    if (
      kind === 'number' &&
      (!/^[+-]?(?:\d+\.?\d*|\.\d+)(?:e[+-]?\d+)?$/i.test(value) || !Number.isFinite(Number(value)))
    )
      continue;
    accepted[name] = value;
  }
  return accepted;
}
