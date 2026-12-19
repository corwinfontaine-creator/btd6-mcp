import { defineConfig } from 'vitest/config';

// Seam 4 (design §5): HttpBridge against a real Btd6Mcp.FakeHost process.
// Build it first: dotnet build mod/src/Btd6Mcp.FakeHost -c Release (or set FAKEHOST_DLL).
export default defineConfig({
  test: {
    include: ['test/e2e/**/*.e2e.test.ts'],
    environment: 'node',
    testTimeout: 30_000,
    hookTimeout: 60_000,
    // One FakeHost per file; files must not share ports or worlds.
    fileParallelism: false,
  },
});
