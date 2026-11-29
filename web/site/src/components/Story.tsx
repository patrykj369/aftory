// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// "After the release": a sticky, scroll-driven walk through 40 days of one
// installation. Left: a day odometer and what just happened. Right: the
// release as a pipeline. Each node is a lane (release → download → deploy →
// runtime → validity); a new event travels down the lanes it touches, the
// verdict shows "checking evidence…" and then resolves, and the header keeps
// the ticket's claim next to what the evidence supports.
// Scrolling only re-renders when the beat changes; the ruler playhead is
// written straight to a CSS variable on the ruler. Each beat also sends a
// wave through the card and appends an entry to the evidence stream.
import { Fragment, useState } from 'react';
import type { Copy } from '../i18n';
import { aggregate, type NodeState, type InstallationSnapshot } from '../demo/ledger';
import { useScrollDriver } from '../hooks/motion';
import { Status } from './Status';

type Kind = 'download' | 'pipeline' | 'runtime' | 'change' | 'expiry';
interface Beat { kind: Kind; day: number; targets: number[]; nodes: NodeState[]; validity: number[] }

// Node states after each event. Validated against the aggregation rules in tests.
export const beats: Beat[] = [
  { kind: 'download', day: 0, targets: [0, 1, 2], nodes: ['unknown', 'unknown', 'unknown'], validity: [0, 0, 0] },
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

/** How far down the lane a node got, and the tone of the stage it stopped at. */
function lane(state: NodeState): { reached: number; tone: string } {
  switch (state) {
    case 'unknown': return { reached: 2, tone: 'unknown' }; // release, download
    case 'pending': return { reached: 3, tone: 'pending' }; // … deploy
    case 'fixed': return { reached: 5, tone: 'fixed' }; // … runtime, validity
    case 'affected': return { reached: 4, tone: 'affected' }; // runtime shows the old build
    case 'stale': return { reached: 5, tone: 'stale' }; // proof expired
    default: return { reached: 1, tone: 'unknown' };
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
  const ref = useScrollDriver<HTMLElement>((p, el) => {
    const f = p * beats.length * 0.999;
    const i = Math.min(beats.length - 1, Math.floor(f));
    const b = beats[i]!;
    const next = beats[i + 1];
    const local = f - i;
    // Playhead eases from this beat's day towards the next one near the end of the beat.
    const head = next ? dayToX(b.day) + (dayToX(next.day) - dayToX(b.day)) * Math.max(0, (local - 0.7) / 0.3) : dayToX(b.day);
    el.querySelector<HTMLElement>('.ruler')?.style.setProperty('--head', head.toFixed(4));
    setIdx((prev) => (prev === i ? prev : i));
  }, 'sticky');

  const beat = beats[idx]!;
  const inst = aggregate(beatInstallation(beat));
  const step = t.story.steps[idx]!;
  const fl = t.story.flow;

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
                  <p className="story__kind mono"><i className={`story__kinddot kind--${beats[i]!.kind}`} />{s.tag} · {fl.day(beats[i]!.day)}</p>
                  <p className="story__title">
                    {s.title.split(' ').map((w, k) => (
                      <Fragment key={k}><span className="story__w"><span style={{ transitionDelay: `${80 + k * 45}ms` }}>{w}</span></span>{' '}</Fragment>
                    ))}
                  </p>
                  <p className="story__body">{s.body}</p>
                </div>
              ))}
            </div>
          </div>

          <figure className={`flow flow--${inst}`} aria-label={`${fl.title}: ${step.title} ${t.states[inst]}`}>
            <span className="flow__wave" key={`w-${idx}`} aria-hidden="true" />
            <div className="flow__head">
              <p className="flow__title mono">{fl.title}</p>
              <span className="demo-badge">{t.app.demo}</span>
            </div>
            <div className="flow__verdicts">
              <div className="flow__claim">
                <span className="flow__label">{fl.claimed}</span>
                <span className="flow__shipped"><StatusMark /> {fl.claim}</span>
              </div>
              <div className="flow__evidence" key={`v-${idx}`}>
                <span className="flow__label">{fl.evidence}</span>
                <span className="flow__checking mono" aria-hidden="true">{fl.checking}</span>
                <span className="flow__result"><Status state={inst} t={t} /></span>
              </div>
            </div>

            <div className="flow__stages mono" aria-hidden="true">
              <span />
              {fl.stages.map((s) => <span key={s}>{s}</span>)}
              <span />
            </div>
            <ul className="flow__lanes">
              {beat.nodes.map((state, n) => {
                const { reached, tone } = lane(state);
                const hit = beat.targets.includes(n);
                const v = beat.validity[n] ?? 0;
                return (
                  <li key={hit ? `${n}-${idx}` : n} className={`lane lane--${tone}${hit ? ' is-hit' : ''}`} style={{ '--reached': reached, '--to': (reached - 1) / 4 } as React.CSSProperties}>
                    <span className="lane__name mono">{t.story.nodes[n]}</span>
                    <span className="lane__track" aria-hidden="true">
                      <span className="lane__rail"><i /></span>
                      {[0, 1, 2, 3, 4].map((k) => (
                        <span key={k} className={`lane__stop${k < reached - 1 ? ' is-done' : k === reached - 1 ? ' is-last' : ''}`} style={{ '--k': k } as React.CSSProperties}>
                          {k === 4 && <b className="lane__ttl" style={{ transform: `scaleX(${v})` }} />}
                        </span>
                      ))}
                      {hit && <span className="lane__pulse"><i /></span>}
                    </span>
                    <span className="lane__verdict">
                      {hit && <span className="lane__checking mono" aria-hidden="true">{fl.checking}</span>}
                      <span className="lane__result">
                        <Status state={state} t={t} compact />
                        {hit && <span className="lane__note">{fl.notes[idx]}</span>}
                      </span>
                    </span>
                  </li>
                );
              })}
            </ul>
            <div className="flow__feed">
              <p className="flow__feedtitle"><span className="live" aria-hidden="true" />{fl.feed}</p>
              <ol className="flow__log">
                {beats.slice(0, idx + 1).map((b, i) => ({ b, i })).reverse().slice(0, 3).map(({ b, i }) => {
                  const [kind, text, meta] = fl.log[i]!;
                  return (
                    <li key={i} className={`logline kind--${b.kind}${i === idx ? ' is-new' : ''}`}>
                      <span className="logline__kind mono">{kind}</span>
                      <span className="logline__text">{text}</span>
                      <span className="logline__meta mono">{meta}</span>
                      <span className="logline__day mono">{fl.day(b.day)}</span>
                    </li>
                  );
                })}
              </ol>
            </div>
          </figure>
        </div>

        <div className="wrap ruler-wrap">
          <div className="ruler" aria-hidden="true">
            <div className="ruler__ticks">
              {Array.from({ length: 41 }, (_, d) => (
                <i key={d} style={{ left: `${dayToX(d) * 100}%`, '--x': dayToX(d) } as React.CSSProperties} className={d % 5 === 0 ? 'major' : ''} />
              ))}
            </div>
            {beats.map((b, i) => (
              <span key={b.day} className={`ruler__mark${i === idx ? ' is-active' : i < idx ? ' is-past' : ''}`} style={{ left: `${dayToX(b.day) * 100}%` }}>
                <b className="mono">{t.story.steps[i]!.tag}</b>
              </span>
            ))}
            <span className="ruler__fill" />
            <span className="ruler__head" />
          </div>
        </div>
      </div>
    </section>
  );
}

function StatusMark() {
  return (
    <svg viewBox="0 0 16 16" width="14" height="14" aria-hidden="true"><path d="M3 8.5 6.5 12 13 4.5" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" /></svg>
  );
}
