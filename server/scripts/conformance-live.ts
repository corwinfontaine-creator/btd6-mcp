// Live conformance (design §5, seam 6): drive the REAL built MCP server over stdio
// against a RUNNING game with the btd6-mcp mod. Never runs in CI.
//
//   pnpm build && pnpm conformance:live                      # the default walkthrough
//   pnpm conformance:live abilities                          # Ability Targets (Overclock onto a Tower)
//   pnpm conformance:live call <tool> '<json args>'          # one tool call, for exploring
//
// The walkthrough needs the game on the main menu, a profile where Monkey Meadow is
// unlocked, and no saved game on it. It starts an Easy Standard Match there.
//
// The abilities walkthrough is opt-in: it starts a Medium Deflation Match on
// BTD6_LIVE_ABILITY_MAP (default Monkey Meadow), places an Engineer Monkey and a Druid, buys
// the Engineer's Overclock (0-4-0) and uses it, first onTower, then (once the cooldown is
// over) at a spot just off the Druid. It never overwrites a saved Match. When no Tower with
// an Ability that needs a Tower ends up on the board (Cash short, locked, ...), or the
// cooldown does not end, those steps are skipped and reported as such. A run with any step
// skipped exits 1: what it skipped is still unverified.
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

/** The first Tower on the board with a ready Ability whose Ability Target is a Tower, or undefined. */
async function towerWithTargetedAbility(client: Client): Promise<{ tower: number; ability: any } | undefined> {
  const board: any[] = (await call(client, 'get_match')).structuredContent?.board?.towers ?? [];
  for (const t of board) {
    const d = (await call(client, 'get_tower', { tower: t.id })).structuredContent?.data?.tower;
    const a = (d?.abilities ?? []).find((x: any) => x.target === 'tower');
    if (a) return { tower: t.id, ability: a };
  }
  return undefined;
}

/** Where a Tower Type can stand near a spot: the spot, or the nearest one check_placement suggests. */
async function spotFor(client: Client, towerType: string, at: { x: number; y: number }) {
  const sc = (await call(client, 'check_placement', { towerType, at })).structuredContent ?? {};
  return sc.result?.canPlace ? at : (sc.result?.nearest?.[0] ?? at);
}

/**
 * Ninja Kiwi's Modded Client popup is the player's decision. When `r` was refused for it and
 * BTD6_LIVE_POPUP_CHOICE names the button the player chose, answer it with that button, wait for
 * the load it paused, and return true so the caller retries.
 */
async function answerModdedClient(client: Client, r: ToolResult): Promise<boolean> {
  const choice = process.env.BTD6_LIVE_POPUP_CHOICE;
  if (!choice || !/Modded Client/.test(text(r))) return false;
  console.log(`  (Modded Client popup: answering with the player's choice "${choice}", then retrying)`);
  const d = await call(client, 'dismiss_popup', { button: choice, userDecision: true });
  console.log('  dismiss_popup → ' + text(d).split('\n')[0]);
  // The popup paused a load; wait for the game to finish it before retrying.
  for (let i = 0; i < 60; i++) {
    const st = await call(client, 'get_status');
    if (!/loading|changing Screen|popup is open/i.test(text(st))) { console.log('  get_status → ' + (text(st).split('\n')[0] ?? '').slice(0, 80)); break; }
    await new Promise((res) => setTimeout(res, 1000));
  }
  return true;
}

/**
 * The abilities walkthrough (design "Targeted Abilities" §10). Returns [passed, failed, skipped].
 * Each step prints what it saw, so research 07 can record which UNVERIFIED items held.
 */
async function abilities(client: Client): Promise<[number, number, number]> {
  let passed = 0, failed = 0, skipped = 0;
  const check = (what: string, why: string | undefined) => {
    if (why) { failed++; console.log(`  ✗ FAIL ${what}: ${why}`); } else { passed++; console.log(`  ✓ ${what}`); }
  };
  const show = (r: ToolResult) => console.log('  ' + text(r).replace(/\n/g, '\n  '));
  const step = async (tool: string, args: Record<string, unknown> = {}) => {
    console.log(`\n▶ ${tool} ${JSON.stringify(args)}`);
    const r = await call(client, tool, args);
    show(r);
    return r;
  };

  const map = process.env.BTD6_LIVE_ABILITY_MAP ?? 'Monkey Meadow';
  let start = await step('start_match', { map, difficulty: 'Medium', mode: 'Deflation' });
  if (start.isError && await answerModdedClient(client, start)) start = await step('start_match', { map, difficulty: 'Medium', mode: 'Deflation' });
  // A Mode's rules popup ("Deflation": OK) opens over the new Match; answer it, as a player does.
  const rules = /A popup is open: '([^']+)'.*dismiss_popup with one of: ([^.,]+)/s.exec(text(start));
  if (start.isError && rules && !/Modded Client/.test(rules[1] ?? '')) {
    await step('dismiss_popup', { button: (rules[2] ?? '').trim() });
    start = await step('get_match');
  }
  if (start.isError) {
    console.log(/saved Match/.test(text(start))
      ? `  (stopped: ${map} has a saved Match; it is not overwritten. Set BTD6_LIVE_ABILITY_MAP to a Map with no save.)`
      : '  (stopped: the Match did not start)');
    return [passed, failed + (/saved Match/.test(text(start)) ? 0 : 1), skipped + 1];
  }

  // Set up an Engineer 0-4-0 (Overclock) and a Druid to Overclock. Cash short or locked: skip.
  const placed: Record<string, number> = {};
  for (const [type, at] of [['Engineer Monkey', { x: -60, y: -40 }], ['Druid', { x: -60, y: 40 }]] as const) {
    const spot = await spotFor(client, type, at);
    const r = await step('place_tower', { towerType: type, at: spot });
    if (!r.isError && typeof r.structuredContent?.result?.towerId === 'number') placed[type] = r.structuredContent.result.towerId;
  }
  if (placed['Engineer Monkey'] !== undefined) await step('upgrade_tower', { tower: placed['Engineer Monkey'], to: '0-4-0' });
  // A defender, so the Match outlives two cooldowns' worth of Rounds (Deflation round 31+ leaks
  // the 150 lives in about a minute with only an Engineer and a Druid; live, 58.2).
  await step('place_tower', { towerType: 'Super Monkey', at: await spotFor(client, 'Super Monkey', { x: 0, y: 0 }) });

  const found = await towerWithTargetedAbility(client);
  const druid = placed['Druid'];
  if (!found || druid === undefined) {
    skipped += 11; // every check below: get_tower (2), steps 4 to 7 (9)
    console.log('\n  (skipped: no Tower with an Ability that needs a Tower, or no Druid, is on the board; the prices are above)');
    await step('quit_to_menu');
    return [passed, failed, skipped];
  }
  const eng = found.tower;
  const name = found.ability.name ?? found.ability.id;
  const valid: number[] | undefined = found.ability.validTargets ?? undefined;
  check(`get_tower: ${name} needs a Tower`, found.ability.target === 'tower' ? undefined : `target ${found.ability.target}`);
  if (valid === undefined) console.log('  (lens finding: validTargets is absent: GetCustomInputData was not OverclockCIData or threw)');
  else check('the Druid is a valid target', valid.includes(druid) ? undefined : `validTargets ${JSON.stringify(valid)}`);

  const ready = async () =>
    ((await call(client, 'get_tower', { tower: eng })).structuredContent?.data?.tower?.abilities ?? []).find((x: any) => x.id === found.ability.id)?.ready;
  // A freshly bought Overclock starts cooling down (per model: AbilityModel.startOffCooldown), and its cooldown ticks only while a Round runs
  // (live, 58.2). Keep a Round running until it is ready (Deflation: 150 lives, no income).
  const waitReady = async (why: string) => {
    for (let i = 0; i < 36; i++) {
      const a = ((await call(client, 'get_tower', { tower: eng })).structuredContent?.data?.tower?.abilities ?? []).find((x: any) => x.id === found.ability.id);
      if (a?.ready === true) { console.log(`  (${name} is ready ${why})`); return true; }
      const r = await call(client, 'start_round', {});
      console.log(`  (${name} cooling down ${a?.cooldownRemainingSec} s; start_round → ${text(r).split('\n')[0]?.slice(0, 120)})`);
      if (/defeat|game over|not in a Match/i.test(text(r))) return false;
      await new Promise((res) => setTimeout(res, 5000));
    }
    return false;
  };
  if (!(await waitReady('for the target checks'))) {
    skipped += 9; // the checks of steps 4 (2), 5 (4), 6 (2) and 7 (1)
    console.log(`\n  (skipped: ${name} did not cool down within 3 minutes of Rounds; the target checks stay unverified)`);
    await step('quit_to_menu');
    return [passed, failed, skipped];
  }

  // 4. No target: refused before anything is pressed.
  const none = await step('use_ability', { tower: eng, ability: found.ability.id });
  check('no target is refused with "needs a Tower"', none.isError && /needs a Tower/.test(text(none)) ? undefined : 'expected a refusal naming the valid Towers');
  check('still ready', (await ready()) ? undefined : 'not ready after a refusal');

  // 5. Empty grass: the game keeps its targeting mode open; the Plan cancels it.
  const grass = await spotFor(client, 'Dart Monkey', { x: 60, y: -40 });
  const miss = await step('use_ability', { tower: eng, ability: found.ability.id, at: grass });
  check('a click on empty grass is invalid_target', miss.isError && /invalid_target/.test(text(miss)) ? undefined : 'expected invalid_target');
  check('still ready', (await ready()) ? undefined : 'not ready after a missed click');
  const status = await step('get_status');
  check('no open prime', /primed|custom/i.test(text(status)) ? 'get_status mentions an open mode' : undefined);
  const dart = await step('place_tower', { towerType: 'Dart Monkey', at: grass });
  check('place_tower works after the cancel (ExitCustomMode released the input)', dart.isError ? text(dart) : undefined);

  // 6. Onto the Druid. result.onTower is the Tower the game reports it used (selectedTower), not an echo.
  const hit = await step('use_ability', { tower: eng, ability: found.ability.id, onTower: druid });
  check(`${name} onto the Druid, as the game reports it`, hit.isError ? text(hit) : hit.structuredContent?.result?.onTower === druid ? undefined : `onTower ${hit.structuredContent?.result?.onTower} (absent: selectedTower was not read)`);
  check(`${name} is cooling down`, (await ready()) === false ? undefined : 'still ready after it fired');
  await step('screenshot');
  console.log('  (look at the screenshot: does the Druid show the Overclock buff?)');

  // 7. Which Tower a click at `at` selects (FakeWorld believes: the nearest within 8 board units).
  const druidAt = (await call(client, 'get_tower', { tower: druid })).structuredContent?.data?.tower?.at;
  const cooled = await waitReady('again');
  if (!cooled || !druidAt) {
    skipped++;
    console.log(`\n  (skipped: ${!druidAt ? 'the Druid has no position' : `${name} did not cool down within 3 minutes of Rounds`}; which Tower a click at \`at\` selects stays unverified)`);
  } else {
    // By its display name this time: use_ability resolves "Overclock" as well as the model's id.
    const near = { x: druidAt.x + 3, y: druidAt.y + 2 };
    const byAt = await step('use_ability', { tower: eng, ability: name, at: near });
    check(`${name} by name at ${JSON.stringify(near)}, just off the Druid, goes on the Druid`, byAt.isError ? text(byAt) : byAt.structuredContent?.result?.onTower === druid ? undefined : `onTower ${byAt.structuredContent?.result?.onTower}`);
  }

  await step('quit_to_menu');
  return [passed, failed, skipped];
}

async function main() {
  const [mode, tool, json] = process.argv.slice(2);
  const client = await connect();
  try {
    if (mode === 'abilities') {
      const [passed, failed, skipped] = await abilities(client);
      console.log(`\nabilities: ${passed} passed, ${failed} failed, ${skipped} skipped`);
      // Skipped steps verified nothing: the capability stays unverified, so the run does not pass.
      if (skipped > 0 && !failed) console.log('NOT PASSED: some steps were skipped; record them in research 07 as still unverified.');
      process.exitCode = failed || skipped || passed === 0 ? 1 : 0;
      return;
    }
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
      if (r.isError && await answerModdedClient(client, r)) r = await call(client, step.tool, args);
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
