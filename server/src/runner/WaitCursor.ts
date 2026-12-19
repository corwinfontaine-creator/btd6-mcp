/**
 * WaitCursor (design §1.1 Journal, §5 Waits): the seq a `wait_for` should look
 * from, so an event that fired before the wait registered is still seen.
 *
 * Per Match id it keeps the last envelope seq and, once an Action starts, the
 * seq seen just before it (the mark). A wait sends the mark when there is one,
 * else the last seq. A reply that reports an `ended` event (await,
 * play_round) consumed that event, so the next wait looks past it. Match ids
 * change on restart and on every mod start (when the Journal's seq restarts),
 * so one Match's seq is never sent for another.
 */
import type { Bridge, ObserveArgs, RunOptions } from '../bridge/Bridge.js';
import type { Envelope, Lens } from '../protocol/types.js';

interface MatchSeq {
  seen: number;
  mark?: number;
}

export class WaitCursor {
  private readonly matches = new Map<string, MatchSeq>();
  private current: string | undefined;

  /** The Bridge, with every envelope it returns noted. */
  watch(bridge: Bridge): Bridge {
    const note = (env: Envelope) => {
      this.note(env);
      return env;
    };
    return {
      hello: () => bridge.hello(),
      observe: (lenses: readonly Lens[], args?: ObserveArgs) => bridge.observe(lenses, args).then(note),
      run: (plan: string, args: Record<string, unknown>, options?: RunOptions) => bridge.run(plan, args, options).then(note),
      await: (ticket: string, waitMs: number) => bridge.await(ticket, waitMs).then(note),
      cancel: (ticket: string) => bridge.cancel(ticket).then(note),
    };
  }

  /** An Action is about to start: its events come after what was last seen. */
  beforeAction(): void {
    const state = this.state();
    if (state && state.mark === undefined) state.mark = state.seen;
  }

  /** The sinceSeq for a wait starting now, or undefined outside a known Match. Kept until an event is consumed. */
  waitFrom(): number | undefined {
    const state = this.state();
    if (!state) return undefined;
    state.mark ??= state.seen;
    return state.mark;
  }

  private state(): MatchSeq | undefined {
    return this.current === undefined ? undefined : this.matches.get(this.current);
  }

  private note(env: Envelope): void {
    const id = env.match?.id;
    this.current = id ?? undefined;
    if (!id) return;
    const state = this.matches.get(id) ?? { seen: env.seq };
    this.matches.set(id, state);
    state.seen = env.seq;
    const result = env.result as { ended?: unknown; seq?: unknown } | undefined;
    if (!env.pending && result && typeof result === 'object' && typeof result.ended === 'string') {
      if (typeof result.seq === 'number') state.seen = result.seq;
      delete state.mark;
    }
  }
}
