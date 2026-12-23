// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The application the conformance kit talks to when it checks PHP-FPM (PSCP-109, docs/85 §4): a server and a visitor who
// asks for its page five times a second. server.mjs <directory of the application> <settings.json> <php.ini setting>...

import { createInterface } from 'node:readline';
import { setTimeout as sleep } from 'node:timers/promises';
import { startServer } from './fastcgi.mjs';

const [, , app, settingsFile, ...settings] = process.argv;
const server = await startServer(process.cwd(), { settings: Object.fromEntries(settings.map((s) => s.split('='))) });
server.child.stderr.pipe(process.stderr);
process.on('exit', () => server.child.kill());
process.on('SIGTERM', () => process.exit(1));
const say = (answer) => process.stdout.write(`${JSON.stringify(answer)}\n`);
const visit = async () => {
  const { body, errors } = await server.get(`${app}/index.php`, { CONFORMANCE_SETTINGS: settingsFile });
  if (errors) process.stderr.write(`${errors}\n`);
  return JSON.parse(body);
};

let running = true;
const { ready } = await visit();
say({ ready });
const input = createInterface({ input: process.stdin });
input.on('line', async (line) => {
  if (line === 'status') {
    const { status } = await visit();
    say({ status });
  } else if (line === 'stop') {
    running = false;
    input.close();
    process.stdin.destroy();
    await server.stop();
  }
});
while (running) {
  await visit().catch((e) => { if (running) throw e; });
  await sleep(200);
}
