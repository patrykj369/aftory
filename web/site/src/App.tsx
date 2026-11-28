// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useId, useMemo, useState } from 'react';
import { copy, detectLang, saveLang, type Copy, type Lang } from './i18n';
import { aggregate, steps, summarize, type InstallationState } from './demo/ledger';
import { demoActions, demoGaps, plan } from './demo/planner';
import aftermark from '../../../assets/aftermark.svg';
import afiSus from '../../../assets/mascot/afi-sus.svg';
import afiIdle from '../../../assets/afi.svg';

const stateOrder: InstallationState[] = ['affected', 'conflict', 'unknown', 'stale', 'pending', 'partial', 'fixed'];

export function StatusIcon({ state }: { state: InstallationState }) {
  const common = { width: 14, height: 14, viewBox: '0 0 16 16', 'aria-hidden': true, focusable: false } as const;
  switch (state) {
    case 'affected':
      return (
        <svg {...common}><path d="M8 1.5 15 14H1L8 1.5Z" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinejoin="round" /><path d="M8 6v4M8 11.6v.4" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" /></svg>
      );
    case 'fixed':
      return (
        <svg {...common}><circle cx="8" cy="8" r="6.4" fill="none" stroke="currentColor" strokeWidth="1.6" /><path d="m5 8.2 2 2 4-4.3" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" /></svg>
      );
    case 'pending':
      return (
        <svg {...common}><circle cx="8" cy="8" r="6.4" fill="none" stroke="currentColor" strokeWidth="1.6" /><path d="M8 4.6V8l2.2 1.6" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" /></svg>
      );
    case 'stale':
      return (
        <svg {...common}><path d="M4 2h8M4 14h8M5 2c0 3 6 3 6 6s-6 3-6 6M11 2c0 3-6 3-6 6s6 3 6 6" fill="none" stroke="currentColor" strokeWidth="1.4" strokeLinecap="round" /></svg>
      );
    case 'conflict':
      return (
        <svg {...common}><path d="M2 5h10l-2.5-2.5M14 11H4l2.5 2.5" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" /></svg>
      );
    case 'partial':
      return (
        <svg {...common}><circle cx="8" cy="8" r="6.4" fill="none" stroke="currentColor" strokeWidth="1.6" strokeDasharray="2.6 2.2" /></svg>
      );
    default:
      return (
        <svg {...common}><circle cx="8" cy="8" r="6.4" fill="none" stroke="currentColor" strokeWidth="1.6" /><path d="M6.3 6.2a1.8 1.8 0 1 1 2.5 1.7c-.5.2-.8.6-.8 1.1v.3M8 11.4v.4" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" /></svg>
      );
  }
}

function Status({ state, t }: { state: InstallationState; t: Copy }) {
  return (
    <span className={`status status--${state}`}>
      <StatusIcon state={state} />
      {t.states[state]}
    </span>
  );
}

function Ledger({ t }: { t: Copy }) {
  const [index, setIndex] = useState(0);
  const step = steps[index]!;
  const summary = useMemo(() => summarize(step), [step]);
  const sliderId = useId();
  return (
    <section className="ledger" aria-labelledby={`${sliderId}-title`}>
      <header className="ledger__head">
        <div>
          <p className="ledger__title" id={`${sliderId}-title`}>{t.ledger.title}</p>
          <p className="ledger__meta mono">{t.ledger.vuln} · {t.ledger.fixedIn}</p>
        </div>
        <span className="demo-badge">{t.ledger.demo}</span>
      </header>

      <div className="ledger__timeline">
        <p className="ledger__label" id={`${sliderId}-days`}>{t.ledger.dayLabel}</p>
        <div className="ledger__days" role="group" aria-labelledby={`${sliderId}-days`}>
          {steps.map((s, i) => (
            <button
              key={s.day}
              type="button"
              className="day"
              aria-pressed={i === index}
              onClick={() => setIndex(i)}
            >
              {t.ledger.day(s.day)}
            </button>
          ))}
        </div>
      </div>

      <div className="ledger__table" role="table" aria-label={t.ledger.title}>
        <div className="ledger__row ledger__row--head" role="row">
          <span role="columnheader">{t.ledger.installation}</span>
          <span role="columnheader">{t.ledger.status}</span>
          <span role="columnheader">{t.ledger.nodes}</span>
        </div>
        {step.installations.map((inst) => {
          const agg = aggregate(inst);
          return (
            <div className="ledger__row" role="row" key={inst.id}>
              <span role="cell" className="ledger__customer">
                {t.ledger.customer(inst.customer)}
                {!inst.scopeConfirmed && <small>{t.ledger.scopeOpen}</small>}
              </span>
              <span role="cell"><Status state={agg} t={t} /></span>
              <span role="cell" className="ledger__nodes">
                {inst.nodes.map((n) => (
                  <span key={n.id} className={`node node--${n.state}`}>
                    <StatusIcon state={n.state} />
                    <span className="mono">{n.id}</span>
                    <span className="node__reason">{t.reasons[n.reason]}</span>
                  </span>
                ))}
              </span>
            </div>
          );
        })}
      </div>

      <p className="ledger__note" aria-live="polite">{t.ledger.note(step.day)}</p>

      <dl className="ledger__summary" aria-label={t.ledger.summary}>
        {stateOrder.filter((s) => summary[s] > 0).map((s) => (
          <div key={s}>
            <dt><Status state={s} t={t} /></dt>
            <dd>{summary[s]}/{step.installations.length}</dd>
          </div>
        ))}
      </dl>
    </section>
  );
}

function Planner({ t }: { t: Copy }) {
  const [budget, setBudget] = useState(60);
  const [contact, setContact] = useState(true);
  const result = useMemo(
    () => plan({ gaps: demoGaps, actions: demoActions, budget, allowContact: contact }),
    [budget, contact],
  );
  const budgetId = useId();
  return (
    <div className="planner">
      <div className="planner__controls">
        <div className="field">
          <label htmlFor={budgetId}>
            {t.planner.budget} <strong className="mono">{t.planner.minutes(budget)}</strong>
          </label>
          <input id={budgetId} type="range" min={0} max={120} step={5} value={budget} onChange={(e) => setBudget(Number(e.target.value))} />
        </div>
        <label className="toggle">
          <input type="checkbox" checked={contact} onChange={(e) => setContact(e.target.checked)} />
          <span className="toggle__track" aria-hidden="true" />
          {t.planner.contact}
        </label>
        <dl className="planner__kpis" aria-live="polite">
          <div><dt>{t.planner.gaps}</dt><dd className="mono">{result.covered.length}/{demoGaps.length}</dd></div>
          <div><dt>{t.planner.cost}</dt><dd className="mono">{t.planner.minutes(result.minutes)}</dd></div>
          <div><dt>{t.planner.mode}</dt><dd className="mono">{t.planner.optimal}</dd></div>
        </dl>
      </div>

      <div className="planner__result">
        <ul className="actions" aria-label={t.planner.chosen}>
          {demoActions.map((a) => {
            const chosen = result.selected.includes(a.id);
            const excluded = a.needsContact && !contact;
            return (
              <li key={a.id} className={`action${chosen ? ' action--chosen' : ''}${excluded ? ' action--excluded' : ''}`}>
                <span className="action__mark" aria-hidden="true">{chosen ? '✓' : ''}</span>
                <span className="action__body">
                  <span className="action__name">{t.planner.actions[a.id]}</span>
                  <span className="action__meta">
                    <span className="mono">{t.planner.minutes(a.minutes)}</span> · {t.planner.covers(a.covers.length)}
                    {excluded && <> · {t.planner.excluded}</>}
                  </span>
                </span>
                <span className="sr-only">{chosen ? t.planner.chosen : t.planner.notChosen}</span>
              </li>
            );
          })}
        </ul>
        <div className="gaps">
          <p className="gaps__title">{t.planner.uncovered}</p>
          {result.uncovered.length === 0 ? (
            <p className="gaps__none">{t.planner.none}</p>
          ) : (
            <ul>
              {result.uncovered.map((g) => (
                <li key={g}><StatusIcon state="unknown" /> {t.planner.gapNames[g]}</li>
              ))}
            </ul>
          )}
        </div>
      </div>
      <p className="fineprint">{t.planner.disclaimer}</p>
    </div>
  );
}

function Section({ id, eyebrow, title, lead, children, className = '' }: {
  id: string; eyebrow: string; title: string; lead?: string; children: React.ReactNode; className?: string;
}) {
  return (
    <section id={id} className={`section ${className}`} aria-labelledby={`${id}-title`}>
      <div className="section__intro">
        <p className="eyebrow">{eyebrow}</p>
        <h2 id={`${id}-title`}>{title}</h2>
        {lead && <p className="lead">{lead}</p>}
      </div>
      {children}
    </section>
  );
}

export default function App() {
  const [lang, setLang] = useState<Lang>(detectLang);
  const t = copy[lang];

  useEffect(() => {
    document.documentElement.lang = lang;
    document.title = t.meta.title;
    document.querySelector('meta[name="description"]')?.setAttribute('content', t.meta.description);
    saveLang(lang);
  }, [lang, t]);

  const other: Lang = lang === 'en' ? 'pl' : 'en';

  return (
    <>
      <a className="skip" href="#main">{t.skip}</a>
      <header className="topbar">
        <div className="wrap topbar__inner">
          <a className="brand" href="#top" aria-label="Aftory">
            <img src={aftermark} alt="" width={26} height={26} />
            <span>aftory</span>
          </a>
          <nav aria-label={t.nav.label} className="nav">
            <a href="#proof">{t.nav.proof}</a>
            <a href="#flow">{t.nav.flow}</a>
            <a href="#planner">{t.nav.planner}</a>
            <a href="#faq">{t.nav.faq}</a>
            <a href="#license">{t.nav.license}</a>
          </nav>
          <button
            type="button"
            className="lang"
            onClick={() => setLang(other)}
            aria-label={`${t.langSwitch.label}: ${t.langSwitch.other}`}
            lang={other}
          >
            {t.langSwitch.otherShort}
          </button>
        </div>
      </header>

      <main id="main">
        <section className="hero wrap" id="top" aria-labelledby="hero-title">
          <div className="hero__copy">
            <p className="stage"><span className="stage__dot" aria-hidden="true" />{t.stage}</p>
            <p className="eyebrow">{t.hero.kicker}</p>
            <h1 id="hero-title">
              <span>{t.hero.title[0]}</span>{' '}
              <span className="hero__after">{t.hero.title[1]}</span>
            </h1>
            <p className="lead">{t.hero.lead}</p>
            <div className="cta">
              <a className="btn btn--primary" href="#flow">{t.hero.primary}</a>
              <a className="btn btn--ghost" href="#proof">{t.hero.secondary}</a>
            </div>
            <ul className="hero__points">
              {t.hero.points.map((p) => <li key={p}>{p}</li>)}
            </ul>
          </div>
          <Ledger t={t} />
        </section>

        <div className="wrap">
          <Section id="proof" eyebrow={t.proof.eyebrow} title={t.proof.title} lead={t.proof.lead}>
            <div className="proof">
              <div className="proof__table" role="table" aria-label={t.proof.title}>
                <div className="proof__row proof__row--head" role="row">
                  <span role="columnheader">{t.proof.colSignal}</span>
                  <span role="columnheader">{t.proof.colMeans}</span>
                  <span role="columnheader">{t.proof.colConfirms}</span>
                </div>
                {t.proof.rows.map(([signal, means, confirms], i) => {
                  const level = i === t.proof.rows.length - 1 ? 'yes' : i === t.proof.rows.length - 2 ? 'maybe' : 'no';
                  return (
                    <div className={`proof__row proof__row--${level}`} role="row" key={signal}>
                      <span role="cell" className="proof__signal">{signal}</span>
                      <span role="cell" className="proof__means">{means}</span>
                      <span role="cell" className="proof__verdict">{confirms}</span>
                    </div>
                  );
                })}
              </div>
              <aside className="afi-note">
                <img src={afiSus} alt="" width={88} height={88} />
                <div>
                  <p className="afi-note__title">{t.proof.afiTitle}</p>
                  <p>{t.proof.afiBody}</p>
                </div>
              </aside>
            </div>
          </Section>

          <Section id="flow" eyebrow={t.flow.eyebrow} title={t.flow.title} lead={t.flow.lead}>
            <ol className="flow">
              {t.flow.steps.map((s, i) => (
                <li key={s.title} className="flow__step">
                  <span className="flow__num mono" aria-hidden="true">{String(i + 1).padStart(2, '0')}</span>
                  <div>
                    <h3>{s.title}</h3>
                    <p>{s.body}</p>
                    <code className="flow__code">{s.code}</code>
                  </div>
                </li>
              ))}
            </ol>
          </Section>

          <Section id="planner" eyebrow={t.planner.eyebrow} title={t.planner.title} lead={t.planner.lead}>
            <Planner t={t} />
          </Section>

          <Section id="roles" eyebrow={t.roles.eyebrow} title={t.roles.title}>
            <div className="roles" role="table" aria-label={t.roles.title}>
              <div className="roles__row roles__row--head" role="row">
                <span role="columnheader">{t.roles.colRole}</span>
                <span role="columnheader">{t.roles.colQuestion}</span>
                <span role="columnheader">{t.roles.colAnswer}</span>
              </div>
              {t.roles.rows.map(([role, q, a]) => (
                <div className="roles__row" role="row" key={role}>
                  <span role="cell" className="roles__role">{role}</span>
                  <span role="cell" className="roles__q">“{q}”</span>
                  <span role="cell">{a}</span>
                </div>
              ))}
            </div>
          </Section>

          <Section id="fit" eyebrow={t.fit.eyebrow} title={t.fit.title} lead={t.fit.lead}>
            <div className="fit">
              <div>
                <h3>{t.fit.mvp}</h3>
                <ul className="ticks">{t.fit.mvpItems.map((x) => <li key={x}>{x}</li>)}</ul>
              </div>
              <div>
                <h3>{t.fit.later}</h3>
                <ul className="ticks ticks--muted">{t.fit.laterItems.map((x) => <li key={x}>{x}</li>)}</ul>
              </div>
            </div>
            <p className="never">{t.fit.never}</p>
          </Section>

          <Section id="faq" eyebrow={t.faq.eyebrow} title={t.faq.title} className="section--split">
            <div className="faq">
              {t.faq.items.map(([q, a]) => (
                <details key={q}>
                  <summary>{q}</summary>
                  <p>{a}</p>
                </details>
              ))}
            </div>
          </Section>

          <Section id="license" eyebrow={t.license.eyebrow} title={t.license.title} lead={t.license.body}>
            <div className="license">
              <div>
                <h3>{t.license.free}</h3>
                <ul className="ticks">{t.license.freeItems.map((x) => <li key={x}>{x}</li>)}</ul>
              </div>
              <div>
                <h3>{t.license.paid}</h3>
                <ul className="ticks ticks--muted">{t.license.paidItems.map((x) => <li key={x}>{x}</li>)}</ul>
              </div>
            </div>
            <p className="fineprint">{t.license.note}</p>
          </Section>
        </div>
      </main>

      <footer className="footer">
        <div className="wrap footer__inner">
          <div className="footer__brand">
            <img src={afiIdle} alt="" width={56} height={56} />
            <div>
              <p className="footer__word">aftory</p>
              <p className="footer__tagline">{t.footer.tagline}</p>
            </div>
          </div>
          <div className="footer__meta">
            <p>{t.footer.status}</p>
            <p>{t.footer.demo}</p>
            <p>{t.footer.license}</p>
            <a href="#top">{t.footer.top} ↑</a>
          </div>
        </div>
      </footer>
    </>
  );
}
