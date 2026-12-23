// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Runs one build of the PHP lab application the way a server does (PSCP-109): PHP-FPM with three processes, a small web
// server in front of it and a visitor every second. server.mjs <directory of the application>. SIGHUP reloads PHP-FPM.
// LAB_VALIDATE=1 lets OPcache look at the files again; LAB_WORKER=1 also starts the queue worker, which no reload touches.

import { spawn } from 'node:child_process';
import { chmodSync, mkdtempSync } from 'node:fs';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { startServer } from '../../src/CollectorPhp/conformance/fastcgi.mjs';

const app = process.argv[2];
const run = mkdtempSync(join(tmpdir(), 'aftory-lab-'));
chmodSync(run, 0o755);
const fpm = await startServer(run, { settings: { 'opcache.validate_timestamps': process.env.LAB_VALIDATE ?? '0' } });
fpm.child.stderr.pipe(process.stderr);
if (process.env.LAB_WORKER) spawn(process.env.AFTORY_PHP ?? 'php', [join(app, 'worker.php')], { stdio: 'inherit', env: { ...process.env, TMPDIR: run } });

const page = () => fpm.get(join(app, 'public/index.php'));
const web = createServer(async (_, response) => {
  try {
    const { body, errors } = await page();
    if (errors) console.error(errors);
    response.writeHead(body.startsWith('Lab app') ? 200 : 500).end(body);
  } catch (e) {
    response.writeHead(502).end(e.message);
  }
});
web.listen(Number(process.env.LAB_PORT), '127.0.0.1');
process.on('SIGHUP', () => fpm.reload());
setInterval(() => page().then(({ errors }) => errors && console.error(errors), () => {}), 1000);
