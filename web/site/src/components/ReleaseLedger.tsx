// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Hero visual: one release, four installations. The left column is what the
// ticket claims, the right column is what evidence actually supports. Uses the
// final step of the synthetic demo ledger, so it never contradicts the rules.
// Motion: each verdict resolves once on load (CSS only, off with reduced motion).
import type { Copy } from '../i18n';
import { aggregate, steps } from '../demo/ledger';
import { Status } from './Status';

const snapshot = steps[steps.length - 1]!;
/** Day of the evidence each verdict rests on (synthetic, matches the demo story). */
const observedDay = [9, 1, 9, 4];

export default function ReleaseLedger({ t }: { t: Copy }) {
  const l = t.hero.ledger;
  return (
    <figure className="ledger" aria-labelledby="ledger-title">
      <div className="ledger__head">
        <p id="ledger-title" className="ledger__title mono">{l.title}</p>
        <span className="demo-badge">{t.app.demo}</span>
      </div>
      <div className="ledger__cols" aria-hidden="true">
        <span>{l.claimed}</span>
        <span>{l.evidence}</span>
      </div>
      <ul className="ledger__rows">
        {snapshot.installations.map((inst, i) => {
          const state = aggregate(inst);
          const why = inst.nodes.find((n) => n.state === state) ?? inst.nodes[0]!;
          return (
            <li key={inst.id} className="ledger__row" style={{ '--i': i } as React.CSSProperties}>
              <div className="ledger__claim">
                <strong>{t.app.customer(inst.customer)}</strong>
                <span className="ledger__shipped">
                  <span className="sr-only">{l.claimed}: </span>{l.claim}
                </span>
              </div>
              <div className="ledger__verdict">
                <span className="ledger__checking mono" aria-hidden="true">{l.checking}</span>
                <span className="ledger__result">
                  <span className="sr-only">{l.evidence}: </span>
                  <Status state={state} t={t} compact />
                  <span className="ledger__why">{t.reasons[why.reason]} · {l.observed(observedDay[i] ?? 0)}</span>
                </span>
              </div>
            </li>
          );
        })}
      </ul>
      <figcaption className="ledger__foot">{l.foot}</figcaption>
    </figure>
  );
}
