// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The product in four chapters, one camera move through the studio
// (src/stage/studio.ts): two builds under one version number, evidence docking
// into a release, each server counted on its own, and a campaign that stays open.
// After them: the three things Aftory never does.
import { Eye, KeyRound, UserCheck, type LucideIcon } from 'lucide-react';
import type { Copy } from '../i18n';
import type { NodeState } from '../demo/ledger';
import { useMode } from '../stage/mode';
import Part, { Still } from './Part';
import SplitTitle from './SplitTitle';
import { StatusIcon } from './Status';

const RULE_ICONS: Record<string, LucideIcon> = { read: Eye, keys: KeyRound, human: UserCheck };

export default function Features({ t }: { t: Copy }) {
  const f = t.features, live = useMode() !== 'still';
  const nodes = (rows: readonly (readonly [string, string, string])[]) => (
    <ul className={live ? 'sr-only' : 'cap__nodes'}>
      {rows.map(([n, s]) => <li key={n} className={`is-${s}`}><StatusIcon state={s as NodeState} /><b>{n}</b> {t.days.stamp[s]}</li>)}
    </ul>
  );
  const chapters = f.chapters.map((c, i) => (
    <article key={i} className="cap" data-cap>
      {!live && <Still name={`chapter${i}`} sizes="(min-width: 900px) 720px, 100vw" />}
      <p className="sr-only">{f.scenes[i]}</p>
      <h3>{c.title}</h3>
      <p>{c.body}</p>
      {i === 2 && nodes(f.tree.nodes)}
      {i === 3 && nodes(f.campaign.items)}
    </article>
  ));
  return (
    <section id="features" className="features" aria-labelledby="features-title">
      <div className="features__intro cover cover--up cover--down">
        <div className="wrap"><SplitTitle id="features-title" text={f.title} /></div>
      </div>
      {live
        ? <Part name="features"><div className="caps"><div className="caps__all">{chapters}</div></div></Part>
        : <div className="wrap chapters">{chapters}</div>}
      <div className="features__rules cover cover--up">
        <div className="wrap fx-rules">
          <div className="fx-rules__intro">
            <h3>{t.scope.title}</h3>
            <p>{t.scope.lead}</p>
          </div>
          <ul className="fx-rules__list">
            {t.scope.rules.map(([k, h, b], i) => {
              const Icon = RULE_ICONS[k] ?? Eye;
              return (
                <li key={k} data-reveal style={{ '--d': `${i * 110}ms` } as React.CSSProperties}>
                  <span className="fx-rules__ico" aria-hidden="true"><Icon size={20} strokeWidth={1.8} />{k === 'keys' && <i />}</span>
                  <h4>{h}</h4>
                  <p>{b}</p>
                </li>
              );
            })}
          </ul>
        </div>
      </div>
    </section>
  );
}
