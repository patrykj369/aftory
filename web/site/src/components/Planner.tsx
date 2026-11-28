// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useId, useMemo, useState } from 'react';
import type { Copy } from '../i18n';
import { demoActions, demoGaps, plan } from '../demo/planner';
import { StatusIcon } from './Status';

export default function Planner({ t }: { t: Copy }) {
  const [budget, setBudget] = useState(60);
  const [contact, setContact] = useState(true);
  const result = useMemo(() => plan({ gaps: demoGaps, actions: demoActions, budget, allowContact: contact }), [budget, contact]);
  const budgetId = useId();
  const pct = (result.covered.length / demoGaps.length) * 100;
  return (
    <section id="planner" className="section planner-sec" aria-labelledby="planner-title">
      <div className="wrap">
        <div className="section__intro" data-reveal>
          <p className="eyebrow">{t.planner.eyebrow}</p>
          <h2 id="planner-title">{t.planner.title}</h2>
          <p className="lead">{t.planner.lead}</p>
        </div>
        <div className="planner" data-reveal>
          <div className="planner__ring" aria-hidden="true" />
          <div className="planner__controls">
            <div className="field">
              <label htmlFor={budgetId}>{t.planner.budget} <strong className="mono">{t.planner.minutes(budget)}</strong></label>
              <input id={budgetId} type="range" min={0} max={120} step={5} value={budget} onChange={(e) => setBudget(Number(e.target.value))} style={{ '--fill': `${(budget / 120) * 100}%` } as React.CSSProperties} />
            </div>
            <label className="toggle">
              <input type="checkbox" checked={contact} onChange={(e) => setContact(e.target.checked)} />
              <span className="toggle__track" aria-hidden="true" />
              {t.planner.contact}
            </label>
          </div>
          <dl className="planner__kpis" aria-live="polite">
            <div className="kpi-big">
              <dt>{t.planner.gaps}</dt>
              <dd className="mono">{result.covered.length}<small>/{demoGaps.length}</small></dd>
              <i className="meter"><b style={{ width: `${pct}%` }} /></i>
            </div>
            <div className="kpi-big"><dt>{t.planner.cost}</dt><dd className="mono">{result.minutes}<small> min</small></dd></div>
            <div className="kpi-big"><dt>{t.planner.mode}</dt><dd className="mono kpi-opt">{t.planner.optimal}</dd></div>
          </dl>
          <div className="planner__result">
            <ul className="actions" aria-label={t.planner.chosen}>
              {demoActions.map((a) => {
                const chosen = result.selected.includes(a.id);
                const excluded = a.needsContact && !contact;
                return (
                  <li key={a.id} className={`action${chosen ? ' action--chosen' : ''}${excluded ? ' action--excluded' : ''}`}>
                    <span className="action__mark" aria-hidden="true">
                      <svg viewBox="0 0 16 16" width="12" height="12"><path d="m3.5 8.4 3 3 6-6.6" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" /></svg>
                    </span>
                    <span className="action__body">
                      <span className="action__name">{t.planner.actions[a.id]}</span>
                      <span className="action__meta"><span className="mono">{t.planner.minutes(a.minutes)}</span> · {t.planner.covers(a.covers.length)}{excluded && <> · {t.planner.excluded}</>}</span>
                    </span>
                    <span className="action__gaps" aria-hidden="true">
                      {demoGaps.map((g) => <i key={g.id} className={a.covers.includes(g.id) ? 'on' : ''} />)}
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
                <ul>{result.uncovered.map((g) => <li key={g}><StatusIcon state="unknown" /> {t.planner.gapNames[g]}</li>)}</ul>
              )}
            </div>
          </div>
          <p className="fineprint">{t.planner.disclaimer}</p>
        </div>
      </div>
    </section>
  );
}
