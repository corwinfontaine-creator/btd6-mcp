/** protocol/schema/*.json must match what the ToolCatalog generates (design §5: CI fails on drift). */
import { readdirSync, readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import { planArgSchemas, schemaFileText } from '../src/tools/schema.js';

const dir = join(dirname(fileURLToPath(import.meta.url)), '..', '..', 'protocol', 'schema');

describe('protocol/schema', () => {
  it('has one committed schema per Plan, equal to the generated one (run pnpm gen:schema)', () => {
    const generated = planArgSchemas();
    const committed = readdirSync(dir).filter((f) => f.endsWith('.json')).map((f) => f.replace(/\.json$/, ''));
    expect(committed.sort()).toEqual(Object.keys(generated).sort());
    for (const [plan, schema] of Object.entries(generated)) {
      expect.soft(readFileSync(join(dir, `${plan}.json`), 'utf8').replace(/\r\n/g, '\n'), plan).toBe(schemaFileText(schema));
    }
  });

  it('keeps confirm and quoteId out of the purchase args', () => {
    const purchase = planArgSchemas().purchase as { properties: Record<string, unknown> };
    expect(Object.keys(purchase.properties)).toEqual(['item']);
  });
});
