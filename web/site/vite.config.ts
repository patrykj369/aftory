// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { readFileSync } from 'node:fs';
import { defineConfig } from 'vitest/config';
import react from '@vitejs/plugin-react';
import { fileURLToPath } from 'node:url';
import type { Plugin } from 'vite';
import { demoFile } from './scripts/demo.mjs';

const repoRoot = fileURLToPath(new URL('../..', import.meta.url));
const page = (f: string) => fileURLToPath(new URL(f, import.meta.url));

// The dev server answers the same addresses as the build (src/allRoutes.ts), with
// an empty root that the browser fills.
function devPages(): Plugin {
  return {
    name: 'aftory-dev-pages',
    apply: 'serve',
    configureServer(server) {
      server.middlewares.use((req, res, next) => {
        const path = decodeURI((req.url ?? '/').split('?')[0]!).slice(1).replace(/(^|\/)index\.html$/, '$1');
        if (path.startsWith('demo/')) {
          const found = demoFile(path.slice('demo/'.length));
          if (!found) return next();
          res.setHeader('Content-Type', found.type);
          return void res.end(found.body);
        }
        void (async () => {
          const { routes } = (await server.ssrLoadModule('/src/allRoutes.ts')) as typeof import('./src/allRoutes');
          const r = routes.find((x) => x.path === path);
          if (!r) return next();
          const { headTags } = (await server.ssrLoadModule('/src/head.ts')) as typeof import('./src/head');
          const html = readFileSync(page(r.page === 'home' ? './index.html' : './text.html'), 'utf8')
            .replace('<html lang="en">', `<html lang="${r.lang}" data-page="${r.page}" data-root="${r.root}" data-other="${r.other}">`)
            .replace('src="./theme.js"', `src="${r.root}theme.js"`)
            .replace('<!--head-->', () => headTags(r, ''));
          res.setHeader('Content-Type', 'text/html');
          res.end(await server.transformIndexHtml(req.url ?? '/', html));
        })().catch(next);
      });
    },
  };
}

// Visit statistics (docs/109): the address of our Umami server and the number it gave this site. Both or none.
const stats = { url: (process.env.STATS_URL ?? '').replace(/\/+$/, ''), id: process.env.STATS_ID ?? '' };
if (!stats.url !== !stats.id) throw new Error('Set both STATS_URL and STATS_ID, or neither');
if (stats.url && !/^https?:$/.test(new URL(stats.url).protocol)) throw new Error('STATS_URL must be a full http(s) address');
if (stats.id && !/^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/.test(stats.id)) throw new Error('STATS_ID must be the website ID from Umami');

// The shop (docs/110): its address, or nothing and then the site sells nothing.
const shop = (process.env.SHOP_URL ?? '').replace(/\/+$/, '');
if (shop && !/^https?:$/.test(new URL(shop).protocol)) throw new Error('SHOP_URL must be a full http(s) address');

export default defineConfig({
  define: { 'import.meta.env.SHOP_URL': JSON.stringify(shop), 'import.meta.env.STATS_URL': JSON.stringify(stats.url), 'import.meta.env.STATS_ID': JSON.stringify(stats.id) },
  plugins: [react(), devPages()],
  // relative addresses, so the site also works in a subdirectory
  base: './',
  server: { fs: { allow: [repoRoot] } },
  // chunk size: the largest is three.js with the set, fetched after the first paint (162 kB gzip)
  // license: the libraries' own notices, which minifying takes out of the scripts; linked on the licence page
  build: { outDir: 'dist', sourcemap: false, chunkSizeWarningLimit: 650, license: { fileName: 'third-party.txt' }, rollupOptions: { input: { main: page('./index.html'), text: page('./text.html') } } },
  test: { environment: 'node', include: ['src/**/*.test.{ts,tsx}'] },
});
