// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { describe, expect, it } from 'vitest';
import { locales, messages } from './messages';

describe('messages', () => {
  it('has the same non-empty keys in every locale', () => {
    const reference = Object.keys(messages.en).sort();
    for (const locale of locales) {
      expect(Object.keys(messages[locale]).sort()).toEqual(reference);
      for (const value of Object.values(messages[locale])) expect(value.trim()).not.toBe('');
    }
  });
});
