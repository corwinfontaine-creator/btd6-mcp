/**
 * Cassette replay (design §5): FakeBridge reads protocol/cassettes/*.jsonl, one
 * `{protocol, endpoint, request, status, response}` object per line. This
 * hand-made cassette pins the format until the C# Endpoint tests record real
 * ones; every recorded cassette is also checked to load.
 */
import { existsSync, readdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { afterEach, describe, expect, it } from 'vitest';
import { FakeBridge } from './support/FakeBridge.js';
import { connect, textOf, type Harness } from './support/harness.js';

const here = dirname(fileURLToPath(import.meta.url));
const recorded = join(here, '..', '..', 'protocol', 'cassettes');

let h: Harness | undefined;
afterEach(async () => {
  await h?.close();
  h = undefined;
});

describe('cassettes', () => {
  it('replays a cassette through the MCP client, including its hello and a non-200 status', async () => {
    const fake = FakeBridge.fromCassette(join(here, 'fixtures', 'place.jsonl'));
    h = await connect({ bridge: fake });
    const placed = await h.client.callTool({ name: 'place_tower', arguments: { towerType: 'DartMonkey', at: { x: -40, y: 20 } } });
    expect(textOf(placed)).toBe('Placed Dart Monkey #7 at (-40, 20) for 255. Match m-c: Monkey Meadow, Hard, CHIMPS. Round 6 of 100 next. Cash 395, Lives 1. Towers: Dart Monkey #7 0-0-0 at (-40, 20).');
    const refused = await h.client.callTool({ name: 'place_tower', arguments: { towerType: 'DartMonkey', at: { x: 0, y: 0 } } });
    expect(refused.structuredContent).toMatchObject({ ok: false, error: { code: 'token_mismatch' } });
    fake.assertDone();
  });

  const files = existsSync(recorded) ? readdirSync(recorded).filter((f) => f.endsWith('.jsonl')) : [];
  it.skipIf(files.length === 0)('loads every recorded cassette in protocol/cassettes', () => {
    for (const file of files) expect(() => FakeBridge.fromCassette(join(recorded, file)), file).not.toThrow();
  });
});
