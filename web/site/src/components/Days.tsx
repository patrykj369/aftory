// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The forty-day timeline for phones, short screens and reduced motion: the
// same five beats as the pinned Journey scene, as a vertical rail of events.
// Each event shows the three nodes as small glass stacks whose top slab is
// tinted by the evidence state (and always labelled in text). Each row plays a
// short entry once when it comes into view. Demo data, labelled.
import type { Copy } from '../i18n';
import { Cube, projector, type Tone } from './Iso';
import { beats } from '../demo/story';
import type { NodeState } from '../demo/ledger';
import { StatusIcon } from './Status';
import SplitTitle from './SplitTitle';
import { useMedia } from '../hooks/motion';
import { MQ } from '../motion/mq';

const p = projector(40, 24, 150, 64);
const W = 430, H = 250;
const TONE: Record<string, Tone> = { unknown: 'unknown', pending: 'pending', fixed: 'fixed', affected: 'affected', stale: 'stale' };
const NX = [0, 2.6, 5.2];

export default function Days({ t }: { t: Copy }) {
  const d = t.days;
  // On large screens with motion the pinned Journey tells this story; skip the DOM entirely.
  const full = useMedia(MQ.full);
  const pc = (v: number, of: number) => `${((v / of) * 100).toFixed(2)}%`;
  if (full) return null;
  return (
    <section className="days" aria-labelledby="days-title">
      <div className="wrap">
        <SplitTitle id="days-title" text={d.title} />
        <p className="lead" data-reveal>{d.lead}</p>
        <ol className="days__list">
          {d.steps.map((step, i) => {
            const beat = beats[i]!;
            return (
              <li key={i} className="day" data-reveal>
                <p className="day__n mono">{d.day} <b>{beat.day}</b></p>
                <h3>{step.title}</h3>
                <p className="day__body">{step.body}</p>
                <figure className="day__panel">
                  <svg viewBox={`0 0 ${W} ${H}`} aria-hidden="true">
                    {NX.map((x, n) => (
                      <g key={n} className="day__node" style={{ transitionDelay: `${200 + n * 120}ms` }}>
                        <Cube p={p} b={{ id: 'os', x, y: 0, z: 0, w: 1.8, d: 1.8, h: 0.45, tone: 'dark' }} />
                        <Cube p={p} b={{ id: 'rt', x, y: 0, z: 0.45, w: 1.8, d: 1.8, h: 0.55, tone: 'glass' }} />
                        <Cube p={p} b={{ id: 'app', x, y: 0, z: 1, w: 1.8, d: 1.8, h: 0.6, label: beat.versions[n], side: 'l', tone: TONE[beat.nodes[n]!] ?? 'glass' }} />
                      </g>
                    ))}
                  </svg>
                  <figcaption>
                    {beat.nodes.map((s: NodeState, n) => {
                      const [X, Y] = p.P(NX[n]! + 0.9, 0.9, 1.6);
                      return (
                        <span key={n} className={`stamp stamp--${s}`} style={{ left: pc(X, W), top: pc(Y, H) }}>
                          <StatusIcon state={s} size={11} /> <span className="sr-only">{d.nodes[n]}: </span>{d.stamp[s]}
                        </span>
                      );
                    })}
                  </figcaption>
                  <p className="day__led mono">{t.story.flow.log[i]![1]} · {t.story.flow.log[i]![2]}</p>
                </figure>
              </li>
            );
          })}
        </ol>
        <p className="days__demo mono">{d.demo}</p>
      </div>
    </section>
  );
}
