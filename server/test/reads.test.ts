/**
 * The read tools (design §3.1) through the MCP client: which lenses they
 * observe, with which args, and the text Claude gets. Lens data is hand-made
 * in the shapes of the C# contract records (TowerDetailView, ProfileView, ...).
 */
import { afterEach, describe, expect, it } from 'vitest';
import { FakeBridge } from './support/FakeBridge.js';
import { inMatch, onScreen } from './support/envelopes.js';
import { connect, textOf, type Harness } from './support/harness.js';

let h: Harness;
let fake: FakeBridge;
afterEach(async () => {
  await h?.close();
  fake?.assertDone();
});

function withData(envelope: Record<string, unknown>, data: Record<string, unknown>) {
  return { ...envelope, data };
}

async function start() {
  fake = new FakeBridge();
  h = await connect({ bridge: fake, settings: { debug: true } });
}

describe('read tools', () => {
  it('get_tower reads the tower lens for that Tower Id', async () => {
    await start();
    fake.expect({
      endpoint: 'observe',
      body: { lenses: ['tower', 'hero'], args: { tower: 7 } },
      reply: withData(inMatch(), {
        tower: {
          id: 7,
          type: 'DartMonkey',
          tiers: '0-0-2',
          at: { x: -40, y: 20 },
          targeting: 'First',
          targetingOptions: ['First', 'Last', 'Close', 'Strong'],
          paths: [
            { path: 0, tier: 0, nextName: 'Sharp Shots', nextPrice: 140, allowed: true },
            { path: 1, tier: 0, nextName: 'Quick Shots', nextPrice: 115, allowed: true },
            { path: 2, tier: 2, nextName: 'Crossbow', nextPrice: 600, allowed: false, reason: 'cannot_afford' },
          ],
          abilities: [],
          sell: 400,
        },
      }),
    });
    const result = await h.client.callTool({ name: 'get_tower', arguments: { tower: 7 } });
    expect(textOf(result)).toBe(
      "Dart Monkey #7 0-0-2 at (-40, 20). Targeting First (options: First, Last, Close, Strong). Sell 400. Upgrades: top 0 → 1 'Sharp Shots' 140; middle 0 → 1 'Quick Shots' 115; bottom 2 → 3 'Crossbow' 600 (cannot_afford). No Abilities. Match m-7f3a: Monkey Meadow, Hard, CHIMPS. Round 6 of 100 next. Cash 650, Lives 1. No Towers.",
    );
    expect(result.structuredContent).toMatchObject({ data: { tower: { id: 7 } } });
  });

  it('get_tower names the Tower holding a taken Tier 5 instead of calling it locked', async () => {
    await start();
    fake.expect({
      endpoint: 'observe',
      reply: withData(inMatch(), {
        tower: {
          id: 2,
          type: 'BombShooter',
          tiers: '0-4-0',
          at: { x: 40, y: 20 },
          targeting: 'First',
          targetingOptions: ['First'],
          paths: [
            { path: 0, tier: 0, nextName: 'Bigger Bombs', nextPrice: 380, allowed: true },
            { path: 1, tier: 4, nextName: 'MOAB Eliminator', nextPrice: 28080, allowed: false, reason: 'tier5_taken', heldBy: 1 },
            { path: 2, tier: 0, nextName: 'Extra Range', nextPrice: 215, allowed: true },
          ],
          abilities: [],
          sell: 9000,
        },
      }),
    });
    const result = await h.client.callTool({ name: 'get_tower', arguments: { tower: 2 } });
    expect(textOf(result)).toContain(
      "middle 4 → 5 'MOAB Eliminator' 28,080 (tier5_taken: only one MOAB Eliminator per Match: Bomb Shooter #1 has it);",
    );
  });

  it('get_tower says which Ability Target each Ability needs', async () => {
    await start();
    fake.expect({
      endpoint: 'observe',
      reply: withData(inMatch(), {
        tower: {
          id: 3,
          type: 'EngineerMonkey',
          tiers: '0-4-0',
          at: { x: -40, y: 20 },
          targeting: 'First',
          targetingOptions: [],
          paths: [],
          abilities: [
            { id: 'AbilityModel_Overclock', name: 'Overclock', ready: true, cooldownRemainingSec: 0, target: 'tower', validTargets: [3, 5], inputMode: 'OverclockInput' },
            { id: 'Darkshift', name: 'Darkshift', ready: true, cooldownRemainingSec: 0, target: 'position', inputMode: 'RepositionTowerInput' },
            { id: 'Redeploy', name: 'Redeploy', ready: true, cooldownRemainingSec: 0, target: 'tower_then_position', validTargets: [5], inputMode: 'RedeployInput' },
            { id: 'AmbushTech', name: 'Ambush Tech', ready: true, cooldownRemainingSec: 0, target: 'other', inputMode: 'AmbushTechInput', unsupported: "Ambush Tech's area is opened by the Tech Bot's own tower-menu button" },
          ],
          sell: 300,
        },
      }),
    });
    const result = await h.client.callTool({ name: 'get_tower', arguments: { tower: 3 } });
    expect(textOf(result)).toContain(
      "Abilities: Overclock ready (needs a Tower: pass onTower, one of #3, #5); Darkshift ready (needs a position: pass at); Redeploy ready (needs a Tower then a position: pass onTower, one of #5, and at); Ambush Tech ready (use_ability cannot use it: Ambush Tech's area is opened by the Tech Bot's own tower-menu button).",
    );
    expect(textOf(result)).not.toContain('RedeployInput');
  });

  it('get_tower says when this game build does not support an Ability Target yet, with the mod\'s reason', async () => {
    await start();
    fake.expect({
      endpoint: 'observe',
      reply: withData(inMatch(), {
        tower: {
          id: 6, type: 'SuperMonkey', tiers: '0-0-0', at: { x: 100, y: -60 }, targeting: 'First', targetingOptions: [], paths: [],
          abilities: [{ id: 'Darkshift', name: 'Darkshift', ready: true, cooldownRemainingSec: 0, target: 'position', unsupported: 'built but has not run live' }],
          sell: 1750,
        },
      }),
    });
    const result = await h.client.callTool({ name: 'get_tower', arguments: { tower: 6 } });
    expect(textOf(result)).toContain('Darkshift ready (needs a position, which this game build does not support yet: built but has not run live).');
  });

  it('get_tower on the Hero lists its Hero Panel controls', async () => {
    await start();
    fake.expect({
      endpoint: 'observe',
      reply: withData(inMatch(), {
        tower: { id: 3, type: 'Geraldo', tiers: '0-0-0', at: { x: 0, y: 0 }, targeting: 'First', targetingOptions: [], paths: [], abilities: [{ id: 'a1', name: 'Rejuv Potion', ready: false, cooldownRemainingSec: 12.5, target: 'none' }], sell: 300 },
        hero: {
          type: 'Geraldo',
          towerId: 3,
          level: 3,
          levelUpPrice: 450,
          panel: [
            { id: 'shop.shooty_turret', kind: 'shop_item', label: 'Shooty Turret', available: true, price: 200 },
            { id: 'shop.pickles', kind: 'shop_item', label: 'Jar of Pickles', available: false, price: 300, reason: 'locked' },
          ],
        },
      }),
    });
    const result = await h.client.callTool({ name: 'get_tower', arguments: { tower: 3 } });
    expect(textOf(result)).toMatch(
      /^Geraldo #3 0-0-0 at \(0, 0\)\. Targeting First\. Sell 300\. Abilities: Rejuv Potion in 12\.5 s\. Hero Level 3, next level 450\. Hero Panel: shop\.shooty_turret \(shop_item: Shooty Turret, 200\); shop\.pickles \(shop_item: Jar of Pickles, 300, unavailable: locked\)\. /,
    );
  });

  it('get_tower on a Hero gives its Hero Level and no Tiers or Upgrade Paths', async () => {
    await start();
    fake.expect({
      endpoint: 'observe',
      reply: withData(inMatch(), {
        tower: {
          id: 5882,
          type: 'Quincy',
          tiers: '0-0-0',
          level: 17,
          at: { x: 0, y: 60 },
          targeting: 'First',
          targetingOptions: ['First', 'Last'],
          paths: [],
          abilities: [{ id: 'AbilityModel_StormOfArrowsAbility', name: 'Storm of Arrows', ready: true, cooldownRemainingSec: 0, target: 'none' }],
          sell: 378,
        },
        hero: { type: 'Quincy', towerId: 5882, level: 17, levelUpPrice: 7520, panel: [{ id: 'level_up', kind: 'button', label: 'Level up', available: false, price: 7520, reason: 'cannot_afford' }] },
      }),
    });
    const result = await h.client.callTool({ name: 'get_tower', arguments: { tower: 5882 } });
    expect(textOf(result)).toMatch(
      /^Quincy #5882 level 17 at \(0, 60\)\. Targeting First \(options: First, Last\)\. Sell 378\. Abilities: Storm of Arrows ready\. Hero Level 17, next level 7,520\. Hero Panel: level_up \(button: Level up, 7,520, unavailable: cannot_afford\)\. /,
    );
  });

  it('list_tower_types can leave out locked ones', async () => {
    await start();
    const types = [
      { id: 'DartMonkey', name: 'Dart Monkey', kind: 'tower', cost: 200, locked: false },
      { id: 'SuperMonkey', name: 'Super Monkey', kind: 'tower', cost: 2500, locked: true },
      { id: 'Quincy', name: 'Quincy', kind: 'hero', cost: 540, locked: false },
    ];
    fake.expect(
      { endpoint: 'observe', body: { lenses: ['tower_types'] }, reply: withData(onScreen('main_menu'), { tower_types: types }) },
      { endpoint: 'observe', body: { lenses: ['tower_types'] }, reply: withData(onScreen('main_menu'), { tower_types: types }) },
    );
    const all = await h.client.callTool({ name: 'list_tower_types', arguments: {} });
    expect(textOf(all)).toBe('Tower Types: Dart Monkey (DartMonkey) 200, Super Monkey (SuperMonkey) 2,500 [locked]. Heroes: Quincy (Quincy) 540.');
    const unlocked = await h.client.callTool({ name: 'list_tower_types', arguments: { includeLocked: false } });
    expect(textOf(unlocked)).toBe('Tower Types: Dart Monkey (DartMonkey) 200. Heroes: Quincy (Quincy) 540.');
  });

  it('get_map with simplify rounds points and drops repeats', async () => {
    await start();
    fake.expect({
      endpoint: 'observe',
      body: { lenses: ['map'] },
      reply: withData(onScreen('in_match'), {
        map: {
          id: 'TestMap',
          name: 'Test Map',
          areas: [{ kind: 'land', polygon: [{ x: 0.4, y: 0.4 }, { x: 0.1, y: 0.2 }, { x: 10.6, y: 0 }] }],
          tracks: [{ points: [{ x: -100.2, y: 0 }, { x: 99.7, y: 0.1 }] }],
        },
      }),
    });
    const result = await h.client.callTool({ name: 'get_map', arguments: { simplify: true } });
    expect(textOf(result)).toBe(
      'Map Test Map: 1 Placement Areas (1 land), 1 Track(s). World Positions: {"areas":[{"kind":"land","polygon":[{"x":0,"y":0},{"x":11,"y":0}]}],"tracks":[{"points":[{"x":-100,"y":0},{"x":100,"y":0}]}]}',
    );
  });

  it('get_profile reads profile and inventory, limited to the sections asked', async () => {
    await start();
    const data = {
      profile: { monkeyMoney: 12345, knowledgePoints: 4, xp: 1000, ownedKnowledge: ['MoreCash'], unlockedTowers: ['DartMonkey'], unlockedHeroes: ['Quincy', 'ObynGreenfoot'], selectedHero: 'ObynGreenfoot', accountFlagged: false },
      inventory: { powers: [{ id: 'CashDrop', count: 2 }], instaMonkeys: [{ towerType: 'DartMonkey', tiers: '2-0-3', count: 1 }] },
    };
    fake.expect(
      { endpoint: 'observe', body: { lenses: ['profile', 'inventory'] }, reply: withData(onScreen('main_menu'), data) },
      { endpoint: 'observe', body: { lenses: ['profile', 'inventory'] }, reply: withData(onScreen('main_menu'), data) },
    );
    const all = await h.client.callTool({ name: 'get_profile', arguments: {} });
    expect(textOf(all)).toBe(
      'Monkey Money 12,345, Knowledge Points 4, XP 1,000. Monkey Knowledge owned: More Cash. Unlocked Tower Types: Dart Monkey. Unlocked Heroes: Quincy, Obyn Greenfoot. Selected Hero: Obyn Greenfoot. Powers: Cash Drop ×2. Insta Monkeys: Dart Monkey 2-0-3 ×1.',
    );
    const some = await h.client.callTool({ name: 'get_profile', arguments: { sections: ['inventory'] } });
    expect(textOf(some)).toBe('Powers: Cash Drop ×2. Insta Monkeys: Dart Monkey 2-0-3 ×1.');
  });

  it('check_placement runs the Read Plan and reports nearest spots', async () => {
    await start();
    fake.expect({
      endpoint: 'run',
      body: { plan: 'check_placement', args: { towerType: 'DartMonkey', at: { x: -40, y: 0 } } },
      reply: inMatch({ result: { type: 'DartMonkey', canPlace: false, cost: 255, reason: 'invalid_placement', nearest: [{ x: -40, y: 28 }] } }),
    });
    const result = await h.client.callTool({ name: 'check_placement', arguments: { towerType: 'DartMonkey', at: { x: -40, y: 0 } } });
    expect(textOf(result)).toMatch(/^Dart Monkey cannot stand at \(-40, 0\) \(invalid_placement\)\. Nearest valid: \(-40, 28\)\. /);
  });

  it('ui_inspect reads the ui lens under a path', async () => {
    await start();
    fake.expect({
      endpoint: 'observe',
      body: { lenses: ['ui'], args: { ui: 'Canvas/Shop' } },
      reply: withData(onScreen('store'), { ui: { path: 'Canvas/Shop', buttons: [{ path: 'Canvas/Shop/Buy', text: 'Buy', interactable: true }, { path: 'Canvas/Shop/Back', interactable: false }] } }),
    });
    const result = await h.client.callTool({ name: 'ui_inspect', arguments: { path: 'Canvas/Shop' } });
    expect(textOf(result)).toBe('Buttons under Canvas/Shop: 2. Canvas/Shop/Buy "Buy" Canvas/Shop/Back (disabled)');
  });

  it('get_match off a Match says where the game is', async () => {
    await start();
    fake.expect({ endpoint: 'observe', reply: onScreen('main_menu') });
    const result = await h.client.callTool({ name: 'get_match', arguments: {} });
    expect(textOf(result)).toBe('Not in a Match: you are on the main menu. Call start_match or continue_save first.');
  });
});
