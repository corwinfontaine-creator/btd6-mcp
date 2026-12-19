#!/usr/bin/env node
// Composition root (design §1.2, main.ts). stdout carries JSON-RPC only; log to stderr.
import { serveStdio } from '@modelcontextprotocol/server/stdio';
import { createServer } from './server.js';

serveStdio(() => createServer(), {
  onerror: (error) => console.error('[btd6-mcp]', error),
});
