// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Runs the application of the conformance kit on Windows through the steps of lab/EXPECTED.md ("Collector SDK dla C i C++
// na Windows") and keeps the manifests and the events that the collector sent. WindowsCollectorTests gives them to a real
// Aftory; that needs no Windows. Usage: node lab/native-windows/record.mjs <CMake build directory> [output directory]

import { execFileSync } from 'node:child_process';
import { cpSync, mkdirSync, mkdtempSync, renameSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { App, FakeAftory, newToken, until } from '../../contracts/collector/harness.mjs';

const [build, out = join(import.meta.dirname, '../fixtures/native-windows')] = process.argv.slice(2);
if (!build || process.platform !== 'win32') throw new Error('Runs on Windows, with the build directory of src/CollectorNative.');
const built = (name) => join(build, 'conformance', name);
const root = mkdtempSync(join(tmpdir(), 'aftory-lab-'));
const libraries = { 'lab-windows-w101': 'conformance.dll', 'lab-windows-w102': 'conformance_other.dll' };
const server = await new FakeAftory().listen();
const token = newToken();
const sent = [];
let app;

function install(release, dir) {
  mkdirSync(join(dir, 'lib'), { recursive: true });
  cpSync(built('conformance-app.exe'), join(dir, 'shop.exe'));
  cpSync(built(libraries[release]), join(dir, 'conformance.dll'));
  cpSync(built('conformance.dll'), join(dir, 'lib', 'plugin.dll'));
  return dir;
}
function save(folder, name, value) {
  mkdirSync(join(out, folder), { recursive: true });
  writeFileSync(join(out, folder, `${name}.json`), `${JSON.stringify(value, null, 2)}\n`);
}
async function start(dir) {
  const settings = { enabled: true, endpoint: `http://127.0.0.1:${server.port}`, installation: 'lab-windows-prod', node: 'w1', directory: dir, heartbeat: 10 };
  const env = { SystemRoot: process.env.SystemRoot, TEMP: root, TMP: root, AFTORY_COLLECTOR_TOKEN: token };
  app = new App({ command: join(dir, 'shop.exe'), args: Object.entries(settings).map(([k, v]) => `${k}=${v}`), cwd: root, env });
}
async function stop() {
  await app.stop();
}
/** A virus scanner may hold a new file for some milliseconds. */
async function rename(from, to) {
  await until(() => {
    try { renameSync(from, to); return true; } catch { return false; }
  }, `the new name ${to.split(/[\\/]/).pop()}`, 5000);
}
/** The next event that was observed after now. */
async function next(step) {
  const from = Date.now();
  const request = await until(() => server.requests.find((r) => Date.parse(JSON.parse(r.body).observedAt) >= from - 5 && !sent.includes(r)), step, 30_000);
  sent.push(request);
  save('events', step, JSON.parse(request.body));
  console.log(step);
}

try {
  for (const release of Object.keys(libraries)) {
    const dir = install(release, join(root, release));
    const args = ['--release', release, '--version', release.slice(-4), '--application-directory', dir];
    save('releases', release, JSON.parse(execFileSync(join(build, 'aftory-native-manifest.exe'), args, { encoding: 'utf8' })));
  }
  const dir = install('lab-windows-w101', join(root, 'app'));
  await start(dir);
  await next('1-start');
  await next('2-heartbeat');

  // An update of one library, while the application runs: the old file steps aside.
  await rename(join(dir, 'conformance.dll'), join(dir, 'conformance.dll.old'));
  cpSync(built('conformance_other.dll'), join(dir, 'conformance.dll'));
  await next('3-library-replaced');
  await stop();
  rmSync(join(dir, 'conformance.dll.old'));
  await start(dir);
  await next('4-restart');
  await stop();

  // The whole directory: afterwards every path in Windows leads to the new release, and the old one still runs.
  const again = install('lab-windows-w101', join(root, 'again'));
  await start(again);
  await next('5-start');
  await rename(again, join(root, 'again.old'));
  install('lab-windows-w102', again);
  await next('6-directory-replaced');
  await stop();
  await start(again);
  await next('7-restart');
  await stop();
} finally {
  app?.kill();
  await app?.exited;
  await server.close();
  rmSync(root, { recursive: true, force: true, maxRetries: 20, retryDelay: 100 });
}
