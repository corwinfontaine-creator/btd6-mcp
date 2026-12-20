import { McpServer } from '@modelcontextprotocol/server';
import type { Bridge } from './bridge/Bridge.js';
import type { OpenData } from './opendata/OpenData.js';
import type { Wiki } from './wiki/Wiki.js';
import { register } from './runner/Runner.js';
import { CATALOG } from './tools/catalog.js';

export const SERVER_NAME = 'btd6-mcp';
export const SERVER_VERSION = '0.1.0';

export interface Settings {
  /** BTD6_MCP_CONFIRM_PURCHASES=1: Purchase tools carry _meta["anthropic/requiresUserInteraction"]. */
  confirmPurchases: boolean;
  /** BTD6_MCP_DEBUG=1: also list ui_inspect. */
  debug: boolean;
}

export interface ServerDeps {
  bridge: Bridge;
  openData?: OpenData;
  wiki?: Wiki;
  settings: Settings;
}

export function settingsFromEnv(env: NodeJS.ProcessEnv): Settings {
  return { confirmPurchases: env.BTD6_MCP_CONFIRM_PURCHASES === '1', debug: env.BTD6_MCP_DEBUG === '1' };
}

/** Builds the MCP server: one generic Runner handler per ToolCatalog entry (design §1.2). */
export function createServer(deps: ServerDeps): McpServer {
  const server = new McpServer({ name: SERVER_NAME, version: SERVER_VERSION }, { capabilities: { tools: {} } });
  register(server, CATALOG, deps);
  return server;
}
