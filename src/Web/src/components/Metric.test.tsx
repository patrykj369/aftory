// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { I18nProvider } from '../i18n/I18nProvider';
import { MetricStrip } from './Metric';

afterEach(cleanup);

describe('MetricStrip', () => {
  it('shows each count with its denominator, quiets zero and states when it was computed', () => {
    const { container } = render(
      <I18nProvider initialLocale="en">
        <MetricStrip
          label="Fleet"
          asOf="2026-12-17T10:00:00Z"
          items={[
            { key: 'overdue', label: 'Overdue', value: 2, of: 5, href: '/fleet?update=overdue', attention: 'affected' },
            { key: 'eol', label: 'End of life', value: 0, of: 5, attention: 'affected' },
          ]}
        />
      </I18nProvider>,
    );
    const overdue = screen.getByText('Overdue').closest('.metric');
    expect(overdue?.textContent).toBe('Overdue2of 5');
    expect(overdue?.classList.contains('metric--affected')).toBe(true);
    expect(screen.getByRole('link', { name: '2' }).getAttribute('href')).toBe('/fleet?update=overdue');
    expect(screen.getByText('End of life').closest('.metric')?.classList.contains('metric--zero')).toBe(true);
    expect(container.querySelector('time')?.getAttribute('dateTime')).toBe('2026-12-17T10:00:00Z');
    expect(container.textContent).not.toMatch(/%/);
  });
});
