// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Stacking sticky cards, one per role.
import type { Copy } from '../i18n';
import afiFocus from '../../../../assets/mascot/afi-focus.svg';
import afiSus from '../../../../assets/mascot/afi-sus.svg';
import afiHappy from '../../../../assets/mascot/afi-happy.svg';
import afiShock from '../../../../assets/mascot/afi-shock.svg';

const faces = [afiSus, afiFocus, afiShock, afiHappy];
const tones = ['mint', 'blue', 'sand', 'lime'];

export default function Roles({ t }: { t: Copy }) {
  return (
    <section id="roles" className="section roles-sec" aria-labelledby="roles-title">
      <div className="wrap roles-grid">
        <div className="roles-intro">
          <div className="roles-intro__sticky" data-reveal>
            <p className="eyebrow">{t.roles.eyebrow}</p>
            <h2 id="roles-title">{t.roles.title}</h2>
            <ol className="roles-index">
              {t.roles.cards.map((c, i) => <li key={c.role}><span className="mono">{String(i + 1).padStart(2, '0')}</span>{c.role}</li>)}
            </ol>
          </div>
        </div>
        <div className="stack">
          {t.roles.cards.map((c, i) => (
            <article key={c.role} className={`stack__card tone--${tones[i]}`} style={{ '--i': i } as React.CSSProperties}>
              <div className="stack__top">
                <span className="stack__role mono">{c.role}</span>
                <span className="stack__num mono">{String(i + 1).padStart(2, '0')} / 04</span>
              </div>
              <p className="stack__q">“{c.q}”</p>
              <div className="stack__bottom">
                <p className="stack__a">{c.a}</p>
                <img src={faces[i]} alt="" width={120} height={120} className="stack__afi" />
              </div>
            </article>
          ))}
        </div>
      </div>
    </section>
  );
}
