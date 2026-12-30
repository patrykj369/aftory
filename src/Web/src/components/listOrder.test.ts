// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { describe, expect, it } from 'vitest';
import { holds } from './listOrder';

describe('a list filter', () => {
  it('finds a name whatever its case and Polish marks', () => {
    expect(holds('swierk', 'Szpital Świerk')).toBe(true);
    expect(holds('ŁĄCZNIK', null, 'Zolty lacznik')).toBe(true);
    expect(holds('sosna', 'Szpital Świerk', undefined)).toBe(false);
  });
});
