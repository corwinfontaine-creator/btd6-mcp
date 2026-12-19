/**
 * JSON Schema for every Plan's `args` (design §5: protocol/schema/*.json),
 * generated from the ToolCatalog's zod inputs. Purchase tools send confirm and
 * quoteId as run options, so those fields are not part of the args.
 */
import { z } from 'zod';
import { CATALOG } from './catalog.js';

export function planArgSchemas(): Record<string, unknown> {
  const schemas: Record<string, unknown> = {};
  for (const spec of CATALOG) {
    if (spec.route.kind !== 'run') continue;
    const input = spec.purchase ? spec.input.omit({ confirm: true, quoteId: true }) : spec.input;
    schemas[spec.route.plan] = { title: `${spec.route.plan} args`, ...z.toJSONSchema(input, { io: 'input' }) };
  }
  return schemas;
}

export function schemaFileText(schema: unknown): string {
  return `${JSON.stringify(schema, null, 2)}\n`;
}
