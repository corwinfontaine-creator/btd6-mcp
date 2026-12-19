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
  await client.connect(new StdioClientTransport({ command: process.execPath, args: [server], env: { ...process.env } as Record<string, string>, stderr: 'inherit' }));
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

const state: { towerId?: number; spot: { x: number; y: number }; known: Set<number> } = { spot: { x: -60, y: -40 }, known: new Set() };

const walkthrough: Step[] = [
  { tool: 'get_status', expect: ok },
  { tool: 'start_match', args: { map: 'Monkey Meadow', difficulty: 'Easy', mode: 'Standard' }, expect: ok,
    note: 'if Monkey Meadow has a saved Match, the run continues it instead of overwriting it' },
  { tool: 'get_match', expect: (r) => ok(r) ?? (r.structuredContent?.board?.cash > 0 ? undefined : 'no cash on the board') },
  { tool: 'list_tower_types', expect: ok },
  { tool: 'check_placement', args: { towerType: 'Dart Monkey', at: { x: -100, y: -18 } }, note: 'on Monkey Meadow\'s first Track strip: expect not placeable, with nearest spots' },
  { tool: 'place_tower', args: { towerType: 'Dart Monkey', at: { x: -100, y: -18 } }, expect: (r) => (r.isError ? undefined : 'placing on the Track should be refused') },
  { tool: 'check_placement', args: { towerType: 'Dart Monkey', at: { x: -60, y: -40 } }, note: 'grass near the upper loop; the run places at this spot or its nearest valid one' },
  { tool: 'place_tower', args: { towerType: 'Dart Monkey', at: '$spot' }, expect: ok },
  { tool: 'get_match', expect: (r) => {
    const t = (r.structuredContent?.board?.towers ?? []).find((x: any) => x.id === state.towerId);
    if (!t) return `tower ${state.towerId} not on the board`;
    if (Math.abs(t.at.x - state.spot.x) > 1 || Math.abs(t.at.y - state.spot.y) > 1) return `tower reports ${JSON.stringify(t.at)}, placed at ${JSON.stringify(state.spot)}`;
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
  { tool: 'purchase', args: { item: { kind: 'power', id: 'Monkey Boost', quantity: 1 }, confirm: false }, note: 'quote only: must NOT buy; unsupported until buy buttons are pinned live', expect: (r) => (/confirm|quote|unsupported|does not support/i.test(text(r)) ? undefined : 'expected a quote or an honest unsupported') },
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
    let failures = 0;
    // Ninja Kiwi's Modded Client popup is the player's decision. The run answers it only when
    // BTD6_LIVE_POPUP_CHOICE names the button the player chose (e.g. "Continue").
    const choice = process.env.BTD6_LIVE_POPUP_CHOICE;
    const status = await call(client, 'get_status');
    if (status.structuredContent?.popup || /popup is open/i.test(text(status))) {
      if (!choice) { console.log('A popup is open; set BTD6_LIVE_POPUP_CHOICE to the button the player chose.'); process.exitCode = 1; return; }
      console.log(`\n▶ dismiss_popup ${choice} (the player's choice)`);
      console.log('  ' + text(await call(client, 'dismiss_popup', { button: choice, userDecision: true })).replace(/\n/g, '\n  '));
    }
    const skip = new Set((process.env.BTD6_LIVE_SKIP ?? '').split(',').filter(Boolean));
    for (const step of walkthrough.filter((s) => !skip.has(s.tool))) {
      const args = JSON.parse(JSON.stringify(step.args ?? {})
        .replace(/"\$tower"/g, JSON.stringify(state.towerId ?? 0))
        .replace(/"\$spot"/g, JSON.stringify(state.spot)));
      console.log(`\n▶ ${step.tool} ${JSON.stringify(args)}${step.note ? `   (${step.note})` : ''}`);
      let r = await call(client, step.tool, args);
      if (r.isError && choice && /Modded Client/.test(text(r))) {
        console.log(`  (Modded Client popup: answering with the player's choice "${choice}", then retrying)`);
        const d = await call(client, 'dismiss_popup', { button: choice, userDecision: true });
        console.log('  dismiss_popup → ' + text(d).split('\n')[0]);
        // The popup paused a load; wait for the game to finish it before retrying.
        for (let i = 0; i < 60; i++) {
          const st = await call(client, 'get_status');
          if (!/loading|changing Screen|popup is open/i.test(text(st))) { console.log('  get_status → ' + (text(st).split('\n')[0] ?? '').slice(0, 80)); break; }
          await new Promise((res) => setTimeout(res, 1000));
        }
        r = await call(client, step.tool, args);
      }
      console.log('  ' + text(r).replace(/\n/g, '\n  '));
      if (step.tool === 'start_match' && /saved Match/.test(text(r))) {
        console.log('  (a saved Match exists: continuing it instead of overwriting)');
        r = await call(client, 'continue_save', { map: 'Monkey Meadow' });
        console.log('  ' + text(r).replace(/\n/g, '\n  '));
      }
      const towers: any[] = r.structuredContent?.board?.towers ?? [];
      if (step.tool === 'place_tower' && !r.isError) {
        const fresh = towers.find((t) => !state.known.has(t.id));
        if (fresh) state.towerId = fresh.id;
      } else towers.forEach((t) => state.known.add(t.id));
      if (step.tool === 'check_placement' && step.args && (step.args as any).at?.x === -60) {
        const sc = r.structuredContent ?? {};
        const spot = sc.canPlace || sc.placeable ? (step.args as any).at : (sc.nearest?.[0] ?? sc.result?.nearest?.[0]);
        if (spot) state.spot = { x: spot.x, y: spot.y };
        console.log(`  (placing at ${JSON.stringify(state.spot)})`);
      }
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
