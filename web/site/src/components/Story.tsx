// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Sticky scrollytelling: one installation, three nodes, five events.
import type { Copy } from '../i18n';
import { aggregate, type NodeState, type InstallationSnapshot } from '../demo/ledger';
import { Status, StatusIcon } from './Status';
import { useReducedMotion, useScrollProgress } from '../hooks/motion';

type Kind = 'download' | 'pipeline' | 'runtime' | 'change' | 'expiry';
interface Beat { kind: Kind; targets: number[]; nodes: NodeState[] }

// Node states after each event. Validated against the aggregation rules in tests.
export const beats: Beat[] = [
  { kind: 'download', targets: [], nodes: ['unknown', 'unknown', 'unknown'] },
  { kind: 'pipeline', targets: [0, 1, 2], nodes: ['pending', 'pending', 'pending'] },
  { kind: 'runtime', targets: [0, 1, 2], nodes: ['fixed', 'fixed', 'fixed'] },
  { kind: 'change', targets: [1], nodes: ['fixed', 'affected', 'fixed'] },
  { kind: 'expiry', targets: [2], nodes: ['fixed', 'affected', 'stale'] },
];

export function beatInstallation(b: Beat): InstallationSnapshot {
  return {
    id: 'story', customer: 'C', scopeConfirmed: true,
    nodes: b.nodes.map((s, i) => ({ id: `n${i}`, state: s, reason: 'noSource' })),
  };
}

const NODE_Y = [70, 160, 250];

export default function Story({ t }: { t: Copy }) {
  const [ref, p] = useScrollProgress<HTMLElement>('sticky');
  const reduced = useReducedMotion();
  const idx = Math.min(beats.length - 1, Math.floor(p * beats.length * 0.999));
  const beat = beats[idx]!;
  const inst = aggregate(beatInstallation(beat));
  const bounce = beat.kind === 'download';

  return (
    <section id="story" className="story" ref={ref} aria-labelledby="story-title" style={{ '--beats': beats.length } as React.CSSProperties}>
      <div className="story__sticky">
        <div className="wrap story__grid">
          <div className="story__copy">
            <p className="eyebrow">{t.story.eyebrow}</p>
            <h2 id="story-title">{t.story.title}</h2>
            <ol className="story__steps">
              {t.story.steps.map((s, i) => (
                <li key={s.tag} className={i === idx ? 'is-active' : i < idx ? 'is-past' : ''} aria-current={i === idx ? 'step' : undefined}>
                  <span className="story__tag mono">{String(i + 1).padStart(2, '0')} · {s.tag}</span>
                  <p className="story__title">{s.title}</p>
                  <p className="story__body">{s.body}</p>
                </li>
              ))}
            </ol>
            <div className="story__progress" aria-hidden="true"><i style={{ transform: `scaleX(${p})` }} /></div>
          </div>

          <div className="story__viz">
            <div className="story__card">
              <div className="story__cardhead">
                <span className="mono">{t.story.installation}</span>
                <Status state={inst} t={t} />
              </div>
              <svg viewBox="0 0 520 320" className="story__svg" role="img" aria-label={`${t.story.steps[idx]!.title} ${t.states[inst]}`}>
                <defs>
                  <linearGradient id="wire" x1="0" x2="1">
                    <stop offset="0" stopColor="#d1ee91" stopOpacity="0.1" />
                    <stop offset="1" stopColor="#d1ee91" stopOpacity="0.6" />
                  </linearGradient>
                  <filter id="soft" x="-50%" y="-50%" width="200%" height="200%"><feGaussianBlur stdDeviation="6" /></filter>
                </defs>
                {/* source */}
                <g className={`src src--${beat.kind}`} key={`src-${idx}`}>
                  <rect x="16" y="130" width="130" height="60" rx="14" />
                  <text x="81" y="156" textAnchor="middle" className="src__k">{t.story.steps[idx]!.tag}</text>
                  <text x="81" y="175" textAnchor="middle" className="src__s">{t.story.source}</text>
                </g>
                {NODE_Y.map((y, i) => {
                  const path = `M146 160 C 230 160, 250 ${y}, 330 ${y}`;
                  const active = beat.targets.includes(i) || (bounce && i === 1);
                  return (
                    <g key={i}>
                      <path d={path} className={`wire${active ? ' wire--on' : ''}`} />
                      {active && !reduced && (
                        <circle r="6" className={`packet packet--${beat.kind}`} key={`pk-${idx}-${i}`}>
                          <animateMotion dur={bounce ? '1.6s' : '1.1s'} repeatCount="indefinite" path={path} keyPoints={bounce ? '0;0.75;0' : '0;1'} keyTimes={bounce ? '0;0.6;1' : '0;1'} calcMode="linear" />
                        </circle>
                      )}
                    </g>
                  );
                })}
                {NODE_Y.map((y, i) => {
                  const s = beat.nodes[i]!;
                  return (
                    <g key={`n${i}`} className={`nd nd--${s}`} transform={`translate(330 ${y - 30})`}>
                      <rect width="174" height="60" rx="14" className="nd__box" />
                      <circle cx="28" cy="30" r="16" className="nd__halo" filter="url(#soft)" />
                      <circle cx="28" cy="30" r="9" className="nd__dot" />
                      <text x="50" y="26" className="nd__name">{t.story.nodes[i]}</text>
                      <text x="50" y="44" className="nd__state">{t.states[s]}</text>
                    </g>
                  );
                })}
                {bounce && <text x="238" y="120" textAnchor="middle" className="bounce mono">download ≠ runtime</text>}
              </svg>
              <div className="story__legend">
                {beat.nodes.map((s, i) => (
                  <span key={i} className={`node node--${s}`}><StatusIcon state={s} /> <span className="mono">{t.story.nodes[i]}</span></span>
                ))}
              </div>
            </div>
          </div>
        </div>
      </div>
    </section>
  );
}
