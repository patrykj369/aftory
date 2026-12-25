// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { ReleaseNotes } from '../api/system';
import { I18nProvider } from '../i18n/I18nProvider';
import { About } from '../pages/About';
import { UpdateNotice } from './UpdateNotice';

afterEach(cleanup);

const notes = (over: Partial<ReleaseNotes> = {}): ReleaseNotes => ({
  version: '0.2.0',
  revision: 'abc1234',
  installed: [
    { version: '0.2.0', revision: 'abc1234', installedAt: '2026-12-12T10:00:00Z' },
    { version: '0.1.0', revision: 'def5678', installedAt: '2026-12-01T10:00:00Z' },
  ],
  releases: [
    { version: '0.2.0', date: '2026-12-12', language: 'en', items: ['Groups from your identity provider.', '<b>not html</b>'], current: true },
    { version: '0.1.0', date: '2026-12-01', language: 'en', items: ['First release.'], current: false },
  ],
  seenVersion: '0.1.0',
  notice: true,
  ...over,
});

const ui = (node: React.ReactNode) => render(<I18nProvider initialLocale="en">{node}</I18nProvider>);

describe('UpdateNotice', () => {
  it('shows the new version when the server asks for it, and dismisses it for good', async () => {
    const markReleaseNotesSeen = vi.fn(() => Promise.resolve(undefined));
    const fetchReleaseNotes = vi.fn(() => Promise.resolve(notes()));
    ui(<UpdateNotice client={{ fetchReleaseNotes, markReleaseNotesSeen }} />);

    expect(await screen.findByText('Aftory was updated to 0.2.0')).toBeTruthy();
    expect(screen.getByRole('link', { name: "See what's new" }).getAttribute('href')).toBe('/about');
    expect(fetchReleaseNotes).toHaveBeenCalledWith('en', expect.anything());

    fireEvent.click(screen.getByRole('button', { name: 'Dismiss' }));
    await vi.waitFor(() => expect(screen.queryByText('Aftory was updated to 0.2.0')).toBeNull());
    expect(markReleaseNotesSeen).toHaveBeenCalledOnce();
  });

  it('stays hidden without a notice and when the notes cannot be loaded', async () => {
    const quiet = vi.fn(() => Promise.resolve(notes({ notice: false })));
    const broken = vi.fn(() => Promise.reject(new Error('down')));
    ui(
      <>
        <UpdateNotice client={{ fetchReleaseNotes: quiet, markReleaseNotesSeen: vi.fn() }} />
        <UpdateNotice client={{ fetchReleaseNotes: broken, markReleaseNotesSeen: vi.fn() }} />
      </>,
    );

    await vi.waitFor(() => expect(quiet).toHaveBeenCalled());
    expect(screen.queryByRole('complementary')).toBeNull();
  });
});

describe('About', () => {
  it('lists the running version, the upgrade history and the notes as plain text', async () => {
    ui(<About client={{ fetchReleaseNotes: () => Promise.resolve(notes()) }} />);

    expect(await screen.findByText('Groups from your identity provider.')).toBeTruthy();
    expect(screen.getByText('<b>not html</b>')).toBeTruthy();
    expect(screen.getByRole('heading', { name: /0\.2\.0.*running/ })).toBeTruthy();
    expect(screen.getAllByText('0.1.0').length).toBeGreaterThan(0);
    expect(screen.getAllByText('abc1234').length).toBeGreaterThan(0);
  });

  it('names work that is not in a release yet', async () => {
    ui(
      <About
        client={{
          fetchReleaseNotes: () =>
            Promise.resolve(notes({ releases: [{ version: null, date: null, language: 'en', items: ['Coming.'], current: false }] })),
        }}
      />,
    );

    expect(await screen.findByRole('heading', { name: 'In development' })).toBeTruthy();
  });
});
