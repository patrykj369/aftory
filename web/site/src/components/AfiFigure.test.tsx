// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// PSCP-074: the site draws Afi from the same source as the exported SVG files (assets/mascot/afi.json).
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
// @ts-expect-error plain Node script without types
import { svg } from '../../../../scripts/afi.mjs';
import { AFI_BODY, AfiFaces, FACES, FaceShapes } from './AfiFigure';

const inner = (markup: string) => /<g fill="[^"]+">(.*)<\/g><\/svg>/s.exec(markup)?.[1] ?? '';
// React closes empty elements with an end tag and the exporter self-closes them; colours compare case-blind.
const norm = (markup: string) => markup.replace(/><\/(rect|path|ellipse|circle)>/g, '/>').toLowerCase();

describe('Afi from the shared source', () => {
  it('has the eight official faces', () => {
    expect(FACES).toEqual(['idle', 'happy', 'wink', 'focus', 'shock', 'sad', 'sleep', 'sus']);
  });

  it.each(['idle', 'happy', 'wink', 'focus', 'shock', 'sad', 'sleep', 'sus'] as const)('draws the %s face exactly like the exported file', (face) => {
    const exported = (svg as (f: string, p: string) => string)(face, 'cobalt');
    expect(norm(renderToStaticMarkup(<FaceShapes face={face} />))).toBe(norm(inner(exported)));
    expect(exported).toContain(AFI_BODY);
  });

  it('gives every face its own layer, so only the picked one shows', () => {
    const html = renderToStaticMarkup(
      <svg>
        <AfiFaces />
      </svg>,
    );
    for (const f of FACES) expect(html).toContain(`afig__face afig__face--${f}`);
  });

  it('has a style that shows each face: without it Afi has none', () => {
    const css = readFileSync(fileURLToPath(new URL('../styles.css', import.meta.url)), 'utf8');
    for (const f of FACES) expect(css).toContain(`[data-face='${f}'] .afig__face--${f}`);
  });
});
