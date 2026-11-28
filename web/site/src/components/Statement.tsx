// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { Copy } from '../i18n';
import { useScrollProgress } from '../hooks/motion';

export default function Statement({ t }: { t: Copy }) {
  const [ref, p] = useScrollProgress<HTMLElement>();
  const words = t.statement;
  const k = Math.min(1, Math.max(0, (p - 0.15) / 0.45));
  return (
    <section className="statement" ref={ref} aria-label={words.join(' ')}>
      <div className="wrap">
        <p className="statement__text" aria-hidden="true">
          {words.map((w, i) => {
            const on = Math.min(1, Math.max(0, k * words.length - i));
            return (
              <span key={i} className={`sw${w === '≠' ? ' sw--neq' : ''}${i >= 3 ? ' sw--after' : ''}`} style={{ '--on': on } as React.CSSProperties}>
                {w}
              </span>
            );
          })}
        </p>
        <p className="statement__sub" data-reveal>{t.statementSub}</p>
      </div>
    </section>
  );
}
