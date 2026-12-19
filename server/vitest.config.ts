import { defineConfig } from 'vitest/config';

export default defineConfig({
  test: {
    include: ['test/**/*.test.ts'],
    // The HttpBridge end-to-end tests need a built Btd6Mcp.FakeHost: `pnpm test:e2e`.
    exclude: ['test/e2e/**', 'node_modules/**'],
    environment: 'node',
  },
});
