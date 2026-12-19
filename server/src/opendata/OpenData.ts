/**
 * OpenData (design §1.2): current Ninja Kiwi events for get_current_events.
 * Production adapter NkOpenData reads data.ninjakiwi.com with a 10-minute
 * cache; FixtureOpenData serves hand-made summaries (ADR 0006). Both split the
 * events into running now and upcoming against an injectable clock.
 */

export const EVENT_KINDS = ['races', 'bosses', 'ct', 'odyssey', 'daily'] as const;
export type EventKind = (typeof EVENT_KINDS)[number];

export interface EventSummary {
  kind: EventKind;
  id: string;
  name: string;
  /** ISO 8601; absent when the API gives none (daily challenges give a creation time). */
  start?: string;
  end?: string;
}

export interface EventsReport {
  /** Running now: started (or with no start) and not yet ended. */
  now: EventSummary[];
  /** Not started yet, soonest first, at most UPCOMING_PER_KIND of each kind. */
  upcoming: EventSummary[];
  /** True when some kinds could not be fetched; their last cached values (if any) are used. */
  stale: boolean;
  /** Kinds that failed this time. */
  failed: EventKind[];
}

export interface OpenData {
  current(kinds?: readonly EventKind[]): Promise<EventsReport>;
}

const PATHS: Record<EventKind, string> = {
  races: 'races',
  bosses: 'bosses',
  ct: 'ct',
  odyssey: 'odyssey',
  daily: 'challenges/filter/daily',
};

const TTL_MS = 10 * 60 * 1000;

/** How many upcoming events of one kind a report lists. */
export const UPCOMING_PER_KIND = 5;

/** The clock events are judged against: epoch milliseconds. Tests inject one. */
export type Clock = () => number;

const time = (iso: string | undefined) => (iso === undefined ? undefined : Date.parse(iso));

/**
 * Sorts not-ended events into running now (start <= now < end) and upcoming (start > now,
 * soonest first, at most UPCOMING_PER_KIND per kind). Ended events are dropped.
 */
export function splitByTime(events: readonly EventSummary[], now: number): Pick<EventsReport, 'now' | 'upcoming'> {
  const running: EventSummary[] = [];
  const later: EventSummary[] = [];
  for (const e of events) {
    const end = time(e.end);
    if (end !== undefined && end <= now) continue;
    const start = time(e.start);
    if (start !== undefined && start > now) later.push(e);
    else running.push(e);
  }
  later.sort((a, b) => time(a.start)! - time(b.start)!);
  const perKind = new Map<EventKind, number>();
  const upcoming = later.filter((e) => {
    const n = (perKind.get(e.kind) ?? 0) + 1;
    perKind.set(e.kind, n);
    return n <= UPCOMING_PER_KIND;
  });
  // Keep the kinds in the order asked for, soonest first within each kind.
  upcoming.sort((a, b) => EVENT_KINDS.indexOf(a.kind) - EVENT_KINDS.indexOf(b.kind));
  return { now: running, upcoming };
}

interface NkItem {
  id?: unknown;
  name?: unknown;
  start?: unknown;
  end?: unknown;
  createdAt?: unknown;
}

export class NkOpenData implements OpenData {
  private readonly cache = new Map<EventKind, { at: number; events: EventSummary[] }>();

  constructor(
    private readonly baseUrl = 'https://data.ninjakiwi.com/btd6/',
    private readonly fetchFn: typeof fetch = fetch,
    private readonly clock: Clock = () => Date.now(),
  ) {}

  async current(kinds: readonly EventKind[] = EVENT_KINDS): Promise<EventsReport> {
    const failed: EventKind[] = [];
    const now = this.clock();
    const lists = await Promise.all(
      kinds.map(async (kind) => {
        const cached = this.cache.get(kind);
        if (cached && now - cached.at < TTL_MS) return cached.events;
        try {
          const events = await this.fetchKind(kind, now);
          this.cache.set(kind, { at: now, events });
          return events;
        } catch {
          failed.push(kind);
          return cached?.events ?? [];
        }
      }),
    );
    return { ...splitByTime(lists.flat(), now), stale: failed.length > 0, failed };
  }

  private async fetchKind(kind: EventKind, now: number): Promise<EventSummary[]> {
    const url = new URL(PATHS[kind], this.baseUrl.endsWith('/') ? this.baseUrl : `${this.baseUrl}/`);
    const response = await this.fetchFn(url, { signal: AbortSignal.timeout(10_000) });
    if (!response.ok) throw new Error(`${url} answered ${response.status}`);
    const json = (await response.json()) as { success?: boolean; body?: NkItem[] };
    if (json.success === false || !Array.isArray(json.body)) throw new Error(`${url}: no body`);
    const items = json.body;
    if (kind === 'daily') {
      // Newest first; today's challenge is the first one.
      const first = items[0];
      return first ? [summary(kind, first)] : [];
    }
    // Not yet ended; splitByTime sorts them into now and upcoming against the clock of each call.
    return items.filter((i) => typeof i.end !== 'number' || i.end > now).map((i) => summary(kind, i));
  }
}

function summary(kind: EventKind, item: NkItem): EventSummary {
  const out: EventSummary = {
    kind,
    id: String(item.id ?? ''),
    name: typeof item.name === 'string' ? item.name : kind === 'ct' ? 'Contested Territory' : String(item.id ?? ''),
  };
  const start = typeof item.start === 'number' ? item.start : typeof item.createdAt === 'number' ? item.createdAt : undefined;
  if (start !== undefined) out.start = new Date(start).toISOString();
  if (typeof item.end === 'number') out.end = new Date(item.end).toISOString();
  return out;
}

/** Hand-made summaries for tests (ADR 0006: shaped like the API, not copied from it). */
export class FixtureOpenData implements OpenData {
  constructor(
    private readonly events: EventSummary[],
    private readonly failing: EventKind[] = [],
    private readonly clock: Clock = () => Date.now(),
  ) {}

  async current(kinds: readonly EventKind[] = EVENT_KINDS): Promise<EventsReport> {
    const failed = kinds.filter((k) => this.failing.includes(k));
    return {
      ...splitByTime(this.events.filter((e) => kinds.includes(e.kind) && !failed.includes(e.kind)), this.clock()),
      stale: failed.length > 0,
      failed,
    };
  }
}
