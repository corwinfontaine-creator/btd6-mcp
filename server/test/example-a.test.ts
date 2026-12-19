/**
 * Design §4 (a): a CHIMPS game, a Dart Monkey to 0-0-2, one Round. The Turn
 * Report texts are the ones the design shows; where the design shows none
 * (upgrade_tower), the text here is the spec.
 */
import { afterEach, describe, expect, it } from 'vitest';
import { FakeBridge } from './support/FakeBridge.js';
import { board, dart7, inMatch, onScreen } from './support/envelopes.js';
import { connect, textOf, type Harness } from './support/harness.js';

let h: Harness;
let fake: FakeBridge;
afterEach(async () => {
  await h?.close();
  fake?.assertDone();
});

describe('example (a): CHIMPS, a Dart Monkey to 0-0-2, one Round', () => {
  it('plays the walkthrough with the design Turn Reports', async () => {
    fake = new FakeBridge();
    h = await connect({ bridge: fake });

    // start_match: pending while loading, collected by await.
    fake.expect(
      {
        endpoint: 'run',
        body: { plan: 'start_match', args: { map: 'Monkey Meadow', difficulty: 'Hard', mode: 'CHIMPS', onSave: 'refuse' }, waitMs: 25000 },
        reply: onScreen('loading', { pending: { ticket: 't3', progress: { stage: 'loading' } } }),
      },
      { endpoint: 'await', body: { ticket: 't3', waitMs: 25000 }, reply: inMatch({ result: { started: true } }) },
    );
    const started = await h.client.callTool({ name: 'start_match', arguments: { map: 'Monkey Meadow', difficulty: 'Hard', mode: 'CHIMPS' } });
    expect(started.isError).toBeFalsy();
    expect(textOf(started)).toBe('Match m-7f3a: Monkey Meadow, Hard, CHIMPS. Round 6 of 100 next. Cash 650, Lives 1. No Towers.');

    // place_tower answers directly.
    fake.expect({
      endpoint: 'run',
      body: { plan: 'place_tower', args: { towerType: 'dart', at: { x: -40, y: 20 } } },
      reply: inMatch({ result: { towerId: 7, cost: 255 }, board: { cash: 395, towers: [dart7()] } }),
    });
    const placed = await h.client.callTool({ name: 'place_tower', arguments: { towerType: 'dart', at: { x: -40, y: 20 } } });
    expect(textOf(placed)).toBe('Placed Dart Monkey #7 at (-40, 20) for 255. Cash 395. Next: top 140, mid 115, bottom 85.');
    expect(placed.structuredContent).toMatchObject({
      ok: true,
      screen: 'in_match',
      result: { towerId: 7, cost: 255 },
      board: board({ cash: 395, towers: [dart7()] }),
    });

    fake.expect({
      endpoint: 'run',
      body: { plan: 'upgrade_tower', args: { tower: 7, to: '0-0-2' } },
      reply: inMatch({ result: { tiers: '0-0-2', spent: 315 }, board: { cash: 80, towers: [dart7({ tiers: '0-0-2', next: [140, 115, 600] })] } }),
    });
    const upgraded = await h.client.callTool({ name: 'upgrade_tower', arguments: { tower: 7, to: '0-0-2' } });
    expect(textOf(upgraded)).toBe('Upgraded Dart Monkey #7 to 0-0-2 for 315. Cash 80. Next: top 140, mid 115, bottom 600.');

    // play_round: pending with progress, then the Round Report.
    fake.expect(
      {
        endpoint: 'run',
        body: { plan: 'play_round', args: { timeoutSec: 600 } },
        reply: inMatch({ phase: 'round_running', pending: { ticket: 't4', progress: { round: 6, livesLost: 0 } }, board: { cash: 80, towers: [dart7({ tiers: '0-0-2', next: [140, 115, 600] })] }, seq: 1043 }),
      },
      {
        endpoint: 'await',
        body: { ticket: 't4' },
        reply: inMatch({
          result: { round: 6, ended: 'round_end', livesLost: 0 },
          board: { cash: 312, round: 7, towers: [dart7({ tiers: '0-0-2', next: [140, 115, 600] })] },
          seq: 1050,
        }),
      },
    );

    const progress: string[] = [];
    const round = await h.client.callTool({ name: 'play_round', arguments: {} }, { onprogress: (p) => progress.push(p.message ?? '') });
    expect(textOf(round)).toBe('Round 6 done. Lives 1 (lost 0). Cash 80 → 312. Round 7 next. Affordable: #7 top 140, mid 115.');
    expect(progress).toEqual(['Round 6 running, 0 lives lost']);
  });
});
