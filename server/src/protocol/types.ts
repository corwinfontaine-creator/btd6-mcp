/**
 * Zod mirror of the bridge protocol v1 (design §2). The C# records in
 * mod/src/Btd6Mcp.Core/Contract/ are the other side of this contract.
 *
 * Every object is loose (unknown keys pass through) and every code is an
 * open string, because v1 grows additively (design §2.6): a newer mod may add
 * fields, lenses and error codes. The mod omits null fields, so optional
 * fields accept both absent and null.
 */
import { z } from 'zod';

export const PROTOCOL_VERSION = '1.10';
export const PROTOCOL_HEADER = 'X-Btd6Mcp-Protocol';
export const DEFAULT_PORT = 7643;
export const MAX_WAIT_MS = 25_000;

/** Envelope error codes the mod sends (design §2.3). A closed set per minor version. */
export const MOD_ERROR_CODES = [
  'wrong_screen',
  'not_settled',
  'unexpected_popup',
  'busy',
  'refused_flaggable_mode',
  'unknown_name',
  'rejected_by_game',
  'confirmation_required',
  'quote_expired',
  'price_changed',
  'save_exists',
  'unsupported',
  'wait_timeout',
  'cancelled',
  'game_exception',
] as const;

/** Transport and protocol failures, sent as HTTP status codes (design §2.1). */
export const TRANSPORT_ERROR_CODES = [
  'unauthorized',
  'bad_request',
  'unknown_plan',
  'protocol_mismatch',
  'internal',
] as const;

/** Codes only the TS server produces (design §2.3). */
export const SERVER_ERROR_CODES = ['mod_not_running', 'token_mismatch', 'unsupported_by_mod'] as const;

export const ERROR_CODES = [...MOD_ERROR_CODES, ...TRANSPORT_ERROR_CODES, ...SERVER_ERROR_CODES] as const;
export type ErrorCode = (typeof ERROR_CODES)[number];

/** True for a code this server knows. An unknown code is treated like `internal` (design §2.6). */
export function isKnownErrorCode(code: string): code is ErrorCode {
  return (ERROR_CODES as readonly string[]).includes(code);
}

export const REJECTION_REASONS = [
  'cannot_afford',
  'invalid_placement',
  'locked',
  'not_ready',
  'none_owned',
  'tower_limit',
  'tier_blocked',
  'tier5_taken',
  'invalid_target',
  'ui_changed',
  'other',
] as const;

export const SCREEN_IDS = [
  'title',
  'main_menu',
  'map_select',
  'difficulty_select',
  'mode_select',
  'hero_select',
  'monkey_knowledge',
  'store',
  'other_menu',
  'loading',
  'in_match',
  'victory',
  'defeat',
] as const;

export const LENSES = [
  'screen',
  'match',
  'board',
  'tower',
  'tower_types',
  'placement',
  'map',
  'hero',
  'inventory',
  'profile',
  'names',
  'ui',
] as const;
export type Lens = (typeof LENSES)[number];

export const PLAN_KINDS = ['read', 'wait', 'action', 'purchase'] as const;

const opt = <T extends z.ZodType>(schema: T) => schema.nullish();

export const WorldPosition = z.looseObject({ x: z.number(), y: z.number() });
export type WorldPosition = z.infer<typeof WorldPosition>;

export const ModeFacts = z.looseObject({
  map: z.string(),
  difficulty: z.string(),
  mode: z.string(),
  flaggable: z.boolean(),
  accountFlagged: opt(z.boolean()),
  /** The Map's display name; absent when the mod cannot read it (then the id is spaced). */
  mapName: opt(z.string()),
  /** A race, boss, CT, Odyssey or challenge event's own name, e.g. "Bloon Sprint". */
  eventName: opt(z.string()),
});
export type ModeFacts = z.infer<typeof ModeFacts>;

export const PopupView = z.looseObject({
  title: z.string(),
  body: z.string(),
  buttons: z.array(z.string()),
});

export const ScreenView = z.looseObject({
  id: z.string(),
  phase: opt(z.string()),
  transitioning: z.boolean().default(false),
  loading: z.boolean().default(false),
  popup: opt(PopupView),
  mode: opt(ModeFacts),
});
export type ScreenView = z.infer<typeof ScreenView>;

export const MatchView = z.looseObject({ id: z.string(), actionsAllowed: z.boolean() });
export type MatchView = z.infer<typeof MatchView>;

export const TowerView = z.looseObject({
  id: z.number().int(),
  type: z.string(),
  tiers: z.string(),
  at: WorldPosition,
  targeting: z.string(),
  next: z.array(z.number().nullable()),
  sell: z.number(),
  abilitiesReady: z.array(z.string()),
  paragonDegree: opt(z.number().int()),
  /** The Hero Level; set only for the Hero, which has no Tiers (its tiers are "0-0-0"). */
  level: opt(z.number().int()),
});
export type TowerView = z.infer<typeof TowerView>;

export const HeroPanelControl = z.looseObject({
  id: z.string(),
  kind: z.string(),
  label: z.string(),
  available: z.boolean(),
  price: opt(z.number()),
  reason: opt(z.string()),
});

export const HeroView = z.looseObject({
  type: z.string(),
  towerId: opt(z.number().int()),
  level: z.number().int(),
  levelUpPrice: opt(z.number()),
  panel: opt(z.array(HeroPanelControl)),
});
export type HeroView = z.infer<typeof HeroView>;

/** Rounds are 1-based here, as the player sees them; the mod converts from the game's 0-based count. */
export const BoardView = z.looseObject({
  cash: z.number(),
  lives: z.number(),
  round: z.number().int(),
  lastRound: z.number().int(),
  speed: z.string(),
  autoStart: z.boolean(),
  towers: z.array(TowerView),
  hero: opt(HeroView),
});
export type BoardView = z.infer<typeof BoardView>;

export const Quote = z.looseObject({
  quoteId: z.string(),
  item: z.string(),
  price: z.number(),
  currency: z.string(),
  balance: z.number(),
  balanceAfter: z.number(),
  expiresInSec: z.number(),
});
export type Quote = z.infer<typeof Quote>;

export const ErrorBody = z.looseObject({
  code: z.string(),
  message: z.string(),
  retryable: z.boolean().default(false),
  details: opt(z.record(z.string(), z.unknown())),
});
export type ErrorBody = z.infer<typeof ErrorBody>;

export const Pending = z.looseObject({
  ticket: z.string(),
  progress: opt(z.unknown()),
});
export type Pending = z.infer<typeof Pending>;

/** The reply to observe, run, await and cancel (design §2.2). */
export const Envelope = z.looseObject({
  ok: z.boolean(),
  screen: ScreenView,
  seq: z.number().int(),
  result: opt(z.unknown()),
  pending: opt(Pending),
  match: opt(MatchView),
  board: opt(BoardView),
  error: opt(ErrorBody),
  data: opt(z.record(z.string(), z.unknown())),
});
export type Envelope = z.infer<typeof Envelope>;

export const CapabilityStatus = z.union([z.literal('ok'), z.looseObject({ degraded: z.string() })]);
export type CapabilityStatus = z.infer<typeof CapabilityStatus>;

export const PlanInfo = z.looseObject({ name: z.string(), kind: z.string() });

/** The reply to hello (design §2.1). Not an envelope. */
export const Hello = z.looseObject({
  protocol: z.string(),
  mod: z.string(),
  game: z.string(),
  modHelper: z.string(),
  worksOn: z.string(),
  session: z.string(),
  plans: z.array(PlanInfo),
  lenses: z.array(z.string()),
  capabilities: z.record(z.string(), CapabilityStatus),
  /** True when the mod's try-unproven switch is on (Ability Targets and Power input classes not proven live report ok); absent otherwise. */
  tryUnproven: z.boolean().optional(),
});
export type Hello = z.infer<typeof Hello>;
