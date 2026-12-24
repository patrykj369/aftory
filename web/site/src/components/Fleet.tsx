// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// All installations: the hall from above, filling with light as they report
// (src/stage/hall.ts). A cloud tenant, a customer's rack and a workstation carry
// their record from the list. Below: what the list is used for.
import { FileCheck2, Megaphone, ScanSearch, type LucideIcon } from 'lucide-react';
import type { Copy } from '../i18n';
import Part from './Part';

const OUT_ICON: Record<string, LucideIcon> = { report: FileCheck2, campaign: Megaphone, gaps: ScanSearch };

export default function Fleet({ t }: { t: Copy }) {
  const f = t.fleet;
  return (
    <section className="fleet" aria-labelledby="fleet-title">
      <Part name="fleet" scene={f.scene}>
        <div className="part__copy">
          <h2 id="fleet-title">{f.title}</h2>
          <p>{f.lead}</p>
        </div>
      </Part>
      <div className="cover cover--up cover--down facts">
        <div className="wrap">
          <p className="facts__label">{f.outLabel}</p>
          <ul>
            {f.outs.map(([k, title, body], i) => {
              const Icon = OUT_ICON[k] ?? FileCheck2;
              return <li key={k} data-reveal style={{ '--d': `${i * 110}ms` } as React.CSSProperties}><Icon size={20} strokeWidth={1.7} aria-hidden="true" /><h3>{title}</h3><p>{body}</p></li>;
            })}
          </ul>
        </div>
      </div>
    </section>
  );
}
