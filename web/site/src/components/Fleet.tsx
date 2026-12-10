// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Fleet: the kinds of installation Aftory follows, as one architectural set
// (render/fleet.py): a cloud tenant, a customer's server rack and a workstation,
// built from the same models as the hero. The camera tracks along them as the page
// scrolls; each carries its live installation card (customer, version, state,
// last evidence). They stand for kinds of environment, not for hardware.
// Below the scene: what the collected picture is used for.
import { FileCheck2, Megaphone, ScanSearch, type LucideIcon } from 'lucide-react';
import type { Copy } from '../i18n';
import type { NodeState } from '../demo/ledger';
import { StatusIcon } from './Status';
import Scene from '../cinema/Scene';
import fleetData from '../cinema/fleet.json';

const OUT_ICON: Record<string, LucideIcon> = { report: FileCheck2, campaign: Megaphone, gaps: ScanSearch };
const SHOW: [string, number][] = [['cloud', 0], ['server', 1], ['ws', 3]];

export default function Fleet({ t }: { t: Copy }) {
  const f = t.fleet;
  return (
    <section className="fleet3" aria-labelledby="fleet-title">
      <Scene name="fleet" data={fleetData} side="tl" tall={170} aria={f.scene} labels={SHOW.map(([k, r], i) => {
        const [, who, where, ver, st, src] = f.rows[r]!;
        return {
          key: k, className: `lbl-inst lbl-inst--${st}`, from: 0.1 + i * 0.25,
          node: <><b>{who}</b><span>{where}</span><span className="lbl-inst__st"><StatusIcon state={st as NodeState} /><span className="mono">{ver}</span> · {t.days.stamp[st]}</span><em>{src}</em></>,
        };
      })}>
        <h2 id="fleet-title" className="scene__h2">{f.title}</h2>
        <p>{f.lead}</p>
      </Scene>
      <div className="wrap fleet3__outs">
        <p className="fleet3__label mono">{f.outLabel}</p>
        <ul>
          {f.outs.map(([k, title, body]) => {
            const Icon = OUT_ICON[k] ?? FileCheck2;
            return <li key={k}><Icon size={20} strokeWidth={1.7} aria-hidden="true" /><h3>{title}</h3><p>{body}</p></li>;
          })}
        </ul>
      </div>
    </section>
  );
}
