// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { describe, expect, it } from 'vitest';
import { customerView } from './customerView';
import { environment } from './environment';
import { knownIssues } from './knownIssues';
import { locales, messages } from './messages';
import { strategies } from './strategies';
import { upgrades } from './upgrades';

describe('messages', () => {
  it('has the same non-empty keys in every locale', () => {
    const reference = Object.keys(messages.en).sort();
    for (const locale of locales) {
      expect(Object.keys(messages[locale]).sort()).toEqual(reference);
      for (const value of Object.values(messages[locale])) expect(value.trim()).not.toBe('');
    }
  });

  // The files of single areas are spread into one object, where a repeated key silently takes the place of the first one.
  it('has every key in one file only', () => {
    const parts = [customerView, environment, knownIssues, upgrades, strategies];
    const keys = parts.flatMap((p) => Object.keys(p.en));
    expect(keys.filter((k, n) => keys.indexOf(k) !== n)).toEqual([]);
    for (const p of parts) expect(messages.en).toMatchObject(p.en);
  });
});
