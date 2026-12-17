// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { ReactNode } from 'react';

/**
 * A form for adding something, folded behind one button until someone needs it (PSCP-071, docs/63 §5). Native
 * details/summary: keyboard and screen readers work without script, and the content stays in the page.
 */
export function AddForm({ label, children, defaultOpen = false }: { label: string; children: ReactNode; defaultOpen?: boolean }) {
  return (
    <details className="add-form" open={defaultOpen || undefined}>
      <summary className="add-form__summary">
        <span className="add-form__icon" aria-hidden="true" />
        {label}
      </summary>
      <div className="add-form__body">{children}</div>
    </details>
  );
}
