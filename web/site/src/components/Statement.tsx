// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Words light up one by one as the section scrolls through. The scroll position
// is written to a single CSS variable; no React re-render per frame.
import type { Copy } from '../i18n';
import { useScrollDriver } from '../hooks/motion';

export default function Statement({ t }: { t: Copy }) {
  const words = t.statement;
  const ref = useScrollDriver<HTMLElement>((p, el) => {
    const k = Math.min(1, Math.max(0, (p - 0.15) / 0.45));
    el.style.setProperty('--k', (k * words.length).toFixed(3));
  });
  return (
    <section className="statement" ref={ref} aria-label={words.join(' ')}>
      <div className="wrap">
        <p className="statement__text" aria-hidden="true">
          {words.map((w, i) => (
            <span key={i} className={`sw${w === '≠' ? ' sw--neq' : ''}${i >= 3 ? ' sw--after' : ''}`} style={{ '--i': i } as React.CSSProperties}>
              {w}
            </span>
          ))}
        </p>
        <p className="statement__sub" data-reveal>{t.statementSub}</p>
      </div>
    </section>
  );
}
