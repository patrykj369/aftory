// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The forty-day timeline where the live picture is not shown (reduced motion, low
// windows, no graphics card): the same five beats as the story in Hero, as a list
// of events. Each has a still of the same set and the three installations with
// their version and state, always as icon and text.
import type { Copy } from '../i18n';
import { beats } from '../demo/story';
import type { NodeState } from '../demo/ledger';
import { useMode } from '../stage/mode';
import { Still } from './Part';
import { StatusIcon } from './Status';
import SplitTitle from './SplitTitle';

export default function Days({ t }: { t: Copy }) {
  const d = t.days;
  if (useMode() !== 'still') return null;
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
                <Still name={`day${i}`} sizes="(min-width: 900px) 720px, 100vw" />
                <p className="day__n">{d.day} <b>{beat.day}</b></p>
                <h3>{step.title}</h3>
                <p className="day__body">{step.body}</p>
                <ul className="day__states">
                  {beat.nodes.map((s: NodeState, n) => (
                    <li key={n} className={`is-${s}`}><b>{d.nodes[n]}</b> <span className="mono">{beat.versions[n]}</span> <StatusIcon state={s} />{d.stamp[s]}</li>
                  ))}
                </ul>
              </li>
            );
          })}
        </ol>
      </div>
    </section>
  );
}
