// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Tells administrators in good time that the licence needs them: over the limit, or about to end (PSCP-113, docs/91 §3).
// It stays until the reason is gone. Nobody else sees it, and nothing in it stops the work.
import { useEffect, useState } from 'react';
import type { Membership } from '../api/identity';
import * as licenseApi from '../api/license';
import type { License } from '../api/license';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';

const endingSoonDays = 14;

export const lastDay = (value: string) => new Date(`${value}T12:00:00`);

/** What to say, or nothing when all is well. */
export function licenseNotice(license: License, now: Date): { key: MessageKey; date: Date | null } | null {
  if (license.status === 'blocked') return { key: 'license.notice.blocked', date: null };
  if (license.status === 'over_limit' && license.blocksAt) return { key: 'license.notice.over', date: new Date(license.blocksAt) };
  if (license.status !== 'within_limit' || !license.key || license.key.expired) return null;
  const end = lastDay(license.key.validUntil);
  return end.getTime() - now.getTime() < endingSoonDays * 86_400_000 ? { key: 'license.notice.ending', date: end } : null;
}

export function LicenseNotice({ tenant, client = licenseApi }: { tenant: Membership; client?: Pick<typeof licenseApi, 'getLicense'> }) {
  const { t, formatDate } = useI18n();
  const [license, setLicense] = useState<License | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    // A notice that cannot be loaded is simply not shown: it never blocks the work.
    client.getLicense(tenant.tenantId, controller.signal).then(setLicense, () => undefined);
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  const notice = license && licenseNotice(license, new Date());
  if (!license || !notice) return null;
  return (
    <aside className="update-notice" aria-label={t('license.title')}>
      <p>
        {t(notice.key)
          .replace('{active}', String(license.activeInstallations))
          .replace('{limit}', String(license.limit))
          .replace('{date}', notice.date ? formatDate(notice.date) : '')}
      </p>
      <div className="actions-row">
        <Link className="button-secondary" href="/administration/license">
          {t('license.notice.open')}
        </Link>
      </div>
    </aside>
  );
}
