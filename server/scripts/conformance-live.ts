// Live conformance (design §5, seam 6): drive the REAL built MCP server over stdio
// against a RUNNING game with the btd6-mcp mod. Never runs in CI.
//
//   pnpm build && pnpm conformance:live                      # the default walkthrough
//   pnpm conformance:live call <tool> '<json args>'          # one tool call, for exploring
//
// The walkthrough needs the game on the main menu, a profile where Monkey Meadow is
// unlocked, and no saved game on it. It starts an Easy Standard Match there.
import { Client } from '@modelcontextprotocol/client';
import { StdioClientTransport } from '@modelcontextprotocol/client/stdio';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';
import { writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';

const server = join(dirname(fileURLToPath(import.meta.url)), '..', 'dist', 'index.js');

type Check = (r: ToolResult) => string | undefined; // returns a failure reason
interface ToolResult { isError?: boolean; content: Array<{ type: string; text?: string; data?: string; mimeType?: string }>; structuredContent?: any }
interface Step { tool: string; args?: Record<string, unknown>; expect?: Check; note?: string }

const ok: Check = (r) => (r.isError ? `isError: ${text(r)}` : undefined);
const text = (r: ToolResult) => r.content.filter((c) => c.type === 'text').map((c) => c.text).join('\n');

async function connect() {
  const client = new Client({ name: 'btd6-mcp-conformance', version: '0.1.0' });
  await client.connect(new StdioClientTransport({ command: process.execPath, args: [server], stderr: 'inherit' }));
  return client;
}

async function call(client: Client, tool: string, args: Record<string, unknown> = {}): Promise<ToolResult> {
  const r = (await client.callTool({ name: tool, arguments: args }, { timeout: 15 * 60_000 })) as ToolResult;
  for (const c of r.content) {
    if (c.type === 'image' && c.data) {
      const file = join(tmpdir(), `btd6-mcp-${tool}-${Date.now()}.${c.mimeType?.includes('png') ? 'png' : 'jpg'}`);
      writeFileSync(file, Buffer.from(c.data, 'base64'));
      console.log(`  [image saved: ${file}]`);
    }
  }
  return r;
}

const walkthrough: Step[] = [
  { tool: 'get_status', expect: ok },
  { tool: 'start_match', args: { map: 'Monkey Meadow', difficulty: 'Easy', mode: 'Standard' }, expect: ok },
  { tool: 'get_match', expect: (r) => ok(r) ?? (r.structuredContent?.board?.cash > 0 ? undefined : 'no cash on the board') },
  { tool: 'list_tower_types', expect: ok },
  { tool: 'check_placement', args: { towerType: 'Dart Monkey', at: { x: 0, y: 0 } }, note: 'on the track: expect not placeable, with nearest spots' },
  { tool: 'place_tower', args: { towerType: 'Dart Monkey', at: { x: 0, y: 0 } }, expect: (r) => (r.isError ? undefined : 'placing on the track should be refused') },
  { tool: 'place_tower', args: { towerType: 'Dart Monkey', at: { x: -20, y: -40 } }, expect: ok },
  { tool: 'get_match', expect: (r) => {
    const t = r.structuredContent?.board?.towers?.[0];
    if (!t) return 'no tower on the board';
    if (Math.abs(t.at.x + 20) > 1 || Math.abs(t.at.y + 40) > 1) return `tower reports ${JSON.stringify(t.at)}, placed at (-20,-40)`;
  } },
  { tool: 'upgrade_tower', args: { tower: '$tower', to: '0-0-2' }, expect: ok },
  { tool: 'get_tower', args: { tower: '$tower' }, expect: ok },
  { tool: 'set_targeting', args: { tower: '$tower', targeting: 'Strong' }, expect: ok },
  { tool: 'screenshot', expect: ok },
  { tool: 'play_round', args: { timeoutSec: 180 }, expect: ok },
  { tool: 'set_speed', args: { fastForward: true }, expect: ok },
  { tool: 'play_round', args: { timeoutSec: 180 }, expect: ok },
  { tool: 'set_speed', args: { fastForward: false }, expect: ok },
  { tool: 'sell_tower', args: { tower: '$tower' }, expect: ok },
  { tool: 'get_map', expect: ok },
  { tool: 'restart_match', expect: ok },
  { tool: 'quit_to_menu', expect: ok },
  { tool: 'get_profile', expect: ok },
  { tool: 'purchase', args: { item: { kind: 'power', id: 'Monkey Boost', quantity: 1 }, confirm: false }, note: 'quote only: must NOT buy', expect: (r) => (/confirm|quote/i.test(text(r)) ? undefined : 'expected a quote asking for confirmation') },
  { tool: 'get_current_events', expect: ok },
];

async function main() {
  const [mode, tool, json] = process.argv.slice(2);
  const client = await connect();
  try {
    if (mode === 'call') {
      if (!tool) throw new Error('usage: conformance:live call <tool> [json]');
      const r = await call(client, tool, json ? JSON.parse(json) : {});
      console.log(text(r));
      if (r.structuredContent) console.log(JSON.stringify(r.structuredContent, null, 1).slice(0, 4000));
      process.exitCode = r.isError ? 1 : 0;
      return;
    }
    let towerId: unknown;
    let failures = 0;
    for (const step of walkthrough) {
      const args = JSON.parse(JSON.stringify(step.args ?? {}).replace(/"\$tower"/g, JSON.stringify(towerId ?? 0)));
      console.log(`\n▶ ${step.tool} ${JSON.stringify(args)}${step.note ? `   (${step.note})` : ''}`);
      const r = await call(client, step.tool, args);
      console.log('  ' + text(r).replace(/\n/g, '\n  '));
      const towers = r.structuredContent?.board?.towers;
      if (towers?.length && towerId === undefined) towerId = towers[0].id;
      const why = step.expect?.(r);
      if (why) { failures++; console.log(`  ✗ FAIL: ${why}`); } else console.log('  ✓');
    }
    console.log(`\n${walkthrough.length - failures}/${walkthrough.length} steps passed`);
    process.exitCode = failures ? 1 : 0;
  } finally {
    await client.close();
  }
}
main().catch((e) => { console.error(e); process.exit(2); });
