// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Integrations: plaques that circle the release (src/stage/studio.ts). Each is
// a real button laid over its plaque. Pointing at one, focusing it or tapping
// it stops the ring, turns the plaque to the visitor and shows what that
// integration brings in; a tap or Enter keeps the choice until Escape or a
// second tap. Without the live picture the same buttons stand under a still.
import { useEffect, useState } from 'react';
import type { Copy } from '../i18n';
import { usePage } from '../page';
import { useMode } from '../stage/mode';
import { orbit } from '../stage/part';
import Part from './Part';

export default function Orbit({ t }: { t: Copy }) {
  const sc = t.scope;
  const { to } = usePage(), live = useMode() !== 'still';
  const [hover, setHover] = useState<number | null>(null);
  const [pin, setPin] = useState<number | null>(null);
  const sel = pin ?? hover;
  useEffect(() => { orbit.sel = sel; return () => { orbit.sel = null; }; }, [sel]);
  return (
    <section className="orbit" id="integrations" aria-labelledby="orbit-title">
      <Part name="orbit" side="middle" scene={sc.orbitScene}>
        <div className="orbit__head">
          <h2 id="orbit-title">{sc.orbitTitle}</h2>
          <p>{sc.orbitLead}</p>
        </div>
        <ul className="orbit__list" aria-label={sc.mvp}>
          {sc.mvpItems.map((name, i) => (
            <li key={name} data-tag={live ? `orb${i}` : undefined} style={{ '--col': i % 3, '--row': Math.floor(i / 3) } as React.CSSProperties}>
              <button type="button" aria-pressed={pin === i} aria-describedby="orbit-desc"
                onPointerEnter={(e) => { if (e.pointerType === 'mouse') setHover(i); }} onPointerLeave={() => setHover(null)}
                onFocus={() => setHover(i)} onBlur={() => setHover(null)}
                onClick={() => setPin((p) => (p === i ? null : i))}
                onKeyDown={(e) => { if (e.key === 'Escape') { setPin(null); setHover(null); } }}>{name}</button>
            </li>
          ))}
        </ul>
        <p className="orbit__desc" id="orbit-desc" aria-live="polite">{sel === null ? sc.orbitHint : sc.desc[sel]}</p>
      </Part>
      <div className="cover cover--up orbit__more">
        <p className="wrap"><span>{sc.later}</span> {sc.laterItems.join(' · ')}{sc.planned && <> <em>{sc.planned}</em></>}</p>
        <p className="wrap"><a href={to('functions')}>{t.footer.functions} <span aria-hidden="true">→</span></a></p>
      </div>
    </section>
  );
}
