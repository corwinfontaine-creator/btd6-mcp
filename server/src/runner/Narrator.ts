/**
 * Narrator (design §1.2): turns an envelope into a Turn Report. It keeps the
 * last board seen per Match id and reports the difference: Towers added, sold
 * or upgraded, Hero Level changes, Abilities now ready, Cash/Lives/Round
 * deltas, including changes Claude did not cause; and "affordable now" from
 * the board's next-tier prices. The full board goes only in structuredContent.
 */
import type { BoardView, Envelope, ErrorBody, Hello, TowerView } from '../protocol/types.js';
import { hint } from './NextStep.js';
import { PATH_NAMES, PURCHASE_KINDS, article, currency, num, place, pos, spaced, standing } from './words.js';

export interface Call {
  tool: string;
  args: Record<string, unknown>;
}

export interface Report {
  text: string;
  structured: Record<string, unknown>;
  isError: boolean;
}

/** Errors that are a normal answer, not a failure. */
const SOFT_ERRORS = new Set(['confirmation_required']);

/** Tools whose report is a Round Report. */
const ROUND_TOOLS = new Set(['play_round', 'wait_for']);

type Result = Record<string, unknown>;

function asResult(value: unknown): Result {
  return value && typeof value === 'object' && !Array.isArray(value) ? (value as Result) : {};
}

function n(value: unknown): number | undefined {
  return typeof value === 'number' ? value : undefined;
}

function s(value: unknown): string | undefined {
  return typeof value === 'string' ? value : undefined;
}

function towerName(t: Pick<TowerView, 'type' | 'id'>): string {
  return `${spaced(t.type)} #${t.id}`;
}

/** A Tower the board does not show (yet): its Type, and its Id when the result gave one. */
function unseenTower(type: string | undefined, id: number | undefined): string {
  const name = spaced(type ?? 'Tower');
  return id === undefined ? name : `${name} #${id}`;
}

function nextPrices(t: TowerView): string {
  const parts = t.next.flatMap((price, i) => (price === null || price === undefined ? [] : [`${PATH_NAMES[i] ?? i} ${num(price)}`]));
  return parts.length > 0 ? `Next: ${parts.join(', ')}.` : 'No further upgrades.';
}

function affordable(b: BoardView): string {
  const items: string[] = [];
  for (const t of b.towers) {
    const paths = t.next.flatMap((price, i) => (price !== null && price !== undefined && price <= b.cash ? [`${PATH_NAMES[i] ?? i} ${num(price)}`] : []));
    if (paths.length > 0) items.push(`#${t.id} ${paths.join(', ')}`);
  }
  const hero = b.hero;
  if (hero?.levelUpPrice !== null && hero?.levelUpPrice !== undefined && hero.levelUpPrice <= b.cash) {
    items.push(`${spaced(hero.type)} level up ${num(hero.levelUpPrice)}`);
  }
  return items.length > 0 ? `Affordable: ${items.join('; ')}.` : '';
}

function modeLine(env: Envelope): string {
  const mode = env.screen.mode;
  if (!mode) return '';
  const map = s(mode.mapName) ?? spaced(mode.map);
  return `${map}, ${mode.difficulty}, ${mode.mode}`;
}

function roundLine(env: Envelope, b: BoardView, withLast: boolean): string {
  const state = env.screen.phase === 'round_running' ? 'running' : 'next';
  return withLast ? `Round ${b.round} of ${b.lastRound} ${state}.` : `Round ${b.round} ${state}.`;
}

/** The opening summary of a Match: what a report says the first time it sees a Match id. */
function intro(env: Envelope, b: BoardView): string[] {
  const parts: string[] = [];
  const mode = modeLine(env);
  parts.push(mode ? `Match ${env.match?.id}: ${mode}.` : `Match ${env.match?.id}.`);
  if (env.screen.id === 'victory') parts.push('Victory.');
  if (env.screen.id === 'defeat') parts.push('Defeat.');
  parts.push(roundLine(env, b, true));
  parts.push(`Cash ${num(b.cash)}, Lives ${num(b.lives)}.`);
  parts.push(b.towers.length === 0 ? 'No Towers.' : `Towers: ${b.towers.map((t) => `${towerName(t)} ${standing(t)} at ${pos(t.at)}`).join(', ')}.`);
  if (b.hero) parts.push(`Hero ${spaced(b.hero.type)} level ${b.hero.level}.`);
  return parts;
}

/** Tower Ids the call itself acted on; their changes are the outcome, not news. */
function focalIds(call: Call, result: Result): Set<number> {
  const ids = new Set<number>();
  const towerId = n(result.towerId);
  if (towerId !== undefined) ids.add(towerId);
  const tower = n(call.args.tower);
  if (tower !== undefined) ids.add(tower);
  return ids;
}

/** Changes on the board the call did not cause. */
function news(call: Call, result: Result, prev: BoardView, b: BoardView): string[] {
  const focal = focalIds(call, result);
  const before = new Map(prev.towers.map((t) => [t.id, t]));
  const after = new Map(b.towers.map((t) => [t.id, t]));
  const parts: string[] = [];
  for (const t of b.towers) {
    const old = before.get(t.id);
    if (!old) {
      if (!focal.has(t.id)) parts.push(`New: ${towerName(t)} at ${pos(t.at)}.`);
    } else if (old.tiers !== t.tiers && !focal.has(t.id)) {
      parts.push(`${towerName(t)} is now ${t.tiers}.`);
    }
    const wasReady = new Set(old?.abilitiesReady ?? []);
    for (const ability of t.abilitiesReady) {
      if (!wasReady.has(ability)) parts.push(`Ready: ${towerName(t)} ${spaced(ability)}.`);
    }
  }
  for (const t of prev.towers) {
    if (!after.has(t.id) && !focal.has(t.id)) parts.push(`Gone: ${towerName(t)}.`);
  }
  if (b.hero && prev.hero && b.hero.level > prev.hero.level) {
    parts.push(`${spaced(b.hero.type)} reached Hero Level ${b.hero.level}.`);
  }
  return parts;
}

/** The Cash change the call's own result explains (a spend or a refund). */
function explainedCash(result: Result): number | undefined {
  const cost = n(result.cost) ?? n(result.spent);
  if (cost !== undefined) return -cost;
  const refund = n(result.refund);
  if (refund !== undefined) return refund;
  return undefined;
}

function deltas(call: Call, env: Envelope, result: Result, prev: BoardView, b: BoardView): string[] {
  const parts: string[] = [];
  const roundReport = ROUND_TOOLS.has(call.tool) && typeof result.ended === 'string' && result.ended !== 'no_round_running';
  if (roundReport) {
    const lost = n(result.livesLost) ?? prev.lives - b.lives;
    parts.push(`Lives ${num(b.lives)} (lost ${num(lost)}).`);
    parts.push(prev.cash === b.cash ? `Cash ${num(b.cash)}.` : `Cash ${num(prev.cash)} → ${num(b.cash)}.`);
    if (result.ended === 'round_end') parts.push(roundLine(env, b, false));
  } else {
    if (prev.cash !== b.cash) {
      const explained = explainedCash(result);
      parts.push(explained !== undefined && b.cash - prev.cash === explained ? `Cash ${num(b.cash)}.` : `Cash ${num(prev.cash)} → ${num(b.cash)}.`);
    }
    if (prev.lives !== b.lives) parts.push(`Lives ${num(prev.lives)} → ${num(b.lives)}.`);
    if (prev.round !== b.round) parts.push(roundLine(env, b, false));
  }
  if (['place_tower', 'upgrade_tower', 'place_insta_monkey'].includes(call.tool)) {
    const id = n(result.towerId) ?? n(call.args.tower);
    const t = b.towers.find((x) => x.id === id);
    if (t) parts.push(nextPrices(t));
  }
  parts.push(...news(call, result, prev, b));
  if (roundReport) parts.push(affordable(b));
  return parts;
}

function itemLabel(call: Call, quoteItem: string | undefined): string {
  if (call.tool === 'continue_after_defeat') return 'Continuing after defeat';
  const item = asResult(call.args.item);
  const kind = PURCHASE_KINDS[s(item.kind) ?? ''] ?? 'Item';
  return `${kind} '${spaced(quoteItem ?? s(item.id) ?? '?')}'`;
}

function quoteLine(call: Call, quote: Result): string {
  const price = n(quote.price) ?? 0;
  const code = s(quote.currency) ?? '';
  return `${itemLabel(call, s(quote.item))} costs ${currency(code, price)} (you have ${num(n(quote.balance) ?? 0)}, after: ${num(n(quote.balanceAfter) ?? 0)}).`;
}

function errorText(call: Call, error: ErrorBody, env: Envelope, prev: BoardView | undefined): string[] {
  const d = asResult(error.details);
  switch (error.code) {
    case 'refused_flaggable_mode': {
      const mode = (s(d.mode) ?? env.screen.mode?.mode ?? 'event').toLowerCase();
      return [`Refused: this is ${article(mode)}, a Flaggable Mode. Ninja Kiwi flags accounts that use a modded client here, so btd6-mcp only reads.`];
    }
    case 'confirmation_required':
      if (d.reason === 'account_decision') {
        const title = s(d.title) ?? env.screen.popup?.title ?? 'This popup';
        return [`'${title}' is a decision about the player's account. Nothing was pressed.`];
      }
      return [quoteLine(call, asResult(d.quote)), 'Nothing bought.'];
    case 'price_changed':
      return ['The price changed.', quoteLine(call, asResult(d.quote)), 'Nothing bought.'];
    case 'quote_expired':
      return ['The quote expired.', quoteLine(call, asResult(d.quote)), 'Nothing bought.'];
    case 'rejected_by_game': {
      const parts: string[] = [];
      if (d.reason === 'cannot_afford') {
        parts.push(`Not enough Cash: it costs ${num(n(d.price) ?? 0)}, you have ${num(n(d.have) ?? 0)}.`);
      } else if (d.reason === 'invalid_placement' && call.tool !== 'use_power') {
        const at = call.args.at as { x: number; y: number } | undefined;
        parts.push(`${spaced(s(call.args.towerType) ?? 'That Tower')} cannot stand at ${at ? pos(at) : 'that spot'}.`);
      } else if (d.refusedBy === 'mod') {
        // The mod refused it from what the game reported, before pressing anything.
        parts.push(`Nothing reached the game (${s(d.reason) ?? 'other'}): ${error.message}`.replace(/:\s*$/, '.'));
      } else {
        parts.push(`The game refused (${s(d.reason) ?? 'other'}): ${error.message}`.replace(/:\s*$/, '.'));
      }
      if (typeof d.reachedTiers === 'string') {
        const id = n(call.args.tower);
        const t = prev?.towers.find((x) => x.id === id) ?? env.board?.towers.find((x) => x.id === id);
        parts.push(`${t ? towerName(t) : 'The Tower'} reached ${d.reachedTiers}.`);
      }
      return parts;
    }
    case 'unexpected_popup': {
      const title = s(d.title) ?? env.screen.popup?.title ?? '';
      const body = s(d.body) ?? env.screen.popup?.body ?? '';
      return [`A popup is open: '${title}'${body ? `: ${body.trim().replace(/[.!?]$/, '')}` : ''}. Nothing was done.`];
    }
    case 'wrong_screen':
      return [];
    default:
      return [error.message.trim().replace(/([^.!?])$/, '$1.')];
  }
}

function outcome(call: Call, env: Envelope, result: Result, prev: BoardView | undefined): string[] {
  const b = env.board ?? undefined;
  const byId = (id: number | undefined) => (id === undefined ? undefined : (b?.towers.find((t) => t.id === id) ?? prev?.towers.find((t) => t.id === id)));
  const args = call.args;
  switch (call.tool) {
    case 'place_tower': {
      const t = byId(n(result.towerId));
      const at = t?.at ?? (args.at as { x: number; y: number });
      const name = t ? towerName(t) : unseenTower(s(args.towerType), n(result.towerId));
      return [`Placed ${name} at ${pos(at)} for ${num(n(result.cost) ?? 0)}.`];
    }
    case 'place_insta_monkey': {
      const t = byId(n(result.towerId));
      const name = t ? towerName(t) : unseenTower(s(args.towerType), n(result.towerId));
      return [`Placed Insta Monkey ${name} ${s(args.tiers) ?? ''} at ${pos(t?.at ?? (args.at as { x: number; y: number }))}.`.replace('  ', ' ')];
    }
    case 'upgrade_tower': {
      const t = byId(n(args.tower));
      const name = t ? towerName(t) : `Tower #${n(args.tower)}`;
      if (args.to === 'paragon') {
        const degree = n(result.degree) ?? t?.paragonDegree;
        return [`Made ${name} a Paragon${degree ? ` (degree ${degree})` : ''} for ${num(n(result.spent) ?? 0)}.`];
      }
      return [`Upgraded ${name} to ${s(result.tiers) ?? s(args.to)} for ${num(n(result.spent) ?? 0)}.`];
    }
    case 'sell_tower': {
      const t = prev?.towers.find((x) => x.id === n(args.tower));
      return [`Sold ${t ? towerName(t) : `Tower #${n(args.tower)}`} for ${num(n(result.refund) ?? 0)}.`];
    }
    case 'set_targeting': {
      const t = byId(n(args.tower));
      const name = t ? towerName(t) : `Tower #${n(args.tower)}`;
      const parts: string[] = [];
      const targeting = s(result.targeting) ?? t?.targeting ?? s(args.targeting);
      if (targeting) parts.push(`${name} targets ${targeting}.`);
      if (args.at) parts.push(`Target point ${pos(args.at as { x: number; y: number })}.`);
      return parts;
    }
    case 'use_ability': {
      const t = byId(n(args.tower));
      // The display name get_tower shows; the id is the game's model name.
      const name = s(result.name);
      const id = s(result.ability) ?? s(args.ability);
      const ability = name ?? (id ? spaced(id) : undefined);
      // The Tower it went on and the point, as the game read them back (the result), never the
      // ones asked for. When the mod could not read the game's record (readBack: false), what was
      // asked is named, marked unconfirmed.
      const unconfirmed = result.readBack === false;
      const onId = n(result.onTower) ?? (unconfirmed ? n(args.onTower) : undefined);
      const on = onId === undefined ? undefined : byId(onId);
      const self = onId !== undefined && onId === n(args.tower);
      const onText = onId === undefined ? '' : self ? ' on itself' : ` on ${on ? towerName(on) : `Tower #${onId}`}`;
      const point = (result.at ?? (unconfirmed ? args.at : undefined)) as { x: number; y: number } | undefined;
      // Redeploy: a Tower, then where it went. A Tower picked by position needs no point.
      const atText = !point ? '' : onId !== undefined ? (args.onTower !== undefined && args.at !== undefined ? `, to ${pos(point)}` : '') : ` at ${pos(point)}`;
      const caveat = unconfirmed ? ' (as asked; the game did not confirm the target)' : '';
      return [`Used ${ability ?? 'the Ability'} of ${t ? towerName(t) : `Tower #${n(args.tower)}`}${onText}${atText}${caveat}.`];
    }
    case 'use_hero_panel':
      return [`Used ${spaced(s(result.control) ?? s(args.control) ?? 'the control')}${args.item ? ` (${spaced(String(args.item))})` : ''}.`];
    case 'use_power': {
      const name = spaced(s(result.power) ?? s(args.power) ?? 'the Power');
      // Where it went, as the game read it back (the result); a point the mod could not read back
      // (readBack: false) is the one asked for, marked unconfirmed.
      const unconfirmed = result.readBack === false;
      const point = (result.at ?? (unconfirmed ? args.at : undefined)) as { x: number; y: number } | undefined;
      const placed = n(result.towerId);
      const t = byId(placed);
      const where = placed !== undefined ? `: ${t ? towerName(t) : `Tower #${placed}`}${point ? ` at ${pos(point)}` : ''}` : point ? ` at ${pos(point)}` : '';
      const caveat = unconfirmed ? ' (as asked; the game did not confirm the point)' : '';
      const left = n(result.remaining);
      // The game takes a Power off the Profile itself, and some modes (Sandbox) may not.
      const profile = result.consumed === 0 ? ` The game did not take it off the Profile${left !== undefined ? ` (${num(left)} left)` : ''}.` : left !== undefined ? ` ${num(left)} left.` : '';
      // A Profile change the mod did not expect, reported with the use (never as a refusal).
      const anomaly = s(result.anomaly) ? ` ${s(result.anomaly)}` : '';
      return [`Used ${name}${where}${caveat}.${profile}${anomaly}`];
    }
    case 'play_round':
    case 'wait_for': {
      const round = n(result.round) ?? b?.round;
      if (result.ended === 'victory') return [`Victory: Round ${round} done, the Match is won.`];
      if (result.ended === 'defeat') return [`Defeat on Round ${round}.`];
      if (result.ended === 'round_end') return [`Round ${round} done.`];
      if (result.ended === 'no_round_running')
        return [`No Round is running: Round ${round} was the last to finish. Call play_round or start_round to start Round ${b?.round ?? (round ?? 0) + 1}.`];
      if (b) return [`Round ${b.round} started.`];
      return [];
    }
    case 'start_round':
      return b ? [`Round ${b.round} started.`] : ['Round started.'];
    case 'set_speed':
      return b ? [`Fast forward ${b.speed === 'fast' ? 'on' : 'off'}, auto-start ${b.autoStart ? 'on' : 'off'}.`] : [];
    case 'check_placement': {
      const at = args.at as { x: number; y: number };
      const name = spaced(s(result.type) ?? s(args.towerType) ?? 'Tower');
      if (result.canPlace) return [`${name} can stand at ${pos(at)}${n(result.cost) !== undefined ? ` for ${num(n(result.cost)!)}` : ''}.`];
      const nearest = Array.isArray(result.nearest) ? (result.nearest as Array<{ x: number; y: number }>) : [];
      return [
        `${name} cannot stand at ${pos(at)}${s(result.reason) ? ` (${s(result.reason)})` : ''}.`,
        nearest.length > 0 ? `Nearest valid: ${nearest.map(pos).join(', ')}.` : '',
      ];
    }
    case 'continue_save':
      return ['Continued the saved Match.'];
    case 'restart_match':
      return ['Restarted.'];
    case 'enter_freeplay':
      return ['Entered Freeplay.'];
    case 'quit_to_menu':
      return [`Left the Match; now ${place(env.screen.id)}.`];
    case 'choose_hero': {
      const hero = spaced(s(result.hero) ?? s(args.hero) ?? '?');
      if (result.alreadySelected === true) return [`Hero for new Matches: ${hero}, already the Selected Hero.`];
      return [
        `Hero for new Matches: ${hero}.`,
        result.confirmedBy === 'select_button_gone' ? "Only the select button closing confirmed it: the Profile's Selected Hero could not be read." : '',
      ];
    }
    case 'dismiss_popup':
      return [`Pressed '${s(args.button)}'.`];
    case 'purchase': {
      const spent = n(result.spent) ?? 0;
      const before = n(result.balanceBefore);
      const after = n(result.balanceAfter);
      const code = s(result.currency);
      const line = `Bought ${itemLabel(call, s(result.item))} for ${code ? currency(code, spent) : num(spent)}.`;
      return [line, before !== undefined && after !== undefined ? `Balance ${num(before)} → ${num(after)}.` : ''];
    }
    case 'continue_after_defeat':
      return [`Continued after defeat for ${currency('MonkeyMoney', n(result.spent) ?? 0)}.`];
    default:
      return [];
  }
}

export class Narrator {
  private readonly boards = new Map<string, BoardView>();

  /** The Turn Report for an envelope (any tool). */
  report(call: Call, env: Envelope, extra: { lead?: string[]; structured?: Record<string, unknown> } = {}): Report {
    const result = asResult(env.result);
    const b = env.board ?? undefined;
    const matchId = env.match?.id;
    const prev = b && matchId ? this.boards.get(matchId) : undefined;
    const parts: string[] = [...(extra.lead ?? [])];

    if (env.ok && call.tool === 'get_match' && !b) {
      parts.push(`Not in a Match: you are ${place(env.screen.id)}. Call start_match or continue_save first.`);
    }
    if (env.ok) parts.push(...outcome(call, env, result, prev));
    else if (env.error) parts.push(...errorText(call, env.error, env, prev));

    if (b && matchId) {
      if (!env.ok) {
        parts.push(`Board: round ${b.round}, lives ${num(b.lives)}, cash ${num(b.cash)}.`);
        if (prev) parts.push(...news(call, result, prev, b));
      } else if (!prev || call.tool === 'get_match') {
        parts.push(...intro(env, b));
        if (prev) {
          const changes = news(call, result, prev, b);
          if (changes.length > 0) parts.push('Since the last report:', ...changes);
        }
      } else {
        parts.push(...deltas(call, env, result, prev, b));
      }
      this.boards.set(matchId, b);
    }

    if (!env.ok && env.error) parts.push(hint(env.error, env.screen, call.tool));

    // A quote is a normal answer; an account decision left to the user is a refusal.
    const isError = !env.ok && (!SOFT_ERRORS.has(env.error?.code ?? '') || asResult(env.error?.details).reason === 'account_decision');
    const structured: Record<string, unknown> = { ok: env.ok, screen: env.screen.id };
    if (env.result !== undefined && env.result !== null) structured.result = env.result;
    if (env.error) structured.error = env.error;
    if (env.match) structured.match = env.match;
    if (b) structured.board = b;
    Object.assign(structured, extra.structured);
    return { text: parts.filter((p) => p.length > 0).join(' '), structured, isError };
  }

  /** A progress notification's message for a pending ticket. */
  progress(progress: unknown): string {
    const p = asResult(progress);
    if (typeof p.round === 'number') {
      const lost = n(p.livesLost);
      return lost === undefined ? `Round ${p.round} running` : `Round ${p.round} running, ${num(lost)} ${lost === 1 ? 'life' : 'lives'} lost`;
    }
    if (typeof p.stage === 'string') return spaced(p.stage);
    return JSON.stringify(progress);
  }

  /** get_status: where the game is and whether Actions are allowed. */
  status(hello: Hello, env: Envelope): Report {
    const parts: string[] = [];
    const mode = env.screen.mode;
    if (env.screen.id === 'in_match' && mode) {
      const eventName = s(mode.eventName);
      parts.push(`In a Match: ${eventName ? `${mode.mode.toLowerCase()} '${eventName}'` : modeLine(env)}.`);
      parts.push(mode.flaggable ? 'Actions are NOT allowed (Flaggable Mode). Reads work.' : 'Actions are allowed.');
    } else {
      const where = place(env.screen.id);
      parts.push(`${where.charAt(0).toUpperCase()}${where.slice(1)}.`);
      if (env.screen.transitioning || env.screen.loading) parts.push('The game is still loading or changing Screen.');
    }
    if (env.screen.popup) parts.push(`A popup is open: '${env.screen.popup.title}' (buttons: ${env.screen.popup.buttons.join(', ')}).`);
    if (mode?.accountFlagged) parts.push('The account is flagged by Ninja Kiwi.');
    if (hello.game !== hello.worksOn) parts.push(`The mod targets ${hello.worksOn}, the game is ${hello.game}.`);
    const degraded = Object.entries(hello.capabilities).flatMap(([name, status]) => (status === 'ok' ? [] : [`${name} (${status.degraded})`]));
    if (degraded.length > 0) parts.push(`Degraded: ${degraded.join('; ')}.`);
    if (hello.tryUnproven === true)
      parts.push(
        'try-unproven is on: Ability Targets and Power input classes not yet proven live are switched on for a live conformance run; delete <game>/UserData/btd6-mcp/try-unproven and restart the game to switch them off.',
      );
    if (env.board && env.match) this.boards.set(env.match.id, env.board);
    return {
      text: parts.join(' '),
      structured: {
        ok: true,
        screen: env.screen.id,
        mode: mode ?? null,
        actionsAllowed: env.match?.actionsAllowed ?? !(mode?.flaggable ?? false),
        versions: { protocol: hello.protocol, mod: hello.mod, game: hello.game, worksOn: hello.worksOn, modHelper: hello.modHelper },
        degraded: Object.fromEntries(Object.entries(hello.capabilities).filter(([, st]) => st !== 'ok')),
        ...(hello.tryUnproven === true ? { tryUnproven: true } : {}),
      },
      isError: false,
    };
  }
}
