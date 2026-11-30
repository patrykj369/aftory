// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Finale: the closed Evidence Core with Afi on top as the last calm frame
// (render/finale.py). It turns through a small angle as the page reaches the
// end, a rim light draws its edges and the set fades into the page. Afi's face
// is live and looks at the reader. Then the message and the download.
import { Download } from 'lucide-react';
import type { Copy } from '../i18n';
import { DOWNLOAD_URL } from '../links';
import Scene from '../cinema/Scene';
import finaleData from '../cinema/finale.json';

export default function Finale({ t }: { t: Copy }) {
  const F = t.final;
  return (
    <section className="fn3" aria-labelledby="final-title">
      <Scene name="finale" data={finaleData} side="bl" tall={170} aria={F.scene} afi={{}} labels={[]}>
        <h2 id="final-title" className="fn3__title"><span>{F.title[0]}</span> <span className="fn3__accent">{F.title[1]}</span></h2>
        <p>{F.body}</p>
        <div className="cta">
          <a className="btn btn--primary btn--lg" href={DOWNLOAD_URL}><Download size={18} aria-hidden="true" /> {F.primary}</a>
          <a className="btn btn--line btn--lg" href="#faq">{F.secondary}</a>
        </div>
      </Scene>
    </section>
  );
}
