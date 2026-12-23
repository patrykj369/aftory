// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Which files a Node.js release consists of, and their tree digests (docs/87 §2, ADR-033). The release manifest and the
// collector use this one module, so both choose the same files.
'use strict';

const { createHash } = require('node:crypto');
const fs = require('node:fs/promises');
const path = require('node:path');
const { setTimeout: sleep } = require('node:timers/promises');

/** Never part of a release: the collector itself. */
const OWN_NAME = 'aftory-collector';
const MAX_FILES = 200_000;
const NOT_CODE = new Set(['.git', '.hg', '.svn', '.yarn', '.npm', '.pnpm-store']);

/** The code of this directory cannot be described; the message names no path. */
class ScanError extends Error {}

/** By the path alone. package.json counts, because it decides which file of a package runs. */
function isCode(relative) {
  const name = relative.slice(relative.lastIndexOf('/') + 1);
  if (/\.d\.[cm]?ts$/i.test(name)) return false;
  return /.\.([cm]?js|[cm]?ts|node|wasm|jsc)$/i.test(name) || name === 'package.json' || /(^|\/)bin\/[^./]+$/.test(relative);
}

/** docs/85 §3.4: the SHA-256 of the list of [path, sha256], ordered by the UTF-8 bytes of the path. */
function treeDigest(files) {
  const lines = [];
  for (const [name, sha256] of files) {
    // eslint-disable-next-line no-control-regex
    if (/[\x00-\x1f\\\x7f]/.test(name) || !name.isWellFormed() || name.split('/').some((s) => s === '' || s === '.' || s === '..')) throw new Error('invalid_path');
    if (!/^[0-9a-f]{64}$/.test(sha256 ?? '')) throw new Error('invalid_digest');
    lines.push([Buffer.from(name), sha256]);
  }
  if (lines.length === 0) throw new Error('empty_tree');
  lines.sort((a, b) => Buffer.compare(a[0], b[0]));
  if (lines.some((line, i) => i > 0 && line[0].equals(lines[i - 1][0]))) throw new Error('duplicate_path');
  const sha = createHash('sha256').update('aftory-tree-v1\n');
  for (const [name, sha256] of lines) sha.update(`${sha256}  `).update(name).update('\n');
  return sha.digest('hex');
}

/** How a file looks without reading it. The change time also moves when a file with an old date is put in place. */
async function stamp(file) {
  const s = await fs.stat(file, { bigint: true });
  return { size: s.size, modified: s.mtimeNs, changed: s.ctimeNs, inode: s.ino };
}
const sameStamp = (a, b) => a.size === b.size && a.modified === b.modified && a.changed === b.changed && a.inode === b.inode;

/** The digest of a file that did not change while it was read; without a digest otherwise. */
async function readFile(file) {
  try {
    const before = await stamp(file);
    const sha = createHash('sha256');
    const handle = await fs.open(file);
    try {
      const chunk = Buffer.allocUnsafe(Math.min(Number(before.size) + 1, 256 * 1024));
      for (let read; (read = (await handle.read(chunk, 0, chunk.length)).bytesRead) > 0; ) sha.update(chunk.subarray(0, read));
    } finally {
      await handle.close();
    }
    return { path: file, sha256: sameStamp(before, await stamp(file)) ? sha.digest('hex') : null, stamp: before };
  } catch {
    return { path: file, sha256: null, stamp: null };
  }
}

/** Works for a moment, rests half as long: the application needs its event loop. */
class Pace {
  constructor(rest = (ms) => sleep(ms, undefined, { ref: false })) {
    this.rest = rest;
    this.from = performance.now();
  }

  async step() {
    const worked = performance.now() - this.from;
    if (worked > 5) {
      await this.rest(Math.min(worked / 2, 100));
      this.from = performance.now();
    }
  }
}

/** One artifact: the application's own code, or one package. */
class Tree {
  constructor(name, root, files, app) {
    Object.assign(this, { name, root, files, app, changed: false, loaded: false });
    try {
      this.digest = treeDigest([...files].map(([relative, file]) => [relative, file.sha256]));
    } catch {
      this.digest = null;
    }
  }
}

/** Code under a directory, relative; what is called node_modules is left out and handed to `modules`. Links to directories are not followed. */
async function* codeFiles(root, modules, everywhere) {
  const todo = [''];
  let count = 0;
  while (todo.length > 0) {
    const folder = todo.pop();
    const entries = await fs.readdir(path.join(root, folder), { withFileTypes: true });
    for (const entry of entries) {
      const relative = folder ? `${folder}/${entry.name}` : entry.name;
      if (entry.name === 'node_modules' && (everywhere || folder === '')) {
        modules?.push(path.join(root, relative));
      } else if (entry.isDirectory()) {
        if (!NOT_CODE.has(entry.name)) todo.push(relative);
      } else if (isCode(relative) && (entry.isFile() || (entry.isSymbolicLink() && (await isFile(path.join(root, relative)))))) {
        if (++count > MAX_FILES) throw new ScanError(`More than ${MAX_FILES} code files; is it the right directory?`);
        yield relative;
      }
    }
  }
}

const isFile = (file) => fs.stat(file).then((s) => s.isFile(), () => true);

async function readTree(root, pace, modules, everywhere) {
  const files = new Map();
  for await (const relative of codeFiles(root, modules, everywhere)) {
    files.set(relative, await readFile(path.join(root, ...relative.split('/'))));
    await pace.step();
  }
  return files;
}

/** The packages of one node_modules directory: a real directory for each, wherever a link leads (pnpm, workspaces). */
async function packageRoots(modules) {
  const roots = [];
  const list = async (folder) => (await fs.readdir(folder).catch(() => [])).filter((name) => !name.startsWith('.')).map((name) => path.join(folder, name));
  for (const entry of await list(modules)) {
    for (const place of path.basename(entry).startsWith('@') ? await list(entry) : [entry]) {
      const root = await fs.realpath(place).catch(() => null);
      if (root && (await fs.stat(root)).isDirectory()) roots.push(root);
    }
  }
  return roots;
}

/**
 * The application's code and every package it can reach from its directory: node_modules inside it, those above it, and
 * those of the packages. `unnamed` counts directories with code but without a name and a version.
 */
async function scan(directory, pace, exclude = []) {
  const root = await fs.realpath(directory);
  const modules = [];
  const app = new Tree('tree:app', root, await readTree(root, pace, modules, true), true);
  for (let at = path.dirname(root); ; at = path.dirname(at)) {
    modules.push(path.join(at, 'node_modules'));
    if (at === path.dirname(at)) break;
  }

  const trees = app.files.size > 0 ? [app] : [];
  const skip = new Set([OWN_NAME, ...exclude]);
  const seen = new Set();
  const skipped = [];
  let unnamed = 0;
  while (modules.length > 0) {
    const folder = modules.shift();
    if (seen.has(folder)) continue;
    seen.add(folder);
    for (const place of await packageRoots(folder)) {
      const inside = path.relative(root, place);
      // A workspace linked into node_modules is the application's own code, unless it lies outside of its directory.
      if (seen.has(place) || (!inside.startsWith('..') && !path.isAbsolute(inside) && !inside.split(path.sep).includes('node_modules'))) continue;
      seen.add(place);
      const { name, version } = await describe(place);
      if (skip.has(name)) {
        skipped.push(place);
        continue;
      }
      const files = await readTree(place, pace, modules, false);
      // pnpm puts what a package needs next to it.
      const next = place.lastIndexOf(`${path.sep}node_modules${path.sep}`);
      if (next >= 0) modules.push(place.slice(0, next + 13));
      if (![...files.keys()].some((f) => f !== 'package.json')) continue;
      if (name && version) trees.push(new Tree(`tree:${name}@${version}`.replaceAll('/', '+'), place, files, false));
      else unnamed++;
    }
  }
  return { root, trees, unnamed, skipped };
}

async function describe(place) {
  try {
    const { name, version } = JSON.parse(await fs.readFile(path.join(place, 'package.json'), 'utf8'));
    return typeof name === 'string' && typeof version === 'string' && /^[^\s\\]{1,214}$/.test(name) && /^[^\s\\]{1,100}$/.test(version) ? { name, version } : {};
  } catch {
    return {};
  }
}

/** One artifact for each name: the same package in several places is one, and has no digest when they differ. */
function artifacts(trees) {
  const byName = new Map();
  for (const t of trees) {
    const key = t.name.toLowerCase();
    const known = byName.get(key);
    if (!known) {
      byName.set(key, { name: t.name, digest: t.digest, changed: t.changed, loaded: t.loaded });
    } else {
      if (known.digest !== t.digest) known.digest = null;
      known.changed ||= t.changed;
      known.loaded ||= t.loaded;
    }
  }
  return [...byName.values()].sort((a, b) => (a.name < b.name ? -1 : 1));
}

module.exports = { ScanError, Pace, Tree, artifacts, codeFiles, isCode, readFile, sameStamp, scan, stamp, treeDigest };
