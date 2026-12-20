/** Connects a real MCP client in memory to the real server (seam 3). */
import { Client, InMemoryTransport } from '@modelcontextprotocol/client';
import type { Bridge } from '../../src/bridge/Bridge.js';
import type { OpenData } from '../../src/opendata/OpenData.js';
import type { Wiki } from '../../src/wiki/Wiki.js';
import { createServer, type Settings } from '../../src/server.js';
import { FakeBridge } from './FakeBridge.js';

export interface Harness {
  client: Client;
  bridge: Bridge;
  close(): Promise<void>;
}

export async function connect(
  options: { bridge?: Bridge; openData?: OpenData; wiki?: Wiki; settings?: Partial<Settings> } = {},
): Promise<Harness> {
  const bridge = options.bridge ?? new FakeBridge();
  const server = createServer({
    bridge,
    ...(options.openData ? { openData: options.openData } : {}),
    ...(options.wiki ? { wiki: options.wiki } : {}),
    settings: { confirmPurchases: false, debug: false, ...options.settings },
  });
  const [clientSide, serverSide] = InMemoryTransport.createLinkedPair();
  await server.connect(serverSide);
  const client = new Client({ name: 'test', version: '0.0.0' });
  await client.connect(clientSide);
  return {
    client,
    bridge,
    async close() {
      await client.close();
      await server.close();
    },
  };
}

/** The text of a tool result's text blocks, joined. */
export function textOf(result: { content?: unknown }): string {
  const content = (result.content ?? []) as Array<{ type: string; text?: string }>;
  return content
    .filter((c) => c.type === 'text')
    .map((c) => c.text ?? '')
    .join('\n');
}
