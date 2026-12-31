// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { readdirSync, readFileSync } from 'node:fs';
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import type { ReactNode } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { roles as allRoles, type Role } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { locales, messages } from '../i18n/messages';
import { Guide as GuidePage } from '../pages/Guide';
import { Link, navigate, usePath } from '../router';
import { GuidePanel, GuideToggle, GuideWelcome } from './GuidePanel';
import { GuideProvider } from './GuideProvider';
import { isWholeOrganisation, menu, settings } from '../navigation';
import { guides, guidesFor, isAt, needsRecord, pieces } from './guides';

const source = (folder: string) =>
  readdirSync(`src/${folder}`)
    .filter((f) => f.endsWith('.tsx') && !f.includes('.test.'))
    .map((f) => readFileSync(`src/${folder}/${f}`, 'utf8'))
    .join('\n');
const code = source('pages') + source('components') + source('components/strategies') + source('guide');

describe('the instructions', () => {
  it('have a name of their own and lead on to an instruction that exists', () => {
    const ids = guides.map((g) => g.id);
    expect(new Set(ids).size).toBe(ids.length);
    for (const g of guides) if (g.then) expect(ids).toContain(g.then);
  });

  it('point at sections that the screens have', () => {
    for (const g of guides) {
      for (const mark of g.steps.flatMap((s) => s.mark?.split(', ') ?? [])) {
        const there = mark.startsWith('.') ? code.includes(mark.slice(1)) : code.includes(`id="${mark}"`);
        expect(there, `${g.id}: ${mark}`).toBe(true);
      }
    }
  });

  it('call every button by the words on it, in both languages', () => {
    for (const g of guides) {
      for (const locale of locales) {
        const texts = [g.title, g.lead, ...g.steps.flatMap((s) => [s.title, s.body])].map((x) => x[locale]);
        for (const text of texts) {
          expect(text.trim(), g.id).not.toBe('');
          for (const [, key] of text.matchAll(/\[([^\]]+)\]/g)) expect(messages[locale], `${g.id}: ${key}`).toHaveProperty([key ?? '']);
        }
      }
      for (const s of g.steps) {
        const keys = locales.map((l) => [...s.body[l].matchAll(/\[([^\]]+)\]/g)].map((m) => m[1]).sort());
        expect(keys[0], `${g.id}: ${s.title.en}`).toEqual(keys[1]);
      }
    }
    expect(pieces('Press [a] now', () => 'Save as revision {n}')).toEqual([
      { text: 'Press ', label: false },
      { text: 'Save as revision', label: true },
      { text: ' now', label: false },
    ]);
  });

  it.each(allRoles)('give a %s whole instructions, each starting on a screen with an address', (role) => {
    const mine = guidesFor([role]);
    expect(mine[0]?.id).toBe('tour');
    for (const g of mine) {
      expect(g.steps.length, g.id).toBeGreaterThan(0);
      expect(g.steps.slice(0, 1).some(needsRecord), g.id).toBe(false);
    }
  });

  it.each(allRoles)('lead a %s limited to chosen products only to screens open to them', (role) => {
    const mine = guidesFor([role], true);
    expect(mine[0]?.id).toBe('tour');
    for (const g of mine) {
      expect(g.steps.length, g.id).toBeGreaterThan(0);
      expect(g.steps.slice(0, 1).some(needsRecord), g.id).toBe(false);
      expect(g.steps.filter((s) => isWholeOrganisation(s.at.split('?')[0] ?? ''))).toEqual([]);
    }
  });

  it('reach every entry of the menu', () => {
    const entries = [...menu.flatMap((m) => m.tabs ?? [m]), ...settings.flatMap((g) => g.entries)].map((e) => e.href);
    expect(entries.length).toBeGreaterThan(20);
    for (const href of entries)
      expect(
        guides.some((g) => g.steps.some((s) => isAt(s.at, href))),
        href,
      ).toBe(true);
  });
});

const product = '/products/0b0e3a8e-0000-4000-8000-000000000001';

const source1 = '/integrations/sources/0b0e3a8e-0000-4000-8000-000000000002';

function Screens() {
  const path = usePath();
  if (path === '/guide') return <GuidePage />;
  if (path === '/')
    return (
      <>
        <GuideWelcome />
        <section aria-labelledby="overview-attention">
          <h2 id="overview-attention">Attention</h2>
        </section>
      </>
    );
  if (path === '/integrations')
    return (
      <section aria-labelledby="sources-title">
        <h2 id="sources-title">Sources</h2>
        <Link href={source1}>Pipeline</Link>
      </section>
    );
  if (path === '/products')
    return (
      <>
        <section aria-labelledby="products-title" data-testid="list">
          <h2 id="products-title">List</h2>
          {!empty && <Link href={product}>Desk</Link>}
        </section>
        <section aria-labelledby="products-new" data-testid="new">
          <h2 id="products-new">New</h2>
          <details>
            <summary>Add</summary>
          </details>
        </section>
      </>
    );
  return <p>Another screen</p>;
}

let empty = false;
function Frame({ roles, children }: { roles: readonly Role[]; children: ReactNode }) {
  const path = usePath();
  return (
    <GuideProvider path={path} roles={roles} userId="u1">
      <GuideToggle />
      <main id="main">{children}</main>
      <GuidePanel />
    </GuideProvider>
  );
}
const administrator: readonly Role[] = ['administrator'];
const app = (roles = administrator) =>
  render(
    <I18nProvider initialLocale="en">
      <Frame roles={roles}>
        <Screens />
      </Frame>
    </I18nProvider>,
  );
const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }));
const stepName = () => document.querySelector('.guide__step h3')?.textContent;
const begin = (id: string) => {
  navigate('/guide');
  const view = app();
  const start = document.querySelector(`[aria-describedby="guide-${id}"]`);
  if (!start) throw new Error(`No instruction ${id}`);
  fireEvent.click(start);
  return view;
};

describe('the guide', () => {
  beforeEach(() => {
    empty = false;
    window.localStorage.clear();
    window.sessionStorage.clear();
    window.scrollTo = vi.fn() as typeof window.scrollTo;
    window.history.replaceState(null, '', '/');
  });
  afterEach(() => {
    cleanup();
  });

  it('invites a newcomer once', () => {
    const view = app();
    press('Not now');
    expect(screen.queryByText('New to Aftory?')).toBeNull();
    view.unmount();
    app();
    expect(screen.queryByText('New to Aftory?')).toBeNull();
  });

  it('opens the screen of a step, frames its section and unfolds the form', () => {
    begin('product');
    expect(window.location.pathname).toBe('/products');
    expect(screen.getByText('Step 1 of 5')).toBeTruthy();
    expect(screen.getByTestId('new').hasAttribute('data-guide-mark')).toBe(true);
    expect(screen.getByTestId('new').querySelector('details')?.open).toBe(true);
    press('Next');
    expect(screen.getByTestId('new').hasAttribute('data-guide-mark')).toBe(false);
    expect(screen.getByTestId('list').hasAttribute('data-guide-mark')).toBe(true);
    press('Close the guide');
    expect(document.querySelector('[data-guide-mark]')).toBeNull();
  });

  it('follows a click on a record, and "Next" opens the first one', () => {
    begin('product');
    press('Next');
    fireEvent.click(screen.getByRole('link', { name: 'Desk' }));
    expect(stepName()).toBe('Register a build');
    press('Back');
    expect(window.location.pathname).toBe('/products');
    press('Next');
    expect(window.location.pathname).toBe(product);
    expect(stepName()).toBe('Register a build');
  });

  it('opens the tab a step is about, also when the person clicks the record', () => {
    begin('source');
    press('Next');
    fireEvent.click(screen.getByRole('link', { name: 'Pipeline' }));
    expect(stepName()).toBe('Say which installations it covers');
    expect(window.location.pathname + window.location.search).toBe(`${source1}?tab=scope`);
    press('Next');
    expect(stepName()).toBe('Switch it on');
    expect(window.location.search).toBe('');
    press('Back');
    expect(window.location.search).toBe('?tab=scope');
  });

  it('says so when the person opens another tab, and leads back to the right one', () => {
    begin('source');
    press('Next');
    press('Next');
    expect(window.location.search).toBe('?tab=scope');
    act(() => navigate(`${source1}?tab=settings`));
    expect(screen.getByText('This step is on another screen.')).toBeTruthy();
    press('Go back to it');
    expect(window.location.search).toBe('?tab=scope');
    expect(stepName()).toBe('Say which installations it covers');
  });

  it('says that a list is empty and skips the steps that need a record', () => {
    empty = true;
    begin('product');
    press('Next');
    press('Next');
    expect(stepName()).toBe('Open the product');
    expect(screen.getByText(/The list is empty/)).toBeTruthy();
    press('Skip these steps');
    expect(screen.getByText('That is all')).toBeTruthy();
  });

  it('waits when the person goes elsewhere and leads back', () => {
    begin('product');
    press('Next');
    press('Next');
    window.history.pushState(null, '', '/campaigns');
    fireEvent(window, new PopStateEvent('popstate'));
    expect(screen.getByText('This step is on another screen.')).toBeTruthy();
    press('Go back to it');
    expect(window.location.pathname).toBe(product);
    expect(stepName()).toBe('Register a build');
  });

  it('goes on after a reload and remembers what was completed', () => {
    const view = begin('questions');
    press('Next');
    view.unmount();
    app();
    expect(stepName()).toBe('Read the whole answer');
    press('Finish');
    expect(screen.getByText('That is all')).toBeTruthy();
    press('Other instructions');
    fireEvent.click(screen.getByRole('link', { name: 'All instructions' }));
    expect(screen.getByText('Completed')).toBeTruthy();
    expect(document.querySelector('.guide')).toBeNull();
  });

  it('shows a viewer only what a viewer can do, and finds words without accents', () => {
    navigate('/guide');
    app(['viewer']);
    expect(screen.queryByText('Connect a source of evidence')).toBeNull();
    fireEvent.change(screen.getByLabelText('Find an instruction'), { target: { value: 'token script' } });
    expect(screen.getAllByRole('heading', { level: 3 }).map((h) => h.textContent)).toEqual(['Read data with a script']);
    fireEvent.change(screen.getByLabelText('Find an instruction'), { target: { value: 'zzz' } });
    expect(screen.getByText('No instruction matches these words.')).toBeTruthy();
  });
});
