// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { defineConfig } from 'vitest/config';
import react from '@vitejs/plugin-react';
import { fileURLToPath } from 'node:url';

const repoRoot = fileURLToPath(new URL('../..', import.meta.url));
const page = (f: string) => fileURLToPath(new URL(f, import.meta.url));

export default defineConfig({
  plugins: [react()],
  base: './',
  server: { fs: { allow: [repoRoot] } },
  build: { outDir: 'dist', sourcemap: false, rollupOptions: { input: { main: page('./index.html'), license: page('./license.html') } } },
  test: { environment: 'node', include: ['src/**/*.test.{ts,tsx}'] },
});
