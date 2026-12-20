/**
 * Runner (design §1.2): one generic handler serves every tool. It checks the
 * mod supports the tool (hello.plans, hello.lenses, hello.capabilities), runs
 * the ticket loop (await ≤ 25 s per call, until the tool's timeout), forwards
 * `progress` as MCP progress notifications, cancels on the MCP abort signal,
 * retries `busy` and `not_settled` for up to 5 s, and turns the envelope into
 * a result through Narrator and NextStep. `wait_for` looks from the seq
 * WaitCursor keeps, so a Round that ended before the wait is still seen.
 * Logs go to stderr only.
 */
import type { McpServer, ServerContext } from '@modelcontextprotocol/server';
import { z } from 'zod';
import { BridgeUnavailable, type Bridge } from '../bridge/Bridge.js';
import { MAX_WAIT_MS, type Envelope, type Hello, type Lens } from '../protocol/types.js';
import type { ServerDeps } from '../server.js';
import { toWire, type ToolSpec } from '../tools/catalog.js';
import { compose, type AffineFit } from '../vision/Vision.js';
import { Narrator, type Call, type Report } from './Narrator.js';
import { hint } from './NextStep.js';
import { mapData, readLead } from './reads.js';
import { WaitCursor } from './WaitCursor.js';
import { readWiki, searchWiki } from '../wiki/answers.js';

const ANNOTATIONS = {
  ro: { readOnlyHint: true, destructiveHint: false },
  D: { readOnlyHint: false, destructiveHint: true },
  '-': { readOnlyHint: false, destructiveHint: false },
} as const;

/** How long `busy` and `not_settled` are retried before they are reported. */
export const RETRY_WINDOW_MS = 5_000;
/** Extra time past a tool's timeoutSec before the Runner gives up on a ticket. */
export const TIMEOUT_GRACE_MS = 5_000;

const RETRYABLE = new Set(['busy', 'not_settled']);

/** Permissive: every result carries ok and the Screen; the rest varies by tool. */
const OUTPUT = z.looseObject({ ok: z.boolean(), screen: z.string().nullish() });

function log(...args: unknown[]): void {
  console.error('[btd6-mcp]', ...args);
}

const sleep = (ms: number) => new Promise<void>((resolve) => setTimeout(resolve, ms));

type ToolResult = {
  content: Array<{ type: 'text'; text: string } | { type: 'image'; data: string; mimeType: string }>;
  structuredContent: Record<string, unknown>;
  isError?: boolean;
};

function toResult(report: Report, images: Array<{ data: string; mimeType: string }> = []): ToolResult {
  return {
    content: [...images.map((i) => ({ type: 'image' as const, ...i })), { type: 'text' as const, text: report.text }],
    structuredContent: report.structured,
    ...(report.isError ? { isError: true } : {}),
  };
}

function failure(code: string, message: string, tool: string): Report {
  const next = hint({ code, message }, undefined, tool);
  return { text: [message, next].filter(Boolean).join(' '), structured: { ok: false, error: { code, message } }, isError: true };
}

function timeoutSeconds(spec: ToolSpec, input: Record<string, unknown>): number {
  if (typeof spec.timeoutSec === 'number') return spec.timeoutSec;
  const value = input[spec.timeoutSec.field];
  return typeof value === 'number' ? value : 60;
}

/** The reason a tool cannot run against this mod, or undefined. */
function unsupported(spec: ToolSpec, hello: Hello): Report | undefined {
  const route = spec.route;
  if (route.kind === 'run' && !hello.plans.some((p) => p.name === route.plan)) {
    return failure('unsupported_by_mod', `The installed btd6-mcp mod (${hello.mod}) has no '${route.plan}' Plan, which ${spec.name} needs.`, spec.name);
  }
  const lenses: Lens[] = route.kind === 'observe' ? route.lenses : [];
  const missing = lenses.filter((l) => !hello.lenses.includes(l));
  if (missing.length > 0) {
    return failure('unsupported_by_mod', `The installed btd6-mcp mod (${hello.mod}) has no ${missing.join(', ')} lens, which ${spec.name} needs.`, spec.name);
  }
  for (const capability of [...lenses.map((l) => `lens.${l}`), ...(spec.needs ?? [])]) {
    const status = hello.capabilities[capability];
    if (status && status !== 'ok') {
      return failure('unsupported', `${spec.name} does not work in this game build: ${capability} is degraded (${status.degraded}).`, spec.name);
    }
  }
  return undefined;
}

interface Loop {
  bridge: Bridge;
  ctx: ServerContext;
  narrator: Narrator;
  cursor: WaitCursor;
}

/** The Plan args on the wire: a wait gets the Journal seq to look from; an Action marks where its events begin. */
function wireArgs(spec: ToolSpec & { route: { kind: 'run'; plan: string } }, input: Record<string, unknown>, cursor: WaitCursor): Record<string, unknown> {
  const args = toWire(spec, input);
  if (spec.route.plan === 'await') {
    if (args.sinceSeq !== undefined) return args;
    const sinceSeq = cursor.waitFrom();
    return sinceSeq === undefined ? args : { ...args, sinceSeq };
  }
  if (spec.annotation !== 'ro') cursor.beforeAction();
  return args;
}

/** run, then await until the ticket resolves or the deadline passes. */
async function runTicket(spec: ToolSpec & { route: { kind: 'run'; plan: string } }, input: Record<string, unknown>, loop: Loop): Promise<Envelope> {
  const { bridge, ctx, narrator, cursor } = loop;
  const started = Date.now();
  const deadline = started + timeoutSeconds(spec, input) * 1000 + TIMEOUT_GRACE_MS;
  const waitMs = () => Math.max(0, Math.min(MAX_WAIT_MS, deadline - Date.now()));
  const args = wireArgs(spec, input, cursor);
  const options = spec.purchase
    ? { confirm: input.confirm === true, ...(typeof input.quoteId === 'string' ? { quoteId: input.quoteId } : {}) }
    : {};

  let env = await bridge.run(spec.route.plan, args, { waitMs: waitMs(), ...options });
  while (!env.ok && env.error && RETRYABLE.has(env.error.code) && Date.now() - started < RETRY_WINDOW_MS) {
    const after = Number(env.error.details?.retryAfterMs ?? 250);
    await sleep(Math.max(10, Math.min(after, RETRY_WINDOW_MS - (Date.now() - started))));
    env = await bridge.run(spec.route.plan, args, { waitMs: waitMs(), ...options });
  }

  const progressToken = ctx.mcpReq._meta?.progressToken;
  let progressCount = 0;
  let cancelled = false;
  const cancel = (ticket: string) => {
    if (cancelled) return;
    cancelled = true;
    bridge.cancel(ticket).catch((e: unknown) => log('cancel failed', e));
  };
  const onAbort = () => {
    if (env.pending) cancel(env.pending.ticket);
  };
  ctx.mcpReq.signal.addEventListener('abort', onAbort);
  try {
    while (env.pending) {
      const { ticket, progress } = env.pending;
      if (progress !== undefined && progress !== null && progressToken !== undefined) {
        progressCount += 1;
        await ctx.mcpReq
          .notify({ method: 'notifications/progress', params: { progressToken, progress: progressCount, message: narrator.progress(progress) } })
          .catch((e: unknown) => log('progress notification failed', e));
      }
      if (ctx.mcpReq.signal.aborted) {
        cancel(ticket);
        return env;
      }
      if (Date.now() >= deadline) {
        cancel(ticket);
        const seconds = timeoutSeconds(spec, input);
        const { pending: _pending, ...rest } = env;
        return { ...rest, ok: false, error: { code: 'wait_timeout', message: `Still running after ${seconds} s; stopped waiting.`, retryable: true } };
      }
      env = await bridge.await(ticket, waitMs());
    }
  } finally {
    ctx.mcpReq.signal.removeEventListener('abort', onAbort);
  }
  return env;
}

async function screenshot(env: Envelope, input: Record<string, unknown>, call: Call, narrator: Narrator): Promise<ToolResult> {
  // The capture Plan's result (Core's MatchPlans.CaptureRun): {mime, jpeg, width, height} and, when
  // the frame had World Position samples, the fit's {worldToPixel, residualPx, samplesUsed}.
  const result = (env.result ?? {}) as { jpeg?: string; worldToPixel?: AffineFit['worldToPixel']; residualPx?: number };
  if (!env.ok || typeof result.jpeg !== 'string') return toResult(narrator.report(call, env));
  const fit: AffineFit | undefined = Array.isArray(result.worldToPixel) && result.worldToPixel.length === 6
    ? { worldToPixel: result.worldToPixel, residualPx: result.residualPx ?? 0 }
    : undefined;
  const composed = await compose(Buffer.from(result.jpeg, 'base64'), fit, {
    gridStep: typeof input.gridStep === 'number' ? input.gridStep : 20,
    ...(typeof input.longEdge === 'number' ? { longEdge: input.longEdge } : {}),
  });
  const shown = { ...env, result: { width: composed.width, height: composed.height, fit: composed.fit } };
  const report = narrator.report(call, shown, { lead: [composed.legend] });
  return toResult(report, [{ data: composed.png.toString('base64'), mimeType: 'image/png' }]);
}

async function handle(spec: ToolSpec, input: Record<string, unknown>, ctx: ServerContext, deps: ServerDeps, narrator: Narrator, cursor: WaitCursor): Promise<ToolResult> {
  const call: Call = { tool: spec.name, args: input };
  const bridge = cursor.watch(deps.bridge);
  try {
    if (spec.route.kind === 'node' && spec.route.handler === 'events') {
      if (!deps.openData) return toResult(failure('internal', 'No event source is configured.', spec.name));
      const kinds = Array.isArray(input.kinds) ? (input.kinds as never[]) : undefined;
      const report = await deps.openData.current(kinds);
      const line = (e: { kind: string; name: string; start?: string; end?: string }) =>
        `${e.kind}: ${e.name}${e.start ? ` from ${e.start}` : ''}${e.end ? ` until ${e.end}` : ''}`;
      const text = [
        report.now.length > 0 ? `Running now: ${report.now.map(line).join('; ')}.` : 'Nothing running now.',
        report.upcoming.length > 0 ? `Coming up: ${report.upcoming.map(line).join('; ')}.` : '',
        report.stale ? `Some data may be stale: ${report.failed.join(', ')} could not be fetched.` : '',
      ].filter(Boolean);
      return toResult({ text: text.join(' '), structured: { ok: true, ...report }, isError: false });
    }

    if (spec.route.kind === 'node' && spec.route.handler === 'wiki_search') {
      if (!deps.wiki) return toResult(failure('internal', 'No wiki is configured.', spec.name));
      return toResult(await searchWiki(deps.wiki, input));
    }
    if (spec.route.kind === 'node' && spec.route.handler === 'wiki_read') {
      if (!deps.wiki) return toResult(failure('internal', 'No wiki is configured.', spec.name));
      return toResult(await readWiki(deps.wiki, input));
    }

    const hello = await bridge.hello();
    if (spec.route.kind === 'node') {
      // get_status
      return toResult(narrator.status(hello, await bridge.observe(['screen'])));
    }

    const refusal = unsupported(spec, hello);
    if (refusal) return toResult(refusal);

    if (spec.route.kind === 'observe') {
      const observeArgs = spec.route.args?.(input);
      const env = await bridge.observe(spec.route.lenses, observeArgs);
      const data = (env.data ?? {}) as Record<string, unknown>;
      const shown = spec.name === 'get_map' ? { ...data, map: mapData(data, input) } : data;
      return toResult(narrator.report(call, env, { lead: env.ok ? readLead(spec.name, data, input) : [], structured: { data: shown } }));
    }

    const env = await runTicket(spec as ToolSpec & { route: { kind: 'run'; plan: string } }, input, { bridge, ctx, narrator, cursor });
    if (spec.name === 'screenshot') return await screenshot(env, input, call, narrator);
    return toResult(narrator.report(call, env));
  } catch (error) {
    if (error instanceof BridgeUnavailable) return toResult(failure(error.code, error.message, spec.name));
    log(`${spec.name} failed`, error);
    return toResult(failure('internal', `Internal error in ${spec.name}: ${error instanceof Error ? error.message : String(error)}`, spec.name));
  }
}

export function register(server: McpServer, catalog: readonly ToolSpec[], deps: ServerDeps): void {
  const narrator = new Narrator();
  const cursor = new WaitCursor();
  for (const spec of catalog) {
    if (spec.debugOnly && !deps.settings.debug) continue;
    const meta = spec.purchase && deps.settings.confirmPurchases ? { _meta: { 'anthropic/requiresUserInteraction': true } } : {};
    server.registerTool(
      spec.name,
      {
        title: spec.title,
        description: spec.description,
        inputSchema: spec.input,
        outputSchema: OUTPUT,
        annotations: { title: spec.title, ...ANNOTATIONS[spec.annotation], openWorldHint: spec.openWorld ?? false },
        ...meta,
      },
      (input: Record<string, unknown>, ctx: ServerContext) => handle(spec, input, ctx, deps, narrator, cursor),
    );
  }
}
