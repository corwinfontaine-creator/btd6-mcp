/**
 * Runner behaviour through the MCP client (seam 3): capability checks, the
 * ticket loop's deadline, MCP cancel → bridge cancel, busy/not_settled
 * retries, and an unreachable mod.
 */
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
