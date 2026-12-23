// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// How to build, configure and start an application with each Collector SDK (PSCP-105, docs/85 §4). A new SDK adds an entry
// here and a small application of its own; the scenarios stay as they are.

import { execFile } from 'node:child_process';
import { createHash } from 'node:crypto';
import { copyFile, cp, link, mkdir, readFile, rename, rm, writeFile } from 'node:fs/promises';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';
import { treeDigest } from './tree-digest.mjs';

const repo = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const windows = process.platform === 'win32';
const python = process.env.AFTORY_PYTHON ?? (windows ? 'python' : 'python3');
const exec = promisify(execFile);
/** Another build directory, for example one with sanitizers. */
const nativeBuild = process.env.AFTORY_NATIVE_BUILD ?? join(repo, 'src/CollectorNative/build');

const program = windows ? 'conformance-app.exe' : 'conformance-app';
const library = (name) => (windows ? `${name}.dll` : `lib${name}.so`);

/** For example x86_64-unknown-linux-musl, for one static file. */
const rustTarget = process.env.AFTORY_RUST_TARGET ? ['--target', process.env.AFTORY_RUST_TARGET] : [];

async function tool(command, args, cwd = repo, env = {}) {
  try {
    // mvn is a script on Windows, and those start through a shell only; every argument is fixed here.
    await exec(command, args, { cwd, env: { ...process.env, ...env }, shell: windows && command === 'mvn', maxBuffer: 16 * 1024 * 1024 });
  } catch (e) {
    throw new Error(`${command} ${args.join(' ')} failed:\n${`${e.stdout ?? ''}${e.stderr ?? e.message}`.slice(-2000)}`, { cause: e });
  }
}

const sha256 = (bytes) => createHash('sha256').update(bytes).digest('hex');

/** Puts other bytes under the name of a file, the way an update does: a new file is moved over the old one. */
async function replace(path, bytes) {
  // Windows does not let go of a program that runs, but it can be renamed.
  if (windows && /\.(exe|dll)$/.test(path)) await rename(path, `${path}.old`);
  await writeFile(`${path}.new`, bytes);
  await rename(`${path}.new`, path);
  return sha256(bytes);
}

/** So many copies of a file, under long names, that their list alone is larger than an event may be. */
async function crowd(file, dir, extension, bytes) {
  const name = (i) => `${String(i).padStart(5, '0')}-${'x'.repeat(200)}${extension}`;
  const count = Math.ceil(bytes / 200);
  let source = file;
  for (let i = 0; i < count; i++) {
    // NTFS keeps at most 1024 names of one file.
    if (windows && i % 1000 === 0) await copyFile(file, source = join(dir, name(i)));
    else await link(source, join(dir, name(i)));
  }
}

/** The application in C, Go or Rust, with its settings as arguments. */
async function launchProgram(dir, s) {
  const settings = without({
    enabled: s.enabled, endpoint: s.endpoint, installation: s.installationExternalId, node: s.nodeExternalId, claimed: s.claimedReleaseExternalId,
    directory: join(dir, 'app'), heartbeat: s.heartbeatSeconds, queue: s.maxQueuedEvents, timeout: s.requestTimeoutSeconds, retry: s.maxRetryDelaySeconds,
  });
  return { command: join(dir, 'app', program), args: settings.map(([k, v]) => `${k}=${v}`) };
}

/** An application that is one executable; `build` returns it and another build of it. */
function oneFile(id, build) {
  let built;
  return {
    id,
    method: 'collector-sdk-native-v1',
    known: (scenario, expected) => expected,
    prepare: async () => { built = await build(); },
    async install(dir) {
      await mkdir(join(dir, 'app'), { recursive: true });
      await cp(built.app, join(dir, 'app', 'conformance-app'));
    },
    launch: launchProgram,
    async replaceLoadedFile(dir) {
      const name = 'conformance-app';
      return { name, newDigest: await replace(join(dir, 'app', name), await readFile(built.other)) };
    },
    async fill(dir, bytes) {
      // The start of a shared library is enough to be taken for one.
      const library = join(dir, 'library.so');
      await writeFile(library, Buffer.from([0x7f, 0x45, 0x4c, 0x46, 2, 1, 1, ...Array(9).fill(0), 3, 0, 0, 0]));
      await crowd(library, join(dir, 'app'), '.so', bytes);
    },
  };
}

/** A package as npm leaves it. */
async function nodePackage(app, name, source) {
  const folder = join(app, 'node_modules', name);
  await mkdir(folder, { recursive: true });
  await writeFile(join(folder, 'index.mjs'), source);
  await writeFile(join(folder, 'package.json'), JSON.stringify({ name, version: '1.0.0', exports: './index.mjs' }));
}

/** A package as pip leaves it: its file, METADATA and RECORD. */
async function pythonPackage(dir, name, file, source) {
  const info = join(dir, 'packages', `${name.replaceAll('-', '_')}-1.0.dist-info`);
  await mkdir(info, { recursive: true });
  await writeFile(join(dir, 'packages', file), source);
  await writeFile(join(info, 'METADATA'), `Metadata-Version: 2.1\nName: ${name}\nVersion: 1.0\n`);
  await writeFile(join(info, 'RECORD'), `${file},sha256=${createHash('sha256').update(source).digest('base64url')},${source.length}\n`);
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

  python: {
    id: 'python',
    method: 'collector-sdk-python-v1',
    known: (scenario, expected) => expected,
    // Nothing to build: the package is run from its source.
    prepare: () => tool(python, ['-c', 'import sys; sys.exit(sys.version_info < (3, 11) and "Python 3.11 or newer is needed")']),
    async install(dir) {
      await mkdir(join(dir, 'app'), { recursive: true });
      await cp(join(repo, 'src/CollectorPython/conformance/app.py'), join(dir, 'app', 'app.py'));
      await pythonPackage(dir, 'conformance-library', 'conformance_library.py', 'def ready():\n    return True\n');
    },
    async launch(dir, s) {
      const settings = Object.fromEntries(without({
        enabled: s.enabled, endpoint: s.endpoint, installation_external_id: s.installationExternalId, node_external_id: s.nodeExternalId,
        claimed_release_external_id: s.claimedReleaseExternalId, application_directory: join(dir, 'app'), heartbeat_interval: s.heartbeatSeconds,
        max_queued_events: s.maxQueuedEvents, request_timeout: s.requestTimeoutSeconds, max_retry_delay: s.maxRetryDelaySeconds,
      }));
      await writeFile(join(dir, 'settings.json'), JSON.stringify(settings));
      // -S: without the packages of this machine.
      return { command: python, args: ['-S', join(dir, 'app', 'app.py'), join(dir, 'settings.json'), join(dir, 'packages'), join(repo, 'src/CollectorPython/src')] };
    },
    async replaceLoadedFile(dir) {
      const file = 'conformance_library.py';
      const sha = await replace(join(dir, 'packages', file), Buffer.from('def ready():\n    return "another"\n'));
      return { name: 'tree:conformance-library@1.0', newDigest: treeDigest([{ path: file, sha256: sha }]) };
    },
    /** One artifact for each package, so it takes many packages. */
    async fill(dir, bytes) {
      const count = Math.ceil(bytes / 200);
      const name = (i) => `p${String(i).padStart(5, '0')}-${'x'.repeat(100)}`;
      for (let i = 0; i < count; i++) await pythonPackage(dir, name(i), `p${i}.py`, '');
    },
  },

  native: {
    id: 'native',
    method: 'collector-sdk-native-v1',
    known: (scenario, expected) => expected,
    async prepare() {
      await tool('cmake', ['-S', 'src/CollectorNative', '-B', nativeBuild, '-DAFTORY_COLLECTOR_TESTS=ON']);
      await tool('cmake', ['--build', nativeBuild, '--parallel', '--config', 'Release']);
    },
    async install(dir) {
      await mkdir(join(dir, 'app'), { recursive: true });
      for (const file of [program, library('conformance')]) await cp(join(nativeBuild, 'conformance', file), join(dir, 'app', file));
    },
    launch: launchProgram,
    async replaceLoadedFile(dir) {
      const name = library('conformance');
      return { name, newDigest: await replace(join(dir, 'app', name), await readFile(join(nativeBuild, 'conformance', library('conformance_other')))) };
    },
    fill: (dir, bytes) => crowd(join(dir, 'app', library('conformance')), join(dir, 'app'), windows ? '.dll' : '.so', bytes),
  },

  node: {
    id: 'node',
    method: 'collector-sdk-node-v1',
    known: (scenario, expected) => expected,
    // Nothing to build: the package is run from its source, copied as npm would install it.
    prepare: async () => {},
    async install(dir) {
      const app = join(dir, 'app');
      const collector = join(app, 'node_modules/aftory-collector');
      await mkdir(collector, { recursive: true });
      for (const part of ['package.json', 'index.js', 'lib']) await cp(join(repo, 'src/CollectorNode', part), join(collector, part), { recursive: true });
      await cp(join(repo, 'src/CollectorNode/conformance/app.mjs'), join(app, 'app.mjs'));
      await nodePackage(app, 'conformance-library', 'export const ready = () => true;\n');
    },
    async launch(dir, s) {
      const settings = Object.fromEntries(without({
        enabled: s.enabled, endpoint: s.endpoint, installationExternalId: s.installationExternalId, nodeExternalId: s.nodeExternalId,
        claimedReleaseExternalId: s.claimedReleaseExternalId, applicationDirectory: join(dir, 'app'), heartbeatInterval: s.heartbeatSeconds,
        maxQueuedEvents: s.maxQueuedEvents, requestTimeout: s.requestTimeoutSeconds, maxRetryDelay: s.maxRetryDelaySeconds,
      }));
      await writeFile(join(dir, 'settings.json'), JSON.stringify(settings));
      return { command: process.env.AFTORY_NODE ?? process.execPath, args: [join(dir, 'app', 'app.mjs'), join(dir, 'settings.json')] };
    },
    async replaceLoadedFile(dir) {
      const folder = join(dir, 'app/node_modules/conformance-library');
      const code = await replace(join(folder, 'index.mjs'), Buffer.from('export const ready = () => "another";\n'));
      const description = sha256(await readFile(join(folder, 'package.json')));
      return {
        name: 'tree:conformance-library@1.0.0', newDigest: treeDigest([{ path: 'index.mjs', sha256: code }, { path: 'package.json', sha256: description }]),
      };
    },
    /** One artifact for each package, so it takes many packages. */
    async fill(dir, bytes) {
      const count = Math.ceil(bytes / 200);
      for (let i = 0; i < count; i++) await nodePackage(join(dir, 'app'), `p${String(i).padStart(5, '0')}-${'x'.repeat(100)}`, '');
    },
  },

  go: oneFile('go', async () => {
    const out = join(repo, 'src/CollectorGo/build');
    const build = (name, ...flags) => tool('go', ['build', '-trimpath', ...flags, '-o', join(out, name), './conformance'], join(repo, 'src/CollectorGo'), { CGO_ENABLED: '0' });
    await build('conformance-app');
    await build('conformance-other', '-ldflags=-X=main.build=other');
    return { app: join(out, 'conformance-app'), other: join(out, 'conformance-other') };
  }),

  rust: oneFile('rust', async () => {
    const crate = join(repo, 'src/CollectorRust');
    const out = join(crate, 'target/conformance');
    await mkdir(out, { recursive: true });
    for (const [name, build] of [['conformance-app', 'one'], ['conformance-other', 'other']]) {
      await tool('cargo', ['build', '--locked', '--quiet', '--release', '--example', 'conformance', ...rustTarget], crate, { AFTORY_BUILD: build });
      await cp(join(crate, 'target', rustTarget[1] ?? '', 'release/examples/conformance'), join(out, name));
    }
    return { app: join(out, 'conformance-app'), other: join(out, 'conformance-other') };
  }),

  php: phpEntry('php', async (dir, settings) => ({ command: process.env.AFTORY_PHP ?? 'php', args: [join(dir, 'app', 'worker.php'), settings] })),
  // The same package where no process outlives its request. OPcache never looks at the files again, as in most production setups.
  'php-fpm': phpEntry('php-fpm', async (dir, settings) => ({
    command: process.execPath, args: [join(repo, 'src/CollectorPhp/conformance/server.mjs'), join(dir, 'app'), settings, 'opcache.validate_timestamps=0', 'opcache.file_update_protection=0'],
  })),
};

function phpEntry(id, command) {
  return {
    id,
    method: 'collector-sdk-php-v1',
    known: (scenario, expected) => expected,
    // Nothing to build: the package is run from its source, laid out as Composer would install it.
    prepare: async () => {},
    async install(dir) {
      const app = join(dir, 'app');
      const collector = join(app, 'vendor/aftory/collector');
      await mkdir(collector, { recursive: true });
      for (const part of ['composer.json', 'src']) await cp(join(repo, 'src/CollectorPhp', part), join(collector, part), { recursive: true });
      for (const page of ['index.php', 'worker.php']) await cp(join(repo, 'src/CollectorPhp/conformance', page), join(app, page));
      await writeFile(join(app, 'vendor/autoload.php'), PHP_AUTOLOAD);
      await phpPackages(app, ['conformance/library']);
    },
    async launch(dir, s) {
      const settings = join(dir, 'settings.json');
      await writeFile(settings, JSON.stringify(Object.fromEntries(without({
        enabled: s.enabled, endpoint: s.endpoint, installationExternalId: s.installationExternalId, nodeExternalId: s.nodeExternalId,
        claimedReleaseExternalId: s.claimedReleaseExternalId, applicationDirectory: join(dir, 'app'), heartbeatInterval: s.heartbeatSeconds,
        maxQueuedEvents: s.maxQueuedEvents, requestTimeout: s.requestTimeoutSeconds, maxRetryDelay: s.maxRetryDelaySeconds,
      }))));
      return command(dir, settings);
    },
    async replaceLoadedFile(dir) {
      const code = await replace(join(dir, 'app/vendor/conformance/library/src/Library.php'), Buffer.from(phpLibrary("'another'")));
      return { name: 'tree:conformance+library@1.0.0', newDigest: treeDigest([{ path: 'src/Library.php', sha256: code }]) };
    },
    /** One artifact for each package, so it takes many packages. */
    fill: (dir, bytes) => phpPackages(join(dir, 'app'), ['conformance/library', ...Array.from({ length: Math.ceil(bytes / 200) }, (_, i) => `p/${String(i).padStart(5, '0')}-${'x'.repeat(100)}`)]),
  };
}

const phpLibrary = (answer) => `<?php\nnamespace Conformance;\n\nfinal class Library\n{\n    public static function ready(): mixed\n    {\n        return ${answer};\n    }\n}\n`;
const PHP_AUTOLOAD = `<?php
spl_autoload_register(static function (string $class): void {
    $places = ['Aftory\\\\Collector\\\\' => 'aftory/collector/src/', 'Conformance\\\\' => 'conformance/library/src/'];
    foreach ($places as $prefix => $place) {
        if (str_starts_with($class, $prefix)) {
            require __DIR__ . '/' . $place . str_replace('\\\\', '/', substr($class, strlen($prefix))) . '.php';
        }
    }
});
`;

async function phpPackages(app, names) {
  for (const name of names) {
    await mkdir(join(app, 'vendor', name, 'src'), { recursive: true });
    await writeFile(join(app, 'vendor', name, 'src/Library.php'), phpLibrary('true'));
  }
  await mkdir(join(app, 'vendor/composer'), { recursive: true });
  await writeFile(join(app, 'vendor/composer/installed.json'), JSON.stringify({
    packages: ['aftory/collector', ...names].map((name) => ({ name, version: '1.0.0', 'install-path': `../${name}` })),
  }));
}
