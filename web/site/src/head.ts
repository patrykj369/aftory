// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// What search engines, link previews and feed readers get: title, description,
// the address of each page and of its other language, structured data, the
// sitemap, the feeds, robots.txt and security.txt. Everything that needs a full
// address is written only when the public address is known (SITE_URL).
import { copy, type Lang } from './i18n';
import { posts } from './blog/posts';
import { buy, terms } from './texts/buy';
import { product } from './texts/product';
import { functions } from './texts/functions';
import { CONTACT_EMAIL, REPO_URL, SECURITY_URL } from './links';
import { FREE_LIMIT, PLANS } from './prices';
import { routes, type Route } from './allRoutes';
import { pathOf } from './routes';

const esc = (v: string) => v.replace(/&/g, '&amp;').replace(/"/g, '&quot;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
const LANGS: Lang[] = ['en', 'pl'];
const postOf = (r: Route) => posts.find((p) => `post:${p.id}` === r.page);

export function metaOf(r: Route): { title: string; description: string } {
  const t = copy[r.lang];
  const post = postOf(r);
  if (post) return { title: `${post[r.lang].title} | Aftory`, description: post[r.lang].description };
  switch (r.page) {
    case 'home': return t.meta;
    case 'product': return { title: `${product[r.lang].title} | Aftory`, description: product[r.lang].description };
    case 'functions': return { title: `${functions[r.lang].title} | Aftory`, description: functions[r.lang].description };
    case 'blog': return { title: `${t.blogPage.title} | Aftory`, description: t.blogPage.description };
    case 'license': return { title: `${t.licensePage.title} | Aftory`, description: t.licensePage.description };
    case 'privacy': return { title: `${t.privacyPage.title} | Aftory`, description: t.privacyPage.description };
    case 'buy': return { title: `${buy[r.lang].title.replace(/\.$/, '')} | Aftory`, description: buy[r.lang].description };
    case 'terms': return { title: `${terms[r.lang].title} | Aftory`, description: terms[r.lang].description };
    default: return { title: `${copy.en.missingPage.title} | Aftory`, description: copy.en.missingPage.text };
  }
}

const maker = { '@type': 'Person', name: 'Patryk Jabłoński' };
function structured(r: Route, site: string): object[] {
  const abs = (p: string) => `${site}/${p}`;
  const { description } = metaOf(r);
  const post = postOf(r);
  if (post) {
    const p = post[r.lang];
    return [
      { '@type': 'BlogPosting', headline: p.title, description: p.description, datePublished: post.date, dateModified: post.updated, inLanguage: r.lang, mainEntityOfPage: abs(r.path), image: abs('og-image.png'), author: { '@type': 'Organization', name: 'Aftory', url: abs('') }, publisher: { '@type': 'Organization', name: 'Aftory', url: abs(''), logo: abs('icon-512.png') } },
      { '@type': 'BreadcrumbList', itemListElement: [['Aftory', pathOf('home', r.lang)], [copy[r.lang].blogPage.title, pathOf('blog', r.lang)], [p.title, r.path]].map(([name, path], i) => ({ '@type': 'ListItem', position: i + 1, name, item: abs(path!) })) },
    ];
  }
  if (r.page === 'home') {
    const offer = (limit: number, price: number) => ({ '@type': 'Offer', price: String(price), priceCurrency: 'PLN', description: r.lang === 'pl' ? `do ${limit} aktywnych instalacji, netto miesięcznie` : `up to ${limit} active installations, net a month` });
    return [
      { '@type': 'WebSite', name: 'Aftory', url: abs(''), inLanguage: LANGS },
      { '@type': 'SoftwareApplication', name: 'Aftory', url: abs(r.path), description, applicationCategory: 'BusinessApplication', operatingSystem: 'Linux', softwareHelp: `${REPO_URL}/tree/main/docs`, license: `${REPO_URL}/blob/main/LICENSE.md`, author: maker, offers: [offer(FREE_LIMIT, 0), ...PLANS.map((p) => offer(p.limit, p.month))] },
    ];
  }
  return [];
}

/** The tags for `<head>`; `site` is the public address without a trailing slash, or ''. */
export function headTags(r: Route, site: string): string {
  const { title, description } = metaOf(r);
  const abs = (p: string) => (site ? `${site}/${p}` : `${r.root}${p}`);
  const meta = (k: string, v: string) => `<meta property="${k}" content="${esc(v)}" />`;
  const post = postOf(r);
  const tags = [
    `<title>${esc(title)}</title>`,
    `<meta name="description" content="${esc(description)}" />`,
    `<link rel="icon" type="image/svg+xml" href="${r.root}favicon.svg" />`,
    `<link rel="icon" type="image/png" sizes="48x48" href="${r.root}icon-48.png" />`,
    `<link rel="apple-touch-icon" href="${r.root}apple-touch-icon.png" />`,
    `<link rel="manifest" href="${r.root}site.webmanifest" />`,
  ];
  if (r.page === 'missing') return [...tags, '<meta name="robots" content="noindex" />'].join('\n    ');
  tags.push(
    meta('og:type', post ? 'article' : 'website'), meta('og:site_name', 'Aftory'), meta('og:title', post ? post[r.lang].title : title), meta('og:description', description),
    meta('og:image', abs('og-image.png')), meta('og:image:width', '1200'), meta('og:image:height', '630'),
    meta('og:image:alt', r.lang === 'pl' ? 'Aftory: rząd szaf serwerowych z Afim na pierwszej' : 'Aftory: a row of server racks with Afi on the first one'),
    meta('og:locale', r.lang === 'pl' ? 'pl_PL' : 'en_GB'), meta('og:locale:alternate', r.lang === 'pl' ? 'en_GB' : 'pl_PL'),
    '<meta name="twitter:card" content="summary_large_image" />',
  );
  if (post) tags.push(meta('article:published_time', post.date), meta('article:modified_time', post.updated));
  if (site) {
    tags.push(meta('og:url', abs(r.path)), `<link rel="canonical" href="${esc(abs(r.path))}" />`);
    for (const l of LANGS) tags.push(`<link rel="alternate" hreflang="${l}" href="${esc(abs(l === r.lang ? r.path : r.other))}" />`);
    tags.push(`<link rel="alternate" hreflang="x-default" href="${esc(abs(r.lang === 'en' ? r.path : r.other))}" />`);
    if (r.page === 'blog' || post) tags.push(`<link rel="alternate" type="application/rss+xml" title="Aftory" href="${esc(abs(`${pathOf('blog', r.lang)}feed.xml`))}" />`);
    const data = structured(r, site);
    // "<" cannot end the script element early
    if (data.length) tags.push(`<script type="application/ld+json">${JSON.stringify({ '@context': 'https://schema.org', '@graph': data }).replace(/</g, '\\u003c')}</script>`);
  }
  return tags.join('\n    ');
}

export function sitemap(site: string): string {
  const url = (r: Route) => {
    const post = postOf(r);
    const alt = LANGS.map((l) => `<xhtml:link rel="alternate" hreflang="${l}" href="${esc(`${site}/${l === r.lang ? r.path : r.other}`)}"/>`).join('');
    return `  <url><loc>${esc(`${site}/${r.path}`)}</loc>${post ? `<lastmod>${post.updated}</lastmod>` : ''}${alt}</url>`;
  };
  return `<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:xhtml="http://www.w3.org/1999/xhtml">\n${routes.filter((r) => r.page !== 'missing').map(url).join('\n')}\n</urlset>\n`;
}

export function feed(lang: Lang, site: string): string {
  const b = copy[lang].blogPage;
  const items = routes.filter((r) => r.lang === lang && postOf(r)).map((r) => {
    const post = postOf(r)!;
    const link = `${site}/${r.path}`;
    return `    <item><title>${esc(post[lang].title)}</title><link>${esc(link)}</link><guid>${esc(link)}</guid><pubDate>${new Date(`${post.date}T00:00:00Z`).toUTCString()}</pubDate><description>${esc(post[lang].description)}</description></item>`;
  });
  return `<?xml version="1.0" encoding="UTF-8"?>\n<rss version="2.0" xmlns:atom="http://www.w3.org/2005/Atom">\n  <channel>\n    <title>Aftory: ${esc(b.title)}</title>\n    <link>${esc(`${site}/${pathOf('blog', lang)}`)}</link>\n    <atom:link href="${esc(`${site}/${pathOf('blog', lang)}feed.xml`)}" rel="self" type="application/rss+xml"/>\n    <description>${esc(b.description)}</description>\n    <language>${lang}</language>\n${items.join('\n')}\n  </channel>\n</rss>\n`;
}

export const robots = (site: string): string => `User-agent: *\nAllow: /\n${site ? `\nSitemap: ${site}/sitemap.xml\n` : ''}`;

/** RFC 9116. It must not be valid for more than a year, so the site has to be built again before it expires. */
export function securityTxt(site: string, now: Date): string {
  const expires = new Date(now.getTime() + 330 * 86_400_000).toISOString().slice(0, 10);
  return [
    `Contact: mailto:${CONTACT_EMAIL}`,
    `Expires: ${expires}T00:00:00.000Z`,
    'Preferred-Languages: en, pl',
    `Policy: ${SECURITY_URL.en}`,
    ...(site ? [`Canonical: ${site}/.well-known/security.txt`] : []),
  ].join('\n') + '\n';
}
