/**
 * Cassette replay (design §5, seam 3): FakeBridge replays protocol/cassettes/*.jsonl, recorded
 * by the C# Endpoint suite over a real loopback socket from protocol/scenarios. Two checks:
 *
 * 1. Every recorded exchange goes through the Bridge port and its wire reply is accepted by the
 *    zod mirror (a 200 parses as an Envelope, a refusal maps to the right BridgeUnavailable), so
 *    the C# records and server/src/protocol/types.ts cannot drift apart unnoticed.
 * 2. Design examples (a)-(c) run through a real MCP client against the recorded cassettes, with
 *    the Turn Report texts pinned. An unmatched request fails the test.
 *
 * The hand-made fixtures/place.jsonl keeps the 401 path covered.
 */
import { readdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { afterEach, describe, expect, it } from 'vitest';
import { BridgeUnavailable } from '../src/bridge/Bridge.js';
import { Hello, PROTOCOL_VERSION } from '../src/protocol/types.js';
import { FakeBridge, isEndpoint, readCassette, statusError, type CassetteLine } from './support/FakeBridge.js';
import { connect, textOf, type Harness } from './support/harness.js';

const here = dirname(fileURLToPath(import.meta.url));
const recorded = join(here, '..', '..', 'protocol', 'cassettes');
const files = readdirSync(recorded).filter((f) => f.endsWith('.jsonl')).sort();

let h: Harness | undefined;
let fake: FakeBridge | undefined;
afterEach(async () => {
  await h?.close();
  h = undefined;
  try {
    fake?.assertDone();
  } finally {
    fake = undefined;
  }
});

function call(bridge: FakeBridge, line: CassetteLine) {
  const r = line.request as Record<string, unknown>;
  switch (line.endpoint) {
    case 'observe':
      return bridge.observe(r.lenses as never, r.args as never);
    case 'run': {
      const { plan, args, ...options } = r;
      return bridge.run(plan as string, (args ?? {}) as Record<string, unknown>, options as never);
    }
    case 'await':
      return bridge.await(r.ticket as string, (r.waitMs as number) ?? 0);
    default:
      return bridge.cancel(r.ticket as string);
  }
}

describe('recorded cassettes', () => {
  it('finds the cassettes the C# Endpoint suite recorded', () => {
    expect(files.length).toBeGreaterThanOrEqual(17);
  });

  it.each(files)('%s: every exchange replays through the Bridge port and parses', async (file) => {
    const lines = readCassette(join(recorded, file));
    const bridge = FakeBridge.fromCassette(join(recorded, file));
    for (const line of lines) {
      expect(line.protocol, `${file} step ${line.step}`).toBe(PROTOCOL_VERSION);
      if (line.endpoint === 'hello') {
        if (line.status === 200) expect(() => Hello.parse(line.response), `${file} step ${line.step}`).not.toThrow();
        continue;
      }
      if (!isEndpoint(line.endpoint) || line.path) continue;
      if (line.status === 200) {
        const env = await call(bridge, line);
        expect(env.ok, `${file} step ${line.step}`).toBe((line.response as { ok: boolean }).ok);
        expect(env.screen?.id, `${file} step ${line.step}`).toBe((line.response as { screen?: { id: string } }).screen?.id);
      } else {
        const want = statusError(line.status, line.response).code;
        await expect(call(bridge, line), `${file} step ${line.step}`).rejects.toSatisfy(
          (e: unknown) => e instanceof BridgeUnavailable && e.code === want,
        );
      }
    }
    bridge.assertDone();
  });

  it('replays the hand-made cassette, including a non-200 status', async () => {
    fake = FakeBridge.fromCassette(join(here, 'fixtures', 'place.jsonl'));
    h = await connect({ bridge: fake });
    const placed = await h.client.callTool({ name: 'place_tower', arguments: { towerType: 'DartMonkey', at: { x: -40, y: 20 } } });
    expect(textOf(placed)).toBe(
      'Placed Dart Monkey #7 at (-40, 20) for 255. Match m-c: Monkey Meadow, Hard, CHIMPS. Round 6 of 100 next. Cash 395, Lives 1. Towers: Dart Monkey #7 0-0-0 at (-40, 20).',
    );
    const refused = await h.client.callTool({ name: 'place_tower', arguments: { towerType: 'DartMonkey', at: { x: 0, y: 0 } } });
    expect(refused.structuredContent).toMatchObject({ ok: false, error: { code: 'token_mismatch' } });
  });
});

describe('design examples over the recorded cassettes', () => {
  it('(a) CHIMPS, a Dart Monkey to 0-0-2, one Round', async () => {
    fake = FakeBridge.fromCassette(join(recorded, 'a-chimps-dart-to-002-one-round.jsonl'));
    h = await connect({ bridge: fake });

    const started = await h.client.callTool({ name: 'start_match', arguments: { map: 'Monkey Meadow', difficulty: 'Hard', mode: 'CHIMPS' } });
    expect(started.isError).toBeFalsy();
    expect(textOf(started)).toBe(EXPECT.aStarted);

    const placed = await h.client.callTool({ name: 'place_tower', arguments: { towerType: 'dart', at: { x: -40, y: 20 } } });
    expect(textOf(placed)).toBe(EXPECT.aPlaced);
    expect(placed.structuredContent).toMatchObject({ ok: true, screen: 'in_match', result: { towerId: 1, cost: 255 } });

    const upgraded = await h.client.callTool({ name: 'upgrade_tower', arguments: { tower: 1, to: '0-0-2' } });
    expect(textOf(upgraded)).toBe(EXPECT.aUpgraded);

    const round = await h.client.callTool({ name: 'play_round', arguments: {} });
    expect(round.isError).toBeFalsy();
    expect(textOf(round)).toBe(EXPECT.aRound);
  });

  it('(b) buy a Monkey Knowledge item in two phases', async () => {
    fake = FakeBridge.fromCassette(join(recorded, 'b-buy-monkey-knowledge.jsonl'));
    h = await connect({ bridge: fake });
    const item = { kind: 'monkey_knowledge', id: 'More Cash' };

    const first = await h.client.callTool({ name: 'purchase', arguments: { item, confirm: false } });
    expect(first.isError).toBeFalsy();
    expect(textOf(first)).toBe(EXPECT.bQuote);
    expect(first.structuredContent).toMatchObject({ ok: false, error: { code: 'confirmation_required', details: { quote: { quoteId: 'q1' } } } });

    const second = await h.client.callTool({ name: 'purchase', arguments: { item, confirm: true, quoteId: 'q1' } });
    expect(second.isError).toBeFalsy();
    expect(textOf(second)).toBe(EXPECT.bBought);

    const profile = await h.client.callTool({ name: 'get_profile', arguments: {} });
    expect(profile.isError).toBeFalsy();
    expect(profile.structuredContent).toMatchObject({ ok: true });
  });

  it('(c) an Action attempted in a race', async () => {
    fake = FakeBridge.fromCassette(join(recorded, 'c-race-refuses-actions.jsonl'));
    h = await connect({ bridge: fake });

    const status = await h.client.callTool({ name: 'get_status', arguments: {} });
    expect(textOf(status)).toBe(EXPECT.cStatus);
    expect(status.structuredContent).toMatchObject({ ok: true, screen: 'in_match', actionsAllowed: false });

    const refused = await h.client.callTool({ name: 'place_tower', arguments: { towerType: 'Ninja Monkey', at: { x: 10, y: -30 } } });
    expect(refused.isError).toBe(true);
    expect(textOf(refused)).toBe(EXPECT.cRefused);

    const round = await h.client.callTool({ name: 'play_round', arguments: {} });
    expect(round.isError).toBe(true);
    expect(round.structuredContent).toMatchObject({ ok: false, error: { code: 'refused_flaggable_mode' } });

    const shot = await h.client.callTool({ name: 'screenshot', arguments: {} });
    expect(shot.isError).toBeFalsy();
    expect((shot.content as Array<{ type: string }>).some((c) => c.type === 'image')).toBe(true);
  });
});

/** The Turn Reports for the recorded examples; numbers are FakeWorld's, wording is design §4's. */
const EXPECT = {
  aStarted: 'Match m-0001: Monkey Meadow, Hard, CHIMPS. Round 6 of 100 next. Cash 650, Lives 1. No Towers.',
  aPlaced: 'Placed Dart Monkey #1 at (-40, 20) for 255. Cash 395. Next: top 140, mid 115, bottom 85.',
  aUpgraded: 'Upgraded Dart Monkey #1 to 0-0-2 for 315. Cash 80. Next: top 140, mid 115, bottom 520.',
  aRound: 'Round 6 done. Lives 1 (lost 0). Cash 80 → 312. Round 7 next. Affordable: #1 top 140, mid 115.',
  bQuote:
    "Monkey Knowledge 'More Cash' costs 1 Knowledge Point (you have 4, after: 3). Nothing bought. Call purchase again with confirm: true, quoteId: q1 within 120 s.",
  bBought: "Bought Monkey Knowledge 'More Cash' for 1 Knowledge Point. Balance 4 → 3.",
  cStatus: "In a Match: race 'Bloon Sprint'. Actions are NOT allowed (Flaggable Mode). Reads work.",
  cRefused:
    'Refused: this is a race, a Flaggable Mode. Ninja Kiwi flags accounts that use a modded client here, so btd6-mcp only reads. Board: round 14, lives 87, cash 2,310. get_match and screenshot still work.',
};
