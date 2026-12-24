// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The last calm picture: a release with three sockets filled by evidence and one
// still empty, because one installation has sent nothing (src/stage/studio.ts).
// Then the message and the way to install.
import { Download, Terminal } from 'lucide-react';
import type { Copy } from '../i18n';
import { HAS_RELEASE, INSTALL_URL } from '../links';
import Part from './Part';

export default function Finale({ t }: { t: Copy }) {
  const F = t.final;
  return (
    <section className="finale" aria-labelledby="final-title">
      <Part name="finale" scene={F.scene}>
        <div className="part__copy">
          <h2 id="final-title"><span>{F.title[0]}</span> <span className="finale__accent">{F.title[1]}</span></h2>
          <p>{F.body}</p>
          <div className="cta">
            <a className="btn btn--primary btn--lg" href={INSTALL_URL}>{HAS_RELEASE ? <Download size={18} aria-hidden="true" /> : <Terminal size={18} aria-hidden="true" />} {HAS_RELEASE ? t.nav.download : F.primary}</a>
            <a className="btn btn--line btn--lg" href="#faq">{F.secondary}</a>
          </div>
        </div>
      </Part>
    </section>
  );
}
