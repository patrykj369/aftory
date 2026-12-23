// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// An application on the disk and processes that run it.
'use strict';

const { execFile } = require('node:child_process');
const { createHash } = require('node:crypto');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { promisify } = require('node:util');

const SDK = path.dirname(__dirname);

/** The tree digest, written down a second time from docs/85 §3.4. */
function digest(files) {
  const lines = Object.entries(files).map(([name, text]) => [Buffer.from(name), createHash('sha256').update(text).digest('hex')]);
  lines.sort((a, b) => Buffer.compare(a[0], b[0]));
  return createHash('sha256').update(`aftory-tree-v1\n${lines.map(([name, sha]) => `${sha}  ${name}\n`).join('')}`).digest('hex');
}

/** Files as { path: text }, all with an old date. */
function write(root, files) {
  for (const [name, text] of Object.entries(files)) {
    const file = path.join(root, name);
    fs.mkdirSync(path.dirname(file), { recursive: true });
    fs.writeFileSync(file, text);
    fs.utimesSync(file, 1e9, 1e9);
  }
}

const describe = (name, version, more = {}) => JSON.stringify({ name, version, ...more });

function folder(t) {
  const root = fs.realpathSync(fs.mkdtempSync(path.join(os.tmpdir(), 'aftory-node-')));
  t.after(() => fs.rmSync(root, { recursive: true, force: true }));
  return root;
}

/** Runs a file of the application; what it prints as JSON lines. */
async function run(file, { args = [], env = {}, options = [] } = {}) {
  const { stdout } = await promisify(execFile)(process.execPath, ['--no-warnings', ...options, file, ...args], {
    timeout: 30_000, env: { PATH: process.env.PATH, SystemRoot: process.env.SystemRoot, SDK, ...env },
  });
  return stdout.trim().split('\n').filter(Boolean).map((line) => JSON.parse(line));
}

module.exports = { SDK, describe, digest, folder, run, write };
