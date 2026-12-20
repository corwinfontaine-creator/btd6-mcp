/** protocol/schema/*.json must match what the ToolCatalog generates (design §5: CI fails on drift). */
import { readdirSync, readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import { planArgSchemas, schemaFileText } from '../src/tools/schema.js';
import { PROTOCOL_VERSION } from '../src/protocol/types.js';

const dir = join(dirname(fileURLToPath(import.meta.url)), '..', '..', 'protocol', 'schema');

describe('protocol/schema', () => {
  it('speaks bridge protocol 1.7', () => {
    expect(PROTOCOL_VERSION).toBe('1.7');
  });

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

  it('names the purchase kinds as design §3.3 does, and allows a quantity of 1 only', () => {
    const purchase = planArgSchemas().purchase as { properties: { item: { properties: Record<string, { enum?: string[]; minimum?: number; maximum?: number }> } } };
    const item = purchase.properties.item.properties;
    expect(item.kind?.enum).toEqual(['monkey_knowledge', 'hero', 'upgrade', 'tower_type', 'power', 'insta_monkey']);
    expect(item.quantity).toMatchObject({ minimum: 1, maximum: 1 });
  });
});
