/**
 * Runner (design §1.2): one generic handler serves every tool.
 */
import type { McpServer } from '@modelcontextprotocol/server';
import type { ServerDeps } from '../server.js';
import type { ToolSpec } from '../tools/catalog.js';

const ANNOTATIONS = {
  ro: { readOnlyHint: true, destructiveHint: false },
  D: { readOnlyHint: false, destructiveHint: true },
  '-': { readOnlyHint: false, destructiveHint: false },
} as const;

export function register(server: McpServer, catalog: readonly ToolSpec[], deps: ServerDeps): void {
  for (const spec of catalog) {
    if (spec.debugOnly && !deps.settings.debug) continue;
    const meta = spec.purchase && deps.settings.confirmPurchases ? { _meta: { 'anthropic/requiresUserInteraction': true } } : {};
    server.registerTool(
      spec.name,
      {
        title: spec.title,
        description: spec.description,
        inputSchema: spec.input,
        annotations: { title: spec.title, ...ANNOTATIONS[spec.annotation], openWorldHint: spec.openWorld ?? false },
        ...meta,
      },
      async () => ({ content: [{ type: 'text' as const, text: 'not implemented' }], isError: true }),
    );
  }
}
