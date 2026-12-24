// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { Link } from '../router';

export interface TabItem {
  href: string;
  label: string;
  current: boolean;
  /** Shown after the label when it is not zero. */
  count?: number;
}

/** Screens or parts of one subject, side by side (docs/63 §9). Links and not an ARIA tab list: each has an address of its own. */
export function Tabs({ label, items }: { label: string; items: TabItem[] }) {
  return (
    <nav className="section-tabs" aria-label={label}>
      <ul>
        {items.map((i) => (
          <li key={i.href}>
            <Link href={i.href} aria-current={i.current ? 'page' : undefined}>
              {i.count ? `${i.label} (${i.count})` : i.label}
            </Link>
          </li>
        ))}
      </ul>
    </nav>
  );
}
