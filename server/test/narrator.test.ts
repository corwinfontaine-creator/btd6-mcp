/**
 * Narrator diff table (design §5: "the most important TS tests"). Each row
 * shows Claude a previous board (through get_match), then makes one call;
 * the Turn Report must name exactly what changed, including what Claude did
 * not cause. Expected texts are written by hand.
 */
import { afterEach, describe, expect, it } from 'vitest';
import { FakeBridge } from './support/FakeBridge.js';
import { CATALOG } from '../src/tools/catalog.js';
import { dart7, error, inMatch, onScreen } from './support/envelopes.js';
import { connect, textOf, type Harness } from './support/harness.js';

let h: Harness;
let fake: FakeBridge;
afterEach(async () => {
  await h?.close();
  fake?.assertDone();
});

const tack8 = (o: Record<string, unknown> = {}) => ({
  id: 8,
  type: 'TackShooter',
  tiers: '0-0-0',
  at: { x: 30, y: -10 },
  targeting: 'First',
  next: [150, 100, 120],
  sell: 200,
  abilitiesReady: [],
  ...o,
});
const quincy = (level: number, o: Record<string, unknown> = {}) => ({ type: 'Quincy', towerId: 3, level, ...o });
/** The Hero as a Tower on the board: a Hero Level, no Tiers and no upgrade prices (C# TowerView.Level). */
const quincy5882 = (level: number, o: Record<string, unknown> = {}) => ({
  id: 5882,
  type: 'Quincy',
  tiers: '0-0-0',
  level,
  at: { x: 0, y: 60 },
  targeting: 'First',
  next: [null, null, null],
  sell: 378,
  abilitiesReady: [],
  ...o,
});

interface Row {
  name: string;
  before: Record<string, unknown>;
  tool: string;
  args: Record<string, unknown>;
  plan: string;
  after: Record<string, unknown>;
  text: string;
}

const ROWS: Row[] = [
  {
    name: 'a refund that explains the Cash change, and a Tower Claude did not place',
    before: { cash: 650, towers: [dart7(), tack8()] },
    tool: 'sell_tower',
    args: { tower: 8 },
    plan: 'sell_tower',
    after: inMatch({
      result: { refund: 200 },
      board: { cash: 850, towers: [dart7(), { ...tack8(), id: 9, type: 'BoomerangMonkey', at: { x: 10, y: 10 } }] },
    }),
    text: 'Sold Tack Shooter #8 for 200. Cash 850. New: Boomerang Monkey #9 at (10, 10).',
  },
  {
    name: 'Cash the cost does not explain (income during a running Round) shows both values',
    before: { cash: 650, towers: [] },
    tool: 'place_tower',
    args: { towerType: 'DartMonkey', at: { x: -40, y: 20 } },
    plan: 'place_tower',
    after: inMatch({ phase: 'round_running', result: { towerId: 7, cost: 255 }, board: { cash: 420, towers: [dart7()] } }),
    text: 'Placed Dart Monkey #7 at (-40, 20) for 255. Cash 650 → 420. Next: top 140, mid 115, bottom 85.',
  },
  {
    name: 'Lives lost while acting',
    before: { cash: 650, lives: 100, towers: [dart7()] },
    tool: 'set_targeting',
    args: { tower: 7, targeting: 'Strong' },
    plan: 'set_targeting',
    after: inMatch({ phase: 'round_running', result: { targeting: 'Strong' }, board: { cash: 650, lives: 98, towers: [dart7({ targeting: 'Strong' })] } }),
    text: 'Dart Monkey #7 targets Strong. Lives 100 → 98.',
  },
  {
    name: 'a Round Report with an Ability now ready, a Hero Level gained and affordable upgrades',
    before: { cash: 1000, lives: 100, round: 10, towers: [dart7({ tiers: '0-0-0' })], hero: quincy(3, { levelUpPrice: 900 }) },
    tool: 'play_round',
    args: {},
    plan: 'play_round',
    after: inMatch({
      result: { round: 10, ended: 'round_end', livesLost: 0 },
      board: {
        cash: 1300,
        lives: 100,
        round: 11,
        towers: [dart7({ abilitiesReady: ['SuperMonkeyFanClub'], next: [140, 1500, null] })],
        hero: quincy(4, { levelUpPrice: 1100 }),
      },
    }),
    text: 'Round 10 done. Lives 100 (lost 0). Cash 1,000 → 1,300. Round 11 next. Ready: Dart Monkey #7 Super Monkey Fan Club. Quincy reached Hero Level 4. Affordable: #7 top 140; Quincy level up 1,100.',
  },
  {
    name: 'a Tower gone and another upgraded while waiting, with nothing affordable',
    before: { cash: 100, round: 12, towers: [dart7(), tack8()] },
    tool: 'wait_for',
    args: { until: 'round_end' },
    plan: 'await',
    after: inMatch({
      result: { round: 12, ended: 'round_end', livesLost: 3 },
      board: { cash: 130, lives: 97, round: 13, towers: [dart7({ tiers: '1-0-0', next: [300, 300, 300] })] },
    }),
    text: 'Round 12 done. Lives 97 (lost 3). Cash 100 → 130. Round 13 next. Dart Monkey #7 is now 1-0-0. Gone: Tack Shooter #8.',
  },
  {
    name: 'waiting when no Round is running says so instead of claiming a Round started',
    before: { cash: 2000, round: 88, towers: [dart7()] },
    tool: 'wait_for',
    args: { until: 'round_end' },
    plan: 'await',
    after: inMatch({
      result: { round: 87, ended: 'no_round_running' },
      board: { cash: 2000, round: 88, towers: [dart7()] },
    }),
    text: 'No Round is running: Round 87 was the last to finish. Call play_round or start_round to start Round 88.',
  },
  {
    name: 'victory ends the Round Report without a next Round',
    before: { cash: 5000, lives: 5, round: 100, towers: [dart7({ next: [null, null, null] })] },
    tool: 'play_round',
    args: {},
    plan: 'play_round',
    after: inMatch({ result: { round: 100, ended: 'victory', livesLost: 0 }, board: { cash: 5400, lives: 5, round: 100, towers: [dart7({ next: [null, null, null] })] } }),
    text: 'Victory: Round 100 done, the Match is won. Lives 5 (lost 0). Cash 5,000 → 5,400.',
  },
  {
    name: 'a restart is a new Match id, so the report starts over',
    before: { cash: 3000, round: 30, towers: [dart7()] },
    tool: 'restart_match',
    args: {},
    plan: 'restart',
    after: inMatch({ matchId: 'm-8b2c', result: { restarted: true }, board: { cash: 650, round: 6, towers: [] } }),
    text: 'Restarted. Match m-8b2c: Monkey Meadow, Hard, CHIMPS. Round 6 of 100 next. Cash 650, Lives 1. No Towers.',
  },
  {
    name: 'an Ability is named as get_tower names it, not by its model id',
    before: { cash: 650, towers: [quincy5882(17)], hero: quincy(17, { towerId: 5882 }) },
    tool: 'use_ability',
    args: { tower: 5882, ability: 'storm' },
    plan: 'use_ability',
    after: inMatch({
      result: { tower: 5882, ability: 'AbilityModel_StormOfArrowsAbility', name: 'Storm of Arrows' },
      board: { cash: 650, towers: [quincy5882(17)], hero: quincy(17, { towerId: 5882 }) },
    }),
    text: 'Used Storm of Arrows of Quincy #5882.',
  },
  {
    name: 'an Ability used on a Tower names the Tower it went on',
    before: { cash: 650, towers: [dart7({ id: 3, type: 'EngineerMonkey' }), dart7({ id: 5, type: 'Druid' })] },
    tool: 'use_ability',
    args: { tower: 3, onTower: 5 },
    plan: 'use_ability',
    after: inMatch({
      result: { tower: 3, ability: 'AbilityModel_Overclock', name: 'Overclock', onTower: 5 },
      board: { cash: 650, towers: [dart7({ id: 3, type: 'EngineerMonkey' }), dart7({ id: 5, type: 'Druid' })] },
    }),
    text: 'Used Overclock of Engineer Monkey #3 on Druid #5.',
  },
  {
    name: 'an Ability whose target the game did not confirm says it went as asked, unconfirmed',
    before: { cash: 650, towers: [dart7({ id: 3, type: 'EngineerMonkey' })] },
    tool: 'use_ability',
    args: { tower: 3, onTower: 3 },
    plan: 'use_ability',
    after: inMatch({
      result: { tower: 3, ability: 'AbilityModel_Overclock', name: 'Overclock', readBack: false },
      board: { cash: 650, towers: [dart7({ id: 3, type: 'EngineerMonkey' })] },
    }),
    text: 'Used Overclock of Engineer Monkey #3 on itself (as asked; the game did not confirm the target).',
  },
  {
    name: 'a Darkshift whose Tower had not moved reports the point as asked, unconfirmed',
    before: { cash: 650, towers: [dart7({ id: 4, type: 'SuperMonkey' })] },
    tool: 'use_ability',
    args: { tower: 4, at: { x: 30, y: 50 } },
    plan: 'use_ability',
    after: inMatch({
      result: { tower: 4, ability: 'DarkKnightDarkshift', name: 'Darkshift', readBack: false },
      board: { cash: 650, towers: [dart7({ id: 4, type: 'SuperMonkey' })] },
    }),
    text: 'Used Darkshift of Super Monkey #4 at (30, 50) (as asked; the game did not confirm the target).',
  },
  {
    name: 'a Power on the Track says where it went as asked, unconfirmed, and what is left',
    before: { cash: 650, towers: [dart7()] },
    tool: 'use_power',
    args: { power: 'road spikes', at: { x: -80, y: 0 } },
    plan: 'use_power',
    after: inMatch({
      result: { power: 'RoadSpikes', input: 'track', used: 1, consumed: 1, remaining: 1, readBack: false },
      board: { cash: 650, towers: [dart7()] },
    }),
    text: 'Used Road Spikes at (-80, 0) (as asked; the game did not confirm the point). 1 left.',
  },
  {
    name: 'a Power placed like a Tower names the Tower the game placed',
    before: { cash: 650, towers: [dart7()] },
    tool: 'use_power',
    args: { power: 'Energising Totem', at: { x: 130, y: 90 } },
    plan: 'use_power',
    after: inMatch({
      result: { power: 'EnergisingTotem', input: 'placement', used: 1, consumed: 1, remaining: 2, towerId: 12, at: { x: 130, y: 90 } },
      board: { cash: 650, towers: [dart7()] },
    }),
    text: 'Used Energising Totem: Tower #12 at (130, 90). 2 left.',
  },
  {
    name: 'a Power the game used but left on the Profile says so',
    before: { cash: 650, towers: [dart7()] },
    tool: 'use_power',
    args: { power: 'MonkeyBoost' },
    plan: 'use_power',
    after: inMatch({
      result: { power: 'MonkeyBoost', input: 'instant', used: 1, consumed: 0, remaining: 3 },
      board: { cash: 650, towers: [dart7()] },
    }),
    text: 'Used Monkey Boost. The game did not take it off the Profile (3 left).',
  },
  {
    name: 'a Power used with an odd Profile change reports the change with the use',
    before: { cash: 650, towers: [dart7()] },
    tool: 'use_power',
    args: { power: 'MonkeyBoost' },
    plan: 'use_power',
    after: inMatch({
      result: { power: 'MonkeyBoost', input: 'instant', used: 1, consumed: 2, remaining: 1, anomaly: 'The Profile went from 3 to 1, not down by one or unchanged.' },
      board: { cash: 650, towers: [dart7()] },
    }),
    text: 'Used Monkey Boost. 1 left. The Profile went from 3 to 1, not down by one or unchanged.',
  },
  {
    name: 'nothing changed: only the outcome',
    before: { cash: 650, towers: [dart7()] },
    tool: 'set_speed',
    args: { fastForward: true },
    plan: 'set_speed',
    after: inMatch({ result: { fastForward: true }, board: { cash: 650, speed: 'fast', towers: [dart7()] } }),
    text: 'Fast forward on, auto-start off.',
  },
];

describe('Narrator diff table', () => {
  for (const row of ROWS) {
    it(row.name, async () => {
      fake = new FakeBridge();
      h = await connect({ bridge: fake });
      fake.expect(
        { endpoint: 'observe', body: { lenses: ['match', 'board', 'hero'] }, reply: inMatch({ board: row.before }) },
        { endpoint: 'run', body: { plan: row.plan, args: row.args }, reply: row.after },
      );
      await h.client.callTool({ name: 'get_match', arguments: {} });
      const result = await h.client.callTool({ name: row.tool, arguments: row.args });
      expect(textOf(result)).toBe(row.text);
    });
  }

  it('get_match always gives the whole board, then what changed since the last report', async () => {
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    fake.expect(
      { endpoint: 'observe', reply: inMatch({ board: { towers: [dart7()] } }) },
      { endpoint: 'observe', reply: inMatch({ phase: 'round_running', board: { cash: 700, towers: [dart7(), tack8()], hero: quincy(2) } }) },
    );
    const first = await h.client.callTool({ name: 'get_match', arguments: {} });
    expect(textOf(first)).toBe('Match m-7f3a: Monkey Meadow, Hard, CHIMPS. Round 6 of 100 next. Cash 650, Lives 1. Towers: Dart Monkey #7 0-0-0 at (-40, 20).');
    const second = await h.client.callTool({ name: 'get_match', arguments: {} });
    expect(textOf(second)).toBe(
      'Match m-7f3a: Monkey Meadow, Hard, CHIMPS. Round 6 of 100 running. Cash 700, Lives 1. Towers: Dart Monkey #7 0-0-0 at (-40, 20), Tack Shooter #8 0-0-0 at (30, -10). Hero Quincy level 2. Since the last report: New: Tack Shooter #8 at (30, -10).',
    );
    expect(second.structuredContent).toMatchObject({ board: { cash: 700 }, match: { id: 'm-7f3a' } });
  });

  it('get_match shows the Hero with its Hero Level, never Tiers', async () => {
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    fake.expect({ endpoint: 'observe', reply: inMatch({ board: { towers: [dart7(), quincy5882(17)], hero: quincy(17, { towerId: 5882 }) } }) });
    const result = await h.client.callTool({ name: 'get_match', arguments: {} });
    expect(textOf(result)).toBe(
      'Match m-7f3a: Monkey Meadow, Hard, CHIMPS. Round 6 of 100 next. Cash 650, Lives 1. Towers: Dart Monkey #7 0-0-0 at (-40, 20), Quincy #5882 level 17 at (0, 60). Hero Quincy level 17.',
    );
  });

  it('keeps boards per Match id: a report in another Match does not reset this one', async () => {
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    fake.expect(
      { endpoint: 'observe', reply: inMatch({ board: { cash: 650, towers: [dart7()] } }) },
      { endpoint: 'observe', reply: inMatch({ matchId: 'm-other', board: { cash: 9999, towers: [] } }) },
      { endpoint: 'run', body: { plan: 'sell_tower' }, reply: inMatch({ result: { refund: 178 }, board: { cash: 828, towers: [] } }) },
    );
    await h.client.callTool({ name: 'get_match', arguments: {} });
    await h.client.callTool({ name: 'get_match', arguments: {} });
    const sold = await h.client.callTool({ name: 'sell_tower', arguments: { tower: 7 } });
    expect(textOf(sold)).toBe('Sold Dart Monkey #7 for 178. Cash 828.');
  });
});

describe('Narrator outside a Match', () => {
  // Minimal valid arguments for every tool that reaches the mod.
  const ARGS: Record<string, Record<string, unknown>> = {
    get_tower: { tower: 7 },
    check_placement: { towerType: 'DartMonkey', at: { x: 0, y: 0 } },
    place_tower: { towerType: 'DartMonkey', at: { x: 0, y: 0 } },
    upgrade_tower: { tower: 7, to: '0-0-2' },
    sell_tower: { tower: 7 },
    set_targeting: { tower: 7 },
    use_ability: { tower: 7 },
    use_hero_panel: { control: 'shop' },
    use_power: { power: 'CashDrop' },
    place_insta_monkey: { towerType: 'DartMonkey', tiers: '2-0-0', at: { x: 0, y: 0 } },
    wait_for: { until: 'round_end' },
    start_match: { map: 'Monkey Meadow', difficulty: 'Easy' },
    continue_save: { map: 'Monkey Meadow' },
    choose_hero: { hero: 'Quincy' },
    continue_after_defeat: { confirm: false },
    purchase: { item: { kind: 'power', id: 'Cash Drop' }, confirm: false },
    dismiss_popup: { button: 'OK' },
  };
  const tools = CATALOG.filter((t) => t.route.kind !== 'node' || t.route.handler === 'status');
  const endpointOf = (t: (typeof CATALOG)[number]) => (t.route.kind === 'run' ? 'run' : 'observe');
  const menuEnvelopes: Array<[string, Record<string, unknown>]> = [
    ['an ok envelope with no data or result', onScreen('title')],
    ['a wrong_screen error', onScreen('title', { error: error('wrong_screen', 'This needs the in_match Screen; the game is on title.', { expected: ['in_match'], actual: 'title', suggest: 'start_match' }) })],
  ];

  for (const [kind, reply] of menuEnvelopes) {
    it(`never prints "undefined" for ${kind} on the title screen, in any tool`, async () => {
      for (const tool of tools) {
        fake = new FakeBridge();
        h = await connect({ bridge: fake, settings: { debug: true } });
        fake.expect({ endpoint: endpointOf(tool), reply });
        const result = await h.client.callTool({ name: tool.name, arguments: ARGS[tool.name] ?? {} });
        expect.soft(textOf(result), tool.name).not.toMatch(/undefined|NaN/);
        await h.close();
        fake.assertDone();
      }
    });
  }
});

describe('choose_hero text', () => {
  const run = async (result: Record<string, unknown>) => {
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    fake.expect({ endpoint: 'run', body: { plan: 'choose_hero', args: { hero: 'Quincy' } }, reply: onScreen('hero_select', { result }) });
    return textOf(await h.client.callTool({ name: 'choose_hero', arguments: { hero: 'Quincy' } }));
  };

  it('names the Hero the Profile now has selected', async () => {
    expect(await run({ hero: 'Quincy', alreadySelected: false, confirmedBy: 'profile' })).toMatch(/^Hero for new Matches: Quincy\.( |$)/);
  });

  it('says when the Hero already was the Selected Hero', async () => {
    expect(await run({ hero: 'Quincy', alreadySelected: true, confirmedBy: 'profile' })).toMatch(
      /^Hero for new Matches: Quincy, already the Selected Hero\.( |$)/,
    );
  });

  it('says when only the select button closing confirmed it', async () => {
    expect(await run({ hero: 'Quincy', alreadySelected: false, confirmedBy: 'select_button_gone' })).toMatch(
      /^Hero for new Matches: Quincy\. Only the select button closing confirmed it: the Profile's Selected Hero could not be read\.( |$)/,
    );
  });
});
