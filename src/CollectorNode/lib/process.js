// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// When the application started (docs/87 §4).
'use strict';

const cluster = require('node:cluster');
const fs = require('node:fs');

/** Ticks of 10 ms since the machine started; null elsewhere than on Linux. */
function ticks(pid) {
  try {
    const stat = fs.readFileSync(`/proc/${pid}/stat`, 'latin1');
    const value = Number(stat.slice(stat.lastIndexOf(')') + 2).split(' ')[19]);
    return Number.isSafeInteger(value) && value > 0 ? value : null;
  } catch {
    return null;
  }
}

/**
 * `own`: this process. `application`: the primary of the cluster, for a worker. A worker that reported its own start
 * would look like a restart of everything, while older workers may still run the old code. Where the start of the
 * primary cannot be known, it is null, and Aftory assumes no restart. `key` is the same for all workers of one primary.
 */
function startTimes(worker = cluster.isWorker, parent = process.ppid) {
  const own = Date.now() - process.uptime() * 1000;
  const mine = ticks('self');
  if (!worker) return { own, application: own, key: `${process.pid}/${mine ?? Math.trunc(own)}` };
  const primary = mine === null ? null : ticks(parent);
  return { own, application: primary === null ? null : own - (mine - primary) * 10, key: `${parent}/${primary}` };
}

module.exports = { startTimes };
