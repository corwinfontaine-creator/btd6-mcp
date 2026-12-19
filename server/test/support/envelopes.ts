/**
 * Scripted wire envelopes, built from the design's §2.2 example and the §4
 * walkthroughs. Numbers are illustrative, not game data (ADR 0006). They
 * follow the mod's wire rules: null fields omitted, rounds 1-based.
 */

export const CHIMPS_MODE = { map: 'MonkeyMeadow', difficulty: 'Hard', mode: 'CHIMPS', flaggable: false };

export function dart7(overrides: Record<string, unknown> = {}) {
  return {
    id: 7,
    type: 'DartMonkey',
    tiers: '0-0-0',
    at: { x: -40, y: 20 },
    targeting: 'First',
    next: [140, 115, 85],
    sell: 178,
    abilitiesReady: [],
    ...overrides,
  };
}

export function board(overrides: Record<string, unknown> = {}) {
  return { cash: 650, lives: 1, round: 6, lastRound: 100, speed: 'normal', autoStart: false, towers: [], ...overrides };
}

/** An in-Match envelope as §2.2 shows it. */
export function inMatch(
  parts: { board?: Record<string, unknown>; result?: unknown; error?: unknown; pending?: unknown; phase?: string; mode?: Record<string, unknown>; matchId?: string; seq?: number } = {},
) {
  const envelope: Record<string, unknown> = {
    ok: parts.error === undefined,
    screen: {
      id: 'in_match',
      phase: parts.phase ?? 'between_rounds',
      transitioning: false,
      mode: parts.mode ?? CHIMPS_MODE,
    },
    match: { id: parts.matchId ?? 'm-7f3a', actionsAllowed: !(parts.mode?.flaggable ?? false) },
    board: board(parts.board),
    seq: parts.seq ?? 1042,
  };
  if (parts.result !== undefined) envelope.result = parts.result;
  if (parts.error !== undefined) envelope.error = parts.error;
  if (parts.pending !== undefined) envelope.pending = parts.pending;
  return envelope;
}

export function onScreen(id: string, parts: { result?: unknown; error?: unknown; pending?: unknown; popup?: unknown; seq?: number } = {}) {
  const envelope: Record<string, unknown> = {
    ok: parts.error === undefined,
    screen: { id, transitioning: false, ...(parts.popup ? { popup: parts.popup } : {}) },
    seq: parts.seq ?? 1000,
  };
  if (parts.result !== undefined) envelope.result = parts.result;
  if (parts.error !== undefined) envelope.error = parts.error;
  if (parts.pending !== undefined) envelope.pending = parts.pending;
  return envelope;
}

export function error(code: string, message: string, details?: Record<string, unknown>, retryable = false) {
  return { code, message, retryable, ...(details ? { details } : {}) };
}
