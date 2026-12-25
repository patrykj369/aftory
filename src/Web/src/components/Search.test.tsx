// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { Membership } from '../api/identity';
import type { SearchResult } from '../api/search';
import { I18nProvider } from '../i18n/I18nProvider';
import { Search } from './Search';

afterEach(cleanup);
beforeEach(() => window.history.replaceState(null, '', '/'));

const tenant = (roles: string[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles }) as Membership;

const result: SearchResult = {
  query: 'north',
  groups: [
    { kind: 'installation', total: 9, items: [{ id: 'i1', title: 'north-prod', context: ['Hospital North', 'Lab App'] }] },
    { kind: 'customer', total: 1, items: [{ id: 'c1', title: 'Hospital North', context: ['cust-north'] }] },
  ],
};

const show = (find = vi.fn().mockResolvedValue(result), roles = ['viewer'], locale: 'en' | 'pl' = 'en') => {
  render(
    <I18nProvider initialLocale={locale}>
      <Search tenant={tenant(roles)} find={find} delayMs={0} />
    </I18nProvider>,
  );
  return find;
};

const type = (value: string) => fireEvent.change(screen.getByRole('combobox'), { target: { value } });

describe('Search', () => {
  it('opens with a shortcut and offers the most important lists before anything is typed', () => {
    const find = show();
    expect(screen.queryByRole('dialog')).toBeNull();
    fireEvent.keyDown(window, { key: 'k', ctrlKey: true });
    const dialog = screen.getByRole('dialog', { name: 'Search Aftory' });
    expect(document.activeElement).toBe(screen.getByRole('combobox'));
    expect(within(dialog).getByRole('option', { name: 'Installations overdue for an update' }).getAttribute('href')).toBe('/installations?update=overdue');
    type('n');
    expect(find).not.toHaveBeenCalled();
    fireEvent.keyDown(screen.getByRole('combobox'), { key: 'Escape' });
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Search' }));
  });

  it('finds records with where they belong, and the arrows and Enter open one', async () => {
    const find = show();
    fireEvent.click(screen.getByRole('button', { name: 'Search' }));
    type('north');
    const first = await screen.findByRole('option', { name: /north-prod/ });
    expect(find).toHaveBeenCalledWith('t1', 'north', expect.anything());
    expect(first.textContent).toContain('Hospital North · Lab App');
    expect(first.getAttribute('aria-selected')).toBe('true');
    // The rest of a kind is one click away, in its list.
    expect(screen.getByRole('option', { name: '8 more' }).getAttribute('href')).toBe('/installations?q=north');
    fireEvent.keyDown(screen.getByRole('combobox'), { key: 'ArrowDown' });
    fireEvent.keyDown(screen.getByRole('combobox'), { key: 'ArrowDown' });
    fireEvent.keyDown(screen.getByRole('combobox'), { key: 'Enter' });
    expect(window.location.pathname).toBe('/customers/c1');
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('leads to screens too, only those the role may open, with or without Polish letters', async () => {
    const find = vi.fn().mockResolvedValue({ query: '', groups: [] });
    show(find, ['administrator'], 'pl');
    fireEvent.click(screen.getByRole('button', { name: 'Szukaj' }));
    type('zgloszenia');
    expect(screen.getByRole('option', { name: /Zgłoszenia/ }).getAttribute('href')).toBe('/vulnerability-reports');
    cleanup();
    show(find, ['viewer'], 'pl');
    fireEvent.click(screen.getByRole('button', { name: 'Szukaj' }));
    type('zgloszenia');
    expect(await screen.findByText('Nic nie znaleziono dla „zgloszenia”.')).toBeTruthy();
  });

  it('says so when the search fails and does not open an older answer', async () => {
    const find = vi.fn().mockResolvedValueOnce(result).mockRejectedValue(new Error('down'));
    show(find);
    fireEvent.click(screen.getByRole('button', { name: 'Search' }));
    type('north');
    await screen.findByRole('option', { name: /north-prod/ });
    type('northern');
    fireEvent.keyDown(screen.getByRole('combobox'), { key: 'Enter' });
    expect(window.location.pathname).toBe('/');
    await waitFor(() => expect(screen.getByText('The search did not work. Try again.')).toBeTruthy());
  });
});
