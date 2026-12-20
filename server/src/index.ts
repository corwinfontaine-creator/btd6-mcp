#!/usr/bin/env node
// Composition root (design §1.2, main.ts). stdout carries JSON-RPC only; log to stderr.
import { serveStdio } from '@modelcontextprotocol/server/stdio';
import { HttpBridge } from './bridge/HttpBridge.js';
import { NkOpenData } from './opendata/OpenData.js';
import { createServer, settingsFromEnv } from './server.js';
import { BloonsWiki } from './wiki/Wiki.js';

const bridge = new HttpBridge();
const openData = new NkOpenData();
const wiki = new BloonsWiki();
const settings = settingsFromEnv(process.env);

serveStdio(() => createServer({ bridge, openData, wiki, settings }), {
  onerror: (error) => console.error('[btd6-mcp]', error),
});
