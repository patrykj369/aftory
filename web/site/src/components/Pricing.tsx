// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The price list for companies: one table from 10 installations up, what counts,
// and the way to a license. Amounts come from prices.ts (docs/79 §3a).
import type { Copy, Lang } from '../i18n';
import { HAS_RELEASE, LEGAL_URL } from '../links';
import { count, FREE_LIMIT, money, PLANS, yearly } from '../prices';
import { CONTACT_EVENT } from './ContactAfi';
import SplitTitle from './SplitTitle';

export default function Pricing({ t, lang }: { t: Copy; lang: Lang }) {
  const P = t.pricing;
  const last = PLANS[PLANS.length - 1]!.limit;
  return (
    <section id="pricing" className="section pricing" aria-labelledby="pricing-title">
      <div className="wrap">
        <div className="pricing__grid">
          <div className="section__intro">
            <SplitTitle id="pricing-title" text={P.title} />
            <p className="pricing__lead" data-reveal>{P.lead}</p>
            <div className="pricing__cta" data-reveal>
              <button type="button" className="btn btn--primary" onClick={() => window.dispatchEvent(new Event(CONTACT_EVENT))}>{P.write}</button>
              {!HAS_RELEASE && <p className="pricing__pending">{P.pending}</p>}
            </div>
          </div>
          <div data-reveal>
            <table className="prices" aria-labelledby="pricing-title">
              <thead>
                <tr>{P.cols.map((c) => <th scope="col" key={c}>{c}</th>)}</tr>
              </thead>
              <tbody>
                <tr className="prices__free">
                  <th scope="row">{P.upTo} <b>{count(FREE_LIMIT, lang)}</b></th>
                  <td colSpan={2}>{P.free}<small>{P.freeNote}</small></td>
                </tr>
                {PLANS.map((p) => (
                  <tr key={p.limit}>
                    <th scope="row">{P.upTo} <b>{count(p.limit, lang)}</b></th>
                    <td data-label={P.month}>{money(p.month, lang)}</td>
                    <td data-label={P.year}>{money(yearly(p.month), lang)}</td>
                  </tr>
                ))}
                <tr>
                  <th scope="row">{P.over} <b>{count(last, lang)}</b></th>
                  <td colSpan={2}>{P.quote}</td>
                </tr>
              </tbody>
            </table>
            <p className="pricing__net">{P.net}</p>
          </div>
        </div>
        <ul className="pricing__facts" data-reveal>
          {P.facts.map(([h, b]) => <li key={h}><h3>{h}</h3><p>{b}</p></li>)}
        </ul>
        <p className="pricing__more">
          <a href={LEGAL_URL[lang].community}>{P.community}</a>
          <a href={LEGAL_URL[lang].agreement}>{P.agreement}</a>
          <span>{P.personal} <a href="#license">{P.personalLink}</a></span>
        </p>
      </div>
    </section>
  );
}
