import { Client, InMemoryTransport } from '@modelcontextprotocol/client';
import { describe, expect, it } from 'vitest';
import { Envelope } from '../src/protocol/types.js';
import { createServer } from '../src/server.js';

describe('btd6-mcp server', () => {
  it('answers an MCP client connected in memory', async () => {
    const [clientSide, serverSide] = InMemoryTransport.createLinkedPair();
    const server = createServer();
    await server.connect(serverSide);
    const client = new Client({ name: 'smoke', version: '0.0.0' });
    await client.connect(clientSide);

    expect(client.getServerVersion()?.name).toBe('btd6-mcp');
    const { tools } = await client.listTools();
    expect(tools).toEqual([]);

    await client.close();
    await server.close();
  });

  it('parses the in-match envelope from design §2.2', () => {
    const wire = {
      ok: true,
      result: { towerId: 7, cost: 255 },
      pending: null,
      screen: {
        id: 'in_match',
        phase: 'between_rounds',
        transitioning: false,
        popup: null,
        mode: { map: 'MonkeyMeadow', difficulty: 'Hard', mode: 'CHIMPS', flaggable: false },
      },
      match: { id: 'm-7f3a', actionsAllowed: true },
      board: {
        cash: 395,
        lives: 1,
        round: 6,
        lastRound: 100,
        speed: 'normal',
        autoStart: false,
        towers: [
          {
            id: 7,
            type: 'DartMonkey',
            tiers: '0-0-0',
            at: { x: -40, y: 20 },
            targeting: 'First',
            next: [140, 115, 85],
            sell: 178,
            abilitiesReady: [],
          },
        ],
        hero: null,
      },
      seq: 1042,
      someFutureField: 'kept',
    };

    const envelope = Envelope.parse(wire);

    expect(envelope.board?.towers[0]?.at).toEqual({ x: -40, y: 20 });
    expect(envelope.screen.mode?.flaggable).toBe(false);
    expect((envelope as Record<string, unknown>).someFutureField).toBe('kept');
  });
});
