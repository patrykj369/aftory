// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Consent first: with statistics built in, nothing leaves the browser before a yes and nothing after a no.
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AGREEMENTS_URL, INSTALL_GUIDE_URL, RELEASES_URL, REPO_URL } from './links';
import { clickOf, readChoice, visitOf, withSource, writeChoice } from './stats';

const now = new Date('2026-12-29T12:00:00Z'), HOST = 'aftory.example';

describe('the answer', () => {
  it('is kept for 180 days and then asked for again', () => {
    expect(readChoice(writeChoice('yes', now), now)).toBe('yes');
    expect(readChoice('no 2026-07-03', now)).toBe('no');
    expect(readChoice('no 2026-07-02', now)).toBeNull();
  });
  it('is not guessed from anything else', () => {
    for (const raw of [null, '', 'yes', 'true', 'yes 2026-99-99', 'yes 2027-01-05', 'maybe 2026-12-29']) expect(readChoice(raw, now)).toBeNull();
  });
});

describe('what is reported', () => {
  it('is the path and the campaign, not the rest of the address', () => {
    expect(visitOf('/pl/', '?lang=pl&utm_source=linkedin&email=a@b.c&gclid=1', 'https://www.linkedin.com/feed/?x=1', HOST))
      .toEqual({ url: '/pl/?utm_source=linkedin', referrer: 'https://www.linkedin.com' });
    expect(visitOf('/blog/', '', `https://${HOST}/`, HOST)).toEqual({ url: '/blog/', referrer: '' });
    expect(visitOf('/', '?from=<script>', '', HOST).referrer).toBe('');
  });
  it('keeps the source of a visitor who is moved to their language', () => {
    const there = withSource('./pl/#pricing', '?utm_source=x&a=1', 'https://news.example/post', HOST);
    expect(there).toBe('./pl/?utm_source=x&from=news.example#pricing');
    expect(visitOf('/pl/', new URL(there, `https://${HOST}/`).search, `https://${HOST}/`, HOST)).toEqual({ url: '/pl/?utm_source=x', referrer: 'https://news.example' });
    expect(withSource('./pl/', '', '', HOST)).toBe('./pl/');
  });
  it('names clicks that matter', () => {
    expect(clickOf(`https://${HOST}/demo/?lang=pl&theme=dark#/installations/0b8f7a52-1111-2222-3333-444455556666`, HOST)).toEqual(['demo', { screen: '/installations/id' }]);
    expect(clickOf(`https://${HOST}/blog/`, HOST)).toBeNull();
    expect(clickOf(RELEASES_URL, HOST)).toEqual(['download']);
    expect(clickOf(INSTALL_GUIDE_URL.pl, HOST)).toEqual(['install-guide']);
    expect(clickOf(AGREEMENTS_URL, HOST)![0]).toBe('agreements');
    expect(clickOf(REPO_URL, HOST)).toEqual(['repository', { path: '/' }]);
    expect(clickOf('https://x.com/', HOST)).toEqual(['outbound', { host: 'x.com' }]);
    expect(clickOf('mailto:a@b.c', HOST)).toEqual(['contact-email']);
    expect(clickOf('javascript:void 0', HOST)).toBeNull();
  });
});

describe('sending', () => {
  const store = new Map<string, string>();
  const fetched = vi.fn(async (_url: string, _init: { body: string }) => new Response('{}'));
  const load = async (nav: object = {}, on = true) => {
    vi.resetModules();
    vi.stubEnv('STATS_URL', on ? 'https://aftory.example/stats' : '');
    vi.stubEnv('STATS_ID', on ? '11111111-2222-3333-4444-555555555555' : '');
    vi.stubGlobal('navigator', { language: 'pl-PL', ...nav });
    return import('./stats');
  };
  beforeEach(() => {
    store.clear(); fetched.mockClear();
    const page = Object.assign(new EventTarget(), { title: 'Aftory', referrer: '', querySelectorAll: () => [] });
    vi.stubGlobal('document', page);
    vi.stubGlobal('window', Object.assign(new EventTarget(), {
      location: { pathname: '/', search: '', hash: '', host: HOST, hostname: HOST }, screen: { width: 1440, height: 900 }, setTimeout, clearTimeout,
      localStorage: { getItem: (k: string) => store.get(k) ?? null, setItem: (k: string, v: string) => store.set(k, v) },
    }));
    vi.stubGlobal('IntersectionObserver', class { observe() {} disconnect() {} });
    vi.stubGlobal('fetch', fetched);
  });
  afterEach(() => { vi.unstubAllEnvs(); vi.unstubAllGlobals(); });

  it('starts with a yes and ends with a no', async () => {
    const s = await load();
    s.beginStats(); s.track('demo');
    expect(fetched).not.toHaveBeenCalled();
    expect(store.size).toBe(0);
    s.choose('yes'); s.track('demo');
    expect(fetched).toHaveBeenCalledTimes(2);
    expect(fetched.mock.calls[0]![0]).toBe('https://aftory.example/stats/api/send');
    expect(JSON.parse(fetched.mock.calls[0]![1].body).payload).toMatchObject({ url: '/', hostname: HOST, title: 'Aftory' });
    s.choose('no'); s.track('demo');
    expect(fetched).toHaveBeenCalledTimes(2);
    expect(store.get('aftory.consent')).toMatch(/^no /);
  });
  it('remembers a yes on the next page', async () => {
    store.set('aftory.consent', writeChoice('yes', new Date()));
    (await load()).beginStats();
    expect(fetched).toHaveBeenCalledTimes(1);
  });
  it('takes the signal of the browser for a no', async () => {
    const s = await load({ globalPrivacyControl: true });
    s.beginStats(); s.track('demo');
    expect(fetched).not.toHaveBeenCalled();
  });
  it('does nothing in a build without statistics, even after an old yes', async () => {
    store.set('aftory.consent', writeChoice('yes', new Date()));
    const s = await load({}, false);
    s.beginStats(); s.choose('yes'); s.track('demo');
    expect(s.HAS_STATS).toBe(false);
    expect(fetched).not.toHaveBeenCalled();
  });
});
