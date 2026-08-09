import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';

import { describe, expect, it } from 'vitest';

import type { ArgsSpecV1 } from '../../types/models';
import { buildArgumentTokens } from '../argsSpec';

type ArgsSpecCase = {
  name: string;
  argsTemplate: string;
  argsSpec?: ArgsSpecV1 | null;
  values: Record<string, string>;
  expected: string[];
};

describe('args spec cross-language contract', () => {
  const contractPath = resolve(process.cwd(), '../contracts/args-spec-cases.json');
  const contract = JSON.parse(readFileSync(contractPath, 'utf-8')) as {
    cases: ArgsSpecCase[];
  };

  it.each(contract.cases)('$name', (testCase) => {
    expect(
      buildArgumentTokens(
        {
          argsTemplate: testCase.argsTemplate,
          argsSpec: testCase.argsSpec,
        },
        testCase.values
      )
    ).toEqual(testCase.expected);
  });
});
