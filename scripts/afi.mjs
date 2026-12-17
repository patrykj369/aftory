#!/usr/bin/env node
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Afi Peak SVG export (PSCP-074, docs/65). One source: assets/mascot/afi.json.
//
//   node scripts/afi.mjs            write assets/afi.svg, assets/mascot/afi-<face>.svg (canonical palette)
//                                   and assets/mascot/cobalt/afi-<face>.svg (Cobalt Blue, site and app)
//   node scripts/afi.mjs --check    fail if any of those files differs from what the source produces
//
// No dependencies and no network: plain Node.
import { mkdirSync, readFileSync, writeFileSync, existsSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
const afi = JSON.parse(readFileSync(join(root, 'assets/mascot/afi.json'), 'utf8'));

const escape = (v) => String(v).replace(/&/g, '&amp;').replace(/"/g, '&quot;').replace(/</g, '&lt;');

/** One face as standalone SVG markup, in the same form as the canonical files. */
export function svg(face, palette = 'canonical') {
  const p = afi.palettes[palette];
  const els = afi.faces[face];
  if (!p || !els) throw new Error(`unknown face ${face} or palette ${palette}`);
  const inner = els
    .map(([tag, attrs]) => `<${tag}${Object.entries(attrs).map(([k, v]) => ` ${k}="${escape(v === 'ink' ? p.ink : v)}"`).join('')}/>`)
    .join('');
  return (
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="${afi.viewBox}" role="img" aria-label="Afi Peak — ${face}">` +
    `<path d="${afi.body}" fill="${p.body}"/><g fill="${p.ink}">${inner}</g></svg>\n`
  );
}

const files = [['assets/afi.svg', svg('idle')]];
for (const face of Object.keys(afi.faces)) {
  files.push([`assets/mascot/afi-${face}.svg`, svg(face)]);
  files.push([`assets/mascot/cobalt/afi-${face}.svg`, svg(face, 'cobalt')]);
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const check = process.argv.includes('--check');
  const stale = [];
  for (const [rel, content] of files) {
    const path = join(root, rel);
    const current = existsSync(path) ? readFileSync(path, 'utf8') : null;
    if (current === content) continue;
    if (check) stale.push(rel);
    else {
      mkdirSync(dirname(path), { recursive: true });
      writeFileSync(path, content);
      console.log(`wrote ${rel}`);
    }
  }
  if (stale.length) {
    console.error(`Afi files differ from assets/mascot/afi.json: ${stale.join(', ')}. Run: node scripts/afi.mjs`);
    process.exit(1);
  }
  if (check) console.log(`Afi: ${files.length} files match assets/mascot/afi.json`);
}
