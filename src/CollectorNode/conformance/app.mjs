// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The application the conformance kit talks to (PSCP-107, docs/85 §4): app.mjs <settings.json>.

import { readFileSync } from 'node:fs';
import { createInterface } from 'node:readline';
import { start } from 'aftory-collector';
import { ready } from 'conformance-library';

const collector = start(JSON.parse(readFileSync(process.argv[2], 'utf8')));
const say = (answer) => process.stdout.write(`${JSON.stringify(answer)}\n`);
say({ ready: ready() });
const input = createInterface({ input: process.stdin });
input.on('line', (line) => {
  if (line === 'stop') {
    input.close();
    process.stdin.destroy();
  } else if (line === 'status') {
    const { standby, ...status } = collector.status;
    say({ status });
  }
});
