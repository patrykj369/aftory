#!/usr/bin/env node
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Social card templates with Afi (PSCP-074, docs/65). Writes assets/social/<card>-<lang>.svg and, when Playwright
// with Chromium is installed (optional, not a project dependency), the matching 1080 x 1080 PNG with Inter embedded.
//
//   node scripts/social-cards.mjs           SVG (and PNG if Playwright is available)
//   node scripts/social-cards.mjs --svg     SVG only
//
// Nothing is published: the files are for a person to post by hand. No network.
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
const afi = JSON.parse(readFileSync(join(root, 'assets/mascot/afi.json'), 'utf8'));
const out = join(root, 'assets/social');

const C = { bg: '#0B1220', surface: '#14243D', line: '#22355A', text: '#F2F6FC', muted: '#A9B8D0', afi: '#80B5FF', ink: '#0B1220' };
const SIZE = 1080;

/**
 * The cards. Copy is plain and states one thing each (docs/12, no slogans). Lines are broken by hand so the SVG needs
 * no layout engine. `example` marks numbers that are illustrative.
 */
export const cards = [
  {
    id: 'closed-ticket',
    face: 'sus',
    copy: {
      pl: {
        title: ['Zamknięty ticket nie mówi,', 'jaka wersja działa', 'u klienta.'],
        body: ['Aftory sprawdza to z dowodów', 'z uruchomionych instalacji,', 'a nie ze statusu zadania.'],
      },
      en: {
        title: ['A closed ticket doesn’t tell', 'you which version runs', 'at the customer.'],
        body: ['Aftory checks it against evidence', 'from running installations,', 'not the task status.'],
      },
    },
  },
  {
    id: 'unknown',
    face: 'focus',
    copy: {
      pl: {
        title: ['Gdy nie ma dowodu,', 'Aftory pisze „nieznany”,', 'a nie „bezpieczny”.'],
        body: ['Brak danych to luka do uzupełnienia,', 'a nie dobra wiadomość.'],
      },
      en: {
        title: ['With no evidence,', 'Aftory says unknown,', 'not safe.'],
        body: ['Missing data is a gap to close,', 'not good news.'],
      },
    },
  },
  {
    id: 'verified',
    face: 'happy',
    example: true,
    copy: {
      pl: {
        title: ['Poprawka 1.4.2 działa', 'na 4 z 4 instalacji.'],
        body: ['Każda potwierdzona dowodem', 'z działającego systemu,', 'z godziną pomiaru.'],
      },
      en: {
        title: ['Fix 1.4.2 runs on', '4 of 4 installations.'],
        body: ['Each one confirmed by evidence', 'from the running system,', 'with the time it was measured.'],
      },
    },
  },
];

const exampleNote = { pl: 'Dane przykładowe', en: 'Example data' };

const esc = (s) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');

function afiGroup(face, x, y, size) {
  const shapes = afi.faces[face]
    .map(([tag, attrs]) => `<${tag}${Object.entries(attrs).map(([k, v]) => ` ${k}="${v === 'ink' ? C.ink : v}"`).join('')}/>`)
    .join('');
  const s = size / 160;
  return `<g transform="translate(${x} ${y}) scale(${s})"><path d="${afi.body}" fill="${C.afi}"/><g fill="${C.ink}">${shapes}</g></g>`;
}

// The wordmark with Afi peeking over the "o" (brand rule, docs/10), like web/site Wordmark: Afi 0.86 em wide, shown
// down to the top of the "o" (x-height). The "o" centre is measured once for Inter 700 at 40 px (aft = 47.4 px, o = 22.5 px).
function wordmark(x, y) {
  const em = 40;
  const size = 0.86 * em;
  const cx = x + 47.4 + 22.5 / 2;
  const clipBottom = y - 0.55 * em;
  const top = clipBottom - 0.66 * em + 0.02 * size;
  return `<clipPath id="peek"><rect x="${cx - size}" y="${top - size}" width="${2 * size}" height="${clipBottom - top + size}"/></clipPath>
<g clip-path="url(#peek)">${afiGroup('idle', cx - size / 2, top, size)}</g>
<text x="${x}" y="${y}" font-family="Inter, sans-serif" font-size="${em}" font-weight="700" letter-spacing="-1.6" fill="${C.text}">aftory</text>`;
}

export function cardSvg(card, lang, fontCss = '') {
  const { title, body } = card.copy[lang];
  const titleSize = 66;
  const titleLead = 78;
  const bodySize = 34;
  const bodyLead = 46;
  const left = 88;
  let y = 176;
  const titleText = title.map((l, i) => `<tspan x="${left}" y="${y + i * titleLead}">${esc(l)}</tspan>`).join('');
  y += (title.length - 1) * titleLead + 72;
  const bodyText = body.map((l, i) => `<tspan x="${left}" y="${y + i * bodyLead}">${esc(l)}</tspan>`).join('');
  const lang2 = lang === 'pl' ? 'pl' : 'en';
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${SIZE} ${SIZE}" width="${SIZE}" height="${SIZE}" lang="${lang2}" role="img" aria-label="${esc([...title, ...body].join(' '))}">
${fontCss ? `<style>${fontCss}</style>\n` : ''}<rect width="${SIZE}" height="${SIZE}" fill="${C.bg}"/>
<rect x="40" y="40" width="${SIZE - 80}" height="${SIZE - 80}" rx="36" fill="${C.surface}" stroke="${C.line}" stroke-width="2"/>
<text font-family="Inter, sans-serif" font-size="${titleSize}" font-weight="700" letter-spacing="-2" fill="${C.text}">${titleText}</text>
<text font-family="Inter, sans-serif" font-size="${bodySize}" font-weight="400" fill="${C.muted}">${bodyText}</text>
<clipPath id="card"><rect x="40" y="40" width="${SIZE - 80}" height="${SIZE - 80}" rx="36"/></clipPath>
<g clip-path="url(#card)">${afiGroup(card.face, 560, 700, 460)}</g>
${wordmark(left, 960)}
${card.example ? `<text x="${left + 150}" y="958" font-family="Inter, sans-serif" font-size="22" fill="${C.muted}">· ${exampleNote[lang]}</text>\n` : ''}</svg>
`;
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  mkdirSync(out, { recursive: true });
  const files = [];
  for (const card of cards) {
    for (const lang of ['pl', 'en']) {
      const name = `${card.id}-${lang}`;
      writeFileSync(join(out, `${name}.svg`), cardSvg(card, lang));
      files.push(name);
    }
  }
  console.log(`wrote ${files.length} SVG cards to assets/social/`);
  if (process.argv.includes('--svg')) process.exit(0);

  // PNG: Inter from the site's own copy (OFL), embedded so the picture does not depend on installed fonts.
  let chromium;
  try {
    chromium = createRequire(import.meta.url)('playwright').chromium;
  } catch {
    console.log('Playwright not found: PNG skipped (SVG cards need Inter installed to look right).');
    process.exit(0);
  }
  const fontDir = join(root, 'web/site/node_modules/@fontsource-variable/inter/files');
  const face = (file, range) =>
    existsSync(join(fontDir, file))
      ? `@font-face{font-family:Inter;font-weight:100 900;src:url(data:font/woff2;base64,${readFileSync(join(fontDir, file)).toString('base64')}) format('woff2');unicode-range:${range}}`
      : '';
  const fontCss =
    face('inter-latin-wght-normal.woff2', 'U+0000-00FF,U+2018-201F,U+2026') + face('inter-latin-ext-wght-normal.woff2', 'U+0100-024F,U+1E00-1EFF,U+20A0-20CF');
  if (!fontCss) console.log('Inter not found in web/site/node_modules (run npm ci there): PNG uses a fallback font.');
  const browser = await chromium.launch();
  const page = await browser.newPage({ viewport: { width: SIZE, height: SIZE }, deviceScaleFactor: 1 });
  for (const card of cards) {
    for (const lang of ['pl', 'en']) {
      await page.setContent(`<!doctype html><html><body style="margin:0">${cardSvg(card, lang, fontCss)}</body></html>`);
      await page.evaluate(() => document.fonts.ready);
      await page.screenshot({ path: join(out, `${card.id}-${lang}.png`), clip: { x: 0, y: 0, width: SIZE, height: SIZE } });
    }
  }
  await browser.close();
  console.log(`wrote ${files.length} PNG cards to assets/social/`);
}
