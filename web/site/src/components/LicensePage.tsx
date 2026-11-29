// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// license.html: a short summary, then the full LICENSE.md from the repository
// root, rendered as-is (headings, paragraphs and links only; no HTML is
// injected). The license text itself is never edited or translated.
import { Fragment, useEffect, useState, type ReactNode } from 'react';
import licenseRaw from '../../../../LICENSE.md?raw';
import { copy, detectLang, saveLang, type Lang } from '../i18n';
import Footer from './Footer';
import AfiFigure from './AfiFigure';

const slug = (s: string) => s.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');

/** Inline markdown: [text](href) and <https://url>. Everything else is plain text. */
function inline(text: string): ReactNode[] {
  const out: ReactNode[] = [];
  const re = /\[([^\]]+)\]\(([^)]+)\)|<(https?:\/\/[^>]+)>/g;
  let last = 0, m: RegExpExecArray | null, k = 0;
  while ((m = re.exec(text))) {
    if (m.index > last) out.push(text.slice(last, m.index));
    const href = m[2] ?? m[3]!;
    const label = m[1] ?? m[3]!;
    const external = href.startsWith('http');
    out.push(<a key={k++} href={href} {...(external ? { target: '_blank', rel: 'noopener noreferrer' } : {})}>{label}</a>);
    last = m.index + m[0].length;
  }
  if (last < text.length) out.push(text.slice(last));
  return out;
}

export function renderLicense(md: string): ReactNode[] {
  const blocks = md.replace(/\r\n/g, '\n').split(/\n{2,}/).map((b) => b.trim()).filter(Boolean);
  return blocks.map((b, i) => {
    if (b.startsWith('## ')) { const h = b.slice(3); return <h3 key={i} id={slug(h)}>{h}</h3>; }
    if (b.startsWith('# ')) { const h = b.slice(2); return <h2 key={i} id={slug(h)}>{h}</h2>; }
    return <p key={i}>{b.split('\n').map((line, j) => <Fragment key={j}>{j > 0 && ' '}{inline(line)}</Fragment>)}</p>;
  });
}

export default function LicensePage() {
  const [lang, setLang] = useState<Lang>(detectLang);
  const t = copy[lang];
  const lp = t.licensePage;
  const other: Lang = lang === 'en' ? 'pl' : 'en';
  useEffect(() => {
    document.documentElement.lang = lang;
    document.title = `${lp.title} — Aftory`;
    saveLang(lang);
  }, [lang, lp.title]);
  const home = `./index.html?lang=${lang}`;

  return (
    <>
      <header className="topbar is-scrolled lic-top">
        <div className="topbar__inner">
          <a className="brand" href={home} aria-label="Aftory">
            <span className="brand__afi" data-face="idle"><AfiFigure shadeId="brandShade" blink /></span>
            <span>aftory</span>
          </a>
          <div className="topbar__end">
            <button type="button" className="lang" onClick={() => setLang(other)} aria-label={`${t.langSwitch.label}: ${t.langSwitch.other}`} lang={other}>
              {t.langSwitch.otherShort}
            </button>
            <a className="btn btn--glass btn--sm lic__back" href={home}>← {lp.back}</a>
          </div>
        </div>
      </header>
      <main id="main" className="lic">
        <div className="wrap lic__wrap">
          <p className="zero__license mono">{t.zero.license}</p>
          <h1 className="lic__title">{lp.title}</h1>
          <p className="lead">{lp.lead}</p>
          <dl className="zero__facts">
            {t.zero.facts.map(([k, v], i) => (
              <div key={i} className={`zero__fact${i === t.zero.facts.length - 1 ? ' zero__fact--paid' : ''}`}>
                <dt>{k}</dt>
                <dd>{v}</dd>
              </div>
            ))}
          </dl>
          <p className="fineprint">{t.license.note}</p>
          <article className="lic__text" lang="en" aria-label={lp.full}>
            {renderLicense(licenseRaw)}
          </article>
          <p className="lic__official"><a href="https://polyformproject.org/licenses/noncommercial/1.0.0/" target="_blank" rel="noopener noreferrer">{lp.official} ↗</a></p>
        </div>
      </main>
      <Footer t={t} lang={lang} home={home} />
    </>
  );
}
