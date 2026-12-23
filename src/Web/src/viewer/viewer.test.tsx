// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import example from '../../../../contracts/fixtures/customer-view/snapshot.v1.json';
import type { SnapshotDocument } from '../api/customerView';
import { I18nCore, type Locale } from '../i18n/core';
import { customerView } from '../i18n/customerView';
import { openSnapshot, SealError } from './seal';
import { FilePage, PortalPage } from './Viewer';

const document = example.document as SnapshotDocument;
const slot = (c: string) => c.repeat(32);
const key = (c: string) => c.repeat(43);
const hash = (c: string) => `#${slot(c)}.${key(c)}`;

// Decryption itself is tested in seal.test.ts; here every key opens the example.
vi.mock('./seal', async (original) => {
  const real = await original<typeof import('./seal')>();
  return { ...real, openSnapshot: vi.fn(real.openSnapshot) };
});

beforeEach(() => {
  window.sessionStorage.clear();
  window.history.replaceState(null, '', '/');
  vi.setSystemTime(new Date('2026-12-23T11:00:00Z'));
  vi.mocked(openSnapshot).mockClear();
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

const inPage = (page: React.ReactNode, locale: Locale = 'en') =>
  render(
    <I18nCore catalog={customerView} initialLocale={locale}>
      {page}
    </I18nCore>,
  );

const portal = (answer: () => Promise<Response> = () => Promise.resolve(new Response('sealed')), locale: Locale = 'en') => {
  const fetchMock = vi.fn(answer);
  vi.stubGlobal('fetch', fetchMock);
  inPage(<PortalPage />, locale);
  return fetchMock;
};

describe('the page on the portal', () => {
  beforeEach(() => {
    vi.mocked(openSnapshot).mockResolvedValue(document);
  });

  it('takes the key out of the address, sends only the slot, and shows the view', async () => {
    window.location.hash = hash('a');
    const fetchMock = portal();
    expect(await screen.findByRole('heading', { name: document.view.customer })).toBeTruthy();
    expect(window.location.href).not.toContain(slot('a'));
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(JSON.stringify(fetchMock.mock.calls)).toContain(`snapshots/${slot('a')}`);
    expect(JSON.stringify(fetchMock.mock.calls)).not.toContain(key('a'));
    expect(openSnapshot).toHaveBeenCalledWith(key('a'), 'sealed');

    const notices = within(screen.getByRole('region', { name: /Security notices/ }));
    expect(notices.getAllByText(/^Affected/).length).toBeGreaterThan(0);
    expect(notices.getAllByText(/^Not confirmed/).length).toBeGreaterThan(0);
    expect(notices.getByRole('link', { name: 'Open advisory LAB-SA-2026-0001', hidden: true }).getAttribute('href')).toBe(document.view.advisories[0]?.url);
    const table = within(screen.getByRole('table', { name: 'Installations' }));
    expect(table.getByText('Confirmed on 2 of 3 machines')).toBeTruthy();
    expect(table.getByText('No information')).toBeTruthy();
    expect(screen.queryByText(/days old/)).toBeNull();
  });

  it('saves a file from the snapshot and names one that was left out', async () => {
    const saved: Blob[] = [];
    vi.stubGlobal('URL', Object.assign(URL, { createObjectURL: (b: Blob) => (saved.push(b), 'blob:x'), revokeObjectURL: vi.fn() }));
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
    window.location.hash = hash('a');
    portal();
    fireEvent.click(await screen.findByRole('button', { name: 'OpenVEX, Lab App 1.4.0' }));
    expect(click).toHaveBeenCalledOnce();
    expect(saved[0]?.size).toBe('{"statements":[]}'.length);
    expect(screen.getByText(/Too large to include, ask Lab Org/)).toBeTruthy();
    click.mockRestore();
  });

  it('shows the notice in the reader’s language, as text', async () => {
    window.location.hash = hash('a');
    portal(undefined, 'pl');
    expect(await screen.findByText('Zaktualizuj Lab App')).toBeTruthy();
    expect(screen.getByText('Dzień dobry <b>Nordwind</b>')).toBeTruthy();
  });

  it('works again after a reload and follows another link in the same tab', async () => {
    window.sessionStorage.setItem('aftory.customerView', hash('a'));
    const fetchMock = portal();
    await screen.findByRole('heading', { name: document.view.customer });
    act(() => {
      window.location.hash = hash('b');
      window.dispatchEvent(new HashChangeEvent('hashchange'));
    });
    await waitFor(() => expect(JSON.stringify(fetchMock.mock.lastCall)).toContain(slot('b')));
  });

  it('says when newer data stopped coming', async () => {
    vi.setSystemTime(new Date('2026-12-27T11:00:00Z'));
    window.location.hash = hash('a');
    portal();
    expect(await screen.findByText('This data is 4 days old. Lab Org has not sent newer data.')).toBeTruthy();
  });

  it.each([
    [404, /does not work/],
    [410, /has expired or was withdrawn/],
    [429, /Too many requests/],
    [500, /could not be loaded/],
  ])('explains a refusal with status %i', async (status, text) => {
    window.location.hash = hash('a');
    portal(() => Promise.resolve(new Response(null, { status })));
    expect((await screen.findByRole('alert')).textContent).toMatch(text);
  });

  it.each([
    ['wrong_key', /cannot be opened/],
    ['outdated', /too old for the data/],
    ['browser', /cannot decrypt/],
  ] as const)('explains a snapshot that does not open: %s', async (problem, text) => {
    vi.mocked(openSnapshot).mockRejectedValue(new SealError(problem));
    window.location.hash = hash('a');
    portal();
    expect((await screen.findByRole('alert')).textContent).toMatch(text);
  });

  it.each(['', '#aft', `#${slot('a')}`])('asks nothing of the portal without a whole link: "%s"', (value) => {
    window.location.hash = value;
    const fetchMock = portal();
    expect(screen.getByRole('alert').textContent).toMatch(/does not work/);
    expect(fetchMock).not.toHaveBeenCalled();
  });
});

describe('the page as a file', () => {
  it('opens with the code, sends nothing and says that it does not update itself', async () => {
    const fetchMock = vi.fn();
    vi.stubGlobal('fetch', fetchMock);
    vi.mocked(openSnapshot).mockRejectedValueOnce(new SealError('wrong_key')).mockResolvedValueOnce(document);
    inPage(<FilePage sealed="sealed" />);
    const field = screen.getByLabelText('Code');
    fireEvent.change(field, { target: { value: 'typo' } });
    fireEvent.click(screen.getByRole('button', { name: 'Open' }));
    expect((await screen.findByRole('alert')).textContent).toMatch(/does not fit/);
    fireEvent.change(field, { target: { value: 'test test test test test test' } });
    fireEvent.click(screen.getByRole('button', { name: 'Open' }));
    expect(await screen.findByText(/does not update itself/)).toBeTruthy();
    expect(openSnapshot).toHaveBeenLastCalledWith(example.code, 'sealed');
    expect(fetchMock).not.toHaveBeenCalled();
  });
});

it('the page brings every string it shows', () => {
  // t() falls back to the key, so a string missing from the page's own set would show as cview.something.
  const used = import.meta.glob(['./*.tsx', '../components/{CustomerViewContent,Gate,Brand}.tsx', '!./*.test.tsx'], {
    query: '?raw',
    import: 'default',
    eager: true,
  });
  const keys = Object.values(used).flatMap((source) =>
    [...(source as string).matchAll(/'((?:cview|environment|topbar|session)\.[\w.]+)'/g)].map((m) => m[1] ?? ''),
  );
  expect(keys.length).toBeGreaterThan(30);
  for (const k of keys) expect(Object.keys(customerView.en)).toContain(k);
});
