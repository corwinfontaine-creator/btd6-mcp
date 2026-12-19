/**
 * Finding the mod's connection (design §1.2, ADR 0002): BTD6_MCP_TOKEN and
 * BTD6_MCP_PORT, then <BTD6_GAME_DIR>/UserData/btd6-mcp/connection.json, then
 * the BloonsTD6 folder of every Steam library listed in Steam's
 * libraryfolders.vdf.
 */
import { existsSync, readFileSync } from 'node:fs';
import { homedir } from 'node:os';
import { join } from 'node:path';
import { DEFAULT_PORT } from '../protocol/types.js';

export interface Connection {
  port: number;
  token: string;
  /** Where it came from: "env" or the connection.json path. */
  source: string;
}

export const CONNECTION_FILE = join('UserData', 'btd6-mcp', 'connection.json');

export function defaultSteamRoots(env: NodeJS.ProcessEnv = process.env): string[] {
  if (process.platform === 'win32') {
    const pf86 = env['ProgramFiles(x86)'] ?? env['PROGRAMFILES(X86)'] ?? 'C:\\Program Files (x86)';
    return [join(pf86, 'Steam')];
  }
  if (process.platform === 'darwin') return [join(homedir(), 'Library', 'Application Support', 'Steam')];
  return [join(homedir(), '.steam', 'steam'), join(homedir(), '.local', 'share', 'Steam')];
}

/** Library folders listed in <steamRoot>/steamapps/libraryfolders.vdf, plus the root itself. */
export function steamLibraries(steamRoot: string): string[] {
  const libraries = [steamRoot];
  const vdf = join(steamRoot, 'steamapps', 'libraryfolders.vdf');
  if (!existsSync(vdf)) return libraries;
  try {
    const text = readFileSync(vdf, 'utf8');
    for (const m of text.matchAll(/"path"\s+"((?:[^"\\]|\\.)*)"/g)) {
      const path = (m[1] ?? '').replace(/\\\\/g, '\\');
      if (path && !libraries.includes(path)) libraries.push(path);
    }
  } catch {
    // An unreadable vdf only means fewer places to look.
  }
  return libraries;
}

/** The candidate game folders, in precedence order. */
export function gameDirs(env: NodeJS.ProcessEnv, steamRoots: readonly string[]): string[] {
  const dirs: string[] = [];
  if (env.BTD6_GAME_DIR) dirs.push(env.BTD6_GAME_DIR);
  for (const root of steamRoots) {
    for (const lib of steamLibraries(root)) dirs.push(join(lib, 'steamapps', 'common', 'BloonsTD6'));
  }
  return dirs;
}

export function findConnection(env: NodeJS.ProcessEnv, steamRoots: readonly string[]): Connection | undefined {
  if (env.BTD6_MCP_TOKEN) {
    const port = env.BTD6_MCP_PORT ? Number(env.BTD6_MCP_PORT) : DEFAULT_PORT;
    return { port, token: env.BTD6_MCP_TOKEN, source: 'env' };
  }
  for (const dir of gameDirs(env, steamRoots)) {
    const file = join(dir, CONNECTION_FILE);
    if (!existsSync(file)) continue;
    try {
      const json = JSON.parse(readFileSync(file, 'utf8')) as { port?: unknown; token?: unknown };
      if (typeof json.token !== 'string' || !json.token) continue;
      const port = typeof json.port === 'number' ? json.port : DEFAULT_PORT;
      return { port, token: json.token, source: file };
    } catch {
      continue;
    }
  }
  return undefined;
}
