// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// License "Monumental Zero": what Aftory costs for noncommercial use, as a
// monument (render/zero.py). A thick brushed-metal zero between architectural
// planes turns through a limited angle while a strip of light crosses it; Afi
// sits at its foot and watches the light. Below, the facts from the permitted
// purposes of PolyForm Noncommercial 1.0.0 (LICENSE.md) as a plain list, the
// line on commercial use and the link to the full text. Not open source.
import { Building2, Code2, FlaskConical, Heart, type LucideIcon } from 'lucide-react';
import type { Copy, Lang } from '../i18n';
import Scene from '../cinema/Scene';
import zeroData from '../cinema/zero.json';

const ICONS: Record<string, LucideIcon> = { learn: FlaskConical, hobby: Heart, org: Building2, code: Code2 };

export default function LicenseDoc({ t, lang }: { t: Copy; lang: Lang }) {
  const L = t.licDoc;
  return (
    <section id="license" className="ld3" aria-labelledby="license-title">
      <Scene name="zero" data={zeroData} side="br" tall={190} aria={L.scene} afi={{ look: 'zero' }} labels={[]}>
        <p className="scene__tag mono">{t.zero.license}</p>
        <h2 id="license-title" className="scene__h2">{L.title}</h2>
        <p>{L.zero}: 0.</p>
      </Scene>
      <div className="wrap ld3__facts">
        <p className="ld3__lead">{L.lead}</p>
        <ul className="ld3__list">
          {L.free.map(([k, h, b]) => {
            const Icon = ICONS[k] ?? Code2;
            return <li key={k}><Icon size={20} strokeWidth={1.7} aria-hidden="true" /><h3>{h}</h3><p>{b}</p></li>;
          })}
        </ul>
        <p className="ld3__paid"><span aria-hidden="true">*</span> {L.paid}</p>
        <div className="ld3__more">
          <a className="btn btn--line" href={`./license.html?lang=${lang}`}>{t.zero.more} <span aria-hidden="true">→</span></a>
          <p className="ld3__oss">{L.notOss}</p>
        </div>
      </div>
    </section>
  );
}
