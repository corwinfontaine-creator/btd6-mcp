/**
 * get_current_events through the MCP client, with NkOpenData reading a local
 * node:http server that serves hand-made JSON shaped like data.ninjakiwi.com
 * (`{error, success, body: [...]}`, times in epoch ms). No real event data.
 */
import { createServer, type Server } from 'node:http';
import type { AddressInfo } from 'node:net';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { FixtureOpenData, NkOpenData } from '../src/opendata/OpenData.js';
import { connect, textOf, type Harness } from './support/harness.js';

const T0 = Date.parse('2027-01-10T12:00:00.000Z');
const DAY = 24 * 3600 * 1000;

const ok = (body: unknown[]) => ({ error: null, success: true, body });

const FIXTURES: Record<string, unknown> = {
  '/btd6/races': ok([
    { id: 'Fixture_Sprint_aa', name: 'Fixture Sprint', start: T0 - DAY, end: T0 + DAY, totalScores: 0 },
    { id: 'Later_Rush_dd', name: 'Later Rush', start: T0 + 19 * DAY, end: T0 + 21 * DAY, totalScores: 0 },
    { id: 'Next_Rush_cc', name: 'Next Rush', start: T0 + 12 * DAY, end: T0 + 14 * DAY, totalScores: 0 },
    { id: 'Old_Dash_bb', name: 'Old Dash', start: T0 - 9 * DAY, end: T0 - 5 * DAY, totalScores: 0 },
  ]),
  '/btd6/bosses': ok([{ id: 'boss1', name: 'Test Blimp', bossType: 'test', start: T0 - DAY, end: T0 + 2 * DAY }]),
  '/btd6/ct': ok([{ id: 'ct1', start: T0 - 2 * DAY, end: T0 + 5 * DAY, totalScores_player: 0 }]),
  '/btd6/odyssey': ok([{ id: 'od1', name: 'Fixture Voyage', description: 'Hand made.', start: T0 - DAY, end: T0 + 3 * DAY }]),
  '/btd6/challenges/filter/daily': ok([
    { name: 'Standard 2: Fixture Challenge', createdAt: T0 - 3600_000, id: 'rot2' },
    { name: 'Standard 1: Older Challenge', createdAt: T0 - DAY - 3600_000, id: 'rot1' },
  ]),
};

let http: Server;
let baseUrl: string;
let requests: string[];
let failing: Set<string>;
let h: Harness | undefined;

beforeEach(async () => {
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(T0);
  requests = [];
  failing = new Set();
  http = createServer((req, res) => {
    const path = req.url ?? '';
    requests.push(path);
    const body = FIXTURES[path];
    if (!body || failing.has(path)) {
      res.writeHead(500).end('{"error":"boom","success":false}');
      return;
    }
    res.writeHead(200, { 'content-type': 'application/json' }).end(JSON.stringify(body));
  });
  await new Promise<void>((resolve) => http.listen(0, '127.0.0.1', resolve));
  baseUrl = `http://127.0.0.1:${(http.address() as AddressInfo).port}/btd6/`;
});

afterEach(async () => {
  vi.useRealTimers();
  await h?.close();
  h = undefined;
  await new Promise<void>((resolve) => http.close(() => resolve()));
});

const CURRENT =
  'Running now: races: Fixture Sprint from 2027-01-09T12:00:00.000Z until 2027-01-11T12:00:00.000Z; ' +
  'bosses: Test Blimp from 2027-01-09T12:00:00.000Z until 2027-01-12T12:00:00.000Z; ' +
  'ct: Contested Territory from 2027-01-08T12:00:00.000Z until 2027-01-15T12:00:00.000Z; ' +
  'odyssey: Fixture Voyage from 2027-01-09T12:00:00.000Z until 2027-01-13T12:00:00.000Z; ' +
  'daily: Standard 2: Fixture Challenge from 2027-01-10T11:00:00.000Z. ' +
  'Coming up: races: Next Rush from 2027-01-22T12:00:00.000Z until 2027-01-24T12:00:00.000Z; ' +
  'races: Later Rush from 2027-01-29T12:00:00.000Z until 2027-01-31T12:00:00.000Z.';

describe('get_current_events over NkOpenData', () => {
  it('lists the events running now, then those coming up soonest first, dropping ended ones, and today\'s daily challenge', async () => {
    h = await connect({ openData: new NkOpenData(baseUrl) });
    const result = await h.client.callTool({ name: 'get_current_events', arguments: {} });
    expect(result.isError).toBeFalsy();
    expect(textOf(result)).toBe(CURRENT);
    expect(result.structuredContent).toMatchObject({ ok: true, stale: false, failed: [] });
    const structured = result.structuredContent as { now: Array<{ id: string }>; upcoming: Array<{ id: string }> };
    expect(structured.now.map((e) => e.id)).toEqual(['Fixture_Sprint_aa', 'boss1', 'ct1', 'od1', 'rot2']);
    expect(structured.upcoming.map((e) => e.id)).toEqual(['Next_Rush_cc', 'Later_Rush_dd']);
  });

  it('asks only for the kinds requested', async () => {
    h = await connect({ openData: new NkOpenData(baseUrl) });
    const result = await h.client.callTool({ name: 'get_current_events', arguments: { kinds: ['odyssey'] } });
    expect(textOf(result)).toBe('Running now: odyssey: Fixture Voyage from 2027-01-09T12:00:00.000Z until 2027-01-13T12:00:00.000Z.');
    expect(requests).toEqual(['/btd6/odyssey']);
  });

  it('caches for 10 minutes', async () => {
    h = await connect({ openData: new NkOpenData(baseUrl) });
    await h.client.callTool({ name: 'get_current_events', arguments: { kinds: ['races'] } });
    vi.setSystemTime(T0 + 9 * 60_000);
    await h.client.callTool({ name: 'get_current_events', arguments: { kinds: ['races'] } });
    expect(requests).toEqual(['/btd6/races']);
    vi.setSystemTime(T0 + 11 * 60_000);
    await h.client.callTool({ name: 'get_current_events', arguments: { kinds: ['races'] } });
    expect(requests).toEqual(['/btd6/races', '/btd6/races']);
  });

  it('on a partial failure keeps the last good data and says it may be stale', async () => {
    h = await connect({ openData: new NkOpenData(baseUrl) });
    await h.client.callTool({ name: 'get_current_events', arguments: { kinds: ['races', 'bosses'] } });
    failing.add('/btd6/races');
    vi.setSystemTime(T0 + 11 * 60_000);
    const result = await h.client.callTool({ name: 'get_current_events', arguments: { kinds: ['races', 'bosses'] } });
    expect(textOf(result)).toBe(
      'Running now: races: Fixture Sprint from 2027-01-09T12:00:00.000Z until 2027-01-11T12:00:00.000Z; bosses: Test Blimp from 2027-01-09T12:00:00.000Z until 2027-01-12T12:00:00.000Z. ' +
        'Coming up: races: Next Rush from 2027-01-22T12:00:00.000Z until 2027-01-24T12:00:00.000Z; races: Later Rush from 2027-01-29T12:00:00.000Z until 2027-01-31T12:00:00.000Z. ' +
        'Some data may be stale: races could not be fetched.',
    );
    expect(result.structuredContent).toMatchObject({ stale: true, failed: ['races'] });
  });

  it('with nothing fetched and no cache, says so', async () => {
    failing.add('/btd6/ct');
    h = await connect({ openData: new NkOpenData(baseUrl) });
    const result = await h.client.callTool({ name: 'get_current_events', arguments: { kinds: ['ct'] } });
    expect(textOf(result)).toBe('Nothing running now. Some data may be stale: ct could not be fetched.');
  });
});

describe('get_current_events over FixtureOpenData', () => {
  const NOW = Date.parse('2026-12-19T12:00:00.000Z');
  const at = (days: number) => new Date(NOW + days * DAY).toISOString();
  const race = (id: string, from: number, to: number) => ({ kind: 'races' as const, id, name: id, start: at(from), end: at(to) });

  it('serves hand-made summaries without the network or the game', async () => {
    h = await connect({ openData: new FixtureOpenData([race('Hand Race', -1, 1)], [], () => NOW) });
    const result = await h.client.callTool({ name: 'get_current_events', arguments: {} });
    expect(textOf(result)).toBe('Running now: races: Hand Race from 2026-12-18T12:00:00.000Z until 2026-12-20T12:00:00.000Z.');
  });

  it('never lists a far-future race as running now (live: 58.2, a race starting 2027-01-22 on 2026-12-19)', async () => {
    h = await connect({ openData: new FixtureOpenData([race('Future Race', 34, 37)], [], () => NOW) });
    const result = await h.client.callTool({ name: 'get_current_events', arguments: {} });
    expect(textOf(result)).toBe('Nothing running now. Coming up: races: Future Race from 2027-01-22T12:00:00.000Z until 2027-01-25T12:00:00.000Z.');
    expect(result.structuredContent).toMatchObject({ now: [], upcoming: [{ id: 'Future Race' }] });
  });

  it('keeps the five soonest upcoming events per kind and drops ended ones', async () => {
    const events = [
      race('R7', 70, 71), race('R3', 30, 31), race('R6', 60, 61), race('R1', 10, 11), race('R5', 50, 51), race('R2', 20, 21), race('R4', 40, 41),
      race('Ended', -5, -1),
      { kind: 'bosses' as const, id: 'B1', name: 'B1', start: at(2), end: at(4) },
    ];
    h = await connect({ openData: new FixtureOpenData(events, [], () => NOW) });
    const result = await h.client.callTool({ name: 'get_current_events', arguments: {} });
    const structured = result.structuredContent as { now: unknown[]; upcoming: Array<{ id: string }> };
    expect(structured.now).toEqual([]);
    expect(structured.upcoming.map((e) => e.id)).toEqual(['R1', 'R2', 'R3', 'R4', 'R5', 'B1']);
    expect(textOf(result)).not.toContain('Ended');
  });

  it('an event that ends exactly now has ended, and one that starts exactly now is running', async () => {
    h = await connect({ openData: new FixtureOpenData([race('Just Ended', -2, 0), race('Just Started', 0, 2)], [], () => NOW) });
    const result = await h.client.callTool({ name: 'get_current_events', arguments: {} });
    expect(result.structuredContent).toMatchObject({ now: [{ id: 'Just Started' }], upcoming: [] });
  });
});
