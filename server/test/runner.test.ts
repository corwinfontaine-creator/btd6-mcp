/**
 * Runner behaviour through the MCP client (seam 3): capability checks, the
 * ticket loop's deadline, MCP cancel → bridge cancel, busy/not_settled
 * retries, an unreachable mod, and waits that see what happened before them.
 */
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { BridgeUnavailable } from '../src/bridge/Bridge.js';
import { DEFAULT_PLANS, FakeBridge } from './support/FakeBridge.js';
import { error, inMatch, onScreen } from './support/envelopes.js';
import { connect, textOf, type Harness } from './support/harness.js';

let h: Harness | undefined;
let fake: FakeBridge | undefined;
afterEach(async () => {
  vi.useRealTimers();
  await h?.close();
  fake?.assertDone();
  h = undefined;
  fake = undefined;
});

describe('capability checks against hello', () => {
  it('answers unsupported_by_mod when the mod lacks the Plan, without calling run', async () => {
    fake = new FakeBridge({ hello: { plans: DEFAULT_PLANS.filter((p) => p.name !== 'use_power') } });
    h = await connect({ bridge: fake });
    const result = await h.client.callTool({ name: 'use_power', arguments: { power: 'Cash Drop' } });
    expect(result.isError).toBe(true);
    expect(textOf(result)).toBe("The installed btd6-mcp mod (0.1.0) has no 'use_power' Plan, which use_power needs. Update the btd6-mcp mod to use this tool.");
    expect(result.structuredContent).toMatchObject({ ok: false, error: { code: 'unsupported_by_mod' } });
  });

  it('answers unsupported with the reason when a needed capability is degraded', async () => {
    fake = new FakeBridge({ hello: { capabilities: { 'prim.Prime.power': { degraded: 'InputManager.PrimePower not found' } } } });
    h = await connect({ bridge: fake });
    const result = await h.client.callTool({ name: 'use_power', arguments: { power: 'Cash Drop' } });
    expect(textOf(result)).toBe(
      'use_power does not work in this game build: prim.Prime.power is degraded (InputManager.PrimePower not found). This game build broke that part of the mod; other tools still work, and get_status lists what is degraded.',
    );
  });

  it('answers unsupported for a read whose lens is degraded', async () => {
    fake = new FakeBridge({ hello: { capabilities: { 'lens.map': { degraded: 'MapLoader missing' } } } });
    h = await connect({ bridge: fake });
    const result = await h.client.callTool({ name: 'get_map', arguments: {} });
    expect(result.isError).toBe(true);
    expect(textOf(result)).toMatch(/^get_map does not work in this game build: lens\.map is degraded \(MapLoader missing\)\./);
  });
});

describe('an unreachable mod', () => {
  it('says mod_not_running and how to fix it', async () => {
    fake = new FakeBridge({ helloThrows: new BridgeUnavailable('mod_not_running', 'The mod is not answering on port 7643.') });
    h = await connect({ bridge: fake });
    const result = await h.client.callTool({ name: 'get_match', arguments: {} });
    expect(result.isError).toBe(true);
    expect(textOf(result)).toBe('The mod is not answering on port 7643. Start Bloons TD 6 with the btd6-mcp mod installed, then call get_status.');
    expect(result.structuredContent).toMatchObject({ ok: false, error: { code: 'mod_not_running' } });
  });

  it('says token_mismatch when the token is refused after a re-read', async () => {
    fake = new FakeBridge({ helloThrows: new BridgeUnavailable('token_mismatch', 'The mod refused the token from connection.json.') });
    h = await connect({ bridge: fake });
    const result = await h.client.callTool({ name: 'get_status', arguments: {} });
    expect(textOf(result)).toBe(
      'The mod refused the token from connection.json. Restart the game so the mod rewrites connection.json, or fix BTD6_MCP_TOKEN.',
    );
  });

  it('tells Claude to re-check the game when a ticket dies with the mod', async () => {
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    fake.expect(
      { endpoint: 'run', body: { plan: 'start_match' }, reply: onScreen('loading', { pending: { ticket: 't1' } }) },
      { endpoint: 'await', body: { ticket: 't1' }, reply: onScreen('title', { error: error('cancelled', 'The mod restarted.', { reason: 'mod_restarted' }) }) },
    );
    const result = await h.client.callTool({ name: 'start_match', arguments: { map: 'Monkey Meadow', difficulty: 'Easy' } });
    expect(textOf(result)).toBe('The mod restarted. The mod restarted; call get_status.');
  });
});

describe('the ticket loop', () => {
  it('forwards every progress update while polling with await', async () => {
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    fake.expect(
      { endpoint: 'run', body: { plan: 'await', args: { until: 'match_end', timeoutSec: 300 } }, reply: inMatch({ phase: 'round_running', pending: { ticket: 'w1', progress: { round: 7, livesLost: 0 } } }) },
      { endpoint: 'await', body: { ticket: 'w1' }, reply: inMatch({ phase: 'round_running', pending: { ticket: 'w1', progress: { round: 8, livesLost: 1 } }, board: { round: 8 } }) },
      { endpoint: 'await', body: { ticket: 'w1' }, reply: inMatch({ phase: 'round_running', pending: { ticket: 'w1' }, board: { round: 9 } }) },
      { endpoint: 'await', body: { ticket: 'w1' }, reply: inMatch({ result: { round: 9, ended: 'defeat', livesLost: 1 }, board: { round: 9, lives: 0 } }) },
    );
    const messages: string[] = [];
    const result = await h.client.callTool({ name: 'wait_for', arguments: { until: 'match_end' } }, { onprogress: (p) => messages.push(p.message ?? '') });
    expect(messages).toEqual(['Round 7 running, 0 lives lost', 'Round 8 running, 1 life lost']);
    expect(textOf(result)).toMatch(/^Defeat on Round 9\./);
  });

  it('cancels the ticket on the bridge when the MCP client cancels the call', async () => {
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    const abort = new AbortController();
    let release!: () => void;
    const cancelReached = new Promise<void>((resolve) => (release = resolve));
    fake.expect(
      { endpoint: 'run', body: { plan: 'play_round' }, reply: inMatch({ phase: 'round_running', pending: { ticket: 't9', progress: { round: 6, livesLost: 0 } } }) },
      {
        endpoint: 'await',
        body: { ticket: 't9' },
        reply: () => {
          // The client gives up while this long-poll is in flight.
          abort.abort();
          return cancelReached.then(() => inMatch({ error: error('cancelled', 'Cancelled.', { reason: 'client' }) }));
        },
      },
      {
        endpoint: 'cancel',
        body: { ticket: 't9' },
        reply: () => {
          release();
          return inMatch({ error: error('cancelled', 'Cancelled.', { reason: 'client' }) });
        },
      },
    );
    const call = h.client.callTool({ name: 'play_round', arguments: {} }, { signal: abort.signal });
    await expect(call).rejects.toThrow();
    await cancelReached;
    expect(fake.calls.filter((c) => c.endpoint === 'cancel')).toEqual([{ endpoint: 'cancel', body: { ticket: 't9' } }]);
  });

  it('stops waiting past timeoutSec, cancels the ticket and reports wait_timeout with the board', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    fake.expect(
      { endpoint: 'run', body: { plan: 'play_round', args: { timeoutSec: 30 } }, reply: inMatch({ phase: 'round_running', pending: { ticket: 't5' } }) },
      {
        endpoint: 'await',
        body: { ticket: 't5' },
        reply: () => {
          vi.setSystemTime(Date.now() + 40_000);
          return inMatch({ phase: 'round_running', pending: { ticket: 't5' }, board: { lives: 1, cash: 700 } });
        },
      },
      { endpoint: 'cancel', body: { ticket: 't5' }, reply: inMatch({ error: error('cancelled', 'Cancelled.', { reason: 'client' }) }) },
    );
    const result = await h.client.callTool({ name: 'play_round', arguments: { timeoutSec: 30 } });
    expect(result.isError).toBe(true);
    expect(textOf(result)).toBe(
      'Still running after 30 s; stopped waiting. Board: round 6, lives 1, cash 700. Nothing was undone; call wait_for to keep waiting.',
    );
  });
});

describe('retries', () => {
  it('retries busy until the exclusive lane frees', async () => {
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    fake.expect(
      { endpoint: 'run', body: { plan: 'sell_tower' }, reply: inMatch({ error: error('busy', 'An Action is running.', { ticket: 't2', plan: 'upgrade_tower', retryAfterMs: 20 }, true) }) },
      { endpoint: 'run', body: { plan: 'sell_tower' }, reply: inMatch({ error: error('not_settled', 'Settling.', { retryAfterMs: 20 }, true) }) },
      { endpoint: 'run', body: { plan: 'sell_tower', args: { tower: 7 } }, reply: inMatch({ result: { refund: 178 }, board: { cash: 828 } }) },
    );
    const result = await h.client.callTool({ name: 'sell_tower', arguments: { tower: 7 } });
    expect(result.isError).toBeFalsy();
    expect(fake.calls.filter((c) => c.endpoint === 'run')).toHaveLength(3);
  });

  it('gives up after 5 s and reports busy with the next step', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    const busy = () => {
      vi.setSystemTime(Date.now() + 2_000);
      return inMatch({ error: error('busy', 'An Action is running.', { ticket: 't2', plan: 'upgrade_tower', retryAfterMs: 10 }, true) });
    };
    fake.expect(
      { endpoint: 'run', body: { plan: 'sell_tower' }, reply: busy },
      { endpoint: 'run', body: { plan: 'sell_tower' }, reply: busy },
      { endpoint: 'run', body: { plan: 'sell_tower' }, reply: busy },
    );
    const result = await h.client.callTool({ name: 'sell_tower', arguments: { tower: 7 } });
    expect(result.isError).toBe(true);
    expect(textOf(result)).toBe(
      'An Action is running. Board: round 6, lives 1, cash 650. Another Action is still running; wait for it (wait_for) and retry.',
    );
  });
});

const cassettes = join(dirname(fileURLToPath(import.meta.url)), '..', '..', 'protocol', 'cassettes');
const awaitArgs = (bridge: FakeBridge) => bridge.calls.filter((c) => c.endpoint === 'run' && c.body.plan === 'await').map((c) => c.body.args);

describe('waits see what happened before them (Journal sinceSeq)', () => {
  it('start_round then wait_for finds the Round that ended before the wait registered (edge-waits cassette)', async () => {
    // The recorded start_round reply already carries seq 4, the RoundEnded's own seq: a wait from 4 would hang.
    fake = FakeBridge.fromCassette(join(cassettes, 'edge-waits.jsonl'));
    h = await connect({ bridge: fake });
    await h.client.callTool({ name: 'play_round', arguments: {} });
    await h.client.callTool({ name: 'start_round', arguments: {} });
    const waited = await h.client.callTool({ name: 'wait_for', arguments: { until: 'round_end' } });
    expect(waited.isError).toBeFalsy();
    await h.client.callTool({ name: 'play_round', arguments: {} });
    await h.client.callTool({ name: 'wait_for', arguments: { until: 'match_end' } });
    await h.client.callTool({ name: 'enter_freeplay', arguments: {} });
    // The second wait looks past the victory play_round already reported.
    expect(awaitArgs(fake)).toEqual([
      { until: 'round_end', timeoutSec: 300, sinceSeq: 2 },
      { until: 'match_end', timeoutSec: 300, sinceSeq: 7 },
    ]);
  });

  it('waits from the seq seen before the Action, then from the event the last wait consumed', async () => {
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    fake.expect(
      { endpoint: 'observe', reply: inMatch({ seq: 10 }) },
      { endpoint: 'run', body: { plan: 'start_round' }, reply: inMatch({ phase: 'round_running', seq: 12, result: { round: 7, started: true } }) },
      { endpoint: 'observe', reply: inMatch({ seq: 13 }) },
      { endpoint: 'run', body: { plan: 'await', args: { until: 'round_end', sinceSeq: 10 } }, reply: inMatch({ seq: 14, result: { ended: 'round_end', round: 7, seq: 11 } }) },
      { endpoint: 'run', body: { plan: 'await', args: { until: 'round', round: 9, sinceSeq: 11 } }, reply: inMatch({ seq: 20, result: { ended: 'round', round: 9, seq: 19 } }) },
    );
    await h.client.callTool({ name: 'get_match', arguments: {} });
    await h.client.callTool({ name: 'start_round', arguments: {} });
    await h.client.callTool({ name: 'get_match', arguments: {} });
    expect((await h.client.callTool({ name: 'wait_for', arguments: { until: 'round_end' } })).isError).toBeFalsy();
    expect((await h.client.callTool({ name: 'wait_for', arguments: { until: 'round', round: 9 } })).isError).toBeFalsy();
  });

  it("does not carry one Match's seq into another", async () => {
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    fake.expect(
      { endpoint: 'observe', reply: inMatch({ seq: 50, matchId: 'm-1' }) },
      { endpoint: 'run', body: { plan: 'restart' }, reply: inMatch({ seq: 3, matchId: 'm-2' }) },
      { endpoint: 'run', body: { plan: 'await', args: { until: 'round_end', sinceSeq: 3 } }, reply: inMatch({ seq: 5, matchId: 'm-2', result: { ended: 'round_end', round: 1, seq: 4 } }) },
    );
    await h.client.callTool({ name: 'get_match', arguments: {} });
    await h.client.callTool({ name: 'restart_match', arguments: {} });
    await h.client.callTool({ name: 'wait_for', arguments: { until: 'round_end' } });
  });
});

describe('purchase args on the wire', () => {
  it.each(['tower_type', 'insta_monkey'])('forwards item.kind %s unchanged, without confirm or quoteId', async (kind) => {
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    const item = { kind, id: 'Wizard Monkey', quantity: 1 };
    fake.expect({ endpoint: 'run', body: { plan: 'purchase', confirm: false }, reply: onScreen('main_menu', { error: error('confirmation_required', 'Costs 1000.', { quote: { quoteId: 'q1' } }) }) });
    await h.client.callTool({ name: 'purchase', arguments: { item, confirm: false } });
    expect(fake.calls.find((c) => c.endpoint === 'run')?.body.args).toEqual({ item });
  });

  it('refuses a quantity above 1 before calling the mod', async () => {
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    const result = await h.client.callTool({ name: 'purchase', arguments: { item: { kind: 'power', id: 'Cash Drop', quantity: 3 }, confirm: false } });
    expect(result.isError).toBe(true);
    expect(fake.calls.filter((c) => c.endpoint === 'run')).toEqual([]);
  });
});

describe('Ability Targets over the recorded bridge (edge-ability-targets cassette)', () => {
  it('get_tower names the valid Towers, use_ability refuses no target, a banned one, then Overclocks the Druid', async () => {
    fake = FakeBridge.fromCassette(join(cassettes, 'edge-ability-targets.jsonl'));
    h = await connect({ bridge: fake });
    const tower = await h.client.callTool({ name: 'get_tower', arguments: { tower: 1 } });
    expect(textOf(tower)).toContain('Overclock ready (needs a Tower: pass onTower, one of #1, #2, #4)');
    const none = await h.client.callTool({ name: 'use_ability', arguments: { tower: 1 } });
    expect(none.isError).toBe(true);
    expect(textOf(none)).toContain('Nothing reached the game (other): Overclock needs a Tower: pass onTower (valid: #1, #2, #4).');
    const banned = await h.client.callTool({ name: 'use_ability', arguments: { tower: 1, onTower: 3 } });
    expect(textOf(banned)).toContain('The game refused (invalid_target): The game refused Overclock on Tower #3.');
    const hit = await h.client.callTool({ name: 'use_ability', arguments: { tower: 1, onTower: 2 } });
    expect(hit.isError).toBeFalsy();
    expect(textOf(hit)).toContain('Used Overclock of Engineer Monkey #1 on Druid #2.');
    const after = await h.client.callTool({ name: 'get_tower', arguments: { tower: 1 } });
    expect(textOf(after)).toMatch(/Overclock in [\d.]+ s/);
    const darkshift = await h.client.callTool({ name: 'use_ability', arguments: { tower: 4, at: { x: 0, y: -100 } } });
    expect(darkshift.isError).toBe(true);
    expect(textOf(darkshift)).toContain('use_ability cannot use Darkshift yet (RepositionTowerInput)');
    expect(textOf(darkshift)).toContain('nothing was pressed');
  });
});

describe('Ability Target kinds over the recorded bridge (edge-ability-target-kinds cassette)', () => {
  it('says what each Ability takes, refuses bad targets with the reason, and reports what the game read back', async () => {
    fake = FakeBridge.fromCassette(join(cassettes, 'edge-ability-target-kinds.jsonl'));
    h = await connect({ bridge: fake });
    const heli = textOf(await h.client.callTool({ name: 'get_tower', arguments: { tower: 3 } }));
    expect(heli).toContain('Redeploy ready (needs a Tower then a position: pass onTower, one of #1, #4, #7, and at)');
    expect(heli).toContain('Door Gunner ready (needs a Tower: pass onTower, one of #1, #4, #7)');

    const track = await h.client.callTool({ name: 'use_ability', arguments: { tower: 1, at: { x: 0, y: 0 } } });
    expect(track.isError).toBe(true);
    expect(textOf(track)).toContain('The game refused (invalid_target): The game refused Darkshift at (0, 0).');
    expect(textOf(track)).toContain('Pick a valid target; get_tower with tower 1 lists them.');

    const shift = await h.client.callTool({ name: 'use_ability', arguments: { tower: 1, at: { x: 30, y: 50 } } });
    expect(shift.isError).toBeFalsy();
    expect(textOf(shift)).toContain('Used Darkshift of Super Monkey #1 at (30, 50).');

    const half = await h.client.callTool({ name: 'use_ability', arguments: { tower: 3, ability: 'Redeploy', onTower: 4 } });
    expect(textOf(half)).toContain('Nothing reached the game (other): Redeploy needs a Tower then a position: pass onTower (the Tower to move, one of #1, #4, #7) and at (where to put it).');

    const carry = await h.client.callTool({ name: 'use_ability', arguments: { tower: 3, ability: 'Redeploy', onTower: 4, at: { x: 20, y: -60 } } });
    expect(carry.isError).toBeFalsy();
    expect(textOf(carry)).toContain('Used Redeploy of Heli Pilot #3 on Dart Monkey #4, to (20, -60).');

    const self = await h.client.callTool({ name: 'use_ability', arguments: { tower: 3, ability: 'Door Gunner', onTower: 3 } });
    expect(textOf(self)).toContain('The game refused Door Gunner on Tower #3.');
    expect(textOf(self)).toContain('Pick a valid target (#1, #4, #7)');

    const ambush = await h.client.callTool({ name: 'use_ability', arguments: { tower: 7, ability: 'Ambush Tech' } });
    expect(ambush.isError).toBe(true);
    expect(textOf(ambush)).toContain("use_ability cannot use Ambush Tech (AmbushTechInput): Ambush Tech's area is opened by the Tech Bot's own tower-menu button");

    const overclock = await h.client.callTool({ name: 'use_ability', arguments: { tower: 7, ability: 'Overclock', onTower: 7 } });
    expect(overclock.isError).toBeFalsy();
    expect(textOf(overclock)).toContain('Used Overclock of Engineer Monkey #7 on itself.');
  });
});

