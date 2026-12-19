/**
 * FakeBridge (design §1.2): the test adapter of the Bridge port.
 *
 * It replays a script of exchanges in order: each expected request (endpoint
 * plus a partial body that must match) and the wire reply the mod would send.
 * Replies are parsed with the same zod schemas HttpBridge uses, so a scripted
 * envelope is held to the wire shape. An unmatched or unexpected request is
 * recorded as a failure and `assertDone()` fails the test.
 *
 * Scripts come from hand-written envelopes built from design §2.2/§4, or from
 * protocol/cassettes/*.jsonl recorded by the C# Endpoint tests.
 */
import { readFileSync } from 'node:fs';
import { BridgeUnavailable, type Bridge, type ObserveArgs, type RunOptions } from '../../src/bridge/Bridge.js';
import { Envelope, Hello, PROTOCOL_VERSION, type Lens } from '../../src/protocol/types.js';

export type Endpoint = 'observe' | 'run' | 'await' | 'cancel';

export interface Exchange {
  endpoint: Endpoint;
  /** Fields the request body must contain (deep partial match). */
  body?: Record<string, unknown>;
  /** The wire reply, or a function producing it (may wait, e.g. until a cancel arrives). */
  reply?: unknown | ((body: Record<string, unknown>) => unknown | Promise<unknown>);
  /** Instead of replying, throw this (the mod unreachable, a 401, ...). */
  throws?: BridgeUnavailable;
}

export interface Call {
  endpoint: Endpoint | 'hello';
  body: Record<string, unknown>;
}

export const DEFAULT_PLANS: ReadonlyArray<{ name: string; kind: string }> = [
  { name: 'check_placement', kind: 'read' },
  { name: 'capture', kind: 'read' },
  { name: 'place_tower', kind: 'action' },
  { name: 'upgrade_tower', kind: 'action' },
  { name: 'sell_tower', kind: 'action' },
  { name: 'set_targeting', kind: 'action' },
  { name: 'use_ability', kind: 'action' },
  { name: 'hero_panel', kind: 'action' },
  { name: 'use_power', kind: 'action' },
  { name: 'place_insta', kind: 'action' },
  { name: 'play_round', kind: 'action' },
  { name: 'start_round', kind: 'action' },
  { name: 'await', kind: 'wait' },
  { name: 'set_speed', kind: 'action' },
  { name: 'start_match', kind: 'action' },
  { name: 'continue_save', kind: 'action' },
  { name: 'choose_hero', kind: 'action' },
  { name: 'restart', kind: 'action' },
  { name: 'quit', kind: 'action' },
  { name: 'freeplay', kind: 'action' },
  { name: 'defeat_continue', kind: 'purchase' },
  { name: 'purchase', kind: 'purchase' },
  { name: 'press_popup', kind: 'action' },
];

export const DEFAULT_HELLO = {
  protocol: PROTOCOL_VERSION,
  mod: '0.1.0',
  game: '58.2',
  modHelper: '3.6.15',
  worksOn: '58.2',
  session: 'boot-1',
  plans: DEFAULT_PLANS,
  lenses: ['screen', 'match', 'board', 'tower', 'tower_types', 'placement', 'map', 'hero', 'inventory', 'profile', 'names', 'ui'],
  capabilities: {},
};

export class FakeBridge implements Bridge {
  readonly calls: Call[] = [];
  readonly failures: string[] = [];
  private readonly script: Exchange[] = [];
  private helloWire: unknown;
  private helloThrows: BridgeUnavailable | undefined;

  constructor(options: { hello?: Record<string, unknown>; helloThrows?: BridgeUnavailable } = {}) {
    this.helloWire = { ...DEFAULT_HELLO, ...options.hello };
    this.helloThrows = options.helloThrows;
  }

  /**
   * Loads a protocol cassette: one `{endpoint, request, status, response}` object per line, as
   * recorded by the C# Endpoint suite. A 200 `hello` line becomes the hello reply. Lines the Bridge
   * port cannot express (a `hello` refused at the transport, an endpoint outside the five, a path
   * override) are left out: HttpBridge's end-to-end tests cover those against FakeHost.
   *
   * `waitMs` is not matched: it bounds how long the mod blocks, not what is asked, and the C#
   * scenarios use `waitMs: 0` to record a `pending` reply where the TS Runner sends 25000.
   */
  static fromCassette(path: string, hello?: Record<string, unknown>): FakeBridge {
    const fake = new FakeBridge(hello ? { hello } : {});
    for (const entry of readCassette(path)) {
      if (entry.endpoint === 'hello') {
        if (entry.status === 200 && !entry.path) fake.helloWire = entry.response;
        continue;
      }
      if (!isEndpoint(entry.endpoint) || entry.path) continue;
      const { waitMs: _waitMs, ...body } = entry.request;
      const exchange: Exchange = { endpoint: entry.endpoint, body };
      if (entry.status === 200) exchange.reply = entry.response;
      else exchange.throws = statusError(entry.status, entry.response);
      fake.expect(exchange);
    }
    return fake;
  }

  expect(...exchanges: Exchange[]): this {
    this.script.push(...exchanges);
    return this;
  }

  /** Fails the test if a request went unmatched or a scripted exchange was never used. */
  assertDone(): void {
    const problems = [...this.failures];
    if (this.script.length > 0) {
      problems.push(`${this.script.length} scripted exchange(s) never requested: ${this.script.map((e) => e.endpoint).join(', ')}`);
    }
    if (problems.length > 0) throw new Error(`FakeBridge:\n${problems.join('\n')}`);
  }

  async hello(): Promise<Hello> {
    this.calls.push({ endpoint: 'hello', body: {} });
    if (this.helloThrows) throw this.helloThrows;
    return Hello.parse(this.helloWire);
  }

  observe(lenses: readonly Lens[], args?: ObserveArgs): Promise<Envelope> {
    const body: Record<string, unknown> = { lenses: [...lenses] };
    if (args) body.args = args;
    return this.exchange('observe', body);
  }

  run(plan: string, args: Record<string, unknown>, options: RunOptions = {}): Promise<Envelope> {
    return this.exchange('run', { plan, args, ...options });
  }

  await(ticket: string, waitMs: number): Promise<Envelope> {
    return this.exchange('await', { ticket, waitMs });
  }

  cancel(ticket: string): Promise<Envelope> {
    return this.exchange('cancel', { ticket });
  }

  private async exchange(endpoint: Endpoint, body: Record<string, unknown>): Promise<Envelope> {
    this.calls.push({ endpoint, body });
    const next = this.script[0];
    if (!next || next.endpoint !== endpoint || (next.body && !matches(body, next.body))) {
      const message = `unmatched ${endpoint} ${JSON.stringify(body)}; expected ${next ? `${next.endpoint} ${JSON.stringify(next.body ?? {})}` : 'nothing'}`;
      this.failures.push(message);
      throw new Error(`FakeBridge: ${message}`);
    }
    this.script.shift();
    if (next.throws) throw next.throws;
    const wire = typeof next.reply === 'function' ? await (next.reply as (b: Record<string, unknown>) => unknown)(body) : next.reply;
    return Envelope.parse(wire);
  }
}

export interface CassetteLine {
  protocol: string;
  scenario: string;
  step: number;
  endpoint: string;
  protocolHeader: string | null;
  auth: 'valid' | 'none' | 'bad';
  path?: string;
  request: Record<string, unknown>;
  status: number;
  response: unknown;
}

/** The lines of a recorded cassette, whatever the checkout's line endings. */
export function readCassette(path: string): CassetteLine[] {
  return readFileSync(path, 'utf8')
    .split(/\r?\n/)
    .filter((line) => line.trim())
    .map((line) => JSON.parse(line) as CassetteLine);
}

export function isEndpoint(name: string): name is Endpoint {
  return name === 'observe' || name === 'run' || name === 'await' || name === 'cancel';
}

export function statusError(status: number, body: unknown): BridgeUnavailable {
  const code = status === 401 ? 'token_mismatch' : status === 400 ? 'bad_request' : status === 404 ? 'unknown_plan' : status === 426 ? 'protocol_mismatch' : 'internal';
  return new BridgeUnavailable(code, JSON.stringify(body));
}

/** Deep partial match: every key in `expected` is present in `actual` with a matching value. */
export function matches(actual: unknown, expected: unknown): boolean {
  if (expected === null || typeof expected !== 'object') return Object.is(actual, expected);
  if (Array.isArray(expected)) {
    return Array.isArray(actual) && actual.length === expected.length && expected.every((e, i) => matches(actual[i], e));
  }
  if (actual === null || typeof actual !== 'object') return false;
  return Object.entries(expected).every(([k, v]) => matches((actual as Record<string, unknown>)[k], v));
}
