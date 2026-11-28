// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { Copy } from '../i18n';

const rowA = ['CycloneDX', 'Dependency‑Track', 'Azure DevOps', '.NET', 'IIS', 'Windows Server', 'PostgreSQL', 'OpenAPI', 'OIDC', 'Docker'];

function Row({ items, reverse }: { items: string[]; reverse?: boolean }) {
  const all = [...items, ...items];
  return (
    <div className={`marquee__row${reverse ? ' marquee__row--rev' : ''}`}>
      <div className="marquee__track">
        {all.map((x, i) => (
          <span key={i} className="marquee__item" aria-hidden={i >= items.length}>{x}</span>
        ))}
      </div>
    </div>
  );
}

export default function Marquee({ t }: { t: Copy }) {
  return (
    <section className="marquee" aria-label={t.marquee}>
      <p className="marquee__label">{t.marquee}</p>
      <Row items={rowA} />
    </section>
  );
}
