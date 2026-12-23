// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The CycloneDX SBOM of a crate from its Cargo.lock, and with --scan the known vulnerabilities of what is in it, from
// OSV (which has RustSec). Only names and versions of public crates leave this machine. Exit 1 when something is found.
//
// Usage: node scripts/cargo-sbom.mjs <crate directory> <out.cdx.json> [--scan]

import { execFileSync } from 'node:child_process';
import { writeFileSync } from 'node:fs';

const [, , directory, outFile, scan] = process.argv;
if (!directory || !outFile) {
  console.error('Usage: node scripts/cargo-sbom.mjs <crate directory> <out.cdx.json> [--scan]');
  process.exit(2);
}

const metadata = JSON.parse(execFileSync('cargo', ['metadata', '--locked', '--format-version', '1', '--filter-platform', 'x86_64-unknown-linux-gnu'], { cwd: directory, maxBuffer: 64 * 1024 * 1024 }));
const packages = new Map(metadata.packages.map((p) => [p.id, p]));
const nodes = new Map(metadata.resolve.nodes.map((n) => [n.id, n]));

/** Everything an application on Linux gets with the crate; what only its tests or its build need is marked. */
const shipped = new Set();
const built = new Set();
function visit(id, set, kinds) {
  if (set.has(id)) return;
  set.add(id);
  for (const dep of nodes.get(id).deps) if (dep.dep_kinds.some((k) => kinds.includes(k.kind))) visit(dep.pkg, set, kinds);
}
visit(metadata.resolve.root, shipped, [null]);
visit(metadata.resolve.root, built, [null, 'build']);

const purl = (p) => `pkg:cargo/${p.name}@${p.version}`;
const components = [...built].filter((id) => id !== metadata.resolve.root).map((id) => packages.get(id)).sort((a, b) => purl(a).localeCompare(purl(b)));
const root = packages.get(metadata.resolve.root);
writeFileSync(outFile, `${JSON.stringify({
  bomFormat: 'CycloneDX', specVersion: '1.6', version: 1,
  metadata: { component: { type: 'library', 'bom-ref': purl(root), name: root.name, version: root.version, purl: purl(root) } },
  components: components.map((p) => ({
    type: 'library', 'bom-ref': purl(p), name: p.name, version: p.version, purl: purl(p), scope: shipped.has(p.id) ? 'required' : 'excluded',
    // Older crates write MIT/Apache-2.0 for "one of the two".
    ...(p.license ? { licenses: [{ expression: p.license.replaceAll('/', ' OR ') }] } : {}),
  })),
}, null, 2)}\n`);
console.log(`${components.length} crates, ${components.filter((p) => shipped.has(p.id)).length} of them in an application -> ${outFile}`);

if (scan === '--scan') {
  // curl, because it takes the proxy and the certificates of this machine.
  const query = JSON.stringify({ queries: components.map((p) => ({ package: { purl: purl(p) } })) });
  const answer = JSON.parse(execFileSync('curl', ['-fsS', '--max-time', '60', '--data-binary', '@-', 'https://api.osv.dev/v1/querybatch'], { input: query }));
  if (answer.results?.length !== components.length) throw new Error('OSV answered something else than was asked.');
  const found = answer.results.flatMap((r, i) => (r.vulns ?? []).map((v) => `${purl(components[i])}: ${v.id}`));
  console.log(found.length ? found.join('\n') : 'No known vulnerabilities (OSV).');
  process.exit(found.length ? 1 : 0);
}
