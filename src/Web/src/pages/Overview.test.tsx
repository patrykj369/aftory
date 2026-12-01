// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { I18nProvider } from '../i18n/I18nProvider';
import { Overview } from './Overview';

afterEach(cleanup);

const renderOverview = (loadInfo: Parameters<typeof Overview>[0]['loadInfo'], locale: 'en' | 'pl' = 'en') =>
  render(
    <I18nProvider initialLocale={locale}>
      <Overview loadInfo={loadInfo} />
    </I18nProvider>,
  );

describe('Overview', () => {
  it('shows a textual connected status and the API version', async () => {
    renderOverview(() => Promise.resolve({ product: 'Aftory', version: '0.1.0', apiVersion: 'v1' }));

    expect(await screen.findByText('Connected')).toBeTruthy();
    expect(screen.getByText('0.1.0 · v1')).toBeTruthy();
  });

  it('shows unavailable as text with a retry that calls the API again', async () => {
    const load = vi.fn(() => Promise.reject(new Error('down')));
    renderOverview(load);

    expect(await screen.findByText('Unavailable')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Check again' }));
    expect(await screen.findByText('Unavailable')).toBeTruthy();
    expect(load).toHaveBeenCalledTimes(2);
  });

  it('says that an empty view is not the same as no impact', () => {
    renderOverview(() => new Promise(() => undefined));
    expect(screen.getByText(/not that nothing is affected/)).toBeTruthy();
    expect(screen.getByText('Checking…')).toBeTruthy();
  });

  it('renders in Polish', async () => {
    renderOverview(() => Promise.resolve({ product: 'Aftory', version: '0.1.0', apiVersion: 'v1' }), 'pl');
    expect(await screen.findByText('Połączono')).toBeTruthy();
    expect(screen.getByRole('heading', { level: 1, name: 'Przegląd' })).toBeTruthy();
  });
});
