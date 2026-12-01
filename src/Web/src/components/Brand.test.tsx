// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { Wordmark } from './Brand';

afterEach(cleanup);

describe('Wordmark', () => {
  it('reads as "aftory" and draws the canonical Afi body', () => {
    const { container } = render(<Wordmark blink={false} />);
    expect(screen.getByRole('img', { name: 'aftory' })).toBeTruthy();
    const body = container.querySelector('.afig path')?.getAttribute('d') ?? '';
    expect(body.startsWith('M80 27')).toBe(true);
  });
});
