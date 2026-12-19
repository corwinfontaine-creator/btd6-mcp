/**
 * NextStep hint table (design §1.2, §2.3, §2.5): error code + Screen → the
 * sentence naming the next tool. Each row is one tool call whose envelope
 * carries the error; the whole report text is asserted.
 */
import { afterEach, describe, expect, it, vi } from 'vitest';
import { FakeBridge } from './support/FakeBridge.js';
import { error, inMatch, onScreen } from './support/envelopes.js';
import { connect, textOf, type Harness } from './support/harness.js';

let h: Harness;
let fake: FakeBridge;
afterEach(async () => {
  vi.useRealTimers();
  await h?.close();
  fake?.assertDone();
});

interface Row {
  name: string;
  tool: string;
  args: Record<string, unknown>;
  reply: Record<string, unknown>;
  text: string;
}

const MODDED_CLIENT = { title: 'Modded Client', body: 'A modded client was detected.', buttons: ['Continue', 'Logout', 'Close Game'] };

const ROWS: Row[] = [
  {
    name: 'an in-Match tool on the main menu (design §2.5)',
    tool: 'place_tower',
    args: { towerType: 'DartMonkey', at: { x: 0, y: 0 } },
    reply: onScreen('main_menu', { error: error('wrong_screen', 'place_tower needs in_match.', { expected: ['in_match'], actual: 'main_menu' }) }),
    text: 'You are on the main menu. Call start_match or continue_save first.',
  },
  {
    name: 'a menu tool in a Match without a suggestion',
    tool: 'choose_hero',
    args: { hero: 'Quincy' },
    reply: inMatch({ error: error('wrong_screen', 'choose_hero needs a menu.', { expected: ['main_menu', 'hero_select'], actual: 'in_match' }) }),
    text: 'Board: round 6, lives 1, cash 650. You are in a Match. Call quit_to_menu first.',
  },
  {
    name: 'a suggestion given as a Plan name becomes its tool',
    tool: 'start_match',
    args: { map: 'Monkey Meadow', difficulty: 'Easy' },
    reply: onScreen('victory', { error: error('wrong_screen', 'start_match cannot leave a Match.', { expected: ['main_menu'], actual: 'victory', suggest: 'quit' }) }),
    text: 'You are on the victory Screen. Call quit_to_menu first.',
  },
  {
    name: 'enter_freeplay before the Match is won',
    tool: 'enter_freeplay',
    args: {},
    reply: inMatch({ error: error('wrong_screen', 'freeplay needs victory.', { expected: ['victory'], actual: 'in_match' }) }),
    text: 'Board: round 6, lives 1, cash 650. You are in a Match. That needs the victory Screen: win the Match first.',
  },
  {
    name: 'a popup the Plan did not open is never dismissed for Claude',
    tool: 'start_match',
    args: { map: 'Monkey Meadow', difficulty: 'Easy' },
    reply: onScreen('title', { popup: MODDED_CLIENT, error: error('unexpected_popup', 'A popup is open.', MODDED_CLIENT) }),
    text: "A popup is open: 'Modded Client': A modded client was detected. Nothing was done. Read it, then call dismiss_popup with one of: Continue, Logout, Close Game. Leave account decisions to the user.",
  },
  {
    name: 'an unknown Tower Type with suggestions',
    tool: 'place_tower',
    args: { towerType: 'dartt', at: { x: 0, y: 0 } },
    reply: inMatch({ error: error('unknown_name', "No Tower Type is called 'dartt'.", { kind: 'tower_type', suggestions: ['DartMonkey', 'DartlingGunner'] }) }),
    text: "No Tower Type is called 'dartt'. Board: round 6, lives 1, cash 650. Did you mean: DartMonkey, DartlingGunner? list_tower_types lists the names.",
  },
  {
    name: 'placement on the Track lists the nearest valid spots (design §4 a)',
    tool: 'place_tower',
    args: { towerType: 'DartMonkey', at: { x: -40, y: 0 } },
    reply: inMatch({
      error: error('rejected_by_game', 'The game refused the placement.', { reason: 'invalid_placement', nearest: [{ x: -40, y: 28 }, { x: -36, y: 32 }] }),
    }),
    text: 'Dart Monkey cannot stand at (-40, 0). Board: round 6, lives 1, cash 650. Retry place_tower at one of these: (-40, 28), (-36, 32).',
  },
  {
    name: 'an upgrade that ran out of Cash at step 2 reports the Tiers reached (design §4 a)',
    tool: 'upgrade_tower',
    args: { tower: 7, to: '0-0-2' },
    reply: inMatch({
      error: error('rejected_by_game', 'Not enough Cash.', { reason: 'cannot_afford', reachedTiers: '0-0-1', price: 230, have: 110 }),
      board: {
        cash: 110,
        towers: [{ id: 7, type: 'DartMonkey', tiers: '0-0-1', at: { x: -40, y: 20 }, targeting: 'First', next: [140, 115, 230], sell: 238, abilitiesReady: [] }],
      },
    }),
    text: 'Not enough Cash: it costs 230, you have 110. Dart Monkey #7 reached 0-0-1. Board: round 6, lives 1, cash 110. Earn more Cash first (play_round), then retry.',
  },
  {
    name: 'a saved Match on the Map',
    tool: 'start_match',
    args: { map: 'Monkey Meadow', difficulty: 'Hard' },
    reply: onScreen('main_menu', { error: error('save_exists', 'Monkey Meadow has a saved Match at round 23.', { map: 'MonkeyMeadow', round: 23 }) }),
    text: 'Monkey Meadow has a saved Match at round 23. Call continue_save to resume it, or start_match with onSave: "overwrite" to replace it (ask the user first).',
  },
  {
    name: 'an Ability not ready yet',
    tool: 'use_ability',
    args: { tower: 7 },
    reply: inMatch({ error: error('rejected_by_game', 'Not ready.', { reason: 'not_ready' }) }),
    text: 'The game refused (not_ready): Not ready. Board: round 6, lives 1, cash 650. It is not ready yet; get_tower shows the cooldown.',
  },
  {
    name: 'an exception inside a step',
    tool: 'place_tower',
    args: { towerType: 'DartMonkey', at: { x: 0, y: 0 } },
    reply: inMatch({ error: error('game_exception', 'NullReferenceException in place_tower', { type: 'NullReferenceException', frame: 1234 }) }),
    text: 'NullReferenceException in place_tower. Board: round 6, lives 1, cash 650. Call get_match to see what happened before retrying.',
  },
  {
    name: 'a restart cancels a running wait',
    tool: 'wait_for',
    args: { until: 'round_end' },
    reply: inMatch({ matchId: 'm-new', error: error('cancelled', 'The wait was cancelled.', { reason: 'match_restarted' }) }),
    text: 'The wait was cancelled. Board: round 6, lives 1, cash 650. The Match was restarted; call get_match.',
  },
  {
    name: 'an error code newer than this server shows the message alone',
    tool: 'start_round',
    args: {},
    reply: inMatch({ error: error('future_code', 'Something new happened.') }),
    text: 'Something new happened. Board: round 6, lives 1, cash 650.',
  },
];

describe('NextStep hint table', () => {
  for (const row of ROWS) {
    it(row.name, async () => {
      fake = new FakeBridge();
      h = await connect({ bridge: fake });
      fake.expect({ endpoint: 'run', reply: row.reply });
      const result = await h.client.callTool({ name: row.tool, arguments: row.args });
      expect(result.isError).toBe(true);
      expect(textOf(result)).toBe(row.text);
    });
  }

  it('not_settled past the retry window says to call again', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    const reply = () => {
      vi.setSystemTime(Date.now() + 6_000);
      return onScreen('loading', { error: error('not_settled', 'The game is loading.', { retryAfterMs: 500 }, true) });
    };
    fake.expect({ endpoint: 'run', reply });
    const result = await h.client.callTool({ name: 'continue_save', arguments: { map: 'Monkey Meadow' } });
    expect(textOf(result)).toBe('The game is loading. The game is loading or changing Screen; call the tool again in a moment.');
  });
});
