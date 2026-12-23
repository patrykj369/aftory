// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The Node.js lab application (PSCP-107): a cluster of three workers. SIGHUP replaces the workers and keeps the primary.
'use strict';

const cluster = require('node:cluster');

if (cluster.isPrimary) {
  for (let i = 0; i < 3; i++) cluster.fork();
  process.on('SIGHUP', () => {
    for (const old of Object.values(cluster.workers)) cluster.fork().once('listening', () => old.kill());
  });
} else {
  require('./worker.cjs');
}
