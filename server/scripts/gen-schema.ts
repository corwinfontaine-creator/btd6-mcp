// Writes protocol/schema/<plan>.json from the ToolCatalog (design §5). Run: pnpm gen:schema
import { writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { planArgSchemas, schemaFileText } from '../src/tools/schema.js';

const dir = join(dirname(fileURLToPath(import.meta.url)), '..', '..', 'protocol', 'schema');
for (const [plan, schema] of Object.entries(planArgSchemas())) {
  writeFileSync(join(dir, `${plan}.json`), schemaFileText(schema));
  console.error(`wrote ${plan}.json`);
}
