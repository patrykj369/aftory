// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The conformance kit of the Collector SDKs (PSCP-105, docs/85 §4).
//   node contracts/collector/run.mjs [dotnet] [jvm] [--only <scenario>] [--jobs <n>]
// Without a name every SDK runs. Ends with 1 when any scenario fails.

import { readFileSync, readdirSync } from 'node:fs';
import { cpus } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import Ajv2020 from 'ajv/dist/2020.js';
import addFormats from 'ajv-formats';
import { Run } from './harness.mjs';
import { checkAlways, scenarios } from './scenarios.mjs';

const schemas = join(dirname(fileURLToPath(import.meta.url)), '..', 'schemas');

/** Null for a valid event, the reason otherwise. */
function eventValidator() {
  const ajv = new Ajv2020({ allErrors: true, strict: true, strictRequired: false });
  addFormats(ajv);
  for (const f of readdirSync(schemas).filter((x) => x.endsWith('.json'))) ajv.addSchema(JSON.parse(readFileSync(join(schemas, f), 'utf8')));
  const validate = ajv.getSchema('https://contracts.aftory.local/schemas/ingest-event.v1.schema.json');
  return (event) => (validate(event) ? null : ajv.errorsText(validate.errors));
}

async function runOne(sdk, id, validate) {
  const run = new Run(sdk, validate);
  run.id = id;
  const servers = [];
  const server = run.server.bind(run);
  run.server = async (answer) => {
    const s = await server(answer);
    servers.push(s);
    return s;
  };
  const from = Date.now();
  let error = null;
  try {
    await scenarios[id](run);
    if (run.app.exitCode === null) await run.app.stop();
    assertClean(run.app);
    checkAlways(run, servers);
  } catch (e) {
    error = e;
  } finally {
    await run.end();
  }
  return { sdk: sdk.id, id, error, ms: Date.now() - from, log: run.app?.stderr ?? '' };
}

function assertClean(app) {
  if (app.exitCode !== 0) throw new Error(`the application ended with ${app.exitCode}`);
}

/** Every scenario of every SDK, a few at a time: they mostly wait. */
export async function runAll(sdks, { only = null, jobs = Math.max(4, cpus().length * 2), onResult = () => {} } = {}) {
  const validate = eventValidator();
  const work = sdks.flatMap((sdk) => Object.keys(scenarios).filter((id) => !only || only.includes(id)).map((id) => [sdk, id]));
  const results = [];
  await Promise.all(Array.from({ length: Math.min(jobs, work.length) }, async () => {
    for (let next = work.shift(); next; next = work.shift()) {
      const result = await runOne(...next, validate);
      results.push(result);
      onResult(result);
    }
  }));
  return results;
}

async function main(args) {
  const { sdks } = await import('./sdks.mjs');
  const names = [];
  let only = null;
  let jobs;
  for (let i = 0; i < args.length; i++) {
    if (args[i] === '--only') (only ??= []).push(args[++i]);
    else if (args[i] === '--jobs') jobs = Number(args[++i]);
    else names.push(args[i]);
  }
  const unknown = [...names.filter((n) => !sdks[n]), ...(only ?? []).filter((id) => !scenarios[id])];
  if (unknown.length) throw new Error(`Unknown: ${unknown.join(', ')}. SDKs: ${Object.keys(sdks).join(', ')}.`);
  const chosen = (names.length ? names : Object.keys(sdks).filter((id) => process.platform === 'linux' || !['native', 'go', 'rust', 'php', 'php-fpm'].includes(id))).map((n) => sdks[n]);
  for (const sdk of chosen) await sdk.prepare();
  const results = await runAll(chosen, {
    only,
    jobs,
    onResult: (r) => {
      console.log(`${r.error ? 'FAIL' : 'ok  '}  ${r.sdk.padEnd(7)} ${r.id} (${(r.ms / 1000).toFixed(1)} s)`);
      if (r.error) console.log(`      ${r.error.message.split('\n').join('\n      ')}\n      log: ${r.log.trim().split('\n').slice(-8).join('\n           ')}`);
    },
  });
  for (const sdk of chosen) {
    const own = results.filter((r) => r.sdk === sdk.id);
    console.log(`${sdk.id}: ${own.filter((r) => !r.error).length} of ${own.length} scenarios passed`);
  }
  return results.some((r) => r.error) ? 1 : 0;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) process.exitCode = await main(process.argv.slice(2));
