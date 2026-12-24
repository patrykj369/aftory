// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The forty-day timeline for phones, short screens and reduced motion: the
// same five beats as the pinned story in Hero, as a vertical rail of events.
// Each event shows a still from the same rendered story (the frame where that
// day's change is in view) and, under it, the three installations with their
// state from the beats, always as icon and text. Rows reveal once in view.
import { BASE_URL } from '../base';
import type { Copy } from '../i18n';
import { beats } from '../demo/story';
import type { NodeState } from '../demo/ledger';
import { StatusIcon } from './Status';
import SplitTitle from './SplitTitle';
import { useMedia } from '../hooks/motion';
import { MQ } from '../motion/mq';

const BASE = `${BASE_URL}cinema/story/`;
// a story frame per day (180 frames over the pinned story; days as in Hero's DAYS)
const STILL = [40, 81, 100, 137, 150];
const src = (dir: string, f: number) => `${BASE}${dir}/f${String(f).padStart(3, '0')}.webp`;

export default function Days({ t }: { t: Copy }) {
  const d = t.days;
  // On large screens with motion the pinned story in Hero tells it; skip the DOM entirely.
  const full = useMedia(MQ.full);
  if (full) return null;
  return (
    <section className="days" aria-labelledby="days-title">
      <div className="wrap">
        <SplitTitle id="days-title" text={d.title} />
        <p className="lead" data-reveal>{d.lead}</p>
        <ol className="days__list">
          {d.steps.map((step, i) => {
            const beat = beats[i]!;
            const f = STILL[i]!;
            return (
              <li key={i} className="day" data-reveal>
                <p className="day__n mono">{d.day} <b>{beat.day}</b></p>
                <h3>{step.title}</h3>
                <p className="day__body">{step.body}</p>
                <figure className="day__panel">
                  <img className="day__img" src={src('a178-h540', f)} srcSet={`${src('a178-h540', f)} 960w, ${src('a178-h900', f)} 1600w`}
                    sizes="(min-width: 900px) 640px, 100vw" width={960} height={540} alt="" loading="lazy" decoding="async" />
                  <figcaption>
                    <ul className="day__states">
                      {beat.nodes.map((s: NodeState, n) => (
                        <li key={n} className={`day__st day__st--${s}`}>
                          <span className="day__where">{d.nodes[n]}</span>
                          <span className="day__what"><StatusIcon state={s} size={12} /> {d.stamp[s]} <span className="mono">{beat.versions[n]}</span></span>
                        </li>
                      ))}
                    </ul>
                    <p className="day__led mono">{t.story.flow.log[i]![1]} · {t.story.flow.log[i]![2]}</p>
                  </figcaption>
                </figure>
              </li>
            );
          })}
        </ol>
      </div>
    </section>
  );
}
