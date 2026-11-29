// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The license as one number. A giant zero (what noncommercial use costs) with
// Afi sitting inside it, and next to it the cases that are free, taken from
// the permitted purposes of PolyForm Noncommercial 1.0.0 (LICENSE.md). One
// small line says that commercial use needs a separate license; the full
// text is one link away. The zero draws itself once when it comes into view
// (CSS transition on [data-reveal]). Pointing at it (or tapping it) turns the
// zero into a magnifying glass: a handle grows out of it, the lens tilts and
// sways gently, a glint turns inside and Afi under the glass looks bigger.
// With reduced motion the zero is simply there and the lens does not move.
import { useState } from 'react';
import { Building2, Code2, FlaskConical, Heart, type LucideIcon } from 'lucide-react';
import type { Copy, Lang } from '../i18n';
import AfiFigure from './AfiFigure';

const ICONS: Record<string, LucideIcon> = { learn: FlaskConical, hobby: Heart, org: Building2, code: Code2 };

export default function LicenseDoc({ t, lang }: { t: Copy; lang: Lang }) {
  const L = t.licDoc;
  const [lens, setLens] = useState(false);
  return (
    <section id="license" className="ld" aria-labelledby="license-title">
      <div className="wrap ld__grid">
        <figure
          className="ld-zero"
          data-lens={lens ? 'on' : undefined}
          data-reveal
          aria-label={`0 · ${L.zero}`}
          onPointerEnter={(e) => { if (e.pointerType === 'mouse') setLens(true); }}
          onPointerLeave={(e) => { if (e.pointerType === 'mouse') setLens(false); }}
          onClick={() => setLens((v) => !v)}
        >
          <div className="ld-zero__tilt">
            <svg viewBox="0 0 320 420" className="ld-zero__svg" aria-hidden="true">
              <path className="ld-zero__handle" d="M252 352 L322 444" pathLength={1} />
              <rect className="ld-zero__glass" x="66" y="66" width="188" height="288" rx="94" />
              <g className="ld-zero__glint"><path d="M104 150 A94 94 0 0 1 160 98" /></g>
              <rect className="ld-zero__ring" x="34" y="34" width="252" height="352" rx="126" pathLength={1} />
            </svg>
            <div className="ld-zero__afi" aria-hidden="true">
              <span className="ld-zero__mag" data-face={lens ? 'wink' : 'happy'}><AfiFigure shadeId="ldAfiShade" blink /></span>
            </div>
          </div>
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
            <a className="btn btn--line" href={`./license.html?lang=${lang}`}>{t.zero.more} <span aria-hidden="true">→</span></a>
            <p className="ld__oss">{L.notOss}</p>
          </div>
        </div>
      </div>
    </section>
  );
}
