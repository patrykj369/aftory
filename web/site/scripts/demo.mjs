// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Builds the browser demo from the product's interface (src/Web, docs/96) and puts it into the site.
//   node scripts/demo.mjs          into src/Web/dist-demo, for the dev server and for screens.mjs
//   node scripts/demo.mjs dist     into dist/demo, part of `npm run build`
import { execFileSync } from 'node:child_process';
import { cpSync, existsSync, readFileSync, rmSync } from 'node:fs';
import { createServer } from 'node:http';
import { extname, join, normalize } from 'node:path';
import { argv } from 'node:process';
import { fileURLToPath } from 'node:url';

const web = fileURLToPath(new URL('../../../src/Web/', import.meta.url));
const built = join(web, 'dist-demo/'); // join, so that Windows gets the same separators as in demoFile
const TYPES = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.json': 'application/json', '.svg': 'image/svg+xml', '.woff2': 'font/woff2' };

/** A file of the built demo for an address below /demo/, or null. */
export function demoFile(address) {
  const file = normalize(join(built, address.split(/[?#]/)[0] || 'index.html'));
  if (!file.startsWith(built) || !existsSync(file)) return null;
  return { type: TYPES[extname(file)] ?? 'application/octet-stream', body: readFileSync(file) };
}

/** The built demo on a free port of this computer. */
export async function serveDemo() {
  const server = createServer((req, res) => {
    const found = demoFile((req.url ?? '/').slice(1));
    res.writeHead(found ? 200 : 404, { 'Content-Type': found?.type ?? 'text/plain' });
    res.end(found?.body);
  });
  await new Promise((ready) => server.listen(0, '127.0.0.1', ready));
  return { url: `http://127.0.0.1:${server.address().port}/`, close: () => server.close() };
}

if (argv[1] === fileURLToPath(import.meta.url)) {
  if (!existsSync(`${web}node_modules`)) throw new Error('The demo is built from the interface in src/Web: run `npm ci` there first.');
  execFileSync('npm', ['run', 'build:demo', '--silent'], { cwd: web, stdio: 'inherit', shell: process.platform === 'win32' });
  if (argv[2] === 'dist') {
    const target = fileURLToPath(new URL('../dist/demo/', import.meta.url));
    rmSync(target, { recursive: true, force: true });
    cpSync(built, target, { recursive: true });
  }
}
