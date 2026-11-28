// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// "After the release": a sticky, scroll-driven instrument. A day counter rolls
// like an odometer, a playhead moves along a ruler of days, and one installation
// is drawn as an orbit of three nodes. Each event arrives as a comet; validity
// arcs show how long each node's evidence stays valid.
import type { Copy } from '../i18n';
import { aggregate, type NodeState, type InstallationSnapshot } from '../demo/ledger';
import { useReducedMotion, useScrollProgress } from '../hooks/motion';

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
    nodes: b.nodes.map((s, i) => ({ id: `n${i}`, state: s, reason: 'noSource' })),
  };
}

const MAX_DAY = 40;
const dayToX = (d: number) => Math.sqrt(d / MAX_DAY); // compress late days so early ones breathe
const NODE_ANGLES = [-90, 30, 150];
const R = 165;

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
  const [ref, p] = useScrollProgress<HTMLElement>('sticky');
  const reduced = useReducedMotion();
  const f = p * beats.length * 0.999;
  const idx = Math.min(beats.length - 1, Math.floor(f));
  const beat = beats[idx]!;
  const next = beats[idx + 1];
  const local = f - idx;
  // Playhead eases from this beat's day towards the next one within the beat.
  const head = next ? dayToX(beat.day) + (dayToX(next.day) - dayToX(beat.day)) * Math.max(0, (local - 0.7) / 0.3) : dayToX(beat.day);
  const inst = aggregate(beatInstallation(beat));
  const step = t.story.steps[idx]!;

  return (
    <section id="story" className="story" ref={ref} aria-labelledby="story-title" style={{ '--beats': beats.length } as React.CSSProperties}>
      <h2 id="story-title" className="sr-only">{t.story.title}</h2>
      <div className="story__sticky">
        <div className="story__bg" aria-hidden="true" data-state={inst} />
        <div className="wrap story__grid">
          <div className="story__copy">
            <p className="story__day">
              <span className="story__daylabel">{t.story.dayLabel}</span>
              <Odometer value={beat.day} />
            </p>
            <div className="story__texts" aria-live="polite">
              {t.story.steps.map((s, i) => (
                <div key={s.tag} className={`story__text${i === idx ? ' is-active' : ''}`} aria-hidden={i !== idx}>
                  <p className="story__title">{s.title}</p>
                  <p className="story__body">{s.body}</p>
                </div>
              ))}
            </div>
          </div>

          <div className="story__viz">
            <svg viewBox="-260 -230 520 460" className={`orbit orbit--${beat.kind}`} role="img" aria-label={`${step.title} ${t.states[inst]}`}>
              <defs>
                <radialGradient id="coreGlow"><stop offset="0" stopColor="currentColor" stopOpacity="0.55" /><stop offset="1" stopColor="currentColor" stopOpacity="0" /></radialGradient>
                <filter id="blur8" x="-100%" y="-100%" width="300%" height="300%"><feGaussianBlur stdDeviation="8" /></filter>
              </defs>
              <circle r="205" className="orbit__ring orbit__ring--outer" />
              <circle r={R} className="orbit__ring" />
              <circle r="78" className={`orbit__shield${beat.kind === 'download' ? ' is-on' : ''}`} />
              <g className={`core core--${inst}`}>
                <circle r="120" fill="url(#coreGlow)" className="core__glow" />
                <circle r="58" className="core__body" />
                <text y="5" textAnchor="middle" className="core__label">{t.story.installation}</text>
                <text y="92" textAnchor="middle" className="core__state">{t.states[inst]}</text>
              </g>
              <g className={reduced ? '' : 'orbit__spin'}>
                {NODE_ANGLES.map((a, i) => {
                  const x = Math.cos((a * Math.PI) / 180) * R;
                  const y = Math.sin((a * Math.PI) / 180) * R;
                  const s = beat.nodes[i]!;
                  const v = beat.validity[i]!;
                  const circ = 2 * Math.PI * 30;
                  return (
                    <g key={i} transform={`translate(${x} ${y})`} className={`orb orb--${s}${beat.targets.includes(i) ? ' is-hit' : ''}`}>
                      <circle r="34" className="orb__halo" filter="url(#blur8)" />
                      <circle r="30" className="orb__track" />
                      <circle r="30" className="orb__validity" strokeDasharray={`${circ * v} ${circ}`} transform="rotate(-90)" />
                      <circle r="20" className="orb__body" />
                      <g className={reduced ? '' : 'orbit__counter'}>
                        <text y="54" textAnchor="middle" className="orb__name">{t.story.nodes[i]}</text>
                        <text y="70" textAnchor="middle" className="orb__state">{t.states[s]}</text>
                      </g>
                    </g>
                  );
                })}
              </g>
              {!reduced && (
                <g className="comet" key={`c-${idx}`}>
                  <path d="M-260 -40 Q -160 -60 -80 -10" className={`comet__tail comet__tail--${beat.kind}`} />
                  <circle r="7" className={`comet__head comet__head--${beat.kind}`}>
                    <animateMotion dur="0.9s" fill="freeze" path="M-260 -40 Q -160 -60 -80 -10" calcMode="spline" keyTimes="0;1" keySplines="0.22 1 0.36 1" />
                  </circle>
                </g>
              )}
              {beat.kind === 'download' && <text x="-150" y="-70" textAnchor="middle" className="orbit__note">download ≠ runtime</text>}
            </svg>
          </div>
        </div>

        <div className="wrap ruler-wrap">
          <div className="ruler" aria-hidden="true">
            <div className="ruler__ticks">
              {Array.from({ length: 41 }, (_, d) => (
                <i key={d} style={{ left: `${dayToX(d) * 100}%` }} className={d % 5 === 0 ? 'major' : ''} />
              ))}
            </div>
            {beats.map((b, i) => (
              <span key={b.day} className={`ruler__mark${i === idx ? ' is-active' : i < idx ? ' is-past' : ''}`} style={{ left: `${dayToX(b.day) * 100}%` }}>
                <b className="mono">{t.story.steps[i]!.tag}</b>
              </span>
            ))}
            <span className="ruler__head" style={{ left: `${head * 100}%` }} />
            <span className="ruler__fill" style={{ width: `${head * 100}%` }} />
          </div>
        </div>
      </div>
    </section>
  );
}
