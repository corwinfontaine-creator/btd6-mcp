/**
 * HttpBridge ↔ mod (seam 4).
 *
 * The first block needs no host: it checks connection discovery and
 * precedence through the error HttpBridge raises when nothing answers (the
 * port in the message says which source won). Ports 1-5 on loopback are
 * assumed closed.
 *
 * The tests against Btd6Mcp.FakeHost live in test/e2e (pnpm test:e2e).
 */
import { mkdirSync, mkdtempSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { BridgeUnavailable } from '../src/bridge/Bridge.js';
import { HELLO_MAX_AGE_MS, HttpBridge } from '../src/bridge/HttpBridge.js';
import { DEFAULT_HELLO } from './support/FakeBridge.js';
import { error, inMatch } from './support/envelopes.js';

function gameDir(connection?: { port: number; token: string }): string {
  const dir = mkdtempSync(join(tmpdir(), 'b6g-'));
  if (connection) {
    mkdirSync(join(dir, 'UserData', 'btd6-mcp'), { recursive: true });
    writeFileSync(join(dir, 'UserData', 'btd6-mcp', 'connection.json'), JSON.stringify(connection));
  }
  return dir;
}

/** A fake Steam install whose libraryfolders.vdf lists one extra library holding BloonsTD6. */
function steamRoot(connection: { port: number; token: string }): string {
  const root = mkdtempSync(join(tmpdir(), 'b6s-'));
  const library = mkdtempSync(join(tmpdir(), 'b6l-'));
  const game = join(library, 'steamapps', 'common', 'BloonsTD6', 'UserData', 'btd6-mcp');
  mkdirSync(game, { recursive: true });
  writeFileSync(join(game, 'connection.json'), JSON.stringify(connection));
  mkdirSync(join(root, 'steamapps'), { recursive: true });
  const escaped = library.replace(/\\/g, '\\\\');
  writeFileSync(
    join(root, 'steamapps', 'libraryfolders.vdf'),
    `"libraryfolders"\n{\n\t"0"\n\t{\n\t\t"path"\t\t"${root.replace(/\\/g, '\\\\')}"\n\t}\n\t"1"\n\t{\n\t\t"path"\t\t"${escaped}"\n\t\t"apps"\n\t\t{\n\t\t\t"960090"\t\t"1"\n\t\t}\n\t}\n}\n`,
  );
  return root;
}

async function unavailable(bridge: HttpBridge): Promise<BridgeUnavailable> {
  try {
    await bridge.hello();
  } catch (error) {
    if (error instanceof BridgeUnavailable) return error;
    throw error;
  }
  throw new Error('hello() answered; expected BridgeUnavailable');
}

describe('HttpBridge connection discovery (no host)', () => {
  it('is mod_not_running when no connection.json exists anywhere', async () => {
    const error = await unavailable(new HttpBridge({ env: { BTD6_GAME_DIR: gameDir() }, steamRoots: [] }));
    expect(error.code).toBe('mod_not_running');
    expect(error.message).toMatch(/No connection\.json found/);
  });

  it('is mod_not_running when connection.json names a port nobody listens on', async () => {
    const error = await unavailable(new HttpBridge({ env: { BTD6_GAME_DIR: gameDir({ port: 2, token: 't' }) }, steamRoots: [] }));
    expect(error.code).toBe('mod_not_running');
    expect(error.message).toBe('The mod is not answering on port 2.');
  });

  it('prefers BTD6_MCP_TOKEN/BTD6_MCP_PORT over every connection.json', async () => {
    const env = { BTD6_MCP_TOKEN: 'from-env', BTD6_MCP_PORT: '3', BTD6_GAME_DIR: gameDir({ port: 2, token: 't' }) };
    const error = await unavailable(new HttpBridge({ env, steamRoots: [steamRoot({ port: 4, token: 't' })] }));
    expect(error.message).toBe('The mod is not answering on port 3.');
  });

  it('prefers BTD6_GAME_DIR over the Steam libraries', async () => {
    const env = { BTD6_GAME_DIR: gameDir({ port: 2, token: 't' }) };
    const error = await unavailable(new HttpBridge({ env, steamRoots: [steamRoot({ port: 4, token: 't' })] }));
    expect(error.message).toBe('The mod is not answering on port 2.');
  });

  it("finds BloonsTD6 in a library listed in Steam's libraryfolders.vdf", async () => {
    const error = await unavailable(new HttpBridge({ env: { BTD6_GAME_DIR: gameDir() }, steamRoots: [steamRoot({ port: 4, token: 't' })] }));
    expect(error.message).toBe('The mod is not answering on port 4.');
  });

  it('re-reads connection.json on the next connect after a failure', async () => {
    const dir = gameDir({ port: 2, token: 't' });
    const bridge = new HttpBridge({ env: { BTD6_GAME_DIR: dir }, steamRoots: [] });
    expect((await unavailable(bridge)).message).toBe('The mod is not answering on port 2.');
    writeFileSync(join(dir, 'UserData', 'btd6-mcp', 'connection.json'), JSON.stringify({ port: 5, token: 't' }));
    expect((await unavailable(bridge)).message).toBe('The mod is not answering on port 5.');
  });
});

/**
 * A scripted mod behind HttpBridge's fetch: each hello answers the current session and Plans,
 * and `next` queues replies (a status or a body) for the other endpoints.
 */
function scriptedMod() {
  const mod = {
    session: 'boot-1',
    plans: [{ name: 'play_round', kind: 'action' }] as Array<{ name: string; kind: string }>,
    hellos: 0,
    next: [] as Array<number | unknown>,
    fetch: (async (url: string | URL | Request) => {
      if (String(url).endsWith('/v1/hello')) {
        mod.hellos += 1;
        return new Response(JSON.stringify({ ...DEFAULT_HELLO, session: mod.session, plans: mod.plans }), { status: 200 });
      }
      const reply = mod.next.shift();
      if (typeof reply === 'number') return new Response('{"code":"unauthorized"}', { status: reply });
      return new Response(JSON.stringify(reply), { status: 200 });
    }) as typeof fetch,
  };
  return mod;
}

function bridgeOn(mod: ReturnType<typeof scriptedMod>): HttpBridge {
  return new HttpBridge({ env: { BTD6_MCP_TOKEN: 't', BTD6_MCP_PORT: '1' }, steamRoots: [], fetch: mod.fetch });
}

describe('HttpBridge hello cache (design §1.2, §2.6: dropped when hello.session changes)', () => {
  afterEach(() => vi.useRealTimers());

  it('answers from the cache within the max age', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    const mod = scriptedMod();
    const bridge = bridgeOn(mod);
    await bridge.hello();
    vi.setSystemTime(Date.now() + HELLO_MAX_AGE_MS - 1);
    await bridge.hello();
    expect(mod.hellos).toBe(1);
  });

  it('re-asks after 30 s and drops the old Plans and capabilities when the session changed', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    const mod = scriptedMod();
    const bridge = bridgeOn(mod);
    expect((await bridge.hello()).plans.map((p) => p.name)).toEqual(['play_round']);
    mod.session = 'boot-2';
    mod.plans = [{ name: 'play_round', kind: 'action' }, { name: 'use_power', kind: 'action' }];
    vi.setSystemTime(Date.now() + 30_000);
    const fresh = await bridge.hello();
    expect(fresh.session).toBe('boot-2');
    expect(fresh.plans.map((p) => p.name)).toEqual(['play_round', 'use_power']);
    expect(mod.hellos).toBe(2);
  });

  it('re-asks after an envelope says the mod restarted', async () => {
    const mod = scriptedMod();
    const bridge = bridgeOn(mod);
    await bridge.hello();
    mod.session = 'boot-2';
    mod.next.push(inMatch({ error: error('cancelled', 'The mod restarted.', { reason: 'mod_restarted' }) }));
    await bridge.await('t1', 0);
    expect((await bridge.hello()).session).toBe('boot-2');
  });

  it('re-asks after a 401, even when the re-read token is the same', async () => {
    const mod = scriptedMod();
    const bridge = bridgeOn(mod);
    await bridge.hello();
    mod.session = 'boot-2';
    mod.next.push(401, inMatch());
    await bridge.observe(['screen']);
    expect((await bridge.hello()).session).toBe('boot-2');
  });
});

// The tests against a running host (token, 401 re-read, protocol_mismatch, every scenario,
// examples (a)-(c)) are in test/e2e/httpbridge.e2e.test.ts: `pnpm test:e2e`.
