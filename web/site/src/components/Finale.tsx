// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Finale: the release module with three sockets filled by evidence seals and
// one still empty (an installation that has sent nothing), Afi behind it, as
// the last calm frame; the camera turns slowly as the page reaches the end.
// The gap is shown, not hidden: each socket carries its state as text and
// icon. The module's label and Afi's face are live. Then the message and the
// way to install.
import { Download, Terminal } from 'lucide-react';
import { StatusIcon } from './Status';
import type { Copy } from '../i18n';
import { HAS_RELEASE, INSTALL_URL } from '../links';
import Scene from '../cinema/Scene';
import { ModuleLabel, MOD_SIZE } from './PanelViews';
import finaleData from '../cinema/finale.json';

// three sockets proven, one installation still silent (render/finale.py): the gap stays visible
const FINAL_STATES = ['fixed', 'fixed', 'fixed', 'unknown'] as const;

export default function Finale({ t }: { t: Copy }) {
  const F = t.final;
  return (
    <section className="fn3" aria-labelledby="final-title">
      <Scene name="finale" data={finaleData} side="bl" tall={170} aria={F.scene} afi={{}} labels={FINAL_STATES.map((s, i) => ({
        key: `s${i}`, className: `lbl-node lbl-node--top lbl-node--${s}`, from: 0.15,
        node: <span className="lbl-node__n"><StatusIcon state={s} /><b>{t.days.stamp[s]}</b></span>,
      }))} screens={[{ key: 'M', ...MOD_SIZE, node: <ModuleLabel t={t} /> }]}>
        <h2 id="final-title" className="fn3__title"><span>{F.title[0]}</span> <span className="fn3__accent">{F.title[1]}</span></h2>
        <p>{F.body}</p>
        <div className="cta">
          <a className="btn btn--primary btn--lg" href={INSTALL_URL}>{HAS_RELEASE ? <Download size={18} aria-hidden="true" /> : <Terminal size={18} aria-hidden="true" />} {HAS_RELEASE ? t.nav.download : F.primary}</a>
          <a className="btn btn--line btn--lg" href="#faq">{F.secondary}</a>
        </div>
      </Scene>
    </section>
  );
}
