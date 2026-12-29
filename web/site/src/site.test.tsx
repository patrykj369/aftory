// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The pages, their addresses and what the site says about the repository and about privacy.
import { existsSync, readdirSync, readFileSync, statSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { routes, type Route } from './allRoutes';
import { readPost, posts } from './blog/posts';
import { figureNames } from './components/Figures';
import { feed, headTags, robots, securityTxt, sitemap } from './head';
import { copy, type Lang } from './i18n';
import { markdown } from './markdown';
import { privacyFor } from './components/pages';
import { ASK_AGAIN_DAYS } from './stats';
import { PageProvider } from './page';
import { redirectFor } from './routes';
import screens from './screens.json';
import TextPage from './TextPage';
import { functions } from './texts/functions';
import { product } from './texts/product';

const repo = fileURLToPath(new URL('../../../', import.meta.url));
const SITE = 'https://aftory.example';
const LANGS: Lang[] = ['en', 'pl'];
const html = (r: Route) => renderToStaticMarkup(<PageProvider value={r}><TextPage /></PageProvider>);
const textPages = routes.filter((r) => r.page !== 'home');
const files = (dir: string): string[] => readdirSync(dir).flatMap((f) => (statSync(`${dir}/${f}`).isDirectory() ? files(`${dir}/${f}`) : [`${dir}/${f}`]));

describe('addresses', () => {
  it('are unique and lead back from the other language', () => {
    expect(new Set(routes.map((r) => r.file)).size).toBe(routes.length);
    for (const r of routes.filter((x) => x.page !== 'missing')) {
      const other = routes.find((x) => x.path === r.other)!;
      expect(other.page).toBe(r.page);
      expect(other.lang).not.toBe(r.lang);
      expect(other.other).toBe(r.path);
    }
  });

  it('every internal link leads to a page that is built', () => {
    // demo/: the browser demo, built from src/Web (scripts/demo.mjs)
    // third-party.txt: the libraries' licences, written by the build (vite.config.ts)
    const known = new Set([...routes.map((r) => r.path), 'third-party.txt', 'demo/']);
    for (const r of textPages) {
      for (const [, href] of html(r).matchAll(/<a [^>]*href="([^"]*)"/g)) {
        if (/^(https?:|mailto:)/.test(href!)) continue;
        const [path, hash] = href!.split('#');
        if (path === '') { expect(html(r).includes(`id="${hash}"`) || hash === 'top', `${r.file} #${hash}`).toBe(true); continue; }
        expect(known.has(new URL(path!, `${SITE}/${r.path}`).pathname.slice(1)), `${r.file} → ${href}`).toBe(true);
      }
    }
  });

  it('move a visitor only when the address or their choice says so', () => {
    const en = { page: 'home', lang: 'en', root: './', other: 'pl/' } as const;
    const pl = { page: 'home', lang: 'pl', root: '../', other: '' } as const;
    const license = { page: 'license', lang: 'en', root: './', other: 'pl/licencja.html' } as const;
    expect(redirectFor(en, '', '', null, 'en-US')).toBeNull();
    expect(redirectFor(en, '', '#pricing', null, 'pl-PL')).toBe('./pl/#pricing');
    expect(redirectFor(en, '', '', 'en', 'pl-PL')).toBeNull();
    expect(redirectFor(en, '', '', 'pl', 'en-US')).toBe('./pl/');
    expect(redirectFor(en, '?lang=en', '', 'pl', 'pl')).toBeNull();
    expect(redirectFor(pl, '', '', 'en', 'en-US')).toBeNull();
    expect(redirectFor(pl, '?lang=en', '#faq', null, 'pl')).toBe('../#faq');
    expect(redirectFor(license, '', '', 'pl', 'pl')).toBeNull();
    expect(redirectFor(license, '?lang=pl', '', null, 'en')).toBe('./pl/licencja.html');
  });
});

describe('what the site says about the repository', () => {
  const NAMES: Record<string, string[]> = { Collector: ['.NET'], CollectorJava: ['Java'], CollectorPython: ['Python'], CollectorNode: ['Node.js'], CollectorNative: ['C', 'C++'], CollectorPhp: ['PHP'], CollectorGo: ['Go'], CollectorRust: ['Rust'] };
  it('names every language that has a Collector SDK, in the footer and in the list of features', () => {
    const sdks = readdirSync(`${repo}src`).filter((d) => d.startsWith('Collector'));
    expect(sdks.sort()).toEqual(Object.keys(NAMES).sort());
    for (const lang of LANGS) {
      const listed = copy[lang].footer.platforms.split('SDK: ')[1]!.split(', ');
      expect(listed.sort()).toEqual(Object.values(NAMES).flat().sort());
      const text = JSON.stringify(functions[lang]);
      for (const n of Object.values(NAMES).flat()) expect(text).toContain(n);
    }
  });

  it('links to files that exist', () => {
    const links = files(`${repo}web/site/src`).filter((f) => /\.(tsx?|md)$/.test(f) && !f.endsWith('.test.tsx')).flatMap((f) => [...readFileSync(f, 'utf8').matchAll(/(?:github\.com\/patrykj369\/aftory|\$\{REPO_URL\})\/(?:blob|tree)\/main\/([^`'")#\s]+)/g)].map((m) => m[1]!));
    expect(links.length).toBeGreaterThan(5);
    for (const l of links) expect(existsSync(`${repo}${l}`), l).toBe(true);
  });
});

describe('the Product page', () => {
  it('has a picture of every screen, and each screen is in the demo', () => {
    const { get } = JSON.parse(readFileSync(`${repo}src/Web/src/demo/recording.json`, 'utf8')) as { get: Record<string, unknown> };
    for (const [name, address] of Object.entries(screens)) {
      for (const l of LANGS) for (const shape of ['wide', 'tall']) expect(existsSync(`${repo}web/site/public/product/${name}-${l}-${shape}.avif`), `${name} ${l} ${shape}`).toBe(true);
      // after a new recording the records have new ids: scripts/screens.mjs writes the addresses again
      const id = /[0-9a-f-]{36}/.exec(address)?.[0];
      if (id) expect(Object.keys(get).some((k) => k.includes(id)), `${name}: ${address}`).toBe(true);
    }
    for (const l of LANGS) for (const s of product[l].screens) expect(screens[s.id]).toBeTruthy();
  });
});

describe('articles', () => {
  it('have the same parts in both languages and a picture that exists', () => {
    expect(posts.length).toBeGreaterThan(0);
    for (const p of posts) {
      const shape = (l: Lang) => p[l].body.split('\n').map((x) => (/^(#+ |- |\d+\. |\||!\[)/.exec(x)?.[1] ?? '')).filter(Boolean);
      expect(shape('pl'), p.id).toEqual(shape('en'));
      expect(figureNames).toContain(p.figure);
      expect(p.en.body).toContain(`![${p.figure}]`);
    }
  });

  it('leave no markup on the page', () => {
    for (const r of textPages) {
      const text = html(r).replace(/<(code|pre)[\s\S]*?<\/\1>/g, '').replace(/<[^>]+>/g, ' ');
      expect(text, r.file).not.toMatch(/\*\*|\]\(|```|!\[|undefined|\[object|SPDX-License/);
    }
  });

  it('need a header', () => {
    expect(() => readPost('no header')).toThrow();
    expect(readPost('---\ntitle: A: b\n---\ntext')).toEqual({ title: 'A: b', body: 'text' });
  });
});

describe('markdown', () => {
  const out = (md: string) => renderToStaticMarkup(<>{markdown(md, { figure: (n) => <i>{n}</i> })}</>);
  it('separates blocks also after inline code and keeps empty lines in a code block', () => {
    expect(out('a `x` b\n\n![disk]\n\n```sh\none\n\ntwo\n```')).toBe('<p>a <code>x</code> b</p><i>disk</i><pre tabindex="0"><code>one\n\ntwo</code></pre>');
  });
  it('never passes HTML through', () => {
    expect(out('<script>alert(1)</script>')).toBe('<p>&lt;script&gt;alert(1)&lt;/script&gt;</p>');
  });
});

describe('for search engines', () => {
  it('every page names its address and both languages', () => {
    for (const r of routes.filter((x) => x.page !== 'missing')) {
      const head = headTags(r, SITE);
      expect(head).toContain(`<link rel="canonical" href="${SITE}/${r.path}" />`);
      expect(head).toContain(`hreflang="${r.lang}" href="${SITE}/${r.path}"`);
      expect(head).toContain(`hreflang="${r.lang === 'en' ? 'pl' : 'en'}" href="${SITE}/${r.other}"`);
      const data = /<script type="application\/ld\+json">(.*?)<\/script>/.exec(head)?.[1];
      if (r.page === 'home' || r.page.startsWith('post:')) expect(JSON.parse(data!)['@graph'].length).toBe(2);
    }
    expect(headTags(routes.find((r) => r.page === 'missing')!, SITE)).toContain('noindex');
  });
  it('titles and descriptions are not repeated within a language', () => {
    for (const l of LANGS) for (const re of [/<title>(.*?)<\/title>/, /name="description" content="(.*?)"/]) {
      const own = routes.filter((r) => r.lang === l).map((r) => re.exec(headTags(r, SITE))![1]);
      expect(new Set(own).size).toBe(own.length);
    }
  });
  it('without a public address nothing pretends to know it', () => {
    for (const r of routes) expect(headTags(r, '')).not.toMatch(/canonical|hreflang|ld\+json|https?:\/\//);
    expect(robots('')).not.toContain('Sitemap');
  });
  it('the sitemap and the feeds list every page', () => {
    const map = sitemap(SITE);
    for (const r of routes) expect(map.includes(`<loc>${SITE}/${r.path}</loc>`)).toBe(r.page !== 'missing');
    for (const l of LANGS) expect(feed(l, SITE).match(/<item>/g)!.length).toBe(posts.length);
  });
});

describe('privacy', () => {
  const source = files(`${repo}web/site/src`).filter((f) => /\.tsx?$/.test(f) && !/\.test\./.test(f)).map((f) => readFileSync(f, 'utf8')).join('\n');
  it('the site sets no cookies, and the page names everything kept in the browser', () => {
    expect(source).not.toContain('document.cookie');
    const keys = new Set([...source.matchAll(/_KEY = '(aftory[-.][a-z-]+)'/g)].map((m) => m[1]!));
    expect(keys.size).toBe([...source.matchAll(/Storage\.setItem\(/g)].length);
    for (const l of LANGS) {
      const text = readFileSync(`${repo}web/site/src/texts/privacy.${l}.md`, 'utf8');
      for (const k of keys) expect(text).toContain(`\`${k}\``);
    }
  });
  it('says about statistics what the build does', () => {
    for (const l of LANGS) {
      const md = readFileSync(`${repo}web/site/src/texts/privacy.${l}.md`, 'utf8');
      const on = privacyFor(md, true, false), off = privacyFor(md, false, false);
      expect(on).not.toContain('stats-->');
      expect(off).not.toContain('stats-->');
      expect(on).toContain('Umami');
      expect(on).toContain(`${ASK_AGAIN_DAYS}`);
      expect(on).toContain(`“${copy[l].consent.change}”`.replace('“', l === 'pl' ? '„' : '“'));
      expect(off).not.toMatch(/Umami|aftory\.consent/);
    }
  });
  it('says about purchases what the build does', () => {
    for (const l of LANGS) {
      const md = readFileSync(`${repo}web/site/src/texts/privacy.${l}.md`, 'utf8');
      expect(privacyFor(md, false, true)).toContain('Stripe');
      expect(privacyFor(md, false, true)).not.toContain('shop-->');
      expect(privacyFor(md, true, false)).not.toMatch(/Stripe|shop-->/);
    }
  });
  it('security.txt expires within a year', () => {
    const now = new Date('2026-12-24T10:00:00Z');
    const until = new Date(/^Expires: (.*)$/m.exec(securityTxt(SITE, now))![1]!);
    expect(until.getTime() - now.getTime()).toBeGreaterThan(300 * 86_400_000);
    expect(until.getTime() - now.getTime()).toBeLessThan(365 * 86_400_000);
  });
});
