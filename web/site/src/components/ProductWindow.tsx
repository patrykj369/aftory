// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Hero product view: an app-like window that replays the demo rollout on a loop.
import { useMemo } from 'react';
import type { Copy } from '../i18n';
import { aggregate, steps, summarize } from '../demo/ledger';
import { Status } from './Status';
import { useInView, useReducedMotion, useScrollDriver, useTicker } from '../hooks/motion';
import aftermark from '../../../../assets/aftermark.svg';

const navIcons = [
  'M3 3h4v4H3zM9 3h4v4H9zM3 9h4v4H3zM9 9h4v4H9z',
  'M2 5l6-3 6 3-6 3-6-3zm0 3 6 3 6-3M2 11l6 3 6-3',
  'M2 3h12v7H2zM5 13h6M8 10v3',
  'M8 1.5 15 14H1z',
  'M2 9V6l9-3v10L2 10zM11 6c2 0 3 1 3 2s-1 2-3 2',
  'M3 2h10v12H3zM5 5h6M5 8h6M5 11h3',
  'M2 13 6 7l3 3 5-7',
];

export default function ProductWindow({ t, children }: { t: Copy; children?: React.ReactNode }) {
  const [viewRef, inView] = useInView<HTMLDivElement>();
  const reduced = useReducedMotion();
  // The window settles onto the horizon as it scrolls into place. Written straight
  // to the element's transform so scrolling never re-renders React.
  const scrollRef = useScrollDriver<HTMLDivElement>((p, el) => {
    const pw = el.firstElementChild as HTMLElement | null; // .pw-move: window and anything riding on it
    if (!pw || reduced) return;
    const k = Math.min(1, Math.max(0, (p - 0.05) / 0.35));
    pw.style.transform = `translate3d(0, ${((1 - k) * 60).toFixed(1)}px, 0) rotateX(${((1 - k) * 18).toFixed(2)}deg) scale(${(0.93 + k * 0.07).toFixed(3)})`;
  });
  const tick = useTicker(2600, inView);
  const idx = tick % steps.length;
  const step = steps[idx]!;
  const sum = useMemo(() => summarize(step), [step]);
  const feed = useMemo(() => {
    const n = t.app.events.length;
    return Array.from({ length: 5 }, (_, i) => t.app.events[(tick + n - i) % n]!);
  }, [tick, t]);

  const values = [step.installations.length, sum.fixed, sum.affected, sum.unknown + sum.partial + sum.stale + sum.pending + sum.conflict];

  return (
    <div className="pw-stage" ref={scrollRef}>
      <div className="pw-move">
      {children}
      <div className="pw" ref={viewRef}>
        <div className="pw__chrome">
          <span className="pw__dots" aria-hidden="true"><i /><i /><i /></span>
          <span className="pw__url mono">app.aftory · {t.app.org}</span>
          <span className="demo-badge">{t.app.demo}</span>
        </div>
        <div className="pw__body">
          <aside className="pw__side" aria-hidden="true">
            <img src={aftermark} alt="" width={22} height={22} />
            {t.app.nav.map((label, i) => (
              <span key={label} className={`pw__nav${i === 4 ? ' is-active' : ''}`} title={label}>
                <svg viewBox="0 0 16 16" width="16" height="16"><path d={navIcons[i]} fill="none" stroke="currentColor" strokeWidth="1.4" strokeLinejoin="round" strokeLinecap="round" /></svg>
                <span className="pw__navlabel">{label}</span>
              </span>
            ))}
          </aside>
          <div className="pw__main">
            <div className="pw__head">
              <div>
                <p className="pw__crumb">{t.app.campaign}</p>
                <p className="pw__title">{t.app.vuln}</p>
              </div>
              <div className="pw__day">
                <span className="mono">{t.app.target}</span>
                <span className="pw__daychip mono" key={idx}>{t.app.day(step.day)}</span>
              </div>
            </div>
            <div className="pw__kpis">
              {t.app.kpis.map((label, i) => (
                <div key={label} className={`kpi kpi--${i}`}>
                  <span>{label}</span>
                  <strong className="mono" key={`${idx}-${i}`}>{values[i]}</strong>
                  <i className="kpi__bar" style={{ '--w': `${(values[i]! / step.installations.length) * 100}%` } as React.CSSProperties} />
                </div>
              ))}
            </div>
            <div className="pw__grid">
              <div className="pw__table" role="table" aria-label={t.app.campaign}>
                <div className="pw__row pw__row--head" role="row">
                  {t.app.table.map((h) => <span key={h} role="columnheader">{h}</span>)}
                </div>
                {step.installations.map((inst) => {
                  const agg = aggregate(inst);
                  const why = inst.nodes.find((n) => n.state === agg) ?? inst.nodes[0]!;
                  return (
                    <div className="pw__row" role="row" key={inst.id}>
                      <span role="cell" className="pw__cust">
                        {t.app.customer(inst.customer)}
                        <span className="pw__nodes" aria-hidden="true">
                          {inst.nodes.map((n) => <i key={n.id} className={`dot dot--${n.state}`} />)}
                        </span>
                      </span>
                      <span role="cell"><Status state={agg} t={t} compact /></span>
                      <span role="cell" className="pw__why">{inst.scopeConfirmed ? t.reasons[why.reason] : t.reasons.scopeUnconfirmed}</span>
                    </div>
                  );
                })}
              </div>
              <div className="pw__feed">
                <p className="pw__feedtitle"><span className="live" aria-hidden="true" />{t.app.feed}</p>
                <ul>
                  {feed.map(([kind, node, label, verdict], i) => (
                    <li key={`${tick}-${i}`} className={`ev ev--${kind}${i === 0 ? ' ev--new' : ''}`}>
                      <span className="ev__kind mono">{kind}</span>
                      <span className="ev__label">{label}</span>
                      <span className="ev__meta mono">{node} · {verdict}</span>
                    </li>
                  ))}
                </ul>
              </div>
            </div>
          </div>
        </div>
      </div>
      </div>
      <div className="pw__glow" aria-hidden="true" />
    </div>
  );
}
