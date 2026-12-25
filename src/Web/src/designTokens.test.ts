// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// PSCP-070: the token pairs the interface actually uses meet WCAG 2.2 AA (4.5:1 for text, 3:1 for borders of
// controls and states), measured from the CSS custom properties themselves, so a token change cannot drift silently.
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { beforeEach, describe, expect, it } from 'vitest';

// Read from disk: the test runner does not process stylesheets. Tests run from src/Web.
const css = readFileSync(join(process.cwd(), 'src', 'styles.css'), 'utf8');

const root = /:root\s*{([^}]*)}/.exec(css)?.[1] ?? '';
let theme: 'light' | 'dark' = 'dark';
const token = (name: string): string => {
  const m = new RegExp(`--${name}:\\s*(?:light-dark\\((#[0-9a-f]{6}),\\s*(#[0-9a-f]{6})\\)|(#[0-9a-f]{6}))`, 'i').exec(root);
  const value = m?.[3] ?? m?.[theme === 'light' ? 1 : 2];
  if (!value) throw new Error(`no token --${name}`);
  return value;
};

const channel = (hex: string, at: number) => {
  const c = parseInt(hex.slice(at, at + 2), 16) / 255;
  return c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
};
const luminance = (hex: string) => 0.2126 * channel(hex, 1) + 0.7152 * channel(hex, 3) + 0.0722 * channel(hex, 5);
const contrast = (a: string, b: string) => {
  const [x, y] = [luminance(a), luminance(b)];
  return (Math.max(x, y) + 0.05) / (Math.min(x, y) + 0.05);
};

// surface-2 is the table header and row-hover the hovered row (PSCP-071): text sits on them too.
const backgrounds = ['bg', 'bg-deep', 'surface', 'elevated', 'surface-2', 'row-hover'];

describe.each(['light', 'dark'] as const)('design tokens, %s theme (WCAG 2.2 AA)', (shown) => {
  beforeEach(() => {
    theme = shown;
  });

  it.each(['text', 'muted', 'accent', 'verified', 'review-text', 'critical-text'])('text colour %s is readable on every surface', (fg) => {
    for (const bg of backgrounds) expect(contrast(token(fg), token(bg)), `${fg} on ${bg}`).toBeGreaterThanOrEqual(4.5);
  });

  it('keeps the words on filled controls and on the affected state readable', () => {
    expect(contrast(token('on-accent'), token('accent-fill'))).toBeGreaterThanOrEqual(4.5);
    // The hovered button too: the pointer is on it exactly when somebody reads it.
    expect(contrast(token('on-accent'), token('accent-fill-hi'))).toBeGreaterThanOrEqual(4.5);
    expect(contrast(token('on-critical'), token('critical'))).toBeGreaterThanOrEqual(4.5);
  });

  it('keeps the outlines of review and unknown states and of the focus ring visible (3:1)', () => {
    for (const bg of ['bg', 'surface']) {
      expect(contrast(token('accent'), token(bg))).toBeGreaterThanOrEqual(3);
      expect(contrast(token('review'), token(bg))).toBeGreaterThanOrEqual(3);
      expect(contrast(token('unknown'), token(bg))).toBeGreaterThanOrEqual(3);
      expect(contrast(token('critical'), token(bg))).toBeGreaterThanOrEqual(3);
    }
  });
});

describe('states and motion', () => {
  it('gives every state tone its own icon, so no state is told by colour alone', () => {
    for (const tone of ['verified', 'affected', 'review', 'unknown', 'info']) {
      expect(css).toMatch(new RegExp(`\\.tag--${tone}::before`));
    }
    const icons = [...css.matchAll(/--tag-icon:\s*(url\([^)]*\))/g)].map((m) => m[1]);
    expect(new Set(icons).size).toBe(icons.length);
  });

  it('switches off transitions and animations for people who prefer reduced motion', () => {
    expect(css).toMatch(/@media \(prefers-reduced-motion: reduce\)\s*{\s*\*\s*{\s*transition: none !important;\s*animation: none !important;/);
  });

  it('never hides the keyboard focus ring, except on the skip-link target that only receives focus from a script', () => {
    expect(/:focus-visible\s*{[^}]*outline:\s*2px solid var\(--accent\)/.test(css)).toBe(true);
    const hidden = [...css.matchAll(/([^{}]+){[^}]*outline:\s*(?:none|0)\s*;/g)].map((m) => (m[1] ?? '').trim());
    expect(hidden).toEqual(['.main:focus']);
  });
});
