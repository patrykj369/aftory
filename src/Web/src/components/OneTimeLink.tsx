// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useState, type ReactNode } from 'react';
import type { LinkMail } from '../api/identity';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';

/** Why a mail server did not take a message, in the reader's words. */
export const mailFailure = (code: string | null | undefined) =>
  (mailCodes.includes(code as (typeof mailCodes)[number]) ? `mail.failure.${code}` : 'mail.failure.rejected') as MessageKey;

const mailCodes = ['auth', 'interrupted', 'recipient_refused', 'rejected', 'timeout', 'tls', 'unreachable'] as const;

/** Whether the link also went out by e-mail, so the administrator knows if anything is left to do. */
function MailNote({ mail }: { mail: LinkMail }) {
  const { t } = useI18n();
  const to = mail.address ?? '';
  if (mail.status === 'sent') return <p className="status status-ok">{t('mail.sent').replace('{address}', to)}</p>;
  if (mail.status === 'failed') return <p className="notice">{`${t('mail.notSent').replace('{address}', to)} ${t(mailFailure(mail.reason))}`}</p>;
  if (mail.reason === 'no_public_url') return <p className="hint">{t('mail.noPublicUrl')}</p>;
  if (mail.reason === 'no_address') return <p className="hint">{t('mail.noAddress')}</p>;
  return (
    <p className="hint">
      {t('mail.off')} <Link href="/administration/mail">{t('mail.setUp')}</Link>
    </p>
  );
}

/** A link that is shown once and works once: an invitation, or a new password. */
export function OneTimeLink({ label, link, mail, children }: { label: string; link: string; mail?: LinkMail; children?: ReactNode }) {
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
      {mail && <MailNote mail={mail} />}
      {children && <p className="hint">{children}</p>}
    </div>
  );
}
