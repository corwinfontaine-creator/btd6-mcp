/**
 * HttpBridge (design §1.2, §2.1): the production Bridge. POSTs JSON to
 * http://127.0.0.1:<port>/v1/<endpoint> with the bearer token and protocol
 * header. HTTP status covers transport only; every game outcome is a 200
 * envelope. Throws only BridgeUnavailable.
 *
 * The hello cache (§1.2, §2.6) lives at most HELLO_MAX_AGE_MS, and is dropped
 * at once when something suggests the mod restarted: a cancelled{mod_restarted}
 * envelope, a 401 or a connection error. A re-fetched hello whose `session`
 * differs replaces the cached Plans and capabilities wholesale.
 */
import { BridgeUnavailable, type Bridge, type ObserveArgs, type RunOptions } from './Bridge.js';
import { defaultSteamRoots, findConnection, type Connection } from './connection.js';
import { Envelope, Hello, PROTOCOL_HEADER, PROTOCOL_VERSION, type Lens } from '../protocol/types.js';

/** How long a hello answer is trusted before the Runner's capability pre-check asks again. */
export const HELLO_MAX_AGE_MS = 30_000;

export interface HttpBridgeOptions {
  env?: NodeJS.ProcessEnv;
  /** Steam install folders to search (their libraryfolders.vdf too). */
  steamRoots?: readonly string[];
  fetch?: typeof fetch;
}

export class HttpBridge implements Bridge {
  private connection: Connection | undefined;
  private helloCache: { hello: Hello; at: number } | undefined;
  private readonly env: NodeJS.ProcessEnv;
  private readonly steamRoots: readonly string[];
  private readonly fetchFn: typeof fetch;

  constructor(options: HttpBridgeOptions = {}) {
    this.env = options.env ?? process.env;
    this.steamRoots = options.steamRoots ?? defaultSteamRoots(this.env);
    this.fetchFn = options.fetch ?? fetch;
  }

  async hello(): Promise<Hello> {
    const cached = this.helloCache;
    if (cached && Date.now() - cached.at < HELLO_MAX_AGE_MS) return cached.hello;
    const hello = Hello.parse(await this.post('hello', {}));
    if (cached && cached.hello.session !== hello.session) {
      console.error('[btd6-mcp]', `mod session changed (${cached.hello.session} -> ${hello.session}); dropped the cached Plans and capabilities`);
    }
    this.helloCache = { hello, at: Date.now() };
    return hello;
  }

  async observe(lenses: readonly Lens[], args?: ObserveArgs): Promise<Envelope> {
    return this.envelope(await this.post('observe', args ? { lenses, args } : { lenses }));
  }

  async run(plan: string, args: Record<string, unknown>, options: RunOptions = {}): Promise<Envelope> {
    const body: Record<string, unknown> = { plan, args, waitMs: options.waitMs ?? 0 };
    if (options.confirm !== undefined) body.confirm = options.confirm;
    if (options.quoteId !== undefined) body.quoteId = options.quoteId;
    return this.envelope(await this.post('run', body));
  }

  async await(ticket: string, waitMs: number): Promise<Envelope> {
    return this.envelope(await this.post('await', { ticket, waitMs }));
  }

  async cancel(ticket: string): Promise<Envelope> {
    return this.envelope(await this.post('cancel', { ticket }));
  }

  private envelope(json: unknown): Envelope {
    const envelope = Envelope.parse(json);
    if (envelope.error?.code === 'cancelled' && envelope.error.details?.reason === 'mod_restarted') {
      this.helloCache = undefined;
    }
    return envelope;
  }

  /** Re-reads connection.json on each connect, and once more after a 401. */
  private connect(): Connection {
    const found = findConnection(this.env, this.steamRoots);
    if (!found) {
      throw new BridgeUnavailable(
        'mod_not_running',
        'No connection.json found (set BTD6_GAME_DIR, or BTD6_MCP_TOKEN and BTD6_MCP_PORT). Is the game running with the btd6-mcp mod?',
      );
    }
    if (this.connection && (found.token !== this.connection.token || found.port !== this.connection.port)) {
      this.helloCache = undefined;
    }
    this.connection = found;
    return found;
  }

  private async post(endpoint: string, body: unknown, afterUnauthorized = false): Promise<unknown> {
    const connection = this.connection ?? this.connect();
    let response: Response;
    try {
      response = await this.fetchFn(`http://127.0.0.1:${connection.port}/v1/${endpoint}`, {
        method: 'POST',
        headers: {
          'content-type': 'application/json',
          authorization: `Bearer ${connection.token}`,
          [PROTOCOL_HEADER]: PROTOCOL_VERSION,
        },
        body: JSON.stringify(body),
      });
    } catch (cause) {
      this.connection = undefined;
      this.helloCache = undefined;
      throw new BridgeUnavailable('mod_not_running', `The mod is not answering on port ${connection.port}.`, { cause });
    }
    if (response.status === 401) {
      await response.body?.cancel();
      this.connection = undefined;
      this.helloCache = undefined;
      if (!afterUnauthorized) return this.post(endpoint, body, true);
      throw new BridgeUnavailable('token_mismatch', `The mod refused the token from ${connection.source}.`);
    }
    const text = await response.text();
    if (response.status !== 200) {
      const code =
        response.status === 400 ? 'bad_request' : response.status === 404 ? 'unknown_plan' : response.status === 426 ? 'protocol_mismatch' : 'internal';
      throw new BridgeUnavailable(code, `${endpoint} answered ${response.status}: ${text.slice(0, 500)}`);
    }
    try {
      return JSON.parse(text);
    } catch (cause) {
      throw new BridgeUnavailable('internal', `${endpoint} answered with invalid JSON.`, { cause });
    }
  }
}
