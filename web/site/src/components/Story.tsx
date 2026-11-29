// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// "After the release" as a pipeline. Five stages of one installation (download,
// deploy, runtime, rollback, expiry) run left to right like a CI pipeline; under
// it, what the ticket claims sits next to what the evidence says for each node.
//
// Performance: the active stage changes only when a step crosses the middle of
// the viewport (IntersectionObserver), so React renders 5 times per pass, not
// once per scroll frame. Everything else is CSS transitions on opacity,
// transform and colour. No autoplay (docs/11: no automatic carousels).
import { useEffect, useRef, useState } from 'react';
import type { Copy } from '../i18n';
import { aggregate, type InstallationSnapshot, type NodeState, type Reason } from '../demo/ledger';
import { Status } from './Status';

type Kind = 'download' | 'pipeline' | 'runtime' | 'change' | 'expiry';
interface Beat { kind: Kind; day: number; targets: number[]; nodes: NodeState[]; validity: number[] }

// Node states after each event. Validated against the aggregation rules in tests.
export const beats: Beat[] = [
  { kind: 'download', day: 0, targets: [], nodes: ['unknown', 'unknown', 'unknown'], validity: [0, 0, 0] },
  { kind: 'pipeline', day: 2, targets: [0, 1, 2], nodes: ['pending', 'pending', 'pending'], validity: [0, 0, 0] },
  { kind: 'runtime', day: 5, targets: [0, 1, 2], nodes: ['fixed', 'fixed', 'fixed'], validity: [1, 1, 1] },
  { kind: 'change', day: 9, targets: [1], nodes: ['fixed', 'affected', 'fixed'], validity: [0.88, 0, 0.88] },
  { kind: 'expiry', day: 40, targets: [2], nodes: ['fixed', 'affected', 'stale'], validity: [0.35, 0, 0] },
];

export function beatInstallation(b: Beat): InstallationSnapshot {
  return {
    id: 'story', customer: 'C', scopeConfirmed: true,
    nodes: b.nodes.map((s, i) => ({ id: `n${i}`, state: s, reason: reasonFor(s) })),
  };
}

/** The evidence behind each node state in this story. */
function reasonFor(s: NodeState): Reason {
  switch (s) {
    case 'pending': return 'deployNoRuntime';
    case 'fixed': return 'runtimeFixed';
    case 'affected': return 'rollback';
    case 'stale': return 'expired';
    default: return 'downloadOnly';
  }
}

function Odometer({ value }: { value: number }) {
  const digits = String(value).padStart(2, '0').split('');
  return (
    <span className="odo" aria-hidden="true">
      {digits.map((d, i) => (
        <span className="odo__col" key={i}>
          <span className="odo__strip" style={{ transform: `translateY(${-Number(d) * 10}%)` }}>
            {Array.from({ length: 10 }, (_, n) => <span key={n}>{n}</span>)}
          </span>
        </span>
      ))}
    </span>
  );
}

export default function Story({ t }: { t: Copy }) {
  const [idx, setIdx] = useState(0);
  const stepsRef = useRef<(HTMLLIElement | null)[]>([]);

  useEffect(() => {
    const els = stepsRef.current.filter((e): e is HTMLLIElement => !!e);
    if (!('IntersectionObserver' in window) || els.length === 0) return;
    const io = new IntersectionObserver(
      (entries) => {
        for (const en of entries) if (en.isIntersecting) setIdx(Number((en.target as HTMLElement).dataset.i));
      },
      { rootMargin: '-45% 0px -50% 0px' },
    );
    els.forEach((e) => io.observe(e));
    return () => io.disconnect();
  }, []);

  const go = (i: number) => {
    setIdx(i);
    const el = stepsRef.current[i];
    // On wide screens the steps are a scroll list; bring the chosen one to the middle.
    if (el && el.offsetParent && window.matchMedia('(min-width: 1000px)').matches) {
      el.scrollIntoView({ block: 'center', behavior: window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' });
    }
  };

  const beat = beats[idx]!;
  const inst = aggregate(beatInstallation(beat));
  const s = t.story;
  const step = s.steps[idx]!;

  return (
    <section id="story" className="flow" aria-labelledby="story-title">
      <div className="wrap flow__grid">
        <div className="flow__copy">
          <p className="eyebrow">{s.eyebrow}</p>
          <h2 id="story-title">{s.title}</h2>
          <ol className="flow__steps">
            {s.steps.map((st, i) => (
              <li
                key={st.tag}
                data-i={i}
                ref={(el) => { stepsRef.current[i] = el; }}
                className={`flow__step${i === idx ? ' is-active' : ''}${i < idx ? ' is-past' : ''}`}
              >
                <p className="flow__steptag mono">{s.dayShort(beats[i]!.day)} · {st.tag}</p>
                <p className="flow__steptitle">{st.title}</p>
                <p className="flow__stepbody">{st.body}</p>
              </li>
            ))}
          </ol>
        </div>

        <div className="flow__aside">
          <div className={`flow__panel flow__panel--${inst}`}>
            <div className="flow__head">
              <div>
                <p className="flow__inst">{s.installation}</p>
                <p className="flow__daylabel">{s.dayLabel}</p>
              </div>
              <Odometer value={beat.day} />
              <span className="demo-badge">{t.app.demo}</span>
            </div>

            <ol className="pipe" aria-label={s.pipelineLabel} style={{ '--p': idx / (beats.length - 1) } as React.CSSProperties}>
              {s.steps.map((st, i) => (
                <li key={st.tag} className={`pipe__stage pipe__stage--${beats[i]!.kind}${i === idx ? ' is-active' : ''}${i < idx ? ' is-done' : ''}`}>
                  <button type="button" onClick={() => go(i)} aria-current={i === idx ? 'step' : undefined}>
                    <span className="pipe__dot" aria-hidden="true" />
                    <span className="pipe__tag mono">{st.tag}</span>
                    <span className="pipe__day mono">{s.dayShort(beats[i]!.day)}</span>
                  </button>
                </li>
              ))}
            </ol>

            {/* Narrow screens have no scroll list: the active step's text lives in the panel. */}
            <div className="flow__now" aria-live="polite">
              <p className="flow__steptitle">{step.title}</p>
              <p className="flow__stepbody">{step.body}</p>
            </div>

            <div className="claim">
              <span className="claim__label mono">{s.claimLabel}</span>
              <span className="claim__value" key={`c${idx}`}>{s.claims[idx]}</span>
            </div>

            <div className="evid" role="table" aria-label={s.evidenceLabel}>
              <div className="evid__row evid__row--head" role="row">
                <span role="columnheader">{s.nodeLabel}</span>
                <span role="columnheader">{s.evidenceLabel}</span>
              </div>
              {beat.nodes.map((state, i) => (
                <div className={`evid__row${beat.targets.includes(i) ? ' is-hit' : ''}`} role="row" key={i}>
                  <span role="cell" className="evid__node mono">{s.nodes[i]}</span>
                  <span role="cell" className="evid__verdict" key={`${idx}-${state}`}>
                    <Status state={state} t={t} compact />
                    <span className="evid__why">{t.reasons[reasonFor(state)]}</span>
                  </span>
                </div>
              ))}
            </div>

            <div className="flow__result">
              <span className="mono">{s.result}</span>
              <Status state={inst} t={t} />
            </div>
          </div>
        </div>
      </div>
    </section>
  );
}
