/**
 * The tool list Claude sees (design §3): names, annotations, descriptions,
 * schemas, and the purchase-confirmation setting. Expected values are copied
 * from the design's tables, not derived from the catalog.
 */
import { afterEach, describe, expect, it } from 'vitest';
import { connect, type Harness } from './support/harness.js';

// design §3, in table order. ro = readOnlyHint; D = destructiveHint; - = neither.
const DESIGN_TOOLS: Array<[string, 'ro' | 'D' | '-']> = [
  ['get_status', 'ro'],
  ['get_match', 'ro'],
  ['get_tower', 'ro'],
  ['list_tower_types', 'ro'],
  ['check_placement', 'ro'],
  ['get_map', 'ro'],
  ['screenshot', 'ro'],
  ['get_profile', 'ro'],
  ['get_current_events', 'ro'],
  ['search_wiki', 'ro'],
  ['read_wiki', 'ro'],
  ['place_tower', '-'],
  ['upgrade_tower', '-'],
  ['sell_tower', 'D'],
  ['set_targeting', '-'],
  ['use_ability', '-'],
  ['use_hero_panel', '-'],
  ['use_power', 'D'],
  ['place_insta_monkey', 'D'],
  ['play_round', '-'],
  ['start_round', '-'],
  ['wait_for', 'ro'],
  ['set_speed', '-'],
  ['start_match', '-'],
  ['continue_save', '-'],
  ['choose_hero', '-'],
  ['restart_match', 'D'],
  ['quit_to_menu', 'D'],
  ['enter_freeplay', '-'],
  ['continue_after_defeat', 'D'],
  ['purchase', 'D'],
  ['dismiss_popup', '-'],
];

// Tools that reach outside the game and this machine.
const OPEN_WORLD = new Set(['get_current_events', 'search_wiki', 'read_wiki']);

// design §3 "Key params".
const KEY_PARAMS: Record<string, string[]> = {
  get_tower: ['tower'],
  list_tower_types: ['includeLocked'],
  check_placement: ['towerType', 'at'],
  get_map: ['simplify'],
  screenshot: ['gridStep', 'longEdge'],
  get_profile: ['sections'],
  get_current_events: ['kinds'],
  search_wiki: ['query', 'limit'],
  read_wiki: ['page', 'section'],
  place_tower: ['towerType', 'at'],
  upgrade_tower: ['tower', 'to'],
  sell_tower: ['tower'],
  set_targeting: ['tower', 'targeting', 'at'],
  use_ability: ['tower', 'ability', 'onTower', 'at'],
  use_hero_panel: ['control', 'item', 'at', 'onTower'],
  use_power: ['power', 'at', 'onTower'],
  place_insta_monkey: ['towerType', 'tiers', 'at'],
  play_round: ['fastForward', 'timeoutSec'],
  wait_for: ['until', 'round', 'timeoutSec'],
  set_speed: ['fastForward', 'autoStart'],
  start_match: ['map', 'difficulty', 'mode', 'hero', 'onSave'],
  continue_save: ['map'],
  choose_hero: ['hero', 'skin'],
  continue_after_defeat: ['confirm', 'quoteId'],
  purchase: ['item', 'confirm', 'quoteId'],
  dismiss_popup: ['button', 'userDecision'],
  ui_inspect: ['path'],
};

type JsonSchema = { type?: string; description?: string; properties?: Record<string, JsonSchema>; items?: JsonSchema; required?: string[]; anyOf?: JsonSchema[] };

function undescribed(schema: JsonSchema, path: string): string[] {
  const missing: string[] = [];
  for (const [key, prop] of Object.entries(schema.properties ?? {})) {
    if (!prop.description) missing.push(`${path}.${key}`);
    missing.push(...undescribed(prop, `${path}.${key}`));
    if (prop.items) missing.push(...undescribed(prop.items, `${path}.${key}[]`));
  }
  return missing;
}

let h: Harness;
afterEach(async () => h?.close());

describe('tool list', () => {
  it('lists every tool of design §3 by name, in order, without the debug tool (32)', async () => {
    h = await connect();
    const { tools } = await h.client.listTools();
    expect(tools.map((t) => t.name)).toEqual(DESIGN_TOOLS.map(([name]) => name));
  });

  it('adds ui_inspect as the 33rd tool only with BTD6_MCP_DEBUG', async () => {
    h = await connect({ settings: { debug: true } });
    const { tools } = await h.client.listTools();
    expect(tools).toHaveLength(33);
    expect(tools.at(-1)?.name).toBe('ui_inspect');
    expect(tools.at(-1)?.annotations?.readOnlyHint).toBe(true);
  });

  it('annotates each tool as the design table says', async () => {
    h = await connect();
    const { tools } = await h.client.listTools();
    for (const [name, ann] of DESIGN_TOOLS) {
      const a = tools.find((t) => t.name === name)?.annotations;
      expect.soft(a?.readOnlyHint ?? false, `${name} readOnlyHint`).toBe(ann === 'ro');
      expect.soft(a?.destructiveHint ?? false, `${name} destructiveHint`).toBe(ann === 'D');
      expect.soft(a?.openWorldHint ?? false, `${name} openWorldHint`).toBe(OPEN_WORLD.has(name));
    }
  });

  it('starts every description with "Use when" and names the Screen it needs', async () => {
    h = await connect({ settings: { debug: true } });
    const { tools } = await h.client.listTools();
    for (const tool of tools) {
      expect.soft(tool.description ?? '', tool.name).toMatch(/^Use when /);
      expect.soft(tool.description ?? '', tool.name).toMatch(/Screen: /);
      expect.soft(tool.title, tool.name).toBeTruthy();
    }
  });

  it('takes the design key params and describes every input field', async () => {
    h = await connect({ settings: { debug: true } });
    const { tools } = await h.client.listTools();
    for (const tool of tools) {
      const schema = tool.inputSchema as JsonSchema;
      expect.soft(Object.keys(schema.properties ?? {}).sort(), tool.name).toEqual([...(KEY_PARAMS[tool.name] ?? [])].sort());
      expect.soft(undescribed(schema, tool.name), tool.name).toEqual([]);
    }
  });

  it('requires confirm on purchase and an upgrade target on upgrade_tower', async () => {
    h = await connect();
    const { tools } = await h.client.listTools();
    const required = (name: string) => (tools.find((t) => t.name === name)?.inputSchema as JsonSchema).required ?? [];
    expect(required('purchase').sort()).toEqual(['confirm', 'item']);
    expect(required('upgrade_tower').sort()).toEqual(['to', 'tower']);
    expect(required('place_tower').sort()).toEqual(['at', 'towerType']);
    expect(required('start_match').sort()).toEqual(['difficulty', 'map']);
  });

  it('lets dismiss_popup press an account-decision popup only with the user\'s own choice', async () => {
    h = await connect();
    const { tools } = await h.client.listTools();
    const tool = tools.find((t) => t.name === 'dismiss_popup');
    const userDecision = (tool?.inputSchema as JsonSchema).properties?.userDecision;
    expect(userDecision?.type).toBe('boolean');
    expect(userDecision?.description).toBe(
      "Set true only after the user chose this button themselves; required for popups about the player's account such as Ninja Kiwi's Modded Client",
    );
    expect((tool?.inputSchema as JsonSchema).required).toEqual(['button']);
    expect(tool?.description).toContain('userDecision: true');
    expect(tool?.description).toContain('only after the user chose');
  });

  it('marks no tool as needing user interaction by default', async () => {
    h = await connect();
    const { tools } = await h.client.listTools();
    expect(tools.filter((t) => t._meta?.['anthropic/requiresUserInteraction'])).toEqual([]);
  });

  it('marks the two Purchase tools as needing user interaction when BTD6_MCP_CONFIRM_PURCHASES is on', async () => {
    h = await connect({ settings: { confirmPurchases: true } });
    const { tools } = await h.client.listTools();
    const marked = tools.filter((t) => t._meta?.['anthropic/requiresUserInteraction'] === true).map((t) => t.name);
    expect(marked.sort()).toEqual(['continue_after_defeat', 'purchase']);
  });

  it('keeps the input schemas stable (snapshot)', async () => {
    h = await connect({ settings: { debug: true } });
    const { tools } = await h.client.listTools();
    expect(tools.map((t) => ({ name: t.name, inputSchema: t.inputSchema, annotations: t.annotations }))).toMatchSnapshot();
  });
});
