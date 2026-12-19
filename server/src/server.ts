import { McpServer } from '@modelcontextprotocol/server';

export const SERVER_NAME = 'btd6-mcp';
export const SERVER_VERSION = '0.1.0';

/**
 * Builds the MCP server. Skeleton: the Runner will register every tool from
 * the ToolCatalog here (design §1.2).
 */
export function createServer(): McpServer {
  return new McpServer({ name: SERVER_NAME, version: SERVER_VERSION }, { capabilities: { tools: {} } });
}
