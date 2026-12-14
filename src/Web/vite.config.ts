// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { defineConfig } from 'vitest/config';
import react from '@vitejs/plugin-react';
import { fileURLToPath } from 'node:url';

const repoRoot = fileURLToPath(new URL('../..', import.meta.url));

// Dev server proxies the API so the browser sees one origin, as in Compose (docs/06 §1).
const apiTarget = process.env.AFTORY_API_URL ?? 'http://localhost:8080';

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    fs: { allow: [repoRoot] },
    // Keep the browser's Host header: the API builds the OIDC redirect URI from it, and the
    // identity provider only accepts registered origins (http://localhost:5173 in the dev realm).
    proxy: {
      '/api/': { target: apiTarget, changeOrigin: false, xfwd: true },
      '/health': { target: apiTarget, changeOrigin: false },
    },
  },
  build: { outDir: 'dist', sourcemap: false },
  test: { environment: 'jsdom', include: ['src/**/*.test.{ts,tsx}'] },
});
