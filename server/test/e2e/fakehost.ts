/**
 * Starts Btd6Mcp.FakeHost (real Core and Endpoint over FakeWorld, design §5 seam 4) on a free
 * loopback port, with connection.json in a temp game dir's UserData/btd6-mcp, exactly where the
 * real mod writes it. The DLL comes from FAKEHOST_DLL, or the Release or Debug build output.
 */
import { spawn, type ChildProcessWithoutNullStreams } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readFileSync } from 'node:fs';
import { createServer } from 'node:net';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { createInterface } from 'node:readline';
import { fileURLToPath } from 'node:url';
import { PROTOCOL_VERSION } from '../../src/protocol/types.js';

const here = dirname(fileURLToPath(import.meta.url));
export const repoRoot = resolve(here, '..', '..', '..');
export const scenariosDir = join(repoRoot, 'protocol', 'scenarios');
export const cassettesDir = join(repoRoot, 'protocol', 'cassettes');

export function fakeHostDll(): string {
  const fromEnv = process.env.FAKEHOST_DLL;
  if (fromEnv) return fromEnv;
  const bin = join(repoRoot, 'mod', 'src', 'Btd6Mcp.FakeHost', 'bin');
  for (const config of ['Release', 'Debug']) {
    const dll = join(bin, config, 'net10.0', 'Btd6Mcp.FakeHost.dll');
    if (existsSync(dll)) return dll;
  }
  throw new Error(
    `Btd6Mcp.FakeHost.dll not found under ${bin}. Build it first: dotnet build mod/src/Btd6Mcp.FakeHost -c Release (or set FAKEHOST_DLL).`,
  );
}

export function freePort(): Promise<number> {
  return new Promise((ok, fail) => {
    const server = createServer();
    server.unref();
    server.on('error', fail);
    server.listen(0, '127.0.0.1', () => {
      const address = server.address();
      server.close(() => (typeof address === 'object' && address ? ok(address.port) : fail(new Error('no port'))));
    });
  });
}

export interface FakeHost {
  port: number;
  /** The fake game dir: BTD6_GAME_DIR for HttpBridge. */
  gameDir: string;
  connection(): { port: number; token: string };
  /** POST /v1/_fake/<what> with the host's token. */
  admin(what: 'world' | 'frames' | 'reset' | 'actuated', body: unknown): Promise<unknown>;
  stop(): Promise<void>;
}

export async function startFakeHost(options: { scenario?: string } = {}): Promise<FakeHost> {
  const port = await freePort();
  const gameDir = mkdtempSync(join(tmpdir(), 'b6e-'));
  const connectionDir = join(gameDir, 'UserData', 'btd6-mcp');
  mkdirSync(connectionDir, { recursive: true });
  const args = [fakeHostDll(), '--port', String(port), '--connection-dir', connectionDir];
  if (options.scenario) args.push('--scenario', options.scenario);
  const child: ChildProcessWithoutNullStreams = spawn('dotnet', args, { stdio: ['pipe', 'pipe', 'pipe'] });
  let stderr = '';
  child.stderr.on('data', (chunk: Buffer) => (stderr += chunk.toString()));

  await new Promise<void>((ok, fail) => {
    const timer = setTimeout(() => fail(new Error(`FakeHost did not get ready in 30 s. stderr:\n${stderr}`)), 30_000);
    const lines = createInterface({ input: child.stdout });
    lines.on('line', (line) => {
      try {
        if ((JSON.parse(line) as { ready?: boolean }).ready) {
          clearTimeout(timer);
          ok();
        }
      } catch {
        // not the ready line
      }
    });
    child.on('exit', (code) => {
      clearTimeout(timer);
      fail(new Error(`FakeHost exited with ${code} before it was ready. stderr:\n${stderr}`));
    });
  });

  const connection = () =>
    JSON.parse(readFileSync(join(connectionDir, 'connection.json'), 'utf8')) as { port: number; token: string };

  return {
    port,
    gameDir,
    connection,
    async admin(what, body) {
      const response = await fetch(`http://127.0.0.1:${port}/v1/_fake/${what}`, {
        method: 'POST',
        headers: { 'content-type': 'application/json', authorization: `Bearer ${connection().token}`, 'X-Btd6Mcp-Protocol': PROTOCOL_VERSION },
        body: JSON.stringify(body),
      });
      const text = await response.text();
      if (response.status !== 200) throw new Error(`_fake/${what} answered ${response.status}: ${text}`);
      return JSON.parse(text) as unknown;
    },
    stop() {
      return new Promise<void>((ok) => {
        if (child.exitCode !== null) return ok();
        const timer = setTimeout(() => child.kill(), 5_000);
        child.on('exit', () => {
          clearTimeout(timer);
          ok();
        });
        child.stdin.end();
      });
    },
  };
}
