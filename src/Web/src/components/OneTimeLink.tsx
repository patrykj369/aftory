// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useState, type ReactNode } from 'react';
import { useI18n } from '../i18n/I18nProvider';

/** A link that is shown once and works once: an invitation, or a new password. */
export function OneTimeLink({ label, link, children }: { label: string; link: string; children?: ReactNode }) {
  const { t } = useI18n();
  const [copied, setCopied] = useState<string | null>(null);
  return (
    <div className="issued" role="status">
      <p>{label}</p>
      <div className="issued__row">
        <input className="mono" readOnly value={link} aria-label={label} onFocus={(e) => e.target.select()} />
        <button
          type="button"
          className="button-secondary"
          onClick={() => {
            navigator.clipboard?.writeText(link).then(
              () => setCopied(link),
              () => setCopied(null),
            );
          }}
        >
          {copied === link ? t('invite.copied') : t('invite.copy')}
        </button>
      </div>
      {children && <p className="hint">{children}</p>}
    </div>
  );
}
