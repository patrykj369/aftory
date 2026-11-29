// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The license as one number. A giant zero (what noncommercial use costs) with
// Afi sitting inside it, and next to it the cases that are free, taken from
// the permitted purposes of PolyForm Noncommercial 1.0.0 (LICENSE.md). One
// small line says that commercial use needs a separate license; the full
// text is one link away. The zero draws itself once when it comes into view
// (CSS transition on [data-reveal]); with reduced motion it is simply there.
import { Building2, Code2, FlaskConical, Heart, type LucideIcon } from 'lucide-react';
import type { Copy, Lang } from '../i18n';
import AfiFigure from './AfiFigure';

const ICONS: Record<string, LucideIcon> = { learn: FlaskConical, hobby: Heart, org: Building2, code: Code2 };

export default function LicenseDoc({ t, lang }: { t: Copy; lang: Lang }) {
  const L = t.licDoc;
  return (
    <section id="license" className="ld" aria-labelledby="license-title">
      <div className="wrap ld__grid">
        <figure className="ld-zero" data-reveal aria-label={`0 · ${L.zero}`}>
          <svg viewBox="0 0 320 420" className="ld-zero__svg" aria-hidden="true">
            <rect className="ld-zero__ring" x="34" y="34" width="252" height="352" rx="126" pathLength={1} />
          </svg>
          <div className="ld-zero__afi" data-face="happy" aria-hidden="true"><AfiFigure shadeId="ldAfiShade" blink /></div>
          <figcaption className="ld-zero__cap mono">{L.zero}</figcaption>
        </figure>

        <div className="ld__copy">
          <p className="ld__name mono">{t.zero.license}</p>
          <h2 id="license-title" className="ld__title">{L.title}</h2>
          <p className="ld__lead">{L.lead}</p>
          <ul className="ld__free">
            {L.free.map(([k, h, b], i) => {
              const Icon = ICONS[k] ?? Heart;
              return (
                <li key={k} data-reveal style={{ ['--d' as string]: `${150 + i * 90}ms` }}>
                  <span className="ld__ico" aria-hidden="true"><Icon size={18} strokeWidth={1.8} /></span>
                  <div><h3>{h}</h3><p>{b}</p></div>
                </li>
              );
            })}
          </ul>
          <p className="ld__paid"><span aria-hidden="true">*</span> {L.paid}</p>
          <div className="ld__more">
            <a className="btn btn--ink" href={`./license.html?lang=${lang}`}>{t.zero.more} <span aria-hidden="true">→</span></a>
            <p className="ld__oss">{L.notOss}</p>
          </div>
        </div>
      </div>
    </section>
  );
}
