/**
 * The built server over stdio (design §5): spawn dist/index.js and check that
 * stdout carries nothing but JSON-RPC, including when the mod is unreachable.
 * The bridge is pointed at a closed port so no real game is ever contacted.
 */
import { spawn, execFileSync } from 'node:child_process';
import { mkdtempSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { beforeAll, describe, expect, it } from 'vitest';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');

beforeAll(() => {
  execFileSync(process.execPath, [join(root, 'node_modules', 'typescript', 'bin', 'tsc'), '-p', join(root, 'tsconfig.build.json')], { stdio: 'inherit' });
}, 120_000);

function exchange(messages: object[], expectReplies: number): Promise<{ lines: string[]; stderr: string }> {
  return new Promise((resolve, reject) => {
    const child = spawn(process.execPath, [join(root, 'dist', 'index.js')], {
      env: { ...process.env, BTD6_MCP_TOKEN: 'test-token', BTD6_MCP_PORT: '1', BTD6_GAME_DIR: mkdtempSync(join(tmpdir(), 'b6-')) },
      stdio: ['pipe', 'pipe', 'pipe'],
    });
    let stdout = '';
    let stderr = '';
    const timer = setTimeout(() => {
      child.kill();
      reject(new Error(`timed out; stdout so far: ${stdout}\nstderr: ${stderr}`));
    }, 20_000);
    child.stderr.on('data', (d: Buffer) => (stderr += d.toString()));
    child.stdout.on('data', (d: Buffer) => {
      stdout += d.toString();
      const lines = stdout.split('\n').filter((l) => l.trim());
      const replies = lines.filter((l) => {
        try {
          return 'id' in JSON.parse(l);
        } catch {
          return false;
        }
      });
      if (replies.length >= expectReplies) {
        clearTimeout(timer);
        child.stdin.end();
        child.kill();
        resolve({ lines, stderr });
      }
    });
    for (const m of messages) child.stdin.write(`${JSON.stringify(m)}\n`);
  });
}

describe('stdio', () => {
  it('writes only JSON-RPC to stdout, lists the tools, and reports an unreachable mod as a tool result', async () => {
    const { lines } = await exchange(
      [
        { jsonrpc: '2.0', id: 1, method: 'initialize', params: { protocolVersion: '2025-06-18', capabilities: {}, clientInfo: { name: 'stdio-test', version: '0' } } },
        { jsonrpc: '2.0', method: 'notifications/initialized' },
        { jsonrpc: '2.0', id: 2, method: 'tools/list', params: {} },
        { jsonrpc: '2.0', id: 3, method: 'tools/call', params: { name: 'get_status', arguments: {} } },
      ],
      3,
    );
    for (const line of lines) {
      const message = JSON.parse(line) as { jsonrpc?: string };
      expect(message.jsonrpc).toBe('2.0');
    }
    const byId = new Map(lines.map((l) => JSON.parse(l) as { id?: number; result?: Record<string, unknown> }).map((m) => [m.id, m]));
    expect((byId.get(1)?.result?.serverInfo as { name: string }).name).toBe('btd6-mcp');
    expect((byId.get(2)?.result?.tools as unknown[]).length).toBe(30);
    const status = byId.get(3)?.result as { isError: boolean; content: Array<{ text: string }> };
    expect(status.isError).toBe(true);
    expect(status.content[0]?.text).toBe('The mod is not answering on port 1. Start Bloons TD 6 with the btd6-mcp mod installed, then call get_status.');
  }, 60_000);
});
