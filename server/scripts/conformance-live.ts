// Live conformance (design §5, seam 6): drive the REAL built MCP server over stdio
// against a RUNNING game with the btd6-mcp mod. Never runs in CI.
//
//   pnpm build && pnpm conformance:live                      # the default walkthrough
//   pnpm conformance:live abilities                          # Ability Targets (Overclock onto a Tower)
//   pnpm conformance:live targets                            # every Ability Target kind, in a Sandbox Match
//   pnpm conformance:live powers                             # each owned Power once, in a Logs Sandbox Match
//   pnpm conformance:live call <tool> '<json args>'          # one tool call, for exploring
//
// The walkthrough needs the game on the main menu, a profile where BTD6_LIVE_MAP (default Monkey
// Meadow; also Logs) is unlocked, and no saved game on it. It starts an Easy BTD6_LIVE_MODE
// (default Standard) Match there, and stops if the Map has a saved Match.
//
// The abilities walkthrough is opt-in: it starts a Medium Deflation Match on
// BTD6_LIVE_ABILITY_MAP (default Monkey Meadow), places an Engineer Monkey and a Druid, buys
// the Engineer's Overclock (0-4-0) and uses it, first onTower, then (once the cooldown is
// over) at a spot just off the Druid. It never overwrites a saved Match. When no Tower with
// an Ability that needs a Tower ends up on the board (Cash short, locked, ...), or the
// cooldown does not end, those steps are skipped and reported as such. A run with any step
// skipped exits 1: what it skipped is still unverified.
//
// The targets walkthrough is opt-in too: it starts a BTD6_LIVE_MAP Sandbox Match (difficulty
// BTD6_LIVE_TARGETS_DIFFICULTY, default Easy; Sandbox must be unlocked there), places and upgrades
// an Engineer 0-4-0 (Overclock), a Super Monkey 0-0-3 (Darkshift) next to the Track, a Heli Pilot
// 0-5-0 (Redeploy; Door Gunner too when its Monkey Knowledge is on) and a Dart Monkey to move, runs
// Rounds until each Ability is ready, and for each Ability Target kind makes a valid use with
// read-back and a bad target refused with the Ability still ready. Overclock's valid use is on its
// own Engineer: whether the game accepts that is what it checks. A pass proves the input classes it
// ran (OverclockInput, RepositionTowerInput, RedeployInput, DoorGunnerInput), not others that share
// their gesture. The Ability Targets built
// but not proven live are degraded unless the file <game>/UserData/btd6-mcp/try-unproven exists
// when the game starts; without it their checks are skipped; get_status then says try-unproven is
// on. Mega Mine (Monkey Meadow has no water),
// Spirit Walk (a Hero) and Carpet Bomb (a Paragon) are out of its reach and reported as such.
//
// The powers walkthrough is opt-in too (research 10): it starts a BTD6_LIVE_POWERS_MAP (default
// Logs) Easy Sandbox Match, reads the owned Power counts, and uses each owned Power once the way
// its input class needs (no position; a point on the Track; a spot a Tower could stand on), with
// the result read back. Before the good use of each Track or placed Power it makes a bad one (off
// the Track, on the Track) that must be refused with nothing used. After every call it checks that
// a plain place_tower still works (no power or placement mode left open) and that no owned count
// went down: if one did, Sandbox spends the Profile's Powers, and the run stops at once. All three
// Power input classes passed it on 58.2 (research 07); a class still in PowerInputs.Unproven stays
// degraded unless <game>/UserData/btd6-mcp/try-unproven exists when the game starts, and its uses
// are then skipped, which the run says. The real mouse must
// rest over the map in the game window: the game primes a Power only then (research 10 H4).
import { Client } from '@modelcontextprotocol/client';
import { StdioClientTransport } from '@modelcontextprotocol/client/stdio';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';
import { writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { type PowerInputClass, powerInputOf } from '../src/tools/powers.js';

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

type Pt = { x: number; y: number };
/**
 * Where the walkthroughs stand on each Map they know. BTD6_LIVE_MAP picks one (default Monkey
 * Meadow). A Map with a saved Match is never used: start_match refuses it, and the run stops
 * rather than continue (and later restart) someone's save.
 */
const maps: Record<string, { track: Pt; grass: Pt; engineer: Pt; superMonkey: Pt; heli: Pt; dart: Pt; free: Pt; empty: Pt }> = {
  'Monkey Meadow': { track: { x: -100, y: -18 }, grass: { x: -60, y: -40 }, engineer: { x: -60, y: -40 }, superMonkey: { x: -100, y: 22 }, heli: { x: 100, y: -60 }, dart: { x: 20, y: -60 }, free: { x: 100, y: 80 }, empty: { x: 0, y: 90 } },
  // Live, 58.2: (-50, -32) is on the Track; (-50, -10) is grass 22 units from it.
  Logs: { track: { x: -50, y: -32 }, grass: { x: 0, y: 40 }, engineer: { x: 0, y: 40 }, superMonkey: { x: -50, y: -10 }, heli: { x: 40, y: -55 }, dart: { x: 0, y: 100 }, free: { x: 130, y: 90 }, empty: { x: -130, y: -90 } },
};
const mapName = process.env.BTD6_LIVE_MAP ?? 'Monkey Meadow';

if (!maps[mapName]) throw new Error(`BTD6_LIVE_MAP: no spots known for ${mapName}; known: ${Object.keys(maps).join(', ')}`);
const where = maps[mapName]!;
/** BTD6_LIVE_MODE: the default walkthrough's mode (default Standard; Sandbox keeps it off every Profile reward). */
const liveMode = process.env.BTD6_LIVE_MODE ?? 'Standard';

const state: { towerId?: number; spot: Pt; known: Set<number> } = { spot: where.grass, known: new Set() };

const walkthrough: Step[] = [
  { tool: 'get_status', expect: ok },
  { tool: 'start_match', args: { map: mapName, difficulty: 'Easy', mode: liveMode }, expect: ok,
    note: 'if the Map has a saved Match, the run stops: it never continues, sells on or restarts a save' },
  { tool: 'get_match', expect: (r) => ok(r) ?? (r.structuredContent?.board?.cash > 0 ? undefined : 'no cash on the board') },
  { tool: 'list_tower_types', expect: ok },
  { tool: 'check_placement', args: { towerType: 'Dart Monkey', at: where.track }, note: 'on the Track: expect not placeable, with nearest spots' },
  { tool: 'place_tower', args: { towerType: 'Dart Monkey', at: where.track }, expect: (r) => (r.isError ? undefined : 'placing on the Track should be refused') },
  { tool: 'check_placement', args: { towerType: 'Dart Monkey', at: where.grass }, note: 'grass; the run places at this spot or its nearest valid one' },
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

/** Which `prim.PrimeAbility.*` capabilities get_status reports degraded. */
async function degradedTargets(client: Client): Promise<Set<string>> {
  const said = text(await call(client, 'get_status'));
  const caps = new Set<string>();
  for (const m of said.matchAll(/prim\.PrimeAbility\.([A-Za-z_]+) \(/g)) caps.add(m[1] ?? '');
  return caps;
}

/**
 * The targets walkthrough: every Ability Target kind research 09 found, in a Monkey Meadow
 * Sandbox Match. Returns [passed, failed, skipped]. Each step prints what it saw, so research 07
 * can record which UNVERIFIED items held.
 */
async function targets(client: Client): Promise<[number, number, number]> {
  let passed = 0, failed = 0, skipped = 0;
  const check = (what: string, why: string | undefined) => {
    if (why) { failed++; console.log(`  ✗ FAIL ${what}: ${why}`); } else { passed++; console.log(`  ✓ ${what}`); }
  };
  const skip = (n: number, why: string) => { skipped += n; console.log(`\n  (skipped ${n}: ${why})`); };
  const step = async (tool: string, args: Record<string, unknown> = {}) => {
    console.log(`\n▶ ${tool} ${JSON.stringify(args)}`);
    const r = await call(client, tool, args);
    console.log('  ' + text(r).replace(/\n/g, '\n  '));
    return r;
  };
  const tower = async (id: number) => (await call(client, 'get_tower', { tower: id })).structuredContent?.data?.tower;
  const ability = async (id: number, pick: (a: any) => boolean) => ((await tower(id))?.abilities ?? []).find(pick);
  const near = (p: any, q: any, d = 2) => !!p && !!q && Math.abs(p.x - q.x) <= d && Math.abs(p.y - q.y) <= d;
  /** Runs Rounds until the Ability is ready (cooldowns tick only while a Round runs; live, 58.2). */
  const waitReady = async (id: number, abilityId: string) => {
    for (let i = 0; i < 40; i++) {
      const a = await ability(id, (x) => x.id === abilityId);
      if (a?.ready === true) return true;
      const r = await call(client, 'start_round', {});
      console.log(`  (${a?.name ?? abilityId} cooling down ${a?.cooldownRemainingSec} s; start_round → ${text(r).split('\n')[0]?.slice(0, 100)})`);
      await new Promise((res) => setTimeout(res, 5000));
    }
    return false;
  };
  /** The point a Tower stands at after a move that takes a moment (Darkshift's delay, the Heli's flight). */
  const settlesAt = async (id: number, want: { x: number; y: number }) => {
    for (let i = 0; i < 30; i++) {
      const at = (await tower(id))?.at;
      if (near(at, want)) return at;
      await call(client, 'start_round', {});
      await new Promise((res) => setTimeout(res, 1000));
    }
    return (await tower(id))?.at;
  };
  /** The Placement Ghost and the Targeting Mode are gone: a plain placement works again. */
  const inputFree = async (what: string) => {
    const spot = await spotFor(client, 'Dart Monkey', where.free);
    const r = await step('place_tower', { towerType: 'Dart Monkey', at: spot });
    check(`place_tower works after ${what} (no Targeting Mode or Placement Ghost left open)`, r.isError ? text(r) : undefined);
  };

  const difficulty = process.env.BTD6_LIVE_TARGETS_DIFFICULTY ?? 'Easy';
  let start = await step('start_match', { map: mapName, difficulty, mode: 'Sandbox' });
  if (start.isError && await answerModdedClient(client, start)) start = await step('start_match', { map: mapName, difficulty, mode: 'Sandbox' });
  const rules = /A popup is open: '([^']+)'.*dismiss_popup with one of: ([^.,]+)/s.exec(text(start));
  if (start.isError && rules && !/Modded Client/.test(rules[1] ?? '')) {
    await step('dismiss_popup', { button: (rules[2] ?? '').trim() });
    start = await step('get_match');
  }
  if (start.isError) {
    console.log(`  (stopped: the Sandbox Match did not start; Sandbox must be unlocked on ${mapName}, ${difficulty}, and the Map have no saved Match)`);
    return [passed, failed + 1, skipped + 1];
  }
  const off = await degradedTargets(client);
  if (off.size > 0) console.log(`  (degraded: ${[...off].map((c) => 'prim.PrimeAbility.' + c).join(', ')}; create <game>/UserData/btd6-mcp/try-unproven and restart the game to try them)`);

  const placed: Record<string, number> = {};
  const put = async (type: string, at: { x: number; y: number }, to?: string) => {
    const r = await step('place_tower', { towerType: type, at: await spotFor(client, type, at) });
    const id = r.structuredContent?.result?.towerId;
    if (r.isError || typeof id !== 'number') return undefined;
    placed[type] = id;
    if (to) await step('upgrade_tower', { tower: id, to });
    return id;
  };
  const eng = await put('Engineer Monkey', where.engineer, '0-4-0');
  // Next to the Track point the Darkshift refusal aims at, well within Dark Knight's range of 53,
  // so the Track, not the radius, is what refuses it.
  const trackPoint = where.track;
  const sup = await put('Super Monkey', where.superMonkey, '0-0-3');
  const heli = await put('Heli Pilot', where.heli, '0-5-0');
  const dart = await put('Dart Monkey', where.dart);
  await step('get_match');

  // ---- a Tower, on release: Overclock, then on its own Engineer (research 09 §4 reads the game as
  // allowing it; not yet seen live).
  const oc = eng === undefined ? undefined : await ability(eng, (a) => a.target === 'tower');
  if (eng === undefined || !oc) skip(5, 'no Engineer 0-4-0 with Overclock (locked upgrade?)');
  else {
    check('Overclock lists its own Engineer as a valid target', (oc.validTargets ?? []).includes(eng) ? undefined : `validTargets ${JSON.stringify(oc.validTargets)}`);
    if (!(await waitReady(eng, oc.id))) skip(4, 'Overclock did not cool down');
    else {
      const grass = await spotFor(client, 'Dart Monkey', where.empty);
      const miss = await step('use_ability', { tower: eng, ability: oc.id, at: grass });
      check('Overclock on empty grass is invalid_target', miss.isError && /invalid_target/.test(text(miss)) ? undefined : 'expected invalid_target');
      check('Overclock still ready after the refusal', (await ability(eng, (a) => a.id === oc.id))?.ready ? undefined : 'not ready');
      const self = await step('use_ability', { tower: eng, ability: oc.id, onTower: eng });
      check('Overclock on its own Engineer, as the game reads it back', self.isError ? text(self) : self.structuredContent?.result?.onTower === eng ? undefined : `onTower ${self.structuredContent?.result?.onTower}`);
      check('Overclock is cooling down', (await ability(eng, (a) => a.id === oc.id))?.ready === false ? undefined : 'still ready after it fired');
      await step('screenshot');
      console.log('  (look at the screenshot: does the Engineer show the Overclock buff?)');
    }
  }

  // ---- a position, through the Placement Ghost: Darkshift (Dark Knight: within its range, 53).
  const ds = sup === undefined ? undefined : await ability(sup, (a) => a.target === 'position');
  if (sup === undefined || !ds) skip(6, 'no Super Monkey 0-0-3 with Darkshift (locked upgrade?)');
  else if (ds.unsupported) skip(6, `Darkshift is unsupported here: ${ds.unsupported}`);
  else {
    console.log(`  (Darkshift's input class: ${ds.inputMode})`);
    if (!(await waitReady(sup, ds.id))) skip(6, 'Darkshift did not cool down');
    else {
      const home = (await tower(sup))?.at;
      const away = home ? Math.hypot(home.x - trackPoint.x, home.y - trackPoint.y) : Infinity;
      const track = await step('use_ability', { tower: sup, ability: ds.id, at: trackPoint });
      if (away > 45) skip(1, `the Super Monkey stands ${Math.round(away)} units from the Track point, so its range alone could refuse it`);
      else check(`Darkshift onto the Track ${Math.round(away)} units away (within its range) is invalid_target`, track.isError && /invalid_target/.test(text(track)) ? undefined : 'expected invalid_target');
      check('Darkshift still ready after the refusal', (await ability(sup, (a) => a.id === ds.id))?.ready ? undefined : 'not ready');
      check('the Super Monkey did not move', near((await tower(sup))?.at, home) ? undefined : 'it moved');
      await inputFree('a refused Darkshift');
      const to = await spotFor(client, 'Super Monkey', { x: (home?.x ?? 60) + 30, y: home?.y ?? 40 });
      const go = await step('use_ability', { tower: sup, ability: ds.id, at: to });
      check(`Darkshift to ${JSON.stringify(to)}, as the game reads it back`, go.isError ? text(go) : near(go.structuredContent?.result?.at, to) ? undefined : `result.at ${JSON.stringify(go.structuredContent?.result?.at)} (absent with readBack: false: teleportPos was not read, or the Super Monkey had not moved there yet)`);
      const landed = await settlesAt(sup, to);
      check('the Super Monkey stands at the Darkshift point', near(landed, to) ? undefined : `it stands at ${JSON.stringify(landed)}`);
    }
  }

  // ---- a Tower then a position: Redeploy carries the Dart Monkey.
  const rd = heli === undefined ? undefined : await ability(heli, (a) => a.target === 'tower_then_position');
  if (heli === undefined || dart === undefined || !rd) skip(7, 'no Heli Pilot 0-5-0 with Redeploy, or no Dart Monkey (locked upgrade?)');
  else if (rd.unsupported) skip(7, `Redeploy is unsupported here: ${rd.unsupported}`);
  else {
    check('Redeploy lists the Dart Monkey as a Tower it may move', (rd.validTargets ?? []).includes(dart) ? undefined : `validTargets ${JSON.stringify(rd.validTargets)}`);
    if (!(await waitReady(heli, rd.id))) skip(6, 'Redeploy did not cool down');
    else {
      const home = (await tower(dart))?.at;
      const half = await step('use_ability', { tower: heli, ability: rd.id, onTower: dart });
      check('Redeploy with no drop point is refused before anything is pressed', half.isError && /Nothing reached the game/.test(text(half)) ? undefined : 'expected a mod refusal');
      const track = await step('use_ability', { tower: heli, ability: rd.id, onTower: dart, at: trackPoint });
      check('Redeploy onto the Track is invalid_target', track.isError && /invalid_target/.test(text(track)) ? undefined : 'expected invalid_target');
      check('Redeploy still ready, the Dart Monkey where it was', (await ability(heli, (a) => a.id === rd.id))?.ready && near((await tower(dart))?.at, home) ? undefined : 'it fired or the Dart moved');
      await inputFree('a refused Redeploy');
      const to = await spotFor(client, 'Dart Monkey', { x: (home?.x ?? 20) - 60, y: home?.y ?? -60 });
      const go = await step('use_ability', { tower: heli, ability: rd.id, onTower: dart, at: to });
      const res = go.structuredContent?.result;
      check('Redeploy of the Dart Monkey, as the game reads it back', go.isError ? text(go) : res?.onTower === dart && near(res?.at, to) ? undefined : `result ${JSON.stringify(res)}`);
      const landed = await settlesAt(dart, to);
      check('the Dart Monkey stands at the drop point', near(landed, to) ? undefined : `it stands at ${JSON.stringify(landed)}`);
    }
  }

  // ---- a Tower, on the press: Door Gunner (0-5-0 with its Monkey Knowledge; shares Redeploy's cooldown).
  const dg = heli === undefined ? undefined : await ability(heli, (a) => a.inputMode === 'DoorGunnerInput');
  if (heli === undefined || dart === undefined || !dg) skip(4, 'no Door Gunner on the Heli (0-5-0 and the Door Gunner Monkey Knowledge are needed)');
  else if (dg.unsupported) skip(4, `Door Gunner is unsupported here: ${dg.unsupported}`);
  else if (!(await waitReady(heli, dg.id))) skip(4, 'Door Gunner did not cool down');
  else {
    check('Door Gunner leaves its own Heli out of its valid targets', (dg.validTargets ?? []).includes(heli) ? `validTargets ${JSON.stringify(dg.validTargets)}` : undefined);
    const self = await step('use_ability', { tower: heli, ability: dg.id, onTower: heli });
    check('Door Gunner on its own Heli is invalid_target', self.isError && /invalid_target/.test(text(self)) ? undefined : 'expected invalid_target');
    check('Door Gunner still ready after the refusal', (await ability(heli, (a) => a.id === dg.id))?.ready ? undefined : 'not ready');
    const go = await step('use_ability', { tower: heli, ability: dg.id, onTower: dart });
    check('Door Gunner picks up the Dart Monkey, as the game reads it back', go.isError ? text(go) : go.structuredContent?.result?.onTower === dart ? undefined : `onTower ${go.structuredContent?.result?.onTower}`);
  }

  console.log('\n  (not in reach here: Mega Mine needs water and Brickell, Spirit Walk needs Corvus, Carpet Bomb a Paragon; run `call get_tower` on them elsewhere to read their inputMode)');
  await step('quit_to_menu');
  return [passed, failed, skipped];
}

/** Owned Power counts, by Power id, as get_profile reads them. */
async function powerCounts(client: Client): Promise<Record<string, number>> {
  const r = await call(client, 'get_profile', { sections: ['inventory'] });
  const list: Array<{ id: string; count: number }> = r.structuredContent?.data?.inventory?.powers ?? [];
  return Object.fromEntries(list.map((p) => [p.id, p.count]));
}

/**
 * Where the walkthrough uses each Power it knows, on Logs, where the points were tried; the input
 * class comes from the server's table (src/tools/powers.ts).
 */
const POWER_POINTS: Record<string, { at?: Pt; bad?: Pt }> = {
  MonkeyBoost: {},
  CashDrop: {},
  DartTime: {},
  Thrive: {},
  // Live, 58.2 (research 10 §5): on the Track on Logs. The bad point is grass (a Dart Monkey stands there).
  RoadSpikes: { at: { x: -80, y: 0 }, bad: { x: 0, y: 40 } },
  GlueTrap: { at: { x: 22, y: -40 }, bad: { x: 0, y: 40 } },
  MoabMine: { at: { x: 77, y: 0 }, bad: { x: 0, y: 40 } },
  CamoTrap: { at: { x: -50, y: -32 }, bad: { x: 0, y: 40 } },
  // (130, 90) is land on Logs (research 10 §5); the bad point is the Track.
  EnergisingTotem: { at: { x: 130, y: 90 }, bad: { x: -50, y: -32 } },
};

/** A Power the walkthrough knows: its input class and its points. */
function powerPlan(id: string): { input: PowerInputClass; at?: Pt; bad?: Pt } | undefined {
  const input = powerInputOf(id);
  const points = POWER_POINTS[id];
  return input && points ? { input, ...points } : undefined;
}

/** Checks the walkthrough makes for a bad target: refused, says nothing used, counts held, input free. */
const BAD_CHECKS = 4;
/** Checks for a use: used, (placement) read back, counts held, input free. */
const useChecks = (input: PowerInputClass) => (input === 'placement' ? 4 : 3);

/**
 * The powers walkthrough (research 10): each owned Power once in a Sandbox Match, with read-back,
 * a bad target refused with nothing used, and the owned counts checked after every call.
 * Returns [passed, failed, skipped].
 */
async function powers(client: Client): Promise<[number, number, number]> {
  let passed = 0, failed = 0, skipped = 0;
  const check = (what: string, why: string | undefined) => {
    if (why) { failed++; console.log(`  ✗ FAIL ${what}: ${why}`); } else { passed++; console.log(`  ✓ ${what}`); }
  };
  const step = async (tool: string, args: Record<string, unknown> = {}) => {
    console.log(`\n▶ ${tool} ${JSON.stringify(args)}`);
    const r = await call(client, tool, args);
    console.log('  ' + text(r).replace(/\n/g, '\n  '));
    return r;
  };
  const skip = (n: number, why: string) => { skipped += n; console.log(`\n  (skipped ${n}: ${why})`); };
  const near = (p: any, q: any, d = 2) => !!p && !!q && Math.abs(p.x - q.x) <= d && Math.abs(p.y - q.y) <= d;
  const map = process.env.BTD6_LIVE_POWERS_MAP ?? 'Logs';
  if (map !== 'Logs') console.log(`  (the Track and land points are Logs's; on ${map} they may be wrong)`);
  // Dart Monkeys for the "input is free" checks, away from where the Powers go.
  const freeSpots: Pt[] = [{ x: -130, y: -90 }, { x: -130, y: 90 }, { x: 0, y: 100 }, { x: 130, y: -90 }, { x: -100, y: 60 }, { x: 60, y: 100 }, { x: -60, y: 100 }, { x: 100, y: -60 }];
  let free = 0;
  const inputFree = async (what: string) => {
    const spot = await spotFor(client, 'Dart Monkey', freeSpots[free++ % freeSpots.length]!);
    const r = await step('place_tower', { towerType: 'Dart Monkey', at: spot });
    check(`place_tower works after ${what} (no power or placement mode left open)`, r.isError ? text(r) : undefined);
  };

  const before = await powerCounts(client);
  console.log(`  owned before the Match: ${JSON.stringify(before)}`);
  let start = await step('start_match', { map, difficulty: 'Easy', mode: 'Sandbox' });
  if (start.isError && await answerModdedClient(client, start)) start = await step('start_match', { map, difficulty: 'Easy', mode: 'Sandbox' });
  const intro = start.structuredContent?.error?.code === 'unexpected_popup' && !/Modded Client/.test(text(start)) ? start.structuredContent?.error?.details?.buttons?.[0] : undefined;
  if (start.isError && intro) {
    await step('dismiss_popup', { button: intro });
    start = await step('get_match');
  }
  if (start.isError) {
    console.log(`  (stopped: the Sandbox Match did not start; Sandbox must be unlocked on ${map}, Easy, and the Map have no saved Match)`);
    return [passed, failed + 1, skipped + 1];
  }
  const inMatch = await powerCounts(client);
  check('the owned counts are the same in the Match as on the menu', JSON.stringify(inMatch) === JSON.stringify(before) ? undefined : `${JSON.stringify(inMatch)}`);

  /** False (and the run stops) when any owned count went down: Sandbox would then spend the Profile's Powers. */
  const countsHeld = async (after: string) => {
    const now = await powerCounts(client);
    const dropped = Object.keys(before).filter((id) => (now[id] ?? 0) < (before[id] ?? 0));
    check(`no owned count went down after ${after}`, dropped.length ? dropped.map((id) => `${id} ${before[id]} → ${now[id] ?? 0}`).join(', ') : undefined);
    return dropped.length === 0;
  };
  const stop = async () => {
    console.log('\n  STOPPED: Sandbox spent a Profile Power. Do not run live Power tests in Sandbox again until research 07 records why.');
    await step('quit_to_menu');
    return [passed, failed, skipped] as [number, number, number];
  };

  const owned = Object.keys(before).filter((id) => (before[id] ?? 0) > 0);
  for (const id of owned) {
    const how = powerPlan(id);
    if (!how) {
      skip(1, `${id}: this walkthrough does not know where it goes; try it with \`call use_power\``);
      continue;
    }
    const degraded = `${id}: its input class ${how.input} is degraded; create try-unproven and restart the game to try it`;
    // A bad target first: refused, nothing used, nothing left open.
    if (how.bad) {
      const bad = await step('use_power', { power: id, at: how.bad });
      if (/unsupported|cannot use .* yet/.test(text(bad))) {
        // The use below is skipped with it.
        skip(BAD_CHECKS + useChecks(how.input), degraded);
        continue;
      }
      check(`${id} at ${JSON.stringify(how.bad)} (${how.input === 'track' ? 'off the Track' : 'on the Track'}) is refused with invalid_placement`, bad.isError && /invalid_placement/.test(text(bad)) ? undefined : 'expected invalid_placement');
      check(`${id}'s refusal says nothing was used`, /Nothing was used/.test(text(bad)) ? undefined : 'no "Nothing was used"');
      if (!(await countsHeld(`the refused ${id}`))) return stop();
      await inputFree(`a refused ${id}`);
    }
    const cash = (await call(client, 'get_match')).structuredContent?.board?.cash;
    const at = how.input === 'placement' ? await spotFor(client, 'Dart Monkey', how.at!) : how.at;
    const go = await step('use_power', at ? { power: id, at } : { power: id });
    if (/unsupported|cannot use .* yet/.test(text(go))) {
      skip(useChecks(how.input), degraded);
      continue;
    }
    const res = go.structuredContent?.result;
    check(`${id} is used (${how.input})`, go.isError ? text(go) : res?.used === 1 && res?.input === how.input ? undefined : `result ${JSON.stringify(res)}`);
    if (!go.isError && how.input === 'placement') {
      const t = (go.structuredContent?.board?.towers ?? []).find((x: any) => x.id === res?.towerId);
      check(`${id}'s Tower stands where the game read it back`, t && near(t.at, res?.at) && near(res?.at, at) ? undefined : `towerId ${res?.towerId}, at ${JSON.stringify(res?.at)}, board ${JSON.stringify(t?.at)}`);
    }
    if (!go.isError && how.input === 'track') console.log(`  (readBack ${res?.readBack}: the point is not read back; look at the screenshot for it at ${JSON.stringify(at)})`);
    if (!go.isError && id === 'CashDrop') {
      const later = (await call(client, 'get_match')).structuredContent?.board?.cash;
      console.log(`  (Cash ${cash} → ${later}: Cash Drop drops a crate to collect, so Cash may not change at once)`);
    }
    await step('screenshot');
    if (!(await countsHeld(id))) return stop();
    await inputFree(id);
  }
  await step('quit_to_menu');
  const after = await powerCounts(client);
  check('the owned counts after leaving are the ones before the Match', JSON.stringify(after) === JSON.stringify(before) ? undefined : `${JSON.stringify(after)}`);
  return [passed, failed, skipped];
}

async function main() {
  const [mode, tool, json] = process.argv.slice(2);
  const client = await connect();
  try {
    if (mode === 'abilities' || mode === 'targets' || mode === 'powers') {
      const [passed, failed, skipped] = await (mode === 'targets' ? targets : mode === 'powers' ? powers : abilities)(client);
      console.log(`\n${mode}: ${passed} passed, ${failed} failed, ${skipped} skipped`);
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
        // The walkthrough sells and restarts: on a continued save that would destroy it.
        console.log(`  (stopped: ${mapName} has a saved Match; pick a Map without one with BTD6_LIVE_MAP)`);
        process.exitCode = 1;
        return;
      }
      if (step.tool === 'start_match' && r.isError && r.structuredContent?.error?.code === 'unexpected_popup' && !/Modded Client/.test(text(r))) {
        // Sandbox opens with an intro popup ("Sandbox Mode", OK): this run names its one button.
        const button = r.structuredContent?.error?.details?.buttons?.[0];
        if (button) { console.log(`  (dismissing the start popup with "${button}")`); console.log('  ' + text(await call(client, 'dismiss_popup', { button })).split('\n')[0]); r = await call(client, 'get_match'); }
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
