// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The price list for companies. The reader sets how many installations run at
// their customers; the price rolls to its value, the band of a thousand squares
// fills and the matching row of the full list is marked. On arrival the slider
// makes one run through the whole list by itself and stops as soon as the
// reader takes it. Amounts come from prices.ts (docs/79 §3a); without
// JavaScript the complete table is still there.
import { memo, useCallback, useEffect, useId, useLayoutEffect, useRef, useState } from 'react';
import type { Copy, Lang } from '../i18n';
import { HAS_RELEASE, LEGAL_URL } from '../links';
import { count, countAt, FREE_LIMIT, LAST_LIMIT, money, planFor, PLANS, positionOf, STOPS, yearly } from '../prices';
import { CONTACT_EVENT } from './ContactAfi';
import PriceBand from './PriceBand';
import Rolling from './Rolling';
import SplitTitle from './SplitTitle';

const START = 40;
const RUN_UP = 1700, HOLD = 350, RUN_BACK = 1300;
const inOut = (k: number) => (k < 0.5 ? 4 * k ** 3 : 1 - (-2 * k + 2) ** 3 / 2);
// useLayoutEffect has nothing to measure in the prerender and would only warn there
const useIsoLayoutEffect = typeof document === 'undefined' ? useEffect : useLayoutEffect;

const PriceTable = memo(function PriceTable({ t, lang, active, byYear, onPick }: { t: Copy; lang: Lang; active: number; byYear: boolean; onPick: (n: number) => void }) {
  const P = t.pricing;
  const box = useRef<HTMLDivElement | null>(null);
  const mark = useRef<HTMLElement | null>(null);
  useIsoLayoutEffect(() => {
    const el = box.current, m = mark.current;
    if (!el || !m) return;
    const place = () => {
      const row = el.querySelectorAll<HTMLElement>('tbody tr')[active];
      if (!row) return;
      m.style.transform = `translateY(${row.offsetTop}px)`;
      m.style.height = `${row.offsetHeight}px`;
    };
    place();
    const ro = new ResizeObserver(place);
    ro.observe(el);
    return () => ro.disconnect();
  }, [active, lang]);
  const row = (i: number) => ({ className: i === active ? 'is-on' : undefined, style: { '--i': i } as React.CSSProperties });
  return (
    <div className="prices__box" ref={box} data-reveal>
      <i className="prices__mark" ref={mark} aria-hidden="true" />
      <table className={`prices${byYear ? ' is-year' : ''}`} aria-labelledby="pricing-title">
        <thead>
          <tr>{P.cols.map((c) => <th scope="col" key={c}>{c}</th>)}</tr>
        </thead>
        <tbody>
          <tr {...row(0)} onClick={() => onPick(FREE_LIMIT)}>
            <th scope="row">{P.upTo} <b>{count(FREE_LIMIT, lang)}</b></th>
            <td colSpan={2}>{P.free}<small>{P.freeNote}</small></td>
          </tr>
          {PLANS.map((p, i) => (
            <tr key={p.limit} {...row(i + 1)} onClick={() => onPick(p.limit)}>
              <th scope="row">{P.upTo} <b>{count(p.limit, lang)}</b></th>
              <td data-label={P.month}>{money(p.month, lang)}</td>
              <td data-label={P.year}>{money(yearly(p.month), lang)}</td>
            </tr>
          ))}
          <tr {...row(PLANS.length + 1)} onClick={() => onPick(LAST_LIMIT + 1)}>
            <th scope="row">{P.over} <b>{count(LAST_LIMIT, lang)}</b></th>
            <td colSpan={2}>{P.quote}</td>
          </tr>
        </tbody>
      </table>
      <p className="pricing__net">{P.net}</p>
    </div>
  );
});

export default function Pricing({ t, lang }: { t: Copy; lang: Lang }) {
  const P = t.pricing;
  const [pos, setPos] = useState(() => positionOf(START));
  const [byYear, setByYear] = useState(false);
  const band = useRef<HTMLDivElement | null>(null);
  const run = useRef(0);
  const slider = useId();
  const n = countAt(pos);
  const plan = planFor(n);

  /** The reader takes over: the run on arrival ends at once and does not come back. */
  const take = useCallback((p: number) => { cancelAnimationFrame(run.current); run.current = -1; setPos(p); }, []);
  const pick = useCallback((count: number) => take(positionOf(count)), [take]);

  useEffect(() => {
    const el = band.current;
    if (!el || run.current < 0 || window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
    if (el.getBoundingClientRect().top > window.innerHeight) setPos(0);
    const top = positionOf(LAST_LIMIT), rest = positionOf(START);
    const io = new IntersectionObserver(([e]) => {
      if (!e?.isIntersecting) return;
      io.disconnect();
      if (run.current < 0) return;
      let t0 = 0;
      const step = (now: number) => {
        t0 ||= now;
        const at = now - t0;
        if (at < RUN_UP) setPos(top * inOut(at / RUN_UP));
        else if (at < RUN_UP + HOLD) setPos(top);
        else setPos(top + (rest - top) * inOut(Math.min(1, (at - RUN_UP - HOLD) / RUN_BACK)));
        run.current = at < RUN_UP + HOLD + RUN_BACK ? requestAnimationFrame(step) : -1;
      };
      run.current = requestAnimationFrame(step);
    }, { threshold: 0.35 }); // the band comes last, so by then the slider and the price are on screen too
    io.observe(el);
    return () => { io.disconnect(); if (run.current > 0) cancelAnimationFrame(run.current); };
  }, []);

  const over = n > LAST_LIMIT;
  const amount = plan.month === null ? null : byYear ? yearly(plan.month) : plan.month;
  const price = amount === null ? P.quote : amount === 0 ? P.free : money(amount, lang);
  const per = amount ? (byYear ? P.perYear : P.perMonth) : amount === 0 ? P.freeNote : '';
  const each = byYear && amount ? P.eachMonth.replace('{x}', money(amount / 12, lang)) : '';
  const shown = over ? `${count(LAST_LIMIT, lang)}+` : count(n, lang);

  return (
    <section id="pricing" className="section pricing" aria-labelledby="pricing-title">
      <div className="wrap">
        <div className="pricing__grid">
          <div className="pricing__main">
            <SplitTitle id="pricing-title" text={P.title} />
            <p className="pricing__lead" data-reveal>{P.lead}</p>
            <div className="pcalc" data-reveal>
              <div className="pcalc__top">
                <label htmlFor={slider}>{P.ask}</label>
                <output htmlFor={slider} className="pcalc__n">{shown}</output>
              </div>
              <input id={slider} type="range" min={0} max={100} step={0.5} value={pos} onChange={(e) => take(Number(e.target.value))}
                aria-valuetext={`${over ? `${P.over} ${count(LAST_LIMIT, lang)}` : shown}: ${price}${per && `, ${per}`}`} style={{ '--fill': `${pos}%` } as React.CSSProperties} />
              <div className="pcalc__stops">
                {STOPS.slice(1, -1).map(([at, c]) => (
                  <button type="button" key={c} style={{ '--at': at } as React.CSSProperties} className={n === c ? 'is-on' : undefined} aria-label={`${P.upTo} ${count(c, lang)}`} onClick={() => take(at)}>{count(c, lang)}</button>
                ))}
              </div>
              <div className="pcalc__bill" role="group" aria-label={P.billing}>
                <i aria-hidden="true" style={{ transform: byYear ? 'translateX(100%)' : 'none' }} />
                <button type="button" aria-pressed={!byYear} onClick={() => setByYear(false)}>{P.monthly}</button>
                <button type="button" aria-pressed={byYear} onClick={() => setByYear(true)}>{P.yearly} <span>{P.less}</span></button>
              </div>
              <div className="pcalc__price">
                {amount ? <p className="pcalc__sum"><Rolling text={price} /></p> : <p className="pcalc__sum pcalc__sum--word" key={price}>{price}</p>}
                <p className="pcalc__per">{per}{each && <span key={each}>{each}</span>}</p>
              </div>
            </div>
            <div className="pricing__cta" data-reveal>
              <button type="button" className="btn btn--primary" onClick={() => window.dispatchEvent(new Event(CONTACT_EVENT))}>{P.write}</button>
              {!HAS_RELEASE && <p className="pricing__pending">{P.pending}</p>}
            </div>
          </div>
          <div className="pricing__band" ref={band} data-reveal>
            <PriceBand n={n} limit={plan.limit} onPick={pick} />
            <p>{over ? P.bandOver : P.band}</p>
          </div>
          <PriceTable t={t} lang={lang} active={plan.index} byYear={byYear} onPick={pick} />
        </div>
        <ul className="pricing__facts">
          {P.facts.map(([h, b], i) => <li key={h} data-reveal style={{ '--d': `${i * 90}ms` } as React.CSSProperties}><h3>{h}</h3><p>{b}</p></li>)}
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
