/**
 * HttpBridge ↔ mod (seam 4).
 *
 * The first block needs no host: it checks connection discovery and
 * precedence through the error HttpBridge raises when nothing answers (the
 * port in the message says which source won). Ports 1-5 on loopback are
 * assumed closed.
 *
 * The second block runs only when FAKEHOST_URL is set (the CI job starts
 * Btd6Mcp.FakeHost). FAKEHOST_GAME_DIR must be the game dir the host wrote
 * UserData/btd6-mcp/connection.json into.
 */
import { mkdirSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';
import { BridgeUnavailable } from '../src/bridge/Bridge.js';
import { HttpBridge } from '../src/bridge/HttpBridge.js';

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

const FAKEHOST_URL = process.env.FAKEHOST_URL;
const FAKEHOST_GAME_DIR = process.env.FAKEHOST_GAME_DIR;

describe.skipIf(!FAKEHOST_URL || !FAKEHOST_GAME_DIR)('HttpBridge against Btd6Mcp.FakeHost', () => {
  const env = () => ({ BTD6_GAME_DIR: FAKEHOST_GAME_DIR! });
  const real = () => JSON.parse(readFileSync(join(FAKEHOST_GAME_DIR!, 'UserData', 'btd6-mcp', 'connection.json'), 'utf8')) as { port: number; token: string };

  it('says hello with protocol 1.x, plans, lenses and a session', async () => {
    const hello = await new HttpBridge({ env: env(), steamRoots: [] }).hello();
    expect(hello.protocol).toMatch(/^1\./);
    expect(hello.session).toBeTruthy();
    expect(hello.plans.length).toBeGreaterThan(0);
    expect(hello.lenses).toContain('screen');
  });

  it('observes the screen in an envelope', async () => {
    const envelope = await new HttpBridge({ env: env(), steamRoots: [] }).observe(['screen']);
    expect(envelope.screen.id).toBeTruthy();
    expect(typeof envelope.seq).toBe('number');
  });

  it('is token_mismatch when the token stays wrong after re-reading', async () => {
    const error = await unavailable(new HttpBridge({ env: { BTD6_MCP_TOKEN: 'wrong', BTD6_MCP_PORT: String(real().port) }, steamRoots: [] }));
    expect(error.code).toBe('token_mismatch');
  });

  it('re-reads connection.json once after a 401 and succeeds with the new token', async () => {
    const { port, token } = real();
    const dir = gameDir({ port, token: 'stale' });
    let rewrote = false;
    const fetchFn: typeof fetch = async (input, init) => {
      const response = await fetch(input, init);
      if (response.status === 401 && !rewrote) {
        rewrote = true;
        writeFileSync(join(dir, 'UserData', 'btd6-mcp', 'connection.json'), JSON.stringify({ port, token }));
      }
      return response;
    };
    const hello = await new HttpBridge({ env: { BTD6_GAME_DIR: dir }, steamRoots: [], fetch: fetchFn }).hello();
    expect(rewrote).toBe(true);
    expect(hello.protocol).toMatch(/^1\./);
  });

  it('is protocol_mismatch when the header names another major version', async () => {
    const fetchFn: typeof fetch = (input, init) => fetch(input, { ...init, headers: { ...(init?.headers as Record<string, string>), 'X-Btd6Mcp-Protocol': '9.0' } });
    const error = await unavailable(new HttpBridge({ env: env(), steamRoots: [], fetch: fetchFn }));
    expect(error.code).toBe('protocol_mismatch');
  });
});
