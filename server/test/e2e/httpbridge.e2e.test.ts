/**
 * HttpBridge ↔ mod (design §5, seam 4), against a real Btd6Mcp.FakeHost process: real Core,
 * real Endpoint and real sockets on the mod side, the production HttpBridge on this side.
 *
 * 1. Connection discovery from a temp game dir, the token, the re-read after a 401,
 *    protocol_mismatch, and mod_not_running once the host is gone.
 * 2. Every protocol scenario replayed through HttpBridge, each reply compared with the cassette
 *    the C# Endpoint suite recorded (the frame clock steps on demand, so replies are identical).
 * 3. Design examples (a)-(c) end to end: MCP client → server → HttpBridge → HTTP → Core → FakeWorld.
 *
 * Run with `pnpm test:e2e` after `dotnet build mod/src/Btd6Mcp.FakeHost -c Release`.
 */
import { readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { Client, InMemoryTransport } from '@modelcontextprotocol/client';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { BridgeUnavailable } from '../../src/bridge/Bridge.js';
import { HttpBridge } from '../../src/bridge/HttpBridge.js';
import { PROTOCOL_VERSION } from '../../src/protocol/types.js';
import { createServer } from '../../src/server.js';
import { isEndpoint, readCassette, statusError, type CassetteLine } from '../support/FakeBridge.js';
import { textOf } from '../support/harness.js';
import { cassettesDir, scenariosDir, startFakeHost, type FakeHost } from './fakehost.js';

let host: FakeHost;
beforeAll(async () => {
  host = await startFakeHost();
}, 60_000);
afterAll(async () => {
  await host?.stop();
});

const bridgeFor = (gameDir: string, fetchFn?: typeof fetch) =>
  new HttpBridge({ env: { BTD6_GAME_DIR: gameDir }, steamRoots: [], ...(fetchFn ? { fetch: fetchFn } : {}) });

async function unavailable(promise: Promise<unknown>): Promise<BridgeUnavailable> {
  try {
    await promise;
  } catch (error) {
    if (error instanceof BridgeUnavailable) return error;
    throw error;
  }
  throw new Error('answered; expected BridgeUnavailable');
}

interface Scenario {
  name: string;
  tags?: string[];
  world: unknown;
  steps: Array<Record<string, unknown>>;
}
const scenario = (name: string) => JSON.parse(readFileSync(join(scenariosDir, `${name}.json`), 'utf8')) as Scenario;

describe('HttpBridge against FakeHost: connection', () => {
  it('finds connection.json in <game>/UserData/btd6-mcp and says hello', async () => {
    const hello = await bridgeFor(host.gameDir).hello();
    expect(hello.protocol).toBe(PROTOCOL_VERSION);
    expect(hello.session).toBe('s-test');
    expect(hello.plans.map((p) => p.name)).toContain('play_round');
    expect(hello.lenses).toContain('screen');
  });

  it('observes the screen in an envelope with seq', async () => {
    const envelope = await bridgeFor(host.gameDir).observe(['screen']);
    expect(envelope.ok).toBe(true);
    expect(envelope.screen.id).toBeTruthy();
    expect(typeof envelope.seq).toBe('number');
  });

  it('prefers BTD6_MCP_TOKEN/BTD6_MCP_PORT, and is token_mismatch when that token stays wrong', async () => {
    const bridge = new HttpBridge({ env: { BTD6_MCP_TOKEN: 'wrong', BTD6_MCP_PORT: String(host.port), BTD6_GAME_DIR: host.gameDir }, steamRoots: [] });
    expect((await unavailable(bridge.hello())).code).toBe('token_mismatch');
  });

  it('re-reads connection.json once after a 401 and succeeds with the new token', async () => {
    const { port, token } = host.connection();
    const { mkdtempSync, mkdirSync } = await import('node:fs');
    const { tmpdir } = await import('node:os');
    const dir = mkdtempSync(join(tmpdir(), 'b6g-'));
    mkdirSync(join(dir, 'UserData', 'btd6-mcp'), { recursive: true });
    const file = join(dir, 'UserData', 'btd6-mcp', 'connection.json');
    writeFileSync(file, JSON.stringify({ port, token: 'stale' }));
    let rewrote = false;
    const fetchFn: typeof fetch = async (input, init) => {
      const response = await fetch(input, init);
      if (response.status === 401 && !rewrote) {
        rewrote = true;
        writeFileSync(file, JSON.stringify({ port, token }));
      }
      return response;
    };
    const hello = await bridgeFor(dir, fetchFn).hello();
    expect(rewrote).toBe(true);
    expect(hello.protocol).toBe(PROTOCOL_VERSION);
  });

  it('is protocol_mismatch when the header names another major version', async () => {
    const fetchFn: typeof fetch = (input, init) =>
      fetch(input, { ...init, headers: { ...(init?.headers as Record<string, string>), 'X-Btd6Mcp-Protocol': '9.0' } });
    expect((await unavailable(bridgeFor(host.gameDir, fetchFn).hello())).code).toBe('protocol_mismatch');
  });

  it('is mod_not_running once the host has stopped', async () => {
    const other = await startFakeHost();
    const bridge = bridgeFor(other.gameDir);
    expect((await bridge.hello()).protocol).toBe(PROTOCOL_VERSION);
    await other.stop();
    expect((await unavailable(bridge.observe(['screen']))).code).toBe('mod_not_running');
  }, 60_000);
});

/** Calls one recorded line through HttpBridge and returns the raw reply HttpBridge received. */
async function replay(bridge: HttpBridge, raw: { last?: unknown }, line: CassetteLine): Promise<unknown> {
  const r = line.request;
  switch (line.endpoint) {
    case 'hello':
      return bridge.hello().then(() => raw.last);
    case 'observe':
      return bridge.observe(r.lenses as never, r.args as never).then(() => raw.last);
    case 'run': {
      const { plan, args, ...options } = r;
      return bridge.run(plan as string, (args ?? {}) as Record<string, unknown>, options as never).then(() => raw.last);
    }
    case 'await':
      return bridge.await(r.ticket as string, (r.waitMs as number) ?? 0).then(() => raw.last);
    default:
      return bridge.cancel(r.ticket as string).then(() => raw.last);
  }
}

const scenarioNames = readdirSync(scenariosDir)
  .filter((f) => f.endsWith('.json'))
  .map((f) => f.replace(/\.json$/, ''))
  .sort();

describe('every scenario through HttpBridge matches its recorded cassette', () => {
  it.each(scenarioNames)('%s', async (name) => {
    const s = scenario(name);
    await host.admin('reset', { world: s.world });
    const lines = readCassette(join(cassettesDir, `${name}.jsonl`));
    const raw: { last?: unknown } = {};
    const fetchFn: typeof fetch = async (input, init) => {
      const response = await fetch(input, init);
      const text = await response.clone().text();
      try {
        raw.last = JSON.parse(text);
      } catch {
        raw.last = text;
      }
      return response;
    };
    const bridge = bridgeFor(host.gameDir, fetchFn);
    let next = 0;
    let replayed = 0;
    for (const step of s.steps) {
      if (step.world) {
        await host.admin('world', step.world);
        continue;
      }
      if (typeof step.frames === 'number') {
        await host.admin('frames', { n: step.frames });
        continue;
      }
      const line = lines[next++]!;
      // Lines HttpBridge cannot produce (another auth, header or path) are the C# suite's to cover.
      if (line.auth !== 'valid' || line.protocolHeader !== PROTOCOL_VERSION || line.path) continue;
      if (!isEndpoint(line.endpoint) && line.endpoint !== 'hello') continue;
      const where = `${name} step ${line.step}`;
      if (line.status === 200) {
        expect(await replay(bridge, raw, line), where).toEqual(line.response);
      } else {
        const error = await unavailable(replay(bridge, raw, line));
        expect(error.code, where).toBe(statusError(line.status, line.response).code);
      }
      replayed++;
    }
    expect(next, `${name}: every cassette line was reached`).toBe(lines.length);
    expect(replayed).toBeGreaterThan(0);
  });
});

async function mcpOver(gameDir: string) {
  const server = createServer({ bridge: bridgeFor(gameDir), settings: { confirmPurchases: false, debug: false } });
  const [clientSide, serverSide] = InMemoryTransport.createLinkedPair();
  await server.connect(serverSide);
  const client = new Client({ name: 'e2e', version: '0.0.0' });
  await client.connect(clientSide);
  return {
    client,
    async close() {
      await client.close();
      await server.close();
    },
  };
}

describe('design examples end to end over HTTP', () => {
  it('(a) CHIMPS, a Dart Monkey to 0-0-2, one Round', async () => {
    await host.admin('reset', { world: scenario('a-chimps-dart-to-002-one-round').world });
    const h = await mcpOver(host.gameDir);
    try {
      const started = await h.client.callTool({ name: 'start_match', arguments: { map: 'Monkey Meadow', difficulty: 'Hard', mode: 'CHIMPS' } });
      expect(textOf(started)).toBe('Match m-0001: Monkey Meadow, Hard, CHIMPS. Round 6 of 100 next. Cash 650, Lives 1. No Towers.');
      const placed = await h.client.callTool({ name: 'place_tower', arguments: { towerType: 'dart', at: { x: -40, y: 20 } } });
      expect(textOf(placed)).toBe('Placed Dart Monkey #1 at (-40, 20) for 255. Cash 395. Next: top 140, mid 115, bottom 85.');
      const upgraded = await h.client.callTool({ name: 'upgrade_tower', arguments: { tower: 1, to: '0-0-2' } });
      expect(textOf(upgraded)).toBe('Upgraded Dart Monkey #1 to 0-0-2 for 315. Cash 80. Next: top 140, mid 115, bottom 520.');
      const round = await h.client.callTool({ name: 'play_round', arguments: {} });
      expect(textOf(round)).toBe('Round 6 done. Lives 1 (lost 0). Cash 80 → 312. Round 7 next. Affordable: #1 top 140, mid 115.');
    } finally {
      await h.close();
    }
  });

  it('(b) buy a Monkey Knowledge item in two phases', async () => {
    await host.admin('reset', { world: scenario('b-buy-monkey-knowledge').world });
    const h = await mcpOver(host.gameDir);
    const item = { kind: 'monkey_knowledge', id: 'More Cash' };
    try {
      const first = await h.client.callTool({ name: 'purchase', arguments: { item, confirm: false } });
      expect(first.isError).toBeFalsy();
      expect(textOf(first)).toBe(
        "Monkey Knowledge 'More Cash' costs 1 Knowledge Point (you have 4, after: 3). Nothing bought. Call purchase again with confirm: true, quoteId: q1 within 120 s.",
      );
      // Phase 1 bought nothing.
      const before = await h.client.callTool({ name: 'get_profile', arguments: {} });
      expect(before.structuredContent).toMatchObject({ ok: true, data: { profile: { knowledgePoints: 4, ownedKnowledge: [] } } });
      const second = await h.client.callTool({ name: 'purchase', arguments: { item, confirm: true, quoteId: 'q1' } });
      expect(textOf(second)).toBe("Bought Monkey Knowledge 'More Cash' for 1 Knowledge Point. Balance 4 → 3.");
      const profile = await h.client.callTool({ name: 'get_profile', arguments: {} });
      expect(profile.structuredContent).toMatchObject({ ok: true, data: { profile: { knowledgePoints: 3, ownedKnowledge: ['MoreCash'] } } });
    } finally {
      await h.close();
    }
  });

  it('(c) an Action attempted in a race reaches nothing in the game', async () => {
    await host.admin('reset', { world: scenario('c-race-refuses-actions').world });
    const h = await mcpOver(host.gameDir);
    try {
      const status = await h.client.callTool({ name: 'get_status', arguments: {} });
      // FakeWorld degrades what GameWorld always degrades (the hero skin buttons, not pinned live; the
      // Ability Targets built but not run live, and those use_ability cannot drive), so get_status names them.
      const said = textOf(status);
      expect(said).toMatch(/^In a Match: race 'Bloon Sprint'\. Actions are NOT allowed \(Flaggable Mode\)\. Reads work\. Degraded: /);
      // The reasons are Core's own (AbilityTargets.OtherUnmapped, AbilityInputs.Unproven): only their names and gist are checked here.
      expect(said).toMatch(/prim\.PressButton\.hero_skin \([^)]*not pinned/);
      expect(said).toMatch(/prim\.PrimeAbility\.other \(Ability Targets use_ability cannot drive .*\)/);
      // One capability per input class: OverclockInput, RepositionTowerInput and RedeployInput have run live.
      for (const cap of ['BloodSacrificeInput', 'TechBotInput', 'TechBotUnlinkInput', 'DoorGunnerInput', 'SelectPointInput', 'DeployInput', 'SubTowerDeployInput'])
        expect(said).toMatch(new RegExp(`prim\\.PrimeAbility\\.${cap} \\([^)]*\\(${cap}\\)[^)]* built but has not run live; research 09, live checks\\)`));
      for (const cap of ['OverclockInput', 'RepositionTowerInput', 'RedeployInput']) expect(said).not.toMatch(new RegExp(`prim\\.PrimeAbility\\.${cap} \\(`));
      const refused = await h.client.callTool({ name: 'place_tower', arguments: { towerType: 'Ninja Monkey', at: { x: 10, y: -30 } } });
      expect(refused.isError).toBe(true);
      expect(textOf(refused)).toBe(
        'Refused: this is a race, a Flaggable Mode. Ninja Kiwi flags accounts that use a modded client here, so btd6-mcp only reads. Board: round 14, lives 87, cash 2,310. get_match and screenshot still work.',
      );
      expect(await host.admin('actuated', {})).toMatchObject({ actuated: [] });
      const shot = await h.client.callTool({ name: 'screenshot', arguments: {} });
      expect(shot.isError).toBeFalsy();
      expect((shot.content as Array<{ type: string }>).map((c) => c.type)).toContain('image');
    } finally {
      await h.close();
    }
  });
});
