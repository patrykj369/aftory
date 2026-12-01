// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Aftory's installed-base view for release 4.2.1, as live HTML laid on the
// console panel in the story set (render/story.py exports its corners). The
// story updates it per frame without React state: Hero sets data-st and the
// version on each row, the day and the verified count (see setConsole).
import type { Copy } from '../i18n';
import { StatusIcon } from './Status';

const STATES = ['unknown', 'pending', 'fixed', 'affected', 'stale'] as const;
export const CON_W = 886, CON_H = 500;

export default function ConsoleView({ t }: { t: Copy }) {
  const d = t.days;
  return (
    <div className="cv">
      <div className="rv__bar">
        <span className="rv__dot" />
        <span className="mono">{t.features.chapters[2]!.tag} / 4.2.1</span>
        <span className="cv__day mono">{d.day} <b className="cv__dn">0</b></span>
      </div>
      <div className="cv__head">
        <p className="rv__k">{t.features.release.title}</p>
        <p className="cv__ver">4.2.1</p>
      </div>
      <ul className="cv__rows">
        {d.nodes.map((n) => (
          <li key={n} className="cv__row" data-st="unknown">
            <b>{n}</b>
            <span className="cv__v mono">4.2.0</span>
            <span className="cv__st">
              {STATES.map((s) => <span key={s} data-s={s}><StatusIcon state={s} />{d.stamp[s]}</span>)}
            </span>
          </li>
        ))}
      </ul>
      <div className="cv__foot">
        <span>{t.journey.pub[0]} <b className="mono">{t.journey.pub[1]}</b></span>
        <span>{t.journey.conf[0]} <b className="mono cv__cn">0/3</b></span>
      </div>
    </div>
  );
}

/** Puts the story's state at a moment onto the view (direct DOM, called per frame). */
export function setConsole(el: HTMLElement, day: number, rows: { st: string; ver: string }[]) {
  const dn = el.querySelector('.cv__dn');
  if (dn && dn.textContent !== String(day)) dn.textContent = String(day);
  el.querySelectorAll<HTMLElement>('.cv__row').forEach((r, i) => {
    const s = rows[i];
    if (!s) return;
    if (r.dataset.st !== s.st) r.dataset.st = s.st;
    const v = r.querySelector('.cv__v');
    if (v && v.textContent !== s.ver) v.textContent = s.ver;
  });
  const cn = el.querySelector('.cv__cn');
  const n = `${rows.filter((r) => r.st === 'fixed').length}/3`;
  if (cn && cn.textContent !== n) cn.textContent = n;
}
