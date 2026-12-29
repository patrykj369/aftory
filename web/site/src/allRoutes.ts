// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The complete list of pages, articles included. The build writes one HTML file
// per entry (prerender.tsx) and the dev server answers the same addresses.
import type { Lang } from './i18n';
import { posts } from './blog/posts';
import { HAS_SHOP } from './shop';
import { pathOf, postPath, type FixedPage, type Page, type PageId } from './routes';

export type Route = Page & { path: string; file: string };

const LANGS: Lang[] = ['en', 'pl'];
const pair = (page: PageId, paths: Record<Lang, string>): Route[] => LANGS.map((lang) => {
  const path = paths[lang];
  return {
    page, lang, path, other: paths[lang === 'en' ? 'pl' : 'en'],
    file: path === '' || path.endsWith('/') ? `${path}index.html` : path,
    root: '../'.repeat(path.split('/').length - 1) || './',
  };
});
const fixed = (page: FixedPage) => pair(page, { en: pathOf(page, 'en'), pl: pathOf(page, 'pl') });

export const routes: Route[] = [
  ...(['home', 'product', 'functions', 'blog', 'license', 'privacy'] as const).flatMap(fixed),
  ...(HAS_SHOP ? (['buy', 'terms'] as const).flatMap(fixed) : []),
  ...posts.flatMap((p) => pair(`post:${p.id}`, { en: postPath(p.en.slug, 'en'), pl: postPath(p.pl.slug, 'pl') })),
  fixed('missing')[0]!,
];
