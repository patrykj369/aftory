// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Reads CycloneDX SBOMs produced by scripts/check and reports third-party licences.
// Fails (exit 1) on licences that need an owner decision before merge (docs/16 §6);
// lists components without licence data so they are reviewed by hand, never silently accepted.
//
// Usage: node scripts/license-report.mjs <out.md> <sbom.json> [<sbom.json> ...]

import { readFileSync, writeFileSync } from 'node:fs';

const [, , outFile, ...sbomFiles] = process.argv;
if (!outFile || sbomFiles.length === 0) {
  console.error('Usage: node scripts/license-report.mjs <out.md> <sbom.json> [...]');
  process.exit(2);
}

// Permissive licences accepted without further review.
const allowed = new Set([
  'MIT', 'MIT-0', 'Apache-2.0', 'BSD-2-Clause', 'BSD-3-Clause', 'ISC', '0BSD', 'Zlib',
  'PostgreSQL', 'BlueOak-1.0.0', 'CC0-1.0', 'Unlicense', 'Python-2.0', 'CC-BY-4.0',
  'MS-PL', 'OFL-1.1', 'BSL-1.0', 'WTFPL',
]);
// Copyleft or non-commercial terms: need an explicit decision in the PR.
const needsDecision = /\b(A?GPL|LGPL|SSPL|BUSL|EUPL|MPL|CDDL|EPL|CC-BY-NC|CC-BY-SA|Commons-Clause)/i;

const ownPrefix = /^(Aftory\.|@aftory\/)/;

function licencesOf(component) {
  const out = [];
  for (const entry of component.licenses ?? []) {
    if (entry.expression) out.push(entry.expression);
    else if (entry.license?.id) out.push(entry.license.id);
    else if (entry.license?.name) out.push(entry.license.name);
  }
  return out;
}

function classify(licences) {
  if (licences.length === 0) return 'unknown';
  const ids = licences.flatMap((l) => l.replace(/[()]/g, ' ').split(/\s+(?:OR|AND|WITH)\s+|\s+/i)).filter(Boolean);
  if (licences.some((l) => needsDecision.test(l))) {
    // "X OR Y" where one side is allowed is acceptable: we can choose the permissive option.
    const anyOr = licences.some((l) => /\sOR\s/i.test(l));
    if (anyOr && ids.some((id) => allowed.has(id))) return 'allowed';
    return 'decision';
  }
  return ids.every((id) => allowed.has(id)) ? 'allowed' : 'review';
}

const rows = new Map();
for (const file of sbomFiles) {
  const bom = JSON.parse(readFileSync(file, 'utf8'));
  for (const c of bom.components ?? []) {
    const name = c.group ? `${c.group}/${c.name}` : c.name;
    if (ownPrefix.test(c.name ?? '')) continue;
    const key = `${name}@${c.version ?? ''}`;
    const licences = licencesOf(c);
    rows.set(key, { name, version: c.version ?? '', licences, status: classify(licences), source: file });
  }
}

const sorted = [...rows.values()].sort((a, b) => a.name.localeCompare(b.name));
const count = (s) => sorted.filter((r) => r.status === s).length;

const lines = [
  '# Third-party licence report',
  '',
  `Generated locally by scripts/check from: ${sbomFiles.join(', ')}`,
  '',
  `Components: ${sorted.length} · allowed: ${count('allowed')} · manual review: ${count('review') + count('unknown')} · owner decision: ${count('decision')}`,
  '',
  '| Component | Version | Licence | Status |',
  '|---|---|---|---|',
  ...sorted.map((r) => `| ${r.name} | ${r.version} | ${r.licences.join(' / ') || '(none in metadata)'} | ${r.status} |`),
  '',
];
writeFileSync(outFile, lines.join('\n'));

for (const r of sorted.filter((x) => x.status !== 'allowed')) {
  const tag = r.status === 'decision' ? 'DECISION' : 'REVIEW';
  console.log(`  [${tag}] ${r.name}@${r.version}: ${r.licences.join(' / ') || 'no licence metadata'}`);
}
console.log(`Licence report: ${sorted.length} components, ${count('decision')} need an owner decision -> ${outFile}`);
process.exit(count('decision') > 0 ? 1 : 0);
