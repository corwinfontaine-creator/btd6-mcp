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
  /** The bridge endpoint the tool uses; run unless it is an observe read. */
  endpoint?: 'run' | 'observe';
}

const DAILY_REWARD = { title: 'Daily Reward', body: 'Collect your reward', buttons: ['Collect'] };
const LEVEL_UP = { title: 'Level Up', body: 'Rank 12', buttons: ['Next'] };
const LEVEL_UP_UNKNOWN = { title: 'Level Up', body: 'Something new!', buttons: [] };
const KNOWLEDGE_PAGE = { title: 'Monkey Knowledge Point', body: '1 Monkey Knowledge Point!', buttons: ['Continue'] };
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
    reply: onScreen('main_menu', { popup: DAILY_REWARD, error: error('unexpected_popup', 'A popup is open.', DAILY_REWARD) }),
    text: "A popup is open: 'Daily Reward': Collect your reward. Nothing was done. Read it, then call dismiss_popup with one of: Collect.",
  },
  {
    name: 'an account-decision popup is left to the user, who picks the button',
    tool: 'start_match',
    args: { map: 'Monkey Meadow', difficulty: 'Easy' },
    reply: onScreen('title', { popup: MODDED_CLIENT, error: error('unexpected_popup', 'A popup is open.', { ...MODDED_CLIENT, accountDecision: true }) }),
    text:
      "A popup is open: 'Modded Client': A modded client was detected. Nothing was done. " +
      "It is a decision about the player's account: ask the user which button to press (Continue, Logout, Close Game), then call dismiss_popup with that button and userDecision: true.",
  },
  {
    name: 'a level-up page the mod can press nothing on is left to the user to click through',
    tool: 'start_round',
    args: {},
    reply: onScreen('in_match', { popup: LEVEL_UP_UNKNOWN, error: error('unexpected_popup', 'A popup is open.', LEVEL_UP_UNKNOWN) }),
    text:
      "A popup is open: 'Level Up': Something new. Nothing was done. " +
      'It shows no button the mod can press: ask the user to click through it in the game, then call get_status.',
  },
  {
    name: 'a wait that timed out under an open popup names the dismiss_popup call',
    tool: 'dismiss_popup',
    args: { button: 'Next' },
    reply: onScreen('in_match', {
      popup: LEVEL_UP,
      error: error('wait_timeout', 'The game did not answer within 30 frames. "Level Up" is open over the game; dismiss_popup with one of: Next answers it.', { popup: LEVEL_UP }, true),
    }),
    text:
      'The game did not answer within 30 frames. "Level Up" is open over the game; dismiss_popup with one of: Next answers it. ' +
      'Nothing was undone. Answer the popup first: call dismiss_popup with one of: Next.',
  },
  {
    name: 'a wait that timed out under a page with no button leaves it to the user',
    tool: 'start_round',
    args: {},
    reply: onScreen('in_match', {
      popup: LEVEL_UP_UNKNOWN,
      error: error('wait_timeout', 'Timed out waiting for the round to start.', { popup: LEVEL_UP_UNKNOWN }, true),
    }),
    text:
      'Timed out waiting for the round to start. ' +
      'Nothing was undone. It shows no button the mod can press: ask the user to click through it in the game, then call get_status.',
  },
  {
    name: 'a wait that timed out under an account-decision popup asks the user, never names a button for Claude',
    tool: 'dismiss_popup',
    args: { button: 'Continue', userDecision: true },
    reply: onScreen('title', {
      popup: MODDED_CLIENT,
      error: error('wait_timeout', 'The game did not answer within 30 frames.', { popup: { ...MODDED_CLIENT, accountDecision: true } }, true),
    }),
    text:
      'The game did not answer within 30 frames. ' +
      "Nothing was undone. It is a decision about the player's account: ask the user which button to press (Continue, Logout, Close Game), then call dismiss_popup with that button and userDecision: true.",
  },
  {
    name: 'a press that did not close the page sends Claude to the user instead of pressing again',
    tool: 'dismiss_popup',
    args: { button: 'Continue' },
    reply: onScreen('in_match', {
      popup: KNOWLEDGE_PAGE,
      error: error('wait_timeout', 'Timed out waiting for the popup to close.', { popup: { ...KNOWLEDGE_PAGE, pressed: 'Continue' } }, true),
    }),
    text:
      'Timed out waiting for the popup to close. ' +
      'Nothing was undone. Pressing Continue did not close it: ask the user to click through it in the game, then call get_status.',
  },
  {
    name: 'dismiss_popup on a page with no button leaves it to the user',
    tool: 'dismiss_popup',
    args: { button: 'Continue' },
    reply: onScreen('in_match', {
      popup: LEVEL_UP_UNKNOWN,
      error: error('rejected_by_game', '"Level Up" shows no button the mod can press; nothing was pressed.', { reason: 'ui_changed', title: 'Level Up', buttons: [] }),
    }),
    text:
      'The game refused (ui_changed): "Level Up" shows no button the mod can press; nothing was pressed. ' +
      'It shows no button the mod can press: ask the user to click through it in the game, then call get_status.',
  },
  {
    name: 'dismiss_popup on an account-decision popup without the user\'s choice asks for it',
    tool: 'dismiss_popup',
    args: { button: 'Continue' },
    reply: onScreen('title', {
      popup: MODDED_CLIENT,
      error: error('confirmation_required', '"Modded Client" is a decision about the player\'s account. Nothing was pressed.', {
        title: 'Modded Client',
        buttons: ['Continue', 'Logout', 'Close Game'],
        reason: 'account_decision',
      }),
    }),
    text:
      "'Modded Client' is a decision about the player's account. Nothing was pressed. " +
      "Ask the user which button to press (Continue, Logout, Close Game), then call dismiss_popup with that button and userDecision: true.",
  },
  {
    name: 'an in-Match read on the title screen names both ways into a Match',
    tool: 'get_map',
    endpoint: 'observe',
    args: {},
    reply: onScreen('title', { error: error('wrong_screen', 'This needs the in_match Screen; the game is on title.', { expected: ['in_match'], actual: 'title', suggest: 'start_match' }) }),
    text: 'You are on the title Screen. Call start_match or continue_save first.',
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
    name: 'an upgrade to a Tier 5 another Tower holds names that Tower',
    tool: 'upgrade_tower',
    args: { tower: 2, to: '0-5-0' },
    reply: inMatch({
      error: error('rejected_by_game', 'Stopped at 0-4-0: only one MOAB Eliminator per Match: Bomb Shooter #1 has it.', {
        reason: 'tier5_taken',
        reachedTiers: '0-4-0',
        price: 28080,
        have: 100000,
        heldBy: 1,
      }),
    }),
    text: 'The game refused (tier5_taken): Stopped at 0-4-0: only one MOAB Eliminator per Match: Bomb Shooter #1 has it. The Tower reached 0-4-0. Board: round 6, lives 1, cash 650. Only one Tower of a Tower Type may hold each Tier 5 in a Match; get_tower shows which Upgrade Paths are still open.',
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
    // Live, 58.2: a Sandbox Match reports its Rounds as running from the start (AreRoundsActive).
    name: 'a Round asked for while one runs',
    tool: 'play_round',
    args: {},
    reply: inMatch({ error: error('rejected_by_game', 'Round 1 is already running.', { reason: 'not_ready' }) }),
    text: 'The game refused (not_ready): Round 1 is already running. Board: round 6, lives 1, cash 650. Wait for the running Round to end with wait_for, then retry. In Sandbox the game counts a Round as running all Match long, so no Round can be started there.',
  },
  {
    name: 'an Ability Target the game refused',
    tool: 'use_ability',
    args: { tower: 3, onTower: 9 },
    reply: inMatch({ error: error('rejected_by_game', 'The game refused Overclock on Tower #9.', { reason: 'invalid_target', tower: 3, validTargets: [3, 5] }) }),
    text: 'The game refused (invalid_target): The game refused Overclock on Tower #9. Board: round 6, lives 1, cash 650. Pick a valid target (#3, #5); get_tower with tower 3 lists them.',
  },
  {
    name: 'a target the mod refused before pressing anything does not blame the game',
    tool: 'use_ability',
    args: { tower: 3, onTower: 99 },
    reply: inMatch({ error: error('rejected_by_game', 'There is no Tower #99 to use Overclock on.', { reason: 'invalid_target', refusedBy: 'mod', tower: 3, validTargets: [3, 5] }) }),
    text: 'Nothing reached the game (invalid_target): There is no Tower #99 to use Overclock on. Board: round 6, lives 1, cash 650. Pick a valid target (#3, #5); get_tower with tower 3 lists them.',
  },
  {
    name: 'an Ability Target the mod cannot drive yet points at other Abilities, not a broken build',
    tool: 'use_ability',
    args: { tower: 3, at: { x: 0, y: 40 } },
    reply: inMatch({
      error: error('unsupported', 'use_ability cannot use Darkshift yet (RepositionTowerInput): built but has not run live.', {
        capability: 'prim.PrimeAbility.RepositionTowerInput',
        reason: 'built but has not run live',
        unproven: true,
      }),
    }),
    text: 'use_ability cannot use Darkshift yet (RepositionTowerInput): built but has not run live. Board: round 6, lives 1, cash 650. use_ability cannot use this Ability yet; nothing was pressed, and other Abilities and tools still work.',
  },
  {
    name: 'an Ability the mod has not mapped points at other Abilities, not a broken build',
    tool: 'use_ability',
    args: { tower: 3 },
    reply: inMatch({ error: error('unsupported', 'use_ability cannot use Ambush Tech (AmbushTechInput): opened by the Tech Bot\'s own button.', { capability: 'prim.PrimeAbility.other', reason: "opened by the Tech Bot's own button" }) }),
    text: "use_ability cannot use Ambush Tech (AmbushTechInput): opened by the Tech Bot's own button. Board: round 6, lives 1, cash 650. use_ability cannot use this Ability yet; nothing was pressed, and other Abilities and tools still work.",
  },
  {
    name: 'an Ability Target the game build broke says so, so the caller reports it',
    tool: 'use_ability',
    args: { tower: 3, onTower: 5 },
    reply: inMatch({
      error: error('unsupported', 'This game build does not support prim.PrimeAbility.OverclockInput: OverclockInput.CursorUp not found', {
        capability: 'prim.PrimeAbility.OverclockInput',
        reason: 'OverclockInput.CursorUp not found',
      }),
    }),
    text: 'This game build does not support prim.PrimeAbility.OverclockInput: OverclockInput.CursorUp not found. Board: round 6, lives 1, cash 650. This game build broke that part of the mod; other tools still work, and get_status lists what is degraded.',
  },
  {
    name: 'a Power the game refused off the Track is not called a Tower, and says where it goes',
    tool: 'use_power',
    args: { power: 'RoadSpikes', at: { x: 0, y: 60 } },
    reply: inMatch({
      error: error('rejected_by_game', 'The game refused RoadSpikes at (0, 60): not a point on the Track, so the game kept its power mode open. Nothing was used.', {
        reason: 'invalid_placement', power: 'RoadSpikes', input: 'track', ownedBefore: 2, ownedAfter: 2,
      }),
    }),
    text: 'The game refused (invalid_placement): The game refused RoadSpikes at (0, 60): not a point on the Track, so the game kept its power mode open. Nothing was used. Board: round 6, lives 1, cash 650. Road Spikes, Glue Trap, MOAB Mine and Camo Trap go on the Track; get_map shows where it runs.',
  },
  {
    name: 'a Totem the game refused says to pick a spot a Tower could stand on',
    tool: 'use_power',
    args: { power: 'EnergisingTotem', at: { x: 0, y: 0 } },
    reply: inMatch({
      error: error('rejected_by_game', 'The game refused EnergisingTotem at (0, 0): it cannot stand there, so the game kept its placement mode open. Nothing was used.', {
        reason: 'invalid_placement', power: 'EnergisingTotem', input: 'placement', ownedBefore: 3, ownedAfter: 3,
      }),
    }),
    text: 'The game refused (invalid_placement): The game refused EnergisingTotem at (0, 0): it cannot stand there, so the game kept its placement mode open. Nothing was used. Board: round 6, lives 1, cash 650. Pick a spot a Tower could stand on: check_placement helps.',
  },
  {
    name: 'a Power input class not yet proven live points at other tools, not a broken build',
    tool: 'use_power',
    args: { power: 'MonkeyBoost' },
    reply: inMatch({
      error: error('unsupported', 'use_power cannot use MonkeyBoost yet (instant): built but has not run live.', {
        capability: 'prim.PrimePower.instant', reason: 'built but has not run live', power: 'MonkeyBoost', input: 'instant', unproven: true,
      }),
    }),
    text: 'use_power cannot use MonkeyBoost yet (instant): built but has not run live. Board: round 6, lives 1, cash 650. use_power cannot use this Power yet; nothing was primed, and other tools still work.',
  },
  {
    name: 'a prime that did not take says where the pointer must be',
    tool: 'use_power',
    args: { power: 'RoadSpikes', at: { x: -80, y: 0 } },
    reply: inMatch({
      error: error('rejected_by_game', 'The game did not prime RoadSpikes: the game did not enter its power mode: it does so only while the pointer is over the map, outside the Powers menu. Nothing was used.', {
        reason: 'ui_changed', power: 'RoadSpikes', input: 'track',
        raw: 'the game did not enter its power mode: it does so only while the pointer is over the map, outside the Powers menu',
      }),
    }),
    text: 'The game refused (ui_changed): The game did not prime RoadSpikes: the game did not enter its power mode: it does so only while the pointer is over the map, outside the Powers menu. Nothing was used. Board: round 6, lives 1, cash 650. Ask the user to move the mouse over the map in the game window, then retry.',
  },
  {
    name: 'a Power with no button to press asks for the Powers menu, not the mouse',
    tool: 'use_power',
    args: { power: 'MonkeyBoost' },
    reply: inMatch({
      error: error('rejected_by_game', 'The game did not prime MonkeyBoost: no Power button for MonkeyBoost (open the Powers menu first). Nothing was used.', {
        reason: 'ui_changed', power: 'MonkeyBoost', input: 'instant', raw: 'no Power button for MonkeyBoost (open the Powers menu first)',
      }),
    }),
    text: 'The game refused (ui_changed): The game did not prime MonkeyBoost: no Power button for MonkeyBoost (open the Powers menu first). Nothing was used. Board: round 6, lives 1, cash 650. Ask the user to open the Powers menu in the game, then retry.',
  },
  {
    name: 'a Power the game models differently from the mod is a mod update, not the user',
    tool: 'use_power',
    args: { power: 'EnergisingTotem', at: { x: 130, y: 90 } },
    reply: inMatch({
      error: error('rejected_by_game', "The game did not prime EnergisingTotem: the game's EnergisingTotem places no Tower, not what the mod maps (placement). Nothing was used.", {
        reason: 'ui_changed', power: 'EnergisingTotem', input: 'placement', raw: "the game's EnergisingTotem places no Tower, not what the mod maps (placement)",
      }),
    }),
    text: "The game refused (ui_changed): The game did not prime EnergisingTotem: the game's EnergisingTotem places no Tower, not what the mod maps (placement). Nothing was used. Board: round 6, lives 1, cash 650. The game layout changed and the mod needs an update; nothing was pressed.",
  },
  {
    name: 'a popup button that would not press',
    tool: 'dismiss_popup',
    args: { button: 'Continue', userDecision: true },
    reply: onScreen('loading', { error: error('rejected_by_game', 'The game did not press popup:Continue.', { reason: 'not_ready' }) }),
    text: 'The game refused (not_ready): The game did not press popup:Continue. The popup is still opening; call dismiss_popup again in a moment.',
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
      fake.expect({ endpoint: row.endpoint ?? 'run', reply: row.reply });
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
