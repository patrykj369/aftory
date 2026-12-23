// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// How to build, configure and start an application with each Collector SDK (PSCP-105, docs/85 §4). A new SDK adds an entry
// here and a small application of its own; the scenarios stay as they are.

import { execFile } from 'node:child_process';
import { createHash } from 'node:crypto';
import { cp, link, mkdir, readFile, rename, rm, writeFile } from 'node:fs/promises';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';

const repo = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const windows = process.platform === 'win32';
const exec = promisify(execFile);

async function tool(command, args, cwd = repo) {
  try {
    // mvn is a script on Windows, and those start through a shell only; every argument is fixed here.
    await exec(command, args, { cwd, shell: windows && command === 'mvn', maxBuffer: 16 * 1024 * 1024 });
  } catch (e) {
    throw new Error(`${command} ${args.join(' ')} failed:\n${`${e.stdout ?? ''}${e.stderr ?? e.message}`.slice(-2000)}`, { cause: e });
  }
}

const sha256 = (bytes) => createHash('sha256').update(bytes).digest('hex');

/** Puts other bytes under the name of a file, the way an update does: a new file is moved over the old one. */
async function replace(path, bytes) {
  await writeFile(`${path}.new`, bytes);
  await rename(`${path}.new`, path);
  return sha256(bytes);
}

/** So many copies of a file, under long names, that their list alone is larger than an event may be. */
async function crowd(file, dir, extension, bytes) {
  const name = (i) => `${String(i).padStart(5, '0')}-${'x'.repeat(200)}${extension}`;
  const count = Math.ceil(bytes / 200);
  for (let i = 0; i < count; i++) await link(file, join(dir, name(i)));
}

const without = (object) => Object.entries(object).filter(([, v]) => v !== undefined && v !== null);

/**
 * @typedef {object} Sdk
 * @property {string} id
 * @property {string} method           evidence method in every event
 * @property {() => Promise<void>} prepare            builds once, before the first scenario
 * @property {(dir: string) => Promise<void>} install the application, in a directory of its own
 * @property {(dir: string, settings: object) => Promise<{command: string, args: string[]}>} launch  writes the settings the SDK's own way
 * @property {(dir: string) => Promise<{name: string, newDigest: string}>} replaceLoadedFile
 * @property {(dir: string, bytes: number) => Promise<void>} fill   an application whose list of files is larger than that
 * @property {(scenario: string, expected: string) => string|null} known   agreed differences of this SDK (docs/85 §5)
 */

/** @type {Record<string, Sdk>} */
export const sdks = {
  dotnet: {
    id: 'dotnet',
    method: 'collector-sdk-in-process-v1',
    known: (scenario, expected) => ({ 'installation-missing': 'identity_missing' })[scenario] ?? expected,
    prepare: () => tool('dotnet', ['build', 'tests/CollectorConformance', '-c', 'Release', '--nologo', '-v', 'q']),
    install: (dir) => cp(join(repo, 'tests/CollectorConformance/bin/Release/net10.0'), join(dir, 'app'), { recursive: true }),
    async launch(dir, s) {
      const time = (seconds) => (seconds === undefined ? undefined : new Date(seconds * 1000).toISOString().slice(11, 19));
      const heartbeat = s.heartbeatSeconds >= 86_400 ? `1.${time(s.heartbeatSeconds - 86_400)}` : time(s.heartbeatSeconds);
      const settings = Object.fromEntries(without({
        Enabled: s.enabled, Endpoint: s.endpoint, InstallationExternalId: s.installationExternalId, NodeExternalId: s.nodeExternalId,
        ClaimedReleaseExternalId: s.claimedReleaseExternalId, HeartbeatInterval: heartbeat, MaxQueuedEvents: s.maxQueuedEvents,
        RequestTimeout: time(s.requestTimeoutSeconds), MaxRetryDelay: time(s.maxRetryDelaySeconds),
      }));
      await writeFile(join(dir, 'settings.json'), JSON.stringify({ Aftory: { Collector: settings } }));
      return { command: 'dotnet', args: [join(dir, 'app', 'Aftory.CollectorConformance.dll'), join(dir, 'settings.json')] };
    },
    async replaceLoadedFile(dir) {
      const name = 'Aftory.Observation.dll';
      return { name, newDigest: await replace(join(dir, 'app', name), await readFile(join(dir, 'app', 'Aftory.Collector.dll'))) };
    },
    fill: (dir, bytes) => crowd(join(dir, 'app', 'Aftory.Observation.dll'), join(dir, 'app'), '.dll', bytes),
  },

  jvm: {
    id: 'jvm',
    method: 'collector-sdk-jvm-v1',
    // The agent loads nothing of the collector while it is off, so there is no status to ask for the reason.
    known: (scenario, expected) => (scenario === 'off-by-default' || scenario.startsWith('opt-out-') ? null : expected),
    async prepare() {
      const project = join(repo, 'src/CollectorJava');
      await tool('mvn', ['-B', '-q', 'package', '-DskipTests'], project);
      const out = join(project, 'target/conformance');
      await rm(out, { recursive: true, force: true });
      await mkdir(out, { recursive: true });
      const jar = (name, type) => tool('jar', ['--create', '--file', join(out, name), '-C', join(project, 'target/test-classes'), `aftory/conformance/${type}.class`]);
      await jar('app.jar', 'App');
      await jar('library.jar', 'Library');
    },
    install: (dir) => cp(join(repo, 'src/CollectorJava/target/conformance'), join(dir, 'app'), { recursive: true }),
    async launch(dir, s) {
      const lines = without({
        enabled: s.enabled, endpoint: s.endpoint, installationExternalId: s.installationExternalId, nodeExternalId: s.nodeExternalId,
        claimedReleaseExternalId: s.claimedReleaseExternalId, heartbeatInterval: s.heartbeatSeconds, maxQueuedEvents: s.maxQueuedEvents,
        requestTimeout: s.requestTimeoutSeconds, maxRetryDelay: s.maxRetryDelaySeconds,
      }).map(([k, v]) => `${k}=${v}`);
      await writeFile(join(dir, 'aftory.properties'), lines.join('\n'));
      const agent = join(repo, 'src/CollectorJava/target/aftory-collector.jar');
      return { command: 'java', args: [`-javaagent:${agent}=${join(dir, 'aftory.properties')}`, '-cp', join(dir, 'app', '*'), 'aftory.conformance.App'] };
    },
    async replaceLoadedFile(dir) {
      const name = 'library.jar';
      return { name, newDigest: await replace(join(dir, 'app', name), await readFile(join(dir, 'app', 'app.jar'))) };
    },
    fill: (dir, bytes) => crowd(join(dir, 'app', 'library.jar'), join(dir, 'app'), '.jar', bytes),
  },
};
