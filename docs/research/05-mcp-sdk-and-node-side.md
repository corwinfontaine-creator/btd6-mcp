# 05 — MCP SDK and the Node side

Research date: 2026-12-19. Scope: the TypeScript stdio MCP server that bridges Claude to the in-game HTTP API on `127.0.0.1:7643`. Every claim cites its source inline. Anything I could not confirm is marked **UNCONFIRMED**.

---

## 1. Which SDK to use (v1 vs v2)

### 1.1 Current versions (npm registry, read 2026-12-19)

| Package | Latest | Notes | Source |
|---|---|---|---|
| `@modelcontextprotocol/server` | **2.6.0** (published 2026-12-17) | deps: `zod ^4.2.0`, `@modelcontextprotocol/core 2.6.0`, `@opentelemetry/api ~1.9.0`; `engines.node >=20` | https://registry.npmjs.org/@modelcontextprotocol/server/latest |
| `@modelcontextprotocol/client` | 2.6.0 | used only in tests | https://registry.npmjs.org/@modelcontextprotocol/client/latest |
| `@modelcontextprotocol/sdk` (v1 line) | **1.32.3** (2026-12-17) | `peerDependencies: zod "^3.25 \|\| ^4.0"`, `engines.node >=18` | https://registry.npmjs.org/@modelcontextprotocol/sdk |
| `zod` | 4.6.7 | | https://registry.npmjs.org/zod/latest |
| `vitest` | 5.1.2 | `engines.node ^22.12.0 \|\| ^24.0.0 \|\| >=26.0.0`; peer `vite ^6.4 \|\| ^7 \|\| ^8` | https://registry.npmjs.org/vitest/latest |
| `sharp` | 0.35.6 | `engines.node >=20.9.0`; prebuilt `@img/sharp-win32-x64` as an optional dep | https://registry.npmjs.org/sharp/latest |
| `node-screenshots` | 0.2.9 (2026-12-18) | `engines.node >=20` | https://registry.npmjs.org/node-screenshots |
| `@modelcontextprotocol/inspector` | 2.20.0 | dev tool | https://registry.npmjs.org/@modelcontextprotocol/inspector/latest |
| `tsx` 4.23.16, `tsdown` 0.23.11, `typescript` 7.1.2, `@types/node` 26.6.12 | | build tooling | npm registry `/latest` for each |

GitHub releases (https://github.com/modelcontextprotocol/typescript-sdk/releases): `v2.6.0` and `@modelcontextprotocol/server@2.6.0` are tagged on `main`, 2026-12-17; `1.32.3` is tagged on the `v1.x` branch the same day.

### 1.2 v2 is the stable line

The README on `main` at tag `v2.6.0` says that `main` is v2 (`@modelcontextprotocol/server`, `@modelcontextprotocol/client`), that it is "the stable release line, implementing the 2026-07-28 MCP spec", and that v1.x "continues to receive bug fixes and security updates for at least six months after the v2 release (2026-07-27)" (https://github.com/modelcontextprotocol/typescript-sdk/blob/v2.6.0/README.md). Per `VERSIONING.md`, `core`, `client`, `server`, `server-legacy` and `codemod` "form a fixed group and always release together with the same version" (https://github.com/modelcontextprotocol/typescript-sdk/blob/v2.6.0/VERSIONING.md).

**Recommendation: build on v2 (`@modelcontextprotocol/server@^2.6.0`) with `zod@^4`.** v1 security support is only guaranteed until about 2027-01-27 (six months after 2026-07-27), so a new public project should not start on it.

### 1.3 Zod

- v2: `zod ^4.2.0` is a regular **dependency** of `@modelcontextprotocol/server`, not a peer (npm registry, above). The README says schemas use Standard Schema: "bring Zod v4, Valibot, ArkType, or any compatible library" (README v2.6.0). Every v2 doc example imports `import * as z from 'zod/v4'` (docs/servers/tools.md at v2.6.0). Our project should depend on `zod@^4` itself so the versions match.
- v1: zod is a **required peer** `^3.25 || ^4.0`; "The SDK internally imports from `zod/v4`, but maintains backwards compatibility with projects using Zod v3.25 or later" (https://github.com/modelcontextprotocol/typescript-sdk/blob/1.32.3/README.md, line 38).
- v2 still accepts the v1 raw-shape form (`inputSchema: { x: z.number() }`), but it is marked `@deprecated Wrap with z.object({...}) instead` (packages/server/src/server/mcp.ts at v2.6.0, overloads of `registerTool`). Use `z.object(...)`.

### 1.4 Imports and package layout (v2)

`@modelcontextprotocol/server` has an `exports` map with `.` and `./stdio` (plus `./ext/*` and `./validators/ajv`) (packages/server/package.json at v2.6.0). Deep imports in the v1 style (`.../sdk/server/mcp.js`) do not resolve. From docs/get-started/packages.md (v2.6.0):

```ts
import { McpServer } from '@modelcontextprotocol/server';
import { serveStdio } from '@modelcontextprotocol/server/stdio';   // also exports StdioServerTransport
```

The package is ESM-first ("the SDK ships ES modules only", docs/get-started/first-server.md), so set `"type": "module"`. The package.json also ships `require` conditions, so CJS resolves, but we don't need it.

---

## 2. High-level server API (v2.6.0)

### 2.1 Minimal stdio server

From README v2.6.0 and docs/serving/stdio.md (v2.6.0):

```ts
import { McpServer } from '@modelcontextprotocol/server';
import { serveStdio } from '@modelcontextprotocol/server/stdio';
import * as z from 'zod/v4';

function createServer(): McpServer {
  const server = new McpServer({ name: 'btd6-mcp', version: '1.0.0' });
  server.registerTool('greet', {
    description: 'Greet someone by name',
    inputSchema: z.object({ name: z.string() }),
  }, async ({ name }) => ({ content: [{ type: 'text', text: `Hello, ${name}!` }] }));
  return server;
}

const handle = serveStdio(createServer);
console.error('btd6-mcp running on stdio');           // stderr only!
process.on('SIGINT', () => void handle.close());
```

- In v2, `serveStdio(factory)` "replaces the `new StdioServerTransport()` + `server.connect(transport)` wiring" (docs/serving/stdio.md). The older `new StdioServerTransport()` + `server.connect()` pair still exists (the README Getting Started snippet uses it, and `./stdio` exports it), but `serveStdio` is what the docs recommend.
- `serveStdio` takes a `legacy` option that defaults to `'serve'`: "a 2025-era opening pins the connection to a legacy instance from your factory and serves it exactly as a hand-wired stdio server would" (docs/serving/legacy-clients.md v2.6.0). So hosts on 2025-era protocol revisions keep working, and so do hosts on 2026-07-28.
- **stdout is the JSON-RPC channel. Log with `console.error`**: "one `console.log` corrupts the JSON-RPC stream" (docs/get-started/first-server.md). Implementation rule: no `console.log` anywhere; use a logger that writes to stderr.
- "When the client closes its end (stdin reaches end-of-file), the transport closes itself… If yours does hold a keep-alive handle — a timer, a connection pool… release it when the connection closes", e.g. `server.server.onclose = () => clearInterval(...)` (docs/serving/stdio.md). This matters for us: an HTTP keep-alive agent or a polling timer pointed at the mod must be released, or `node` won't exit when Claude closes the server.

### 2.2 `registerTool(name, config, handler)`

Config fields at v2.6.0 (packages/server/src/server/mcp.ts, `registerTool` overloads): `title?`, `description?`, `inputSchema?` (Standard Schema), `outputSchema?`, `annotations?: ToolAnnotations`, `icons?: Icon[]`, `scopeChallenge?`, `_meta?: Record<string, unknown>`. It returns a `RegisteredTool`, which has update/enable/disable helpers that call `sendToolListChanged()` (same file, around line 1084–1097).

What the SDK does with the schema (docs/servers/tools.md v2.6.0):
- "From that one schema the SDK derives the JSON Schema the model sees, validates arguments before your handler runs, and infers the handler's argument types."
- `.describe()` text becomes the JSON Schema `description`, which is "the only documentation the model gets for that argument". **Describe every field**, coordinates especially (e.g. "world X, map space ≈ −150..150", UNCONFIRMED range; see the map/coordinate research doc).
- Invalid arguments come back as an ordinary result, `isError: true`, with text such as `Input validation error: Invalid arguments for tool search: limit: Too big: expected number to be <=50`, and the handler never runs.
- Optional `maxToolInputElements` in the `McpServer` constructor caps the number of array and object elements per call. It is off by default.

### 2.3 `outputSchema` / `structuredContent`

From docs/servers/tools.md (v2.6.0):

```ts
server.registerTool('get-game-state', {
  description: 'Current match state',
  inputSchema: z.object({}),
  outputSchema: z.object({ cash: z.number(), lives: z.number(), round: z.number().int() }),
}, async () => {
  const output = await api.getState();
  return { content: [{ type: 'text', text: JSON.stringify(output) }], structuredContent: output };
});
```

- "The SDK validates `structuredContent` against `outputSchema` at runtime before the result leaves your server, and advertises the derived JSON Schema in `tools/list`."
- "With a typed `outputSchema` you may leave out `content`; the server then sends the JSON of `structuredContent` as a single text block."
- For compile-time checking, type the callback as `ToolCallback<typeof inputSchema, typeof outputSchema>`.
- "The SDK skips `outputSchema` validation on any `isError` result" (docs/servers/errors.md).
- Design consequence: if the mod's JSON drifts (a game update renames a field), output validation fails and Claude sees an error. Keep output schemas permissive (`.passthrough()` / `z.looseObject`, optional fields) for game-derived data. Whether `.passthrough()` survives the v2 JSON-Schema conversion is **UNCONFIRMED**; test it.

### 2.4 Image content

From docs/servers/tools.md (v2.6.0), "Return other content types": `image` and `audio` carry base64 `data` with a `mimeType`, and one result can mix blocks:

```ts
return {
  content: [
    { type: 'image', data: pngBuffer.toString('base64'), mimeType: 'image/png' },
    { type: 'text', text: JSON.stringify({ gridSpacing: 20, imageSize: [w, h], worldBounds }) },
  ],
};
```

v1 is identical (docs/server.md at 1.32.3, `generate-chart` example).

How Claude Code handles images (https://code.claude.com/docs/en/mcp, "Images in tool results" and "MCP output limits and warnings"):
- PNG, JPEG, GIF and WebP are shown to Claude inline. "The inline copy may be scaled down or compressed", and Claude Code also saves the original bytes under the session's `tool-results` directory and gives Claude the path (requires Claude Code v2.1.283+).
- `MAX_MCP_OUTPUT_TOKENS` defaults to **25,000**, a warning appears above 10,000 tokens, and "Tools that return image data are still subject to `MAX_MCP_OUTPUT_TOKENS`." Text-only results over 50,000 chars are written to a file instead, unless the tool sets `_meta["anthropic/maxResultSizeChars"]` (hard ceiling 500,000).
- `isError` text over about 11,000 chars is truncated to the first 5,000 and last 5,000 characters.

Model-side image limits (https://platform.claude.com/docs/en/build-with-claude/vision, "Resolution and token cost"): cost is `⌈w/28⌉ × ⌈h/28⌉` visual tokens. Claude 4.7+ is "High-resolution" with a max long edge of 2,576 px and at most 4,784 visual tokens. Other models are "Standard" at 1,568 px and 1,568 tokens. 1920×1080 goes to 1456×819 on Standard and is not resized on High-res (2,691 tokens). Maximum dimensions are 8000×8000.

**Recommendation:** resize screenshots in Node before returning them, so the grid labels stay legible and we control the world→pixel mapping exactly. Default to a 1568 px long edge (it works on every model), offer a `maxLongEdge` parameter up to 2576, and prefer JPEG/WebP at quality ~80 over PNG to stay under the 25k-token cap. Return the final image size and mapping in a text or `structuredContent` block next to the image. Whether Claude Code counts image bytes or visual tokens against `MAX_MCP_OUTPUT_TOKENS` is **UNCONFIRMED**; measure a 1568 px JPEG in practice.

### 2.5 Annotations

From docs/servers/tools.md (v2.6.0): `title` is the display name, and `annotations` are behaviour hints: `{ readOnlyHint, destructiveHint, idempotentHint }` (the spec also has `openWorldHint`). "Annotations never change how the SDK runs the tool — clients use them… a host can auto-approve a read-only tool and require confirmation before a destructive one."

Claude Code behaviour (https://code.claude.com/docs/en/mcp, "Mark tools that are safe to call twice"):
- `readOnlyHint: true`: "Claude Code also runs the tool's calls in parallel with other read-only calls", and the call may be repeated after a dropped connection.
- `idempotentHint: true`: safe to repeat once on reconnect. (The doc says the retry happens for HTTP servers and claude.ai connectors; it does not mention stdio.)
- `_meta["anthropic/requiresUserInteraction"]: true` (on the tool entry, not inside annotations) makes Claude Code show the permission prompt **on every call**, even in `auto` / `bypassPermissions` mode, with no "don't ask again" (same page, "Require approval for a specific tool").

Suggested mapping for btd6-mcp:

| Tool class | readOnlyHint | destructiveHint | idempotentHint | `_meta` |
|---|---|---|---|---|
| get_state, list_towers, account info, screenshot | true | false | true | |
| place_tower, upgrade, set_targeting, use_ability, start_round | false | false | false | |
| set_speed, set_auto_start (same args, same result) | false | false | true | |
| sell_tower, restart_match, quit_to_menu | false | **true** | false | |
| spend currency (unlock upgrade with XP, buy MK, buy power) | false | **true** | false | `anthropic/requiresUserInteraction: true` **only when** the user's opt-in "confirm purchases" setting is on (env var/config read at startup; register the `_meta` based on it) |

### 2.6 Error reporting

From docs/servers/errors.md (v2.6.0):
- Return `{ content: [{ type: 'text', text: '…' }], isError: true }` for failures the model should see and recover from. "Put the recovery hint in `text` — it is the only thing the model has to work with."
- A thrown exception in a tool handler is converted to the same `isError: true` shape, with the message as the text. A thrown `ProtocolError` also becomes `isError` inside tools. The only exceptions that escape are `UrlElicitationRequiredError` (2025-11-25) and `MissingRequiredClientCapabilityError` (2026-07-28).
- `ProtocolError` / `ProtocolErrorCode` replace v1's `McpError` / `ErrorCode`, and are meant for resource, prompt and completion callbacks.

Recommendation: wrap all mod HTTP calls in one `callMod()` helper that maps failures to actionable `isError` text:
- `ECONNREFUSED`: "BTD6 is not running or the btd6-mcp mod is not loaded (MelonLoader + Mod Helper)."
- 401: "token mismatch, restart the game".
- 409 or a mod "wrong screen" code: "not in a match; call get_screen first".

---

## 3. Registering with Claude Code and Claude Desktop (Windows, stdio)

### 3.1 Claude Code

Syntax (https://code.claude.com/docs/en/mcp, "Option 3: Add a local stdio server"):

```bash
claude mcp add [options] <name> -- <command> [args...]
# e.g.
claude mcp add --transport stdio --scope user btd6 -- npx -y btd6-mcp
claude mcp add --transport stdio btd6 -- node C:\path\to\btd6-mcp\dist\index.js
```

- The `--` separates Claude's own options (`--transport`, `--env`, `--scope`) from the server command. `--scope` is `local` (the default, current project only), `project` (written to a checked-in `.mcp.json`) or `user` (all projects). For a game bridge, `--scope user` makes sense.
- `--env KEY=value` can be repeated. Put another option between `--env` and the server name, or the name is parsed as another pair.
- JSON form: `claude mcp add-json btd6 '{"command":"npx","args":["-y","btd6-mcp"]}'`. Pass the inner object, not the `mcpServers` wrapper.
- `MCP_TIMEOUT` controls server startup timeout. `MCP_TOOL_TIMEOUT` controls tool calls and is about 28 h if unset.
- The troubleshooting table on the same page says: "If a stdio server takes over 3 seconds to start, change its command from `npx` to the installed program". That favours a global install or `node <path>` over `npx` for daily use.
- Windows: the current page's only Windows-specific stdio note is about shutdown ("Claude Code closes the server's stdin, then ends the server's process tree if the process is still running 300 milliseconds later"). Older guidance said native Windows needed `cmd /c npx …`, because `npx` is a `.cmd` shim that can't be spawned without a shell. I found no such note on the current page, so this is **UNCONFIRMED** for current Claude Code. Document both forms in the README: `-- npx -y btd6-mcp`, with `-- cmd /c npx -y btd6-mcp` as the fallback if the server fails to connect. `node <absolute path>` always avoids the problem, because `node.exe` is a real executable.
- Because Claude Code kills the process tree 300 ms after closing stdin, our shutdown path must be quick: no awaiting a slow HTTP request to the mod on exit.

### 3.2 Claude Desktop

From https://modelcontextprotocol.io/docs/develop/connect-local-servers:
- Config file: `%APPDATA%\Claude\claude_desktop_config.json` on Windows (macOS: `~/Library/Application Support/Claude/claude_desktop_config.json`). Open it via Settings → Developer → Edit Config, then quit and restart Desktop completely.
- Format (Windows paths need escaped backslashes in JSON):

```json
{
  "mcpServers": {
    "btd6": {
      "command": "npx",
      "args": ["-y", "btd6-mcp@1.0.0"],
      "env": { "BTD6_MCP_PORT": "7643" }
    }
  }
}
```

  Or with a local build: `"command": "node", "args": ["C:\\Users\\you\\btd6-mcp\\dist\\index.js"]`.
- The page recommends pinning an exact version in `npx` args ("Always specify an exact version").
- Windows gotcha (same page): an `ENOENT` error with a literal `${APPDATA}` in a path is fixed by adding `"env": { "APPDATA": "C:\\Users\\username\\AppData\\Roaming" }`, and "`npx` may continue to fail if you have not installed npm globally" (`npm install -g npm`).
- Logs are in `%APPDATA%\Claude\logs`: `mcp.log` and `mcp-server-<NAME>.log`, which holds the server's stderr. That's a good reason to keep stderr logging informative.

### 3.3 Token hand-off

The mod generates the token. Rather than making users paste it into `--env`, have the mod write it (plus port) to a well-known file, for example `<BTD6>\UserData\btd6-mcp.json` (the MelonLoader `UserData` folder), or `%LOCALAPPDATA%\btd6-mcp\connection.json`. Node reads that file on every connect attempt, so a game restart that rotates the token just works. Allow `BTD6_MCP_TOKEN` / `BTD6_MCP_PORT` / `BTD6_GAME_DIR` env overrides. (This is a design proposal, not a sourced fact.)

---

## 4. Packaging as an npm package (`npx btd6-mcp`)

- The npm name `btd6-mcp` is **free**: `https://registry.npmjs.org/btd6-mcp` returned 404 on 2026-12-19.
- `bin`: "a map of command name to local file name"; "If you have a single executable, and its name should be the name of the package, then you can just supply it as a string"; "make sure that your file(s) referenced in `bin` starts with `#!/usr/bin/env node`" (https://docs.npmjs.com/cli/v11/configuring-npm/package-json). On Windows, npm generates `.cmd` / `.ps1` shims for `bin` entries, so the shebang isn't used there but is still required for macOS/Linux and `npx`.
- `files` whitelists what is published. `engines` is advisory unless `engine-strict` is set (same page).

Proposed `package.json`:

```json
{
  "name": "btd6-mcp",
  "version": "1.0.0",
  "description": "MCP server that lets Claude play Bloons TD 6 via the btd6-mcp MelonLoader mod",
  "license": "MIT",
  "type": "module",
  "bin": { "btd6-mcp": "dist/index.js" },
  "files": ["dist", "README.md", "LICENSE"],
  "engines": { "node": ">=20.9" },
  "scripts": {
    "build": "tsdown src/index.ts --format esm --platform node",
    "dev": "tsx src/index.ts",
    "test": "vitest run",
    "inspect": "npx @modelcontextprotocol/inspector node dist/index.js",
    "prepublishOnly": "npm run build && npm test"
  },
  "dependencies": {
    "@modelcontextprotocol/server": "^2.6.0",
    "zod": "^4.2.0",
    "sharp": "^0.35.6"
  },
  "devDependencies": {
    "@modelcontextprotocol/client": "^2.6.0",
    "vitest": "^5.1.2",
    "tsx": "^4.23.16",
    "tsdown": "^0.23.11",
    "typescript": "^7.1.2",
    "@types/node": "^26.6.12"
  }
}
```

- `engines >=20.9` is the strictest runtime floor: sharp needs `>=20.9.0` and the SDK needs `>=20`. Vitest 5 needs Node `^22.12 || ^24 || >=26` only for development and CI.
- `src/index.ts` must start with `#!/usr/bin/env node`. tsdown preserves it (**UNCONFIRMED**; otherwise add a banner option or use plain `tsc`). Choosing tsdown or `tsc` is a build-tool decision; `tsc` alone is enough because the package is ESM-only.
- TypeScript 7.1.2 is the native-Go `tsc` rewrite. Whether tsdown / vitest type tooling fully supports TS 7 is **UNCONFIRMED**. If there's friction, pin `typescript@^5.9` (the last JS-based line).
- Publish with npm provenance from GitHub Actions (`npm publish --provenance`). The MCP docs specifically call out provenance for local servers.
- Optional later step: an MCPB (`.mcpb`) Desktop Extension bundle for one-click Claude Desktop install. Out of scope here.

---

## 5. Screenshot strategy

### 5.1 Option A: the mod captures the frame (recommended)

Unity 6000.3 API (Unity Scripting Reference):
- `ScreenCapture.CaptureScreenshotAsTexture()` "Captures a screenshot of the game view into a Texture2D object". "always wait until the frame rendering process is complete before calling this method… call it from a coroutine that yields on WaitForEndOfFrame". Overloads take `int superSize` and `StereoScreenCaptureMode` (https://docs.unity.com/en-us/engine/6000.3/script-reference/unityengine/screencapture/capturescreenshotastexture).
- `ScreenCapture.CaptureScreenshotIntoRenderTexture(RenderTexture)` makes it possible to "read pixels asynchronously using AsyncGPUReadback", with the same end-of-frame rule. The doc example creates `new RenderTexture(Screen.width, Screen.height, 0)` and calls `AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, cb)` (https://docs.unity.com/en-us/engine/6000.3/script-reference/unityengine/screencapture/capturescreenshotintorendertexture). The page does not document vertical orientation. On D3D the RT readback is commonly bottom-up, so a Y-flip may be needed; **UNCONFIRMED, verify empirically**.
- `ImageConversion.EncodeToPNG(Texture2D)` / `EncodeToJPG(Texture2D, quality)` encode to `byte[]`.

Evidence this is usable in BTD6 under MelonLoader / Il2CppInterop:
1. **BTD6 Mod Helper itself calls `ImageConversion.EncodeToPNG`** in `Texture2DExt.SaveToPNG` / `TrySaveToPNG`. The latter does `RenderTexture.GetTemporary` → `Graphics.Blit` → `Texture2D.ReadPixels` → `ImageConversion.EncodeToPNG` → `File.WriteAllBytes` (https://github.com/gurrenm3/BTD-Mod-Helper/blob/master/BloonsTD6%20Mod%20Helper/Extensions/UnityExtensions/Texture2DExt.cs, master @ 1ba9e4e, 2026-12-16). Short excerpt:
   ```csharp
   var bytes = ImageConversion.EncodeToPNG(texture).ToArray();   // Il2Cpp byte[] -> managed
   ```
   Note the `.ToArray()`: the Il2Cpp interop return type is `Il2CppStructArray<byte>`, which must be copied to a managed `byte[]` before it goes on an HTTP response.
2. **Stripping:** I grep'd the local game files for names only (no decompilation). The native icalls `ScreenCapture::CaptureScreenshotAsTexture`, `ScreenCapture::CaptureScreenshotIntoRenderTexture`, `ImageConversion::EncodeToPNG`, `ImageConversion::EncodeToJPG`, `Texture2D::ReadPixelsImpl` and `AsyncGPUReadback` all appear in `UnityPlayer.dll`. In `global-metadata.dat`, `EncodeToPNG`, `ReadPixels`, `AsyncGPUReadback` and `WaitForEndOfFrame` appear, but `CaptureScreenshotAsTexture` does **not**. So the managed `ScreenCapture.CaptureScreenshotAsTexture` method is probably stripped from the game's IL2CPP build.
3. **Il2CppInterop unstripping** restores stripped Unity methods from the original Unity managed assemblies (`--unity <path to original Unity assemblies>`, https://github.com/BepInEx/Il2CppInterop/blob/master/Documentation/Command-Line-Usage.md). For icall-backed methods, it emits a stub that resolves the native icall via `IL2CPP.ResolveICall` (https://github.com/BepInEx/Il2CppInterop/blob/master/Il2CppInterop.Generator/Utils/UnstripGenerator.cs). MelonLoader downloads those assemblies automatically from `https://github.com/LavaGang/MelonLoader.UnityDependencies/releases/download/{EngineVersion}/Managed.zip` (https://github.com/LavaGang/MelonLoader/blob/master/Dependencies/Il2CppAssemblyGenerator/Packages/UnityDependencies.cs), and release **`6000.3.28` exists** (published 2026-11-03). Expected result: the unstripped `CaptureScreenshotAsTexture` stub works because the icall is present in `UnityPlayer.dll`. This is **UNCONFIRMED at runtime**.
   - **Safest path:** use `ReadPixels` (present in metadata and already used by Mod Helper). In an end-of-frame coroutine, call `new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false)`, then `tex.ReadPixels(new Rect(0,0,w,h),0,0)` with `RenderTexture.active = null` (which reads the back buffer), then `tex.Apply()` and `ImageConversion.EncodeToJPG(tex, 80)`. Fall back to `ScreenCapture.CaptureScreenshotAsTexture()` if ReadPixels returns black under DX12.
4. **End-of-frame in MelonLoader:** `MelonCoroutines.Start(IEnumerator)` runs coroutines through Unity. MelonLoader's `MonoEnumeratorWrapper` passes any yielded `Il2CppSystem.Object` straight to Unity, so `yield return new WaitForEndOfFrame();` (the Il2Cpp UnityEngine type) is honoured natively (https://github.com/LavaGang/MelonLoader/blob/master/Dependencies/SupportModules/Il2Cpp/MonoEnumeratorWrapper.cs and `MelonLoader/Utils/MelonCoroutines.cs`; latest release v0.7.4, 2026-12-19). The HTTP thread must hand the request to the main thread (a queue drained in `OnUpdate`), start the coroutine, and complete a `TaskCompletionSource<byte[]>` when the frame is captured. **Never call Unity APIs from the HttpListener thread.**
5. **Gotchas:**
   - Destroy the Texture2D after use (`Object.Destroy(tex)`), or it leaks GPU memory every screenshot.
   - `EncodeToPNG` at 2560×1440 takes tens of ms on the main thread and causes a visible hitch (**UNCONFIRMED** figure). Prefer `EncodeToJPG(tex, 75–85)`, and/or downscale on the GPU first (`Graphics.Blit` into a smaller RT, then ReadPixels). Or use the `CaptureScreenshotIntoRenderTexture` + `AsyncGPUReadback` path and encode raw RGBA on a worker thread. Even simpler: send raw RGBA to Node and let sharp encode it (`sharp(buf, { raw: { width, height, channels: 4 } })`).
   - Whether Screen-Space-Overlay UI canvases (the BTD6 HUD) are included in `CaptureScreenshotAsTexture` / back-buffer ReadPixels: generally yes for the final back buffer, but **UNCONFIRMED** for BTD6. Verify.
   - When the window is minimized, Unity may stop rendering; the capture then fails or is stale. Return a clear error.

**Why A is more robust for this project:**
- It is independent of monitor placement, DPI scaling, HDR, window occlusion and DX12 flip-model presentation.
- The image is in exactly the coordinate frame `Camera.WorldToScreenPoint` uses, so the grid mapping is exact.
- It has no native Node dependency and works the same if the game is on a secondary monitor or behind other windows.

### 5.2 Option B: capture the window from Node

- `node-screenshots` 0.2.9 is "A native Node.js screenshot library based on XCap", Windows x64/x86/ARM64. API: `Window.all()`, `window.captureImage()`, `Monitor.fromPoint()`, `image.crop()`, `toPng()`/`toJpeg()`/`toRaw()` (README in the npm registry, repo https://github.com/nashaofu/node-screenshots, HEAD 31644cc, 2026-12-18).
- node-screenshots depends on `xcap = { version = "0.10.1", features = ["image"] }`, **without** xcap's `wgc` (Windows.Graphics.Capture) feature (https://github.com/nashaofu/node-screenshots/blob/main/Cargo.toml). Without `wgc`, xcap's Windows `capture_window` uses GDI: `PrintWindow(hwnd, hdc, PRINT_WINDOW_FLAGS(2))` (= `PW_RENDERFULLCONTENT`), then flags 0 and 4, then a `BitBlt` fallback (https://github.com/nashaofu/xcap/blob/master/src/windows/gdi.rs and `src/windows/capture.rs`). `PW_RENDERFULLCONTENT` usually works for DXGI flip-model windows, but black or stale frames from D3D12 games are a known failure mode (**UNCONFIRMED** for BTD6). Monitor capture through GDI `BitBlt` of the desktop DC works, but it captures whatever is on top, so the game must be visible.
- PowerShell `PrintWindow` via Add-Type P/Invoke has the same GDI limitations and is slow to spawn (~300–800 ms of PowerShell startup, **UNCONFIRMED** figure).
- Windows.Graphics.Capture is the robust OS-level API for DX12 windows, including occluded ones. I found no maintained npm binding for it. xcap exposes it only behind the `wgc` Cargo feature, which node-screenshots doesn't enable. A custom N-API build would add a native toolchain to the project. **UNCONFIRMED** whether any current npm package exposes WGC.
- Mapping problems specific to B: window client-area offset (title bar and borders), per-monitor DPI scaling, exclusive fullscreen, and keeping the window visible. All of these make world→pixel mapping fragile.

### 5.3 Recommendation

**Use Option A as the primary path.** The mod captures at end of frame, encodes JPEG (or returns raw RGBA), and returns `{ image, width, height, camera mapping }`. Keep Option B (`node-screenshots` window capture) only as an optional diagnostic fallback (`screenshot { source: "window" }`) for when the mod's capture fails. Put it in `optionalDependencies` so a failed native install never breaks `npx btd6-mcp`. Or skip B in v1.

### 5.4 World → pixel mapping for the grid overlay

- The mod computes the projection, because only it knows the camera. In the same frame as the capture, the mod reads the in-game camera, `InGame.instance.sceneCamera`, and returns either:

  > **Correction (synthesis pass, 2026-12-19).** This line first said `Camera.main`. Doc 02 §4.4 found that BTD6 tags no camera `MainCamera`, so `Camera.main` is null unless Mod Helper's `InGame_StartMatch` patch has tagged it. Use `InGame.instance.sceneCamera` explicitly. The simpler calibration in doc 02 §4.4 also works: sample `InGame.instance.GetWorldFromPointer(screenPos)` at a few screen points and fit an affine transform.
  - (a) Pre-computed grid lines: for every world x = k·step and world y = k·step within the map bounds, return `WorldToScreenPoint(new Vector3(x, 0?, y))` for both endpoints. Which world axis is "up" in BTD6's 3D scene (whether map Y is Unity Z, and whether the Y plane is 0) is **UNCONFIRMED**; get it from the tower-position research.
  - (b) An affine transform. BTD6 uses a fixed top-down orthographic-like camera (**UNCONFIRMED**), so `pixel = A·world + b` can be fit from three `WorldToScreenPoint` samples (corners and centre). The mod returns `{ scaleX, scaleY, offsetX, offsetY }`. Node then draws a grid at any spacing and also converts screenshot pixels back to world coordinates (useful if Claude points at a pixel). Return both the affine fit and a residual check. If the residual is above about 1 px (perspective camera), fall back to (a).
- Unity screen space has its origin **bottom-left**; images have it top-left. So `py_img = Screen.height − sy` (Unity `Camera.WorldToScreenPoint` docs). Then scale by `outW / Screen.width` after Node resizes.
- Use `Screen.width/height` (render resolution), not the window size. They differ under DPI scaling and dynamic resolution. **UNCONFIRMED** whether BTD6 uses dynamic resolution.

### 5.5 Drawing the overlay in Node with sharp

- sharp 0.35.6: `composite(images)` accepts an input `Buffer` (image data, SVG included; sharp's constructor accepts "JPEG, PNG, WebP, GIF, AVIF, TIFF or SVG", https://sharp.pixelplumbing.com/api-constructor), with `top`/`left`, `blend` (default `'over'`), and `density` for vector overlays (https://sharp.pixelplumbing.com/api-composite/).
- Pattern:

```ts
import sharp from 'sharp';

const base = sharp(jpegFromMod).resize({ width: outW, height: outH, fit: 'fill' });
const svg = Buffer.from(`<svg xmlns="http://www.w3.org/2000/svg" width="${outW}" height="${outH}">
  ${lines.map(l => `<line x1="${l.x1}" y1="${l.y1}" x2="${l.x2}" y2="${l.y2}" stroke="#fff" stroke-opacity="0.45" stroke-width="1"/>`).join('')}
  ${labels.map(t => `<text x="${t.x}" y="${t.y}" font-family="Arial" font-size="12" fill="#ff0" stroke="#000" stroke-width="2" paint-order="stroke">${t.text}</text>`).join('')}
</svg>`);
const out = await base.composite([{ input: svg, top: 0, left: 0 }]).jpeg({ quality: 80 }).toBuffer();
```

  - The SVG must be exactly the output size: composite overlays must not exceed the base. Resize the base first; with sharp you resize in one pipeline and composite in a second `sharp(buffer)` call if ordering matters. The operation ordering within one pipeline is **UNCONFIRMED**, so compute the final size and do resize → toBuffer → composite to be safe.
  - SVG text rendering uses librsvg with system fonts. On Windows "Arial" resolves; specifying a generic `sans-serif` fallback is prudent.
- sharp ships prebuilt Windows binaries (`@img/sharp-win32-x64` 0.35.6), so `npx` installs need no compiler.
- Alternative with no native dependency: let the mod draw the grid. That needs GL/`Texture2D.SetPixels` in Il2Cpp, which is more painful. Doing it in Node keeps the drawing pure, unit-testable TypeScript (snapshot-test the SVG string).

---

## 6. Testing approach

### 6.1 Vitest

- `vitest` 5.1.2 (npm registry). It requires Node `^22.12 || ^24 || >=26` and a peer `vite ^6.4 || ^7 || ^8`. Pin the CI Node version to 22 or 24.
- Config: `vitest.config.ts` with `defineConfig` from `vitest/config` (standard). The SDK repo itself uses vitest (`vitest.workspace.js` at the v2.6.0 repo root).

### 6.2 In-process MCP tests

From docs/testing.md (v2.6.0):

```ts
import { Client, InMemoryTransport } from '@modelcontextprotocol/client';
import { createServer } from '../src/server.js';

const [clientTransport, serverTransport] = InMemoryTransport.createLinkedPair();
const server = createServer({ modClient: fakeModClient });   // inject a fake HTTP client
const client = new Client({ name: 'test', version: '1.0.0' });
await server.connect(serverTransport);
await client.connect(clientTransport);

const res = await client.callTool({ name: 'get-game-state', arguments: {} });
expect(res.isError).toBeFalsy();
expect(res.structuredContent).toMatchObject({ round: 1 });
```

- `InMemoryTransport.createLinkedPair()` is imported from `@modelcontextprotocol/client`. The docs warn that "`createLinkedPair` connects 2025-era instances only; `handler.fetch` is the in-process entry for 2026-07-28 coverage" (docs/testing.md).
- For 2026-07-28 coverage: `createMcpHandler(createServer)` from `@modelcontextprotocol/server`, plus `StreamableHTTPClientTransport(new URL('http://test.local/mcp'), { fetch: (url, init) => handler.fetch(new Request(url, init)) })` and `new Client(..., { versionNegotiation: { mode: 'auto' } })`. Tear down with `await client.close(); await handler.close();` in `afterEach` (docs/testing.md). This tests the same factory we serve over stdio.
- A tool failure resolves to `{ isError: true }`, never a thrown error: "There is nothing to `catch`" (docs/testing.md).
- Stdio smoke test: `new StdioClientTransport({ command: 'node', args: ['dist/index.js'] })` from `@modelcontextprotocol/client/stdio`, which spawns the real process (docs/testing.md). It belongs in a separate, slower test that catches accidental `console.log` on stdout.
- Manual: `npx @modelcontextprotocol/inspector node dist/index.js` (docs/serving/stdio.md).

### 6.3 Seams to design for testability

- A `createServer(deps)` factory that receives a `ModClient` interface (`get/post` against `127.0.0.1:7643`). Tests pass a fake; production passes a `fetch`-based client. This matches the SDK's own factory pattern (`serveStdio(factory)`, `createMcpHandler(factory)`).
- A pure `projectGrid(mapping, step, outSize) → lines/labels` function and a pure `renderOverlaySvg()` function, both unit-tested without sharp. One integration test runs sharp on a small fixture JPEG and asserts output dimensions.
- Contract fixtures: JSON captured from the real mod (via a `--record` flag), replayed in tests. When a game update changes the shape, the fixtures are refreshed in one place.

---

## 7. Summary of recommendations

1. `@modelcontextprotocol/server@^2.6.0` + `zod@^4`, `serveStdio(createServer)`, ESM, log only to stderr.
2. `registerTool` with `z.object` input and output schemas, `.describe()` on every field, `structuredContent` for state, and permissive output schemas for game data.
3. Annotations per section 2.5, plus `_meta["anthropic/requiresUserInteraction"]` on currency-spending tools when the user enables confirmation.
4. Tool failures are `isError: true` with recovery hints. Map connection-refused, auth and wrong-screen errors explicitly.
5. Publish as `btd6-mcp` (name free) with `"bin": {"btd6-mcp": "dist/index.js"}`, a shebang, `engines.node >=20.9`, and exact version pins in the README configs. Document `node <abs path>` as the most reliable Windows command.
6. Screenshots: the mod captures at end of frame (ReadPixels or CaptureScreenshotAsTexture), downscales and encodes JPEG, and returns the camera affine mapping. Node composites an SVG grid with sharp and resizes to a 1568 px long edge by default (2576 max).
7. Tests: Vitest 5, `InMemoryTransport` + `Client` for 2025-era, `createMcpHandler` + `handler.fetch` for 2026-07-28, one spawned stdio smoke test.

---

## Open questions

1. Does the unstripped `ScreenCapture.CaptureScreenshotAsTexture` actually work in BTD6 under MelonLoader 0.7.x? Is `Texture2D.ReadPixels` on the back buffer non-black under BTD6's D3D12 renderer? (The `D3D12/` folder exists in the game directory.) This needs a runtime spike.
2. Is the captured image vertically flipped, and is the HUD/UI included, for each capture method?
3. Main-thread cost of `EncodeToJPG` vs `EncodeToPNG` vs raw RGBA transfer at 1440p/4K. Pick the default after measuring.
4. BTD6's world axis convention (map X/Y vs Unity X/Z), the camera type (ortho vs perspective), and the map bounds. These decide whether an affine mapping is exact.
5. Does Claude Code still need `cmd /c` before `npx` on native Windows for stdio servers? It is not stated in the current docs; test it on this machine.
6. How does Claude Code count an image result against `MAX_MCP_OUTPUT_TOKENS` (bytes vs visual tokens)? What JPEG size keeps a 1568 px screenshot under 25k?
7. Does tsdown (or the chosen bundler) preserve the `#!/usr/bin/env node` shebang, and does TypeScript 7.1 work with tsdown and vitest? Otherwise pin TypeScript 5.9.
8. Does zod 4 `.passthrough()` / `z.looseObject` convert cleanly to the advertised JSON Schema in SDK v2, and does runtime output validation accept extra fields?
9. Is `idempotentHint` retry-on-reconnect applied to stdio servers in Claude Code? The doc mentions only HTTP servers and claude.ai connectors.
10. Is there a maintained npm binding for Windows.Graphics.Capture, should Option B ever need to handle occluded DX12 windows?
