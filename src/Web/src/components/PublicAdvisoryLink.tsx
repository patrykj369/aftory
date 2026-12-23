// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as advisoryApi from '../api/publicAdvisories';
import type { AdvisoryLanguage, PublicAdvisory } from '../api/publicAdvisories';
import { useI18n } from '../i18n/I18nProvider';
import { Link, navigate } from '../router';
import { hasAnyRole } from '../session/SessionProvider';

export type AdvisoryLinkClient = Pick<typeof advisoryApi, 'listAdvisories' | 'createAdvisory'>;

/** The public advisory of a customer notice (PSCP-100): a link to it, or a way to start one. Starting one publishes nothing. */
export function PublicAdvisoryLink({
  tenant,
  noticeId,
  approved,
  client = advisoryApi,
}: {
  tenant: Membership;
  noticeId: string;
  approved: boolean;
  client?: AdvisoryLinkClient;
}) {
  const { t, locale } = useI18n();
  const [found, setFound] = useState<PublicAdvisory | null | undefined>(undefined);
  const [language, setLanguage] = useState<AdvisoryLanguage>(locale === 'pl' ? 'pl' : 'en');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const canWrite = hasAnyRole(tenant, 'administrator', 'security-manager', 'operator');

  useEffect(() => {
    const controller = new AbortController();
    client.listAdvisories(tenant.tenantId, controller.signal).then(
      (items) => setFound(items.find((i) => i.noticeId === noticeId) ?? null),
      () => !controller.signal.aborted && setFound(undefined),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, noticeId]);

  if (found === undefined) return null;

  const start = () => {
    setBusy(true);
    setError(null);
    client.createAdvisory(tenant.tenantId, noticeId, language).then(
      (d) => navigate(`/public-advisories/${d.advisory.id}`),
      (err: unknown) => {
        setBusy(false);
        setError(err instanceof ApiError && err.status === 409 ? t('pubadv.startRefused') : t('pubadv.failed'));
      },
    );
  };

  return (
    <section className="panel" aria-labelledby="public-advisory-link">
      <div>
        <h2 id="public-advisory-link">{t('pubadv.linkTitle')}</h2>
        <p className="hint">{t(found || approved ? 'pubadv.linkLead' : 'pubadv.needsApproval')}</p>
      </div>
      {found && (
        <p>
          <Link href={`/public-advisories/${found.id}`} className="mono">
            {found.trackingId}
          </Link>{' '}
          <span className="hint">{t(`pubadv.state.${found.state}`)}</span>
        </p>
      )}
      {!found && approved && canWrite && (
        <div className="form-inline">
          <label className="field">
            <span>{t('pubadv.language')}</span>
            <select value={language} onChange={(e) => setLanguage(e.target.value as AdvisoryLanguage)}>
              <option value="en">{t('pubadv.language.en')}</option>
              <option value="pl">{t('pubadv.language.pl')}</option>
            </select>
          </label>
          <button type="button" className="button-secondary" disabled={busy} onClick={start}>
            {t('pubadv.start')}
          </button>
        </div>
      )}
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
    </section>
  );
}
