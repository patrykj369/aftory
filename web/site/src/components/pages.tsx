// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The pages with text: blog and articles, the list of features, privacy, license
// and the page for a missing address. The build renders them to HTML that is
// visible at once; the browser then only attaches the header, the contact window
// and the footer to it (text-main.tsx).
import type { ReactNode } from 'react';
import licenseRaw from '../../../../LICENSE.md?raw';
import termsEn from '../../../../legal/PURCHASE_TERMS.en.md?raw';
import termsPl from '../../../../legal/REGULAMIN_ZAKUPU.md?raw';
import privacyEn from '../texts/privacy.en.md?raw';
import privacyPl from '../texts/privacy.pl.md?raw';
import { copy, type Lang } from '../i18n';
import { posts, type Post } from '../blog/posts';
import screens from '../screens.json';
import { functions } from '../texts/functions';
import { product } from '../texts/product';
import { REPO_URL } from '../links';
import { markdown, slug } from '../markdown';
import { HAS_SHOP } from '../shop';
import { HAS_STATS } from '../stats';
import { terms } from '../texts/buy';
import { usePage } from '../page';
import { postPath } from '../routes';
import ContactAfi, { CONTACT_EVENT } from './ContactAfi';
import Consent from './Consent';
import CursorDot from './CursorDot';
import Figure from './Figures';
import Footer from './Footer';
import ScrollBar from './ScrollBar';
import Shot from './Shot';
import Topbar from './Topbar';

export function Shell({ children, bar = false }: { children: ReactNode; bar?: boolean }) {
  const t = copy[usePage().lang];
  return (
    <>
      <a className="skip" href="#main">{t.skip}</a>
      <Consent t={t} />
      {bar && <ScrollBar />}
      <Topbar t={t} />
      <main id="main" className="page">{children}</main>
      <Footer t={t} />
      <ContactAfi t={t} />
      <CursorDot />
    </>
  );
}

/** 24 December 2026, 24 grudnia 2026. The date has no time, so it is read as UTC. */
export const day = (iso: string, lang: Lang) => new Intl.DateTimeFormat(lang === 'pl' ? 'pl-PL' : 'en-GB', { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' }).format(new Date(`${iso}T00:00:00Z`));

function PostRow({ post, level: H = 'h2' }: { post: Post; level?: 'h2' | 'h3' }) {
  const { lang, root } = usePage();
  const b = copy[lang].blogPage;
  const p = post[lang];
  return (
    <article className="post">
      <div className="post__t">
        <time dateTime={post.date}>{day(post.date, lang)}</time>
        <H><a href={`${root}${postPath(p.slug, lang)}`}>{p.title}</a></H>
        <p>{p.description}</p>
      </div>
      <div className="post__fig" aria-hidden="true" style={{ viewTransitionName: `fig-${post.id}` }}><Figure name={post.figure} t={b} /></div>
    </article>
  );
}

export function BlogPage() {
  const { lang } = usePage();
  const b = copy[lang].blogPage;
  return (
    <Shell>
      <div className="wrap">
        <h1 className="page__title">{b.title}</h1>
        <div className="posts">{posts.map((p) => <PostRow key={p.id} post={p} />)}</div>
      </div>
    </Shell>
  );
}

export function ArticlePage({ post }: { post: Post }) {
  const { lang, to } = usePage();
  const b = copy[lang].blogPage;
  const p = post[lang];
  const parts = [...p.body.matchAll(/^## (.+)$/gm)].map((m) => m[1]!);
  // the two after this one, round the end of the list, so that every article is linked from another
  const at = posts.indexOf(post);
  const others = [...posts.slice(at + 1), ...posts.slice(0, at)].slice(0, 2);
  return (
    <Shell bar>
      <article className="wrap art">
        <header className="art__head">
          <a className="art__back" href={to('blog')}>← {b.title}</a>
          <h1>{p.title}</h1>
          <p className="art__lead">{p.description}</p>
          <p className="art__by">Aftory, <time dateTime={post.date}>{day(post.date, lang)}</time>{post.updated !== post.date && <>, {b.updated} <time dateTime={post.updated}>{day(post.updated, lang)}</time></>}</p>
        </header>
        <nav className="art__toc" aria-label={b.onPage}>
          <ol>{parts.map((h) => <li key={h}><a href={`#${slug(h)}`}>{h}</a></li>)}</ol>
        </nav>
        <div className="prose">
          {markdown(p.body, { figure: (name) => <div className="art__fig" aria-hidden="true" style={{ viewTransitionName: `fig-${post.id}` }}><Figure name={name} t={b} /></div> })}
          <p className="art__ask"><button type="button" className="btn btn--line" onClick={() => window.dispatchEvent(new Event(CONTACT_EVENT))}>{b.ask}</button></p>
        </div>
      </article>
      {others.length > 0 && (
        <section className="wrap" aria-labelledby="next">
          <h2 id="next" className="posts__next">{b.next}</h2>
          <div className="posts">{others.map((x) => <PostRow key={x.id} post={x} level="h3" />)}</div>
        </section>
      )}
    </Shell>
  );
}

export function FunctionsPage() {
  const { lang, demo } = usePage();
  const f = functions[lang];
  return (
    <Shell>
      <div className="wrap">
        <h1 className="page__title">{f.title}</h1>
        <nav className="areas__nav" aria-label={f.title}>{f.areas.map((a) => <a key={a.id} href={`#${slug(a.name)}`}>{a.name}</a>)}</nav>
        <div className="areas">
          {f.areas.map((a) => (
            <section key={a.id} aria-labelledby={slug(a.name)}>
              <div className="areas__see">
                <h2 id={slug(a.name)}>{a.name}</h2>
                <a href={demo(screens[`close-${a.id}`])} aria-label={`${product[lang].openHere}: ${a.name}`}><Shot id={`close-${a.id}`} alt="" /></a>
              </div>
              <dl>{a.items.map(([name, text]) => <div key={name}><dt>{name}</dt><dd>{text}</dd></div>)}</dl>
            </section>
          ))}
        </div>
        <p className="areas__more">{f.more} <a href={`${REPO_URL}/tree/main/docs`}>{f.docs}</a></p>
      </div>
    </Shell>
  );
}

/** The privacy text has parts for a site with statistics or a shop and for one without; the page shows what this build does. */
export const privacyFor = (md: string, stats: boolean, shop: boolean): string =>
  md.replace(stats ? /<!--no-stats-->[\s\S]*?<!--\/no-stats-->/g : /<!--stats-->[\s\S]*?<!--\/stats-->/g, '').replace(shop ? /$^/ : /<!--shop-->[\s\S]*?<!--\/shop-->/g, '').replace(/<!--\/?((no-)?stats|shop)-->\n?/g, '');

export function PrivacyPage() {
  const { lang } = usePage();
  return (
    <Shell>
      <div className="wrap">
        <h1 className="page__title page__title--long">{copy[lang].privacyPage.title}</h1>
        <div className="prose">{markdown(privacyFor(lang === 'pl' ? privacyPl : privacyEn, HAS_STATS, HAS_SHOP))}</div>
      </div>
    </Shell>
  );
}

/** The purchase terms from legal/, without the title, which the page has, and the box that is not part of them. */
export function TermsPage() {
  const { lang } = usePage();
  const text = (lang === 'pl' ? termsPl : termsEn).replace(/^# .*$/m, '').replace(/^> .*$/m, '');
  const link = (href: string) => (/^https?:/.test(href) ? href : new URL(href, `${REPO_URL}/blob/main/legal/`).href);
  return (
    <Shell>
      <div className="wrap">
        <h1 className="page__title page__title--long">{terms[lang].title}</h1>
        <div className="prose">{markdown(text, { link })}</div>
      </div>
    </Shell>
  );
}

/** A short summary, then LICENSE.md from the repository root as it is, never edited or translated. */
export function LicensePage() {
  const { lang, root } = usePage();
  const t = copy[lang];
  const lp = t.licensePage;
  return (
    <Shell>
      <div className="wrap lic__wrap">
        <h1 className="page__title">{lp.title}</h1>
        <p className="lead">{lp.lead}</p>
        <dl className="zero__facts">
          {t.zero.facts.map(([k, v], i) => (
            <div key={i} className={`zero__fact${i === t.zero.facts.length - 1 ? ' zero__fact--paid' : ''}`}><dt>{k}</dt><dd>{v}</dd></div>
          ))}
        </dl>
        <p className="fineprint">{t.license.note}</p>
        <article className="lic__text" lang="en" aria-label={lp.full}>
          {markdown(licenseRaw.replace(/^(#+) /gm, '#$1 '))}
        </article>
        <p className="lic__official"><a href="https://polyformproject.org/licenses/noncommercial/1.0.0" target="_blank" rel="noopener noreferrer">{lp.official} ↗</a></p>
        <p className="lic__official"><a href={`${root}third-party.txt`}>{lp.libraries}</a></p>
      </div>
    </Shell>
  );
}

/** Any address may lead here, so the page speaks both languages. */
export function MissingPage() {
  const { root } = usePage();
  return (
    <Shell>
      <div className="wrap missing">
        {(['en', 'pl'] as const).map((l, i) => {
          const m = copy[l].missingPage;
          const H = i === 0 ? 'h1' : 'h2';
          return (
            <section key={l} lang={l}>
              <H>{m.title}</H>
              <p>{m.text}</p>
              <p className="missing__go"><a className="btn btn--primary" href={`${root}${l === 'pl' ? 'pl/' : ''}`}>{m.home}</a> <a className="btn btn--line" href={`${root}${l === 'pl' ? 'pl/' : ''}blog/`}>{copy[l].blogPage.title}</a></p>
            </section>
          );
        })}
      </div>
    </Shell>
  );
}
