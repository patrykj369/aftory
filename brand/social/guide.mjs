#!/usr/bin/env node
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Checks the profile and post texts against the platforms' limits and writes
// the kit's instructions with every text ready to paste: CZYTAJ-TO.md.
//   node brand/social/guide.mjs [--out DIR]
import { mkdirSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { adAudience, adTexts, captions, profiles } from './texts.mjs';

const i = process.argv.indexOf('--out');
const OUT = i > 0 ? process.argv[i + 1] : join(dirname(fileURLToPath(import.meta.url)), 'dist');
const errors = [];
const check = (what, text, max) => { if (text.length > max) errors.push(`${what}: ${text.length} of ${max} characters`); };
// X counts every link as 23 characters
const xLen = (s) => s.replace(/https?:\/\/\S+/g, 'x'.repeat(23)).length;
const quote = (s) => s.split('\n').map((l) => `> ${l}`).join('\n');
const L = [['pl', 'Po polsku'], ['en', 'Po angielsku']];

let md = `# Aftory: zestaw grafik na media społecznościowe

- \`1-logo\`: logo, awatary i Afi. \`aftory-light\` na ciemne tło, \`aftory-dark\` na jasne, \`mono\` do druku i pieczątek.
- \`2-profile\`: awatar i banery dla każdego serwisu, w jego wymiarach.
- \`3-posty\`: pion 1080 × 1350 (Instagram, Facebook, LinkedIn), poziom 1600 × 900 (X, Reddit, Discord), relacje 1080 × 1920 i karuzela.
- \`4-reklamy\`: trzy pomysły, każdy w pięciu formatach.

Pliki z końcówką \`-pl\` są po polsku, z \`-en\` po angielsku. Bez końcówki: grafika nie ma tekstu do tłumaczenia.

# Profile
`;
for (const p of profiles) {
  md += `\n## ${p.name}\n\n${p.files.map(([f, what, where]) => `- **${what}**: \`2-profile/${f.replace('{lang}', '(pl|en)')}\`. ${where}.`).join('\n')}\n\n${p.note}\n`;
  for (const k of ['bio', 'about']) {
    if (!p[k]) continue;
    for (const [l, name] of L) {
      check(`${p.id} ${k} ${l}`, p[k][l], p[k].max);
      md += `\n${p[k].label}, ${name.toLowerCase()} (${p[k][l].length} z ${p[k].max} znaków):\n\n${quote(p[k][l])}\n`;
    }
  }
}
md += '\n# Posty\n\nW kolejności, w jakiej warto je publikować. Tekst alternatywny wklej w polu opisu zdjęcia dla osób niewidomych.\n';
for (const [id, c] of Object.entries(captions)) {
  md += `\n## ${id}\n`;
  for (const [l, name] of L) {
    const x = c.x?.[l] ?? c[l];
    if (xLen(x) > 280) errors.push(`x ${id} ${l}: ${xLen(x)} of 280 characters`);
    md += `\n${name}:\n\n${quote(c[l])}\n${c.x ? `\nWersja na X:\n\n${quote(x)}\n` : ''}\nTekst alternatywny: ${c.alt[l]}\n`;
  }
}
md += '\n# Reklamy\n\nUruchom je dopiero po pierwszym wydaniu, bo teraz na GitHubie nie ma jeszcze paczki do pobrania.\n\n| Format | Gdzie |\n|---|---|\n| 1200 × 628 | LinkedIn, X, Facebook (poziom) |\n| 1200 × 1200 | LinkedIn, X, Facebook, Instagram, Reddit |\n| 1440 × 1800 | Facebook i Instagram (aktualności), Reddit |\n| 1440 × 2560 | Relacje i Reels |\n| 1920 × 1080 | Reddit (poziom) |\n';
for (const [id, a] of Object.entries(adTexts)) md += `\n## ${id}\n\n${adAudience[id]}\n${L.map(([l, name]) => `\n${name}. Nagłówek: **${a[l][0]}** Tekst: ${a[l][1]}\n`).join('')}`;
mkdirSync(OUT, { recursive: true });
writeFileSync(join(OUT, 'CZYTAJ-TO.md'), md);
if (errors.length) { console.log(`TOO LONG:\n${errors.join('\n')}`); process.exitCode = 1; } else console.log('texts fit their limits');
