// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { defineConfig } from 'vitest/config';
import react from '@vitejs/plugin-react';
import { fileURLToPath } from 'node:url';
import type { Plugin } from 'vite';

const repoRoot = fileURLToPath(new URL('../..', import.meta.url));
const page = (f: string) => fileURLToPath(new URL(f, import.meta.url));

// Link previews (Open Graph, X) for both pages. Crawlers need absolute URLs for
// the image and the page, so set SITE_URL (e.g. https://aftory.example) when the
// public address is known; without it the tags use paths relative to the page,
// which browsers and some crawlers resolve, and no canonical link is written.
const SITE_URL = (process.env.SITE_URL ?? '').replace(/\/+$/, '');
function linkPreviews(): Plugin {
  const esc = (v: string) => v.replace(/&/g, '&amp;').replace(/"/g, '&quot;').replace(/</g, '&lt;');
  return {
    name: 'aftory-link-previews',
    transformIndexHtml(html, ctx) {
      const file = ctx.filename.endsWith('license.html') ? 'license.html' : '';
      const pick = (re: RegExp) => html.match(re)?.[1] ?? '';
      const title = pick(/<title>([^<]*)<\/title>/);
      const desc = pick(/<meta name="description" content="([^"]*)"/);
      const abs = (path: string) => (SITE_URL ? `${SITE_URL}/${path}` : `./${path}`);
      const tags = [
        ['og:type', 'website'], ['og:site_name', 'Aftory'], ['og:title', title], ['og:description', desc],
        ['og:image', abs('og-image.png')], ['og:image:width', '1200'], ['og:image:height', '630'],
        ['og:image:alt', 'Aftory: a row of server racks with Afi on the first one'], ['og:locale', 'en_GB'], ['og:locale:alternate', 'pl_PL'],
      ].map(([k, v]) => `<meta property="${k}" content="${esc(v!)}" />`);
      tags.push('<meta name="twitter:card" content="summary_large_image" />');
      if (SITE_URL) {
        tags.push(`<meta property="og:url" content="${esc(abs(file))}" />`, `<link rel="canonical" href="${esc(abs(file))}" />`);
      }
      return html.replace('</head>', `    ${tags.join('\n    ')}\n  </head>`);
    },
  };
}

export default defineConfig({
  plugins: [react(), linkPreviews()],
  base: './',
  server: { fs: { allow: [repoRoot] } },
  build: { outDir: 'dist', sourcemap: false, rollupOptions: { input: { main: page('./index.html'), license: page('./license.html') } } },
  test: { environment: 'node', include: ['src/**/*.test.{ts,tsx}'] },
});
