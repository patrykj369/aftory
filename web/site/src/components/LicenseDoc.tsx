// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// What Aftory costs for noncommercial use: a zero in metal with a light running
// inside it, Afi at its foot, and the camera going through it
// (src/stage/studio.ts). Below, the facts from the permitted purposes of PolyForm
// Noncommercial 1.0.0 (LICENSE.md), the line on commercial use and the link to
// the full text. Not open source.
import { Building2, Code2, FlaskConical, Heart, type LucideIcon } from 'lucide-react';
import type { Copy } from '../i18n';
import { usePage } from '../page';
import Part from './Part';

const ICONS: Record<string, LucideIcon> = { learn: FlaskConical, hobby: Heart, org: Building2, code: Code2 };

export default function LicenseDoc({ t }: { t: Copy }) {
  const { to } = usePage();
  const L = t.licDoc;
  return (
    <section id="license" className="ld3" aria-labelledby="license-title">
      <Part name="zero" side="right" scene={L.scene}>
        <div className="part__copy">
          <h2 id="license-title">{L.title}</h2>
          <p>{L.zero}: 0.</p>
        </div>
      </Part>
      <div className="cover cover--up cover--down facts ld3__facts">
        <div className="wrap">
          <p className="ld3__lead">{L.lead}</p>
          <ul>
            {L.free.map(([k, h, b], i) => {
              const Icon = ICONS[k] ?? Code2;
              return <li key={k} data-reveal style={{ '--d': `${i * 90}ms` } as React.CSSProperties}><Icon size={20} strokeWidth={1.7} aria-hidden="true" /><h3>{h}</h3><p>{b}</p></li>;
            })}
          </ul>
          <p className="ld3__paid"><span aria-hidden="true">*</span> {L.paid} <a href="#pricing">{L.prices}</a></p>
          <div className="ld3__more">
            <a className="btn btn--line" href={to('license')}>{t.zero.more} <span aria-hidden="true">→</span></a>
            <p className="ld3__oss">{L.notOss}</p>
          </div>
        </div>
      </div>
    </section>
  );
}
