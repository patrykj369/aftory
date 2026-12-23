// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// One reporter among the processes of an application (docs/87 §4).
'use strict';

const { randomUUID } = require('node:crypto');
const fs = require('node:fs/promises');
const os = require('node:os');
const path = require('node:path');

/**
 * Workers of a cluster run the same code, and one event says the same as eight. Those that see the same code share a
 * file that names the reporter; the others wait until it ends or stops renewing the file. Processes that see different
 * code have different files, so Aftory hears of every kind. Node.js has no file locks: in a rare race two processes
 * report at once, which costs an event and is never wrong.
 */
class Turn {
  constructor(staleAfterMs, folder = path.join(os.tmpdir(), `aftory-collector-${process.getuid?.() ?? 'user'}`), pid = process.pid) {
    Object.assign(this, { staleAfterMs, folder, pid, id: randomUUID(), held: null });
  }

  /** Whether this process reports for everybody with this key. True too where no file can be had: twice is harmless. */
  async take(key) {
    const file = path.join(this.folder, `${key}.json`);
    if (this.held && this.held !== file) await this.giveUp();
    try {
      await this.#ownFolder();
      for (let attempt = 0; attempt < 3; attempt++) {
        const reporter = await read(file);
        if (reporter?.id === this.id) {
          await fs.utimes(file, new Date(), new Date());
          return true;
        }
        if (reporter && Date.now() - reporter.renewed < this.staleAfterMs && alive(reporter.pid)) return false;
        if (reporter) await fs.rm(file, { force: true });
        try {
          await fs.writeFile(file, JSON.stringify({ id: this.id, pid: this.pid }), { flag: 'wx', mode: 0o600 });
          this.held = file;
        } catch (e) {
          if (e.code !== 'EEXIST') throw e;
        }
      }
      return (await read(file))?.id === this.id;
    } catch {
      return true;
    }
  }

  async giveUp() {
    const file = this.held;
    this.held = null;
    if (file && (await read(file))?.id === this.id) await fs.rm(file, { force: true }).catch(() => {});
  }

  /** In a directory everybody can write to, somebody else may have been first. */
  async #ownFolder() {
    await fs.mkdir(this.folder, { recursive: true, mode: 0o700 });
    const found = await fs.lstat(this.folder);
    if (!found.isDirectory() || (process.getuid && (found.uid !== process.getuid() || (found.mode & 0o022) !== 0))) throw new Error('not ours');
  }
}

async function read(file) {
  try {
    const handle = await fs.open(file, fs.constants.O_RDONLY | (fs.constants.O_NOFOLLOW ?? 0));
    try {
      const renewed = (await handle.stat()).mtimeMs;
      let content = {};
      try {
        content = JSON.parse(await handle.readFile('utf8'));
      } catch {
        // Being written by another process, or damaged: valid until it is stale.
      }
      return { id: content.id, pid: content.pid, renewed };
    } finally {
      await handle.close();
    }
  } catch (e) {
    if (e.code === 'ENOENT') return null;
    throw e;
  }
}

function alive(pid) {
  if (!Number.isInteger(pid) || pid <= 0) return true;
  try {
    process.kill(pid, 0);
    return true;
  } catch (e) {
    return e.code !== 'ESRCH';
  }
}

module.exports = { Turn };
