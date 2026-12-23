// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// PSCP-105 (docs/85): the conformance kit accepts a collector that behaves and finds each fault of one that does not, and
// the tree digest gives the values written in the contract.

import { describe, test } from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { copyFile, link, mkdir, readFile, rename, writeFile } from 'node:fs/promises';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { runAll } from '../collector/run.mjs';
import { scenarios } from '../collector/scenarios.mjs';
import { sdks } from '../collector/sdks.mjs';
import { treeDigest } from '../collector/tree-digest.mjs';

const here = dirname(fileURLToPath(import.meta.url));

const sample = (fault) => ({
  id: fault ?? 'sample',
  method: 'conformance-sample-v1',
  known: (_, expected) => expected,
  async install(dir) {
    await mkdir(join(dir, 'app'));
    await copyFile(join(here, 'collector-sample.mjs'), join(dir, 'app', 'app.mjs'));
    await writeFile(join(dir, 'app', 'library.mjs'), 'export const version = 1;\n');
  },
  async launch(dir, settings) {
    await writeFile(join(dir, 'settings.json'), JSON.stringify(settings));
    return { command: process.execPath, args: [join(dir, 'app', 'app.mjs'), join(dir, 'settings.json'), ...(fault ? [fault] : [])] };
  },
  async replaceLoadedFile(dir) {
    const file = join(dir, 'app', 'library.mjs');
    await writeFile(`${file}.new`, 'export const version = 2;\n');
    await rename(`${file}.new`, file);
    return { name: 'library.mjs', newDigest: createHash('sha256').update(await readFile(file)).digest('hex') };
  },
  async fill(dir) {
    for (let i = 0; i < 4000; i++) await link(join(dir, 'app', 'library.mjs'), join(dir, 'app', `${i}-${'x'.repeat(200)}.mjs`));
  },
});

/** Each fault of the sample, and a scenario that must notice it. */
const FAULTS = {
  'ignores-opt-out': 'opt-out-true',
  'allows-plain-http': 'endpoint-plain-http',
  'sends-the-environment': 'first-observation',
  'one-id-per-process': 'heartbeat',
  'reports-the-disk': 'file-replaced-without-restart',
  'no-size-limit': 'event-too-large',
  'changes-the-retry': 'server-error-is-retried',
  'no-backoff': 'server-error-is-retried',
  'ignores-retry-after': 'retry-after',
  'obeys-any-retry-after': 'retry-after-is-capped',
  'retries-refusals': 'unauthorised-is-dropped',
  'follows-redirects': 'redirect-is-not-followed',
  'logs-the-token': 'unreachable-then-back',
  'unbounded-queue': 'queue-drops-the-oldest',
  'hides-quarantine': 'quarantine-is-logged',
  'blocks-the-start': 'hanging-server-holds-nobody',
};

// The scenarios mostly wait, so both run at the same time.
describe('conformance kit', { concurrency: true }, () => {
  test('the kit passes a collector that behaves', async () => {
    const results = await runAll([sample()], { jobs: 16 });
    assert.equal(results.length, Object.keys(scenarios).length);
    assert.deepEqual(results.filter((r) => r.error).map((r) => `${r.id}: ${r.error.message}\n${r.log}`), []);
  });

  test('the kit finds every fault it is there for', async () => {
    const missed = await Promise.all(Object.entries(FAULTS).map(async ([fault, id]) => {
      const [result] = await runAll([sample(fault)], { only: [id] });
      return result.error ? null : `${fault} got through ${id}`;
    }));
    assert.deepEqual(missed.filter(Boolean), []);
  });
});

test('agreed differences name real scenarios', () => {
  for (const sdk of Object.values(sdks)) {
    const different = Object.keys(scenarios).filter((id) => sdk.known(id, 'expected') !== 'expected');
    assert.ok(different.length <= 5, `${sdk.id} differs in ${different.join(', ')}`);
    assert.equal(sdk.known('no-such-scenario', 'expected'), 'expected');
  }
});

test('tree digests are the ones in the contract', () => {
  const { cases, refused } = JSON.parse(readFileSync(join(here, '..', 'collector', 'tree-digest.v1.json'), 'utf8'));
  for (const c of cases) {
    const files = c.files.map(({ path, content }) => ({ path, sha256: createHash('sha256').update(content, 'utf8').digest('hex') }));
    assert.equal(treeDigest(files), c.digest, c.name);
    assert.equal(treeDigest(files.toReversed()), c.digest, `${c.name}, in another order`);
  }
  for (const c of refused) assert.throws(() => treeDigest(c.files), { message: c.error }, c.name);
});
