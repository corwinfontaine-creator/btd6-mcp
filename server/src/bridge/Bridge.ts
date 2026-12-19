/**
 * The Bridge port (design §1.2): the TS server's only way to reach the mod.
 * Production adapter: HttpBridge. Test adapter: FakeBridge (cassette replay
 * plus scripted envelopes).
 */
import type { Envelope, Hello, Lens } from '../protocol/types.js';

/** `observe.args`: arguments for the parametrised lenses. */
export interface ObserveArgs {
  tower?: number;
  placement?: { type: string; x: number; y: number };
  names?: string;
  ui?: string;
}

export interface RunOptions {
  /** 0..25000. How long `run` may block before answering `pending`. */
  waitMs?: number;
  /** Purchase phase 2. */
  confirm?: boolean;
  quoteId?: string;
}

export interface Bridge {
  /** Plans, lenses, capabilities and versions. Cached until `session` changes (HttpBridge re-asks at least every 30 s). */
  hello(): Promise<Hello>;
  /** Read lenses in one frame. */
  observe(lenses: readonly Lens[], args?: ObserveArgs): Promise<Envelope>;
  /** Start a Plan; answers `result`, `error`, or `pending{ticket}`. */
  run(plan: string, args: Record<string, unknown>, options?: RunOptions): Promise<Envelope>;
  /** Wait up to `waitMs` (≤ 25000) for a ticket. */
  await(ticket: string, waitMs: number): Promise<Envelope>;
  /** Stop a Plan at its next step; any open prime is cancelled. */
  cancel(ticket: string): Promise<Envelope>;
}

/**
 * The only error a Bridge throws: the mod could not be reached or would not
 * talk to us. Every game outcome, refusals included, comes back as an Envelope.
 */
export class BridgeUnavailable extends Error {
  override readonly name = 'BridgeUnavailable';

  constructor(
    readonly code: 'mod_not_running' | 'token_mismatch' | 'protocol_mismatch' | 'bad_request' | 'unknown_plan' | 'internal',
    message: string,
    options?: { cause?: unknown },
  ) {
    super(message, options);
  }
}
