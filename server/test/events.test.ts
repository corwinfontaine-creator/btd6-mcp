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
  'Current events: races: Fixture Sprint from 2027-01-09T12:00:00.000Z until 2027-01-11T12:00:00.000Z; ' +
  'bosses: Test Blimp from 2027-01-09T12:00:00.000Z until 2027-01-12T12:00:00.000Z; ' +
  'ct: Contested Territory from 2027-01-08T12:00:00.000Z until 2027-01-15T12:00:00.000Z; ' +
  'odyssey: Fixture Voyage from 2027-01-09T12:00:00.000Z until 2027-01-13T12:00:00.000Z; ' +
  'daily: Standard 2: Fixture Challenge from 2027-01-10T11:00:00.000Z.';

describe('get_current_events over NkOpenData', () => {
  it('lists current and upcoming events of every kind, dropping ended ones, and today\'s daily challenge', async () => {
    h = await connect({ openData: new NkOpenData(baseUrl) });
    const result = await h.client.callTool({ name: 'get_current_events', arguments: {} });
    expect(result.isError).toBeFalsy();
    expect(textOf(result)).toBe(CURRENT);
    expect(result.structuredContent).toMatchObject({ ok: true, stale: false, failed: [] });
  });

  it('asks only for the kinds requested', async () => {
    h = await connect({ openData: new NkOpenData(baseUrl) });
    const result = await h.client.callTool({ name: 'get_current_events', arguments: { kinds: ['odyssey'] } });
    expect(textOf(result)).toBe('Current events: odyssey: Fixture Voyage from 2027-01-09T12:00:00.000Z until 2027-01-13T12:00:00.000Z.');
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
      'Current events: races: Fixture Sprint from 2027-01-09T12:00:00.000Z until 2027-01-11T12:00:00.000Z; bosses: Test Blimp from 2027-01-09T12:00:00.000Z until 2027-01-12T12:00:00.000Z. Some data may be stale: races could not be fetched.',
    );
    expect(result.structuredContent).toMatchObject({ stale: true, failed: ['races'] });
  });

  it('with nothing fetched and no cache, says so', async () => {
    failing.add('/btd6/ct');
    h = await connect({ openData: new NkOpenData(baseUrl) });
    const result = await h.client.callTool({ name: 'get_current_events', arguments: { kinds: ['ct'] } });
    expect(textOf(result)).toBe('No current events. Some data may be stale: ct could not be fetched.');
  });
});

describe('get_current_events over FixtureOpenData', () => {
  it('serves hand-made summaries without the network or the game', async () => {
    h = await connect({ openData: new FixtureOpenData([{ kind: 'races', id: 'r1', name: 'Hand Race', start: '2027-01-01T00:00:00.000Z', end: '2027-01-03T00:00:00.000Z' }]) });
    const result = await h.client.callTool({ name: 'get_current_events', arguments: {} });
    expect(textOf(result)).toBe('Current events: races: Hand Race from 2027-01-01T00:00:00.000Z until 2027-01-03T00:00:00.000Z.');
  });
});
