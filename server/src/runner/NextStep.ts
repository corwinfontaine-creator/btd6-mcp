/**
 * NextStep (design §1.2): error code and Screen → the tool to call next. The
 * mod reports facts; only the server knows tool names.
 */
import type { ScreenView } from '../protocol/types.js';
import { powerNames } from '../tools/powers.js';
import { num, place, pos } from './words.js';

export interface HintError {
  code: string;
  message?: string;
  details?: Record<string, unknown> | null | undefined;
}

/** Plan names the mod may suggest, as the tools Claude calls. */
const PLAN_TOOLS: Record<string, string> = {
  quit: 'quit_to_menu',
  restart: 'restart_match',
  freeplay: 'enter_freeplay',
  defeat_continue: 'continue_after_defeat',
  press_popup: 'dismiss_popup',
  hero_panel: 'use_hero_panel',
  place_insta: 'place_insta_monkey',
  await: 'wait_for',
  capture: 'screenshot',
};

const MENU_SCREENS = ['title', 'main_menu', 'map_select', 'difficulty_select', 'mode_select', 'hero_select', 'monkey_knowledge', 'store', 'other_menu'];

function toolFor(plan: string): string {
  return PLAN_TOOLS[plan] ?? plan;
}

function list(value: unknown): unknown[] {
  return Array.isArray(value) ? value : [];
}

function wrongScreen(details: Record<string, unknown>, screen: ScreenView | undefined): string {
  const actual = typeof details.actual === 'string' ? details.actual : (screen?.id ?? 'unknown');
  const expected = list(details.expected).map(String);
  const where = `You are ${place(actual)}.`;
  if (details.suggest === 'start_match') return `${where} Call start_match or continue_save first.`;
  if (typeof details.suggest === 'string') return `${where} Call ${toolFor(details.suggest)} first.`;
  if (expected.includes('in_match')) return `${where} Call start_match or continue_save first.`;
  if (expected.includes('victory')) return `${where} That needs the victory Screen: win the Match first.`;
  if (expected.includes('defeat')) return `${where} That needs the defeat Screen.`;
  if (actual === 'in_match' || actual === 'victory' || actual === 'defeat') {
    if (expected.some((e) => MENU_SCREENS.includes(e))) return `${where} Call quit_to_menu first.`;
  }
  return where;
}

function rejected(details: Record<string, unknown>, tool: string): string {
  switch (details.reason) {
    case 'cannot_afford':
      return 'Earn more Cash first (play_round), then retry.';
    case 'invalid_placement': {
      if (tool === 'use_power')
        return details.input === 'track'
          ? `${powerNames('track')} go on the Track; get_map shows where it runs.`
          : 'Pick a spot a Tower could stand on: check_placement helps.';
      const nearest = list(details.nearest) as Array<{ x: number; y: number }>;
      if (nearest.length > 0) return `Retry ${tool} at one of these: ${nearest.map(pos).join(', ')}.`;
      return 'Pick another spot: check_placement or screenshot helps.';
    }
    case 'locked':
      return 'It is locked in the Profile; get_profile lists the Unlocks.';
    case 'not_ready':
      if (tool === 'dismiss_popup') return 'The popup is still opening; call dismiss_popup again in a moment.';
      if (tool === 'play_round' || tool === 'start_round')
        // Live, 58.2: in Sandbox the game's AreRoundsActive() is true for the whole Match.
        return 'Wait for the running Round to end with wait_for, then retry. In Sandbox the game counts a Round as running all Match long, so no Round can be started there.';
      return 'It is not ready yet; get_tower shows the cooldown.';
    case 'none_owned':
      return 'None is owned; get_profile lists owned Powers and Insta Monkeys.';
    case 'tower_limit':
      return 'This Mode allows no more of that Tower Type.';
    case 'tier_blocked':
      return 'The other Upgrade Paths block that Tier; get_tower shows which paths are open.';
    case 'invalid_target': {
      const valid = list(details.validTargets).map((id) => `#${id}`);
      const tower = typeof details.tower === 'number' ? ` with tower ${details.tower}` : '';
      return `Pick a valid target${valid.length > 0 ? ` (${valid.join(', ')})` : ''}; get_tower${tower} lists them.`;
    }
    case 'tier5_taken':
      return 'Only one Tower of a Tower Type may hold each Tier 5 in a Match; get_tower shows which Upgrade Paths are still open.';
    case 'ui_changed':
      if (tool === 'use_power') {
        // The mod's own words say which: no Power button (the Powers menu is closed), or, research 10
        // section 2.1, a prime that did not take (the game enters power mode only while the real
        // pointer is over the map). Anything else (the game models the Power differently) needs a mod update.
        const raw = typeof details.raw === 'string' ? details.raw : '';
        if (raw.includes('open the Powers menu')) return 'Ask the user to open the Powers menu in the game, then retry.';
        if (raw.includes('pointer')) return 'Ask the user to move the mouse over the map in the game window, then retry.';
      }
      // dismiss_popup on a page with no button: the mod knows no handler, so the user clicks through it.
      if (tool === 'dismiss_popup' && Array.isArray(details.buttons) && details.buttons.length === 0) return answerPopup([], '');
      return 'The game layout changed and the mod needs an update; nothing was pressed.';
    default:
      return '';
  }
}

/** How to answer a popup: dismiss_popup with one of its buttons, or the user's click when it shows none. */
function answerPopup(buttons: string[], lead: string): string {
  if (buttons.length === 0) return 'It shows no button the mod can press: ask the user to click through it in the game, then call get_status.';
  return `${lead} dismiss_popup with one of: ${buttons.join(', ')}.`;
}

/** An account-decision popup: the user picks the button, then dismiss_popup says so. */
function askUser(buttons: string[]): string {
  return `ask the user which button to press (${buttons.join(', ')}), then call dismiss_popup with that button and userDecision: true.`;
}

export function hint(error: HintError, screen: ScreenView | undefined, tool: string): string {
  const d = error.details ?? {};
  switch (error.code) {
    case 'wrong_screen':
      return wrongScreen(d, screen);
    case 'not_settled':
      return 'The game is loading or changing Screen; call the tool again in a moment.';
    case 'unexpected_popup': {
      const buttons = list(d.buttons ?? screen?.popup?.buttons).map(String);
      if (d.accountDecision === true) return `It is a decision about the player's account: ${askUser(buttons)}`;
      return answerPopup(buttons, 'Read it, then call');
    }
    case 'busy':
      return 'Another Action is still running; wait for it (wait_for) and retry.';
    case 'refused_flaggable_mode':
      return 'get_match and screenshot still work.';
    case 'unknown_name': {
      const suggestions = list(d.suggestions).map(String);
      const kind = typeof d.kind === 'string' ? d.kind : '';
      const lookup = kind === 'map' ? 'Check the Map name' : kind === 'power' ? 'get_profile lists owned Powers' : 'list_tower_types lists the names';
      return suggestions.length > 0 ? `Did you mean: ${suggestions.join(', ')}? ${lookup}.` : `${lookup}.`;
    }
    case 'rejected_by_game':
      return rejected(d, tool);
    case 'confirmation_required': {
      if (d.reason === 'account_decision') {
        const buttons = list(d.buttons ?? screen?.popup?.buttons).map(String);
        const ask = askUser(buttons);
        return ask.charAt(0).toUpperCase() + ask.slice(1);
      }
      const quote = d.quote as { quoteId?: string; expiresInSec?: number } | undefined;
      return `Call ${tool} again with confirm: true, quoteId: ${quote?.quoteId ?? '?'} within ${num(quote?.expiresInSec ?? 120)} s.`;
    }
    case 'quote_expired':
    case 'price_changed': {
      const quote = d.quote as { quoteId?: string; expiresInSec?: number } | undefined;
      return `Tell the user the new price; if they agree, call ${tool} with confirm: true, quoteId: ${quote?.quoteId ?? '?'} within ${num(quote?.expiresInSec ?? 120)} s.`;
    }
    case 'save_exists':
      return `Call continue_save to resume it, or start_match with onSave: "overwrite" to replace it (ask the user first).`;
    case 'unsupported':
      // An Ability Target or a Power the mod has not mapped (prim.PrimeAbility.other,
      // prim.PrimePower.other), or built but not yet proven live (unproven: true): nothing is
      // broken. Any other degraded capability, Ability Targets and Powers included, is a game
      // build that broke part of the mod.
      if (tool === 'use_power' && (d.unproven === true || d.capability === 'prim.PrimePower.other'))
        return 'use_power cannot use this Power yet; nothing was primed, and other tools still work.';
      if (d.unproven === true || d.capability === 'prim.PrimeAbility.other')
        return 'use_ability cannot use this Ability yet; nothing was pressed, and other Abilities and tools still work.';
      return 'This game build broke that part of the mod; other tools still work, and get_status lists what is degraded.';
    case 'unsupported_by_mod':
      return 'Update the btd6-mcp mod to use this tool.';
    case 'wait_timeout': {
      // The mod names a popup or full-screen overlay open over the game: it pauses the game.
      const popup = d.popup as { buttons?: unknown; accountDecision?: unknown; pressed?: unknown } | undefined;
      if (popup === undefined) return 'Nothing was undone; call wait_for to keep waiting.';
      const buttons = list(popup.buttons).map(String);
      // dismiss_popup's own press did not close it: pressing again would loop, so the user clicks through.
      if (typeof popup.pressed === 'string') return `Nothing was undone. Pressing ${popup.pressed} did not close it: ask the user to click through it in the game, then call get_status.`;
      if (popup.accountDecision === true) return `Nothing was undone. It is a decision about the player's account: ${askUser(buttons)}`;
      return `Nothing was undone. ${answerPopup(buttons, 'Answer the popup first: call')}`;
    }
    case 'cancelled':
      switch (d.reason) {
        case 'match_restarted':
          return 'The Match was restarted; call get_match.';
        case 'match_quit':
          return 'The Match was quit; call get_status.';
        case 'mod_restarted':
          return 'The mod restarted; call get_status.';
        default:
          return '';
      }
    case 'game_exception':
      return 'Call get_match to see what happened before retrying.';
    case 'mod_not_running':
      return 'Start Bloons TD 6 with the btd6-mcp mod installed, then call get_status.';
    case 'token_mismatch':
      return 'Restart the game so the mod rewrites connection.json, or fix BTD6_MCP_TOKEN.';
    case 'wiki_page_missing':
      return 'Call search_wiki to find its exact title.';
    case 'wiki_section_missing':
      return 'Call read_wiki with only the page to list its sections.';
    case 'wiki_unavailable':
      return 'Call search_wiki or read_wiki again in a minute, or go on without the wiki.';
    case 'protocol_mismatch':
      return 'The mod and this server speak different protocol versions; update both.';
    default:
      return '';
  }
}
