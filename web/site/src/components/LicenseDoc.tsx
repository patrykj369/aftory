// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// What Aftory costs for noncommercial use: a zero in metal with a light running
// inside it, Afi at its foot, and the camera going through it
// (src/stage/studio.ts). Beside it one line on the permitted purposes of PolyForm
// Noncommercial 1.0.0 (LICENSE.md), by the names the licence gives them, one on
// commercial use, and the way to the full text. Not open source.
import type { Copy } from '../i18n';
import { usePage } from '../page';
import Part from './Part';

export default function LicenseDoc({ t }: { t: Copy }) {
  const { to } = usePage(), L = t.licDoc;
  return (
    <section id="license" className="ld3" aria-labelledby="license-title">
      <Part name="zero" side="right" scene={L.scene}>
        <div className="part__copy">
          <h2 id="license-title">{L.title}</h2>
          <p>{L.uses}</p>
          <p>{L.paid} <a href="#pricing">{L.prices}</a></p>
          <a className="btn btn--line" href={to('license')}>{t.zero.more} <span aria-hidden="true">→</span></a>
          <p className="ld3__oss">{L.notOss}</p>
        </div>
      </Part>
    </section>
  );
}
