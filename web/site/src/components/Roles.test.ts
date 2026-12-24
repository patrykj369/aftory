// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { describe, expect, it } from 'vitest';
import { copy } from '../i18n';
import { LIGHTS, VIEWS, arrange } from './Roles';

describe('the four roles look at the same nine installations', () => {
  it('shows every installation once, whoever asks', () => {
    for (const view of VIEWS) expect(view.flat().sort((a, b) => a - b)).toEqual(LIGHTS.map((_, i) => i));
  });

  it('counts the same states as the list of all installations', () => {
    for (const t of Object.values(copy)) for (const [state, n] of t.fleet.counts) expect(LIGHTS.filter((l) => l[2] === state)).toHaveLength(n);
  });

  it('has a name and a note for every group in every language', () => {
    for (const t of Object.values(copy)) {
      expect(t.roles.cards).toHaveLength(VIEWS.length);
      t.roles.cards.forEach((c, v) => { expect(c.groups).toHaveLength(VIEWS[v]!.length); c.groups.flat().forEach((s) => expect(s).not.toBe('')); });
    }
  });

  it('gives every light a place of its own inside the board', () => {
    const size = { cols: 4, line: 110, head: 50, height: 730 };
    for (const view of VIEWS) {
      const { at, groups } = arrange(view, size), spots = Object.values(at);
      expect(new Set(spots.map(({ x, y }) => `${x} ${y}`)).size).toBe(LIGHTS.length);
      for (const { x, y } of spots) { expect(x).toBeGreaterThanOrEqual(0); expect(x).toBeLessThan(1); expect(y).toBeGreaterThanOrEqual(0); expect(y + size.line).toBeLessThanOrEqual(size.height); }
      expect(groups).toHaveLength(view.length);
    }
  });
});
