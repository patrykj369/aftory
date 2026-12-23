// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Builds the customer's page (PSCP-103, docs/84 §4) into one file, dist/customer-view/viewer.html: the customer portal
// serves it, and an encrypted file is this page with a snapshot inside, so it must work without a server and without
// loading anything. The policy in the page allows exactly its own script, and requests only to where it came from.
import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import react from '@vitejs/plugin-react';
import { defineConfig, type Plugin } from 'vite';

function oneFile(): Plugin {
  return {
    name: 'aftory-one-file',
    enforce: 'post',
    generateBundle(_, bundle) {
      const files = Object.values(bundle);
      const page = files.find((f) => f.fileName === 'viewer.html');
      const script = files.find((f) => f.type === 'chunk');
      const styles = files.filter((f) => f.type === 'asset' && f.fileName.endsWith('.css'));
      if (page?.type !== 'asset' || script?.type !== 'chunk' || files.length !== 2 + styles.length)
        this.error(`One script and styles expected, got: ${files.map((f) => f.fileName).join(', ')}`);

      // Neither may end its element early.
      const js = script.code.replace(/<\/(script)/gi, '<\\/$1').replace(/<!--/g, '<\\!--');
      const css = styles.map((f) => (f.type === 'asset' ? String(f.source) : '')).join('\n');
      if (/<\/style/i.test(css)) this.error('A style sheet contains </style');
      const hash = createHash('sha256').update(js).digest('base64');
      const icon = readFileSync(fileURLToPath(new URL('public/favicon.svg', import.meta.url))).toString('base64');
      const policy = `default-src 'none'; script-src 'sha256-${hash}'; style-src 'unsafe-inline'; font-src data:; img-src data:; connect-src 'self'; base-uri 'none'; form-action 'none'`;
      page.source = String(page.source)
        .replace(/\s*<script type="module"[^>]*><\/script>/, '')
        .replace(/\s*<link rel="stylesheet"[^>]*>/g, '')
        .replace('<meta charset="UTF-8" />', () => `<meta charset="UTF-8" />\n    <meta http-equiv="Content-Security-Policy" content="${policy}" />`)
        .replace('</head>', () => `  <link rel="icon" type="image/svg+xml" href="data:image/svg+xml;base64,${icon}" />\n    <style>${css}</style>\n  </head>`)
        .replace('</body>', () => `  <script type="module">${js}</script>\n  </body>`);
      for (const f of files) if (f !== page) Reflect.deleteProperty(bundle, f.fileName);
    },
  };
}

export default defineConfig({
  plugins: [react(), oneFile()],
  publicDir: false,
  build: {
    outDir: 'dist/customer-view',
    sourcemap: false,
    assetsInlineLimit: Number.MAX_SAFE_INTEGER,
    cssCodeSplit: false,
    modulePreload: false,
    rollupOptions: { input: 'viewer.html', output: { inlineDynamicImports: true } },
  },
});
