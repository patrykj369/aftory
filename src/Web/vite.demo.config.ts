// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Builds the browser demo (PSCP-127, docs/96) into dist-demo/: plain files with relative addresses, so the website can
// publish them under /demo/ on any static server. The installed product never contains them.
import { renameSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

const out = process.env.AFTORY_DEMO_DIST ?? 'dist-demo';

export default defineConfig({
  base: './',
  plugins: [
    react(),
    {
      name: 'aftory-demo-index',
      apply: 'build',
      closeBundle: () => renameSync(fileURLToPath(new URL(`${out}/demo.html`, import.meta.url)), fileURLToPath(new URL(`${out}/index.html`, import.meta.url))),
    },
  ],
  build: { outDir: out, sourcemap: false, rollupOptions: { input: 'demo.html' } },
});
