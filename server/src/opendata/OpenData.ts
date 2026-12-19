/**
 * OpenData (design §1.2): current Ninja Kiwi events for get_current_events.
 * Production adapter NkOpenData reads data.ninjakiwi.com with a 10-minute
 * cache; FixtureOpenData serves hand-made summaries (ADR 0006).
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
  events: EventSummary[];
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
  ) {}

  async current(kinds: readonly EventKind[] = EVENT_KINDS): Promise<EventsReport> {
    const failed: EventKind[] = [];
    const now = Date.now();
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
    return { events: lists.flat(), stale: failed.length > 0, failed };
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
    // Current or upcoming: not yet ended.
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
  constructor(private readonly events: EventSummary[], private readonly failing: EventKind[] = []) {}

  async current(kinds: readonly EventKind[] = EVENT_KINDS): Promise<EventsReport> {
    const failed = kinds.filter((k) => this.failing.includes(k));
    return {
      events: this.events.filter((e) => kinds.includes(e.kind) && !failed.includes(e.kind)),
      stale: failed.length > 0,
      failed,
    };
  }
}
