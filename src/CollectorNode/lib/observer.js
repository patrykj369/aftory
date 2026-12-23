// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// What this process runs (docs/87 §3): V8 keeps the source of every module it compiled and gives its SHA-256. That is
// compared with the files of the release.
'use strict';

const { readFileSync } = require('node:fs');
const fs = require('node:fs/promises');
const nodeModule = require('node:module');
const path = require('node:path');
const { fileURLToPath, pathToFileURL } = require('node:url');
const trees = require('./trees.js');

/** Files written later than this after the start may not be what the process loaded. File systems round their times. */
const SLACK_MS = 1000;

/**
 * Every module of this thread that came from a file, CommonJS and ESM alike, with the digest of the source in memory.
 * The inspector is asked within the process: no port is opened, and between the two calls no code of the application runs.
 */
function loadedScripts() {
  let inspector;
  try {
    inspector = require('node:inspector');
  } catch {
    throw new trees.ScanError('This Node.js was built without the inspector');
  }
  const session = new inspector.Session();
  const scripts = [];
  session.on('Debugger.scriptParsed', ({ params }) => {
    const file = fileOf(params.url);
    if (file) scripts.push({ file, sha256: params.hash, wrapper: /[?&]iitm=true\b/.test(params.url) });
  });
  session.connect();
  let failure = null;
  try {
    session.post('Debugger.enable', (e) => { failure = e; });
    session.post('Debugger.disable');
  } finally {
    session.disconnect();
  }
  if (failure) throw new trees.ScanError('The inspector refused to list the loaded modules');
  // Wrappers last: they are judged by the module they wrap.
  return scripts.sort((a, b) => a.wrapper - b.wrapper);
}

function fileOf(url) {
  try {
    if (url.startsWith('file:')) return fileURLToPath(url.replace(/[?#].*$/s, ''));
  } catch {
    return null;
  }
  return path.isAbsolute(url) ? url : null;
}

/** The collector's own files; null when a bundler put them into a file of the application. */
const OWN_DIRECTORY = (() => {
  try {
    const directory = path.dirname(__dirname);
    return JSON.parse(readFileSync(path.join(directory, 'package.json'), 'utf8')).name === 'aftory-collector' ? directory : null;
  } catch {
    return null;
  }
})();

/** Native add-ons and WebAssembly are no scripts; what CommonJS loaded is in its cache. */
const loadedByRequire = () => Object.keys(require.cache ?? {});

class Observer {
  constructor(directory, startedAt, scripts = loadedScripts) {
    this.directory = directory;
    this.startedAt = startedAt;
    this.scripts = scripts;
    /** For the log: names only, no paths. */
    this.notes = [];
    this.verified = new Set();
    this.scanned = null;
  }

  async observe(pace = new trees.Pace()) {
    const first = this.scanned === null;
    const scanned = this.scanned ?? (await trees.scan(this.directory, pace));
    const files = this.files ?? index(scanned.trees);
    if (!first) await this.#lookAgain(scanned, pace);
    const proven = await this.#compareWithMemory(scanned, files, pace);
    if (first) {
      for (const tree of scanned.trees) this.#checkDates(tree, proven);
      if (scanned.unnamed > 0) this.#note(`${scanned.unnamed} directories in node_modules have code but no name and version, and are not reported`);
      this.scanned = scanned;
      this.files = files;
    }
    if (!scanned.trees.some((t) => t.loaded)) throw new trees.ScanError('No code under applicationDirectory is loaded; check that setting');
    return trees.artifacts(scanned.trees);
  }

  /** What was not seen in memory rests on the dates of the files: written after the start, it may have been another file. */
  #checkDates(tree, proven) {
    const limit = BigInt(Math.trunc(this.startedAt + SLACK_MS)) * 1_000_000n;
    for (const file of tree.files.values()) {
      if (proven.has(file) || (file.stamp && file.stamp.modified <= limit && file.stamp.changed <= limit)) continue;
      tree.digest = null;
      tree.changed = true;
    }
  }

  async #lookAgain(scanned, pace) {
    for (const tree of scanned.trees) {
      if (tree.changed) continue;
      if (tree.app) tree.changed = await this.#applicationMoved(tree);
      for (const file of tree.files.values()) {
        if (tree.changed) break;
        tree.changed = await differs(file);
        await pace.step();
      }
    }
  }

  /** The directory now is another one (a link to the current release), or has files that were not there. */
  async #applicationMoved(tree) {
    if ((await fs.realpath(this.directory).catch(() => null)) !== tree.root) return true;
    for await (const relative of trees.codeFiles(tree.root, null, true)) if (!tree.files.has(relative)) return true;
    return false;
  }

  async #compareWithMemory(scanned, files, pace) {
    const proven = new Set();
    const scripts = this.scripts();
    const hosts = hostDirectories(scripts);
    for (const { file: loaded, sha256, wrapper } of scripts) {
      const key = `${sha256} ${loaded}`;
      const found = files.get(loaded) ?? files.get(await fs.realpath(loaded).catch(() => loaded));
      if (!found) {
        if (!this.verified.has(key) && !hosts.some((h) => under(loaded, h))) this.#unknown(scanned, loaded);
        this.verified.add(key);
        continue;
      }
      const [tree, file] = found;
      tree.loaded = true;
      // OpenTelemetry (import-in-the-middle) puts a generated module in front of each ESM module; the real one runs behind it.
      if (wrapper && this.verified.has(`${file.sha256} ${loaded}`)) continue;
      if (sha256 === file.sha256 || this.verified.has(key) || (await isStripped(loaded, sha256, file))) {
        proven.add(file);
      } else {
        // Replaced before the first look, or rewritten by something that hooks into loading: either way not the release.
        tree.digest = null;
        tree.changed = true;
        this.#note(`${tree.name} runs source that is not in its files`);
      }
      this.verified.add(key);
      await pace.step();
    }
    for (const file of loadedByRequire()) {
      const found = files.get(file);
      if (found) found[0].loaded = true;
    }
    return proven;
  }

  /** Loaded, but in no tree. */
  #unknown(scanned, file) {
    if ((OWN_DIRECTORY && under(file, OWN_DIRECTORY)) || scanned.skipped.some((s) => under(file, s))) return;
    const owner = scanned.trees.filter((t) => under(file, t.root)).sort((a, b) => b.root.length - a.root.length)[0];
    if (owner) {
      owner.digest = null;
      owner.changed = true;
      owner.loaded = true;
      this.#note(`${owner.name} runs a file that does not belong to it`);
      return;
    }
    const name = /[\\/]node_modules[\\/]((?:@[^\\/]+[\\/])?[^\\/]+)[\\/](?!.*[\\/]node_modules[\\/])/.exec(file)?.[1].replace(/[\\/]/, '+');
    for (const tree of name ? scanned.trees : []) {
      if (tree.name.startsWith(`tree:${name}@`)) {
        // The package of the release is on the disk, but another copy is what runs.
        tree.digest = null;
        this.#note(`${tree.name} is not what runs: it is loaded from another directory`);
      }
    }
    this.#note(`${name ? `package ${name}` : 'a module'} is loaded from outside applicationDirectory and its packages`);
  }

  #note(text) {
    if (!this.notes.includes(text)) this.notes.push(text);
  }
}

/**
 * pm2 in cluster mode runs the application inside a process of its own: its packages are not the application's. Those next
 * to it count as its own only where the application cannot find them (NODE_PATH).
 */
function hostDirectories(scripts) {
  const found = new Set(scripts.map((s) => /^(.*[\\/]node_modules)[\\/]pm2[\\/]/.exec(s.file)?.[1]).filter(Boolean));
  return [...found].map((modules) => (nodeModule.globalPaths.includes(modules) ? path.join(modules, 'pm2') : modules));
}

function index(all) {
  const files = new Map();
  for (const tree of all) for (const file of tree.files.values()) files.set(file.path, [tree, file]);
  return files;
}

async function differs(file) {
  const now = await trees.stamp(file.path).catch(() => null);
  if (!now || !file.stamp) return true;
  if (trees.sameStamp(now, file.stamp)) return false;
  // Touched, copied over with the same bytes, or given to another owner: only other content is a change.
  const again = await trees.readFile(file.path);
  if (again.sha256 === null || again.sha256 !== file.sha256) return true;
  file.stamp = again.stamp;
  return false;
}

/** Node.js runs TypeScript by removing the types; the same removal gives the same source. */
async function isStripped(loaded, sha256, file) {
  if (!/\.[cm]?ts$/i.test(loaded) || typeof nodeModule.stripTypeScriptTypes !== 'function') return false;
  try {
    const { createHash } = require('node:crypto');
    const source = await fs.readFile(file.path);
    if (createHash('sha256').update(source).digest('hex') !== file.sha256) return false;
    const stripped = quietly(() => nodeModule.stripTypeScriptTypes(source.toString()));
    const hash = (text) => createHash('sha256').update(text).digest('hex');
    return hash(`${stripped}\n\n//# sourceURL=${pathToFileURL(loaded)}`) === sha256 || hash(`${stripped}\n\n//# sourceURL=${loaded}`) === sha256 || hash(stripped) === sha256;
  } catch {
    return false;
  }
}

/** Node.js warns once that this function is experimental; the application did not call it. */
function quietly(work) {
  const emit = process.emitWarning;
  process.emitWarning = () => {};
  try {
    return work();
  } finally {
    process.emitWarning = emit;
  }
}

const under = (file, folder) => file.startsWith(folder.endsWith(path.sep) ? folder : folder + path.sep);

module.exports = { Observer, loadedScripts };
