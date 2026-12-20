// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import type { Membership } from '../api/identity';
import * as noticeApi from '../api/notices';
import type { CustomerNoticeSummary } from '../api/notices';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, navigate } from '../router';
import { hasAnyRole } from '../session/SessionProvider';

export type NoticeLinkClient = Pick<typeof noticeApi, 'listNotices' | 'createNotice'>;

/**
 * The customer notice of one product and vulnerability (PSCP-092), from an alert or a campaign: a link to it, or a way
 * to start one as a draft. Starting one sends nothing.
 */
export function CustomerNoticeLink({
  tenant,
  productId,
  vulnerabilityId,
  client = noticeApi,
}: {
  tenant: Membership;
  productId: string;
  vulnerabilityId: string;
  client?: NoticeLinkClient;
}) {
  const { t } = useI18n();
  const [found, setFound] = useState<CustomerNoticeSummary | null | undefined>(undefined);
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);
  const canWrite = hasAnyRole(tenant, 'administrator', 'security-manager', 'operator');

  useEffect(() => {
    const controller = new AbortController();
    client.listNotices(tenant.tenantId, [], controller.signal).then(
      (r) => setFound(r.items.find((i) => i.notice.productId === productId && i.notice.vulnerabilityId === vulnerabilityId) ?? null),
      () => !controller.signal.aborted && setFound(undefined),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, productId, vulnerabilityId]);

  if (found === undefined) return null;

  const start = () => {
    setBusy(true);
    setFailed(false);
    client.createNotice(tenant.tenantId, productId, vulnerabilityId).then(
      (d) => navigate(`/customer-notices/${d.notice.id}`),
      () => {
        setBusy(false);
        setFailed(true);
      },
    );
  };

  return (
    <section className="panel" aria-labelledby="customer-notice-link">
      <div>
        <h2 id="customer-notice-link">{t('notices.linkTitle')}</h2>
        <p className="hint">{t('notices.humanOnly')}</p>
      </div>
      {found ? (
        <p>
          <Link href={`/customer-notices/${found.notice.id}`}>{t('notices.openNotice')}</Link>{' '}
          <span className="hint">
            {t(`notices.state.${found.notice.state}` as MessageKey)} · {t('notices.revisionN').replace('{n}', String(found.notice.revision))}
          </span>
        </p>
      ) : canWrite ? (
        <div className="actions-row">
          <button type="button" className="button-secondary" disabled={busy} onClick={start}>
            {t('notices.prepare')}
          </button>
        </div>
      ) : (
        <p className="hint">{t('notices.noneYet')}</p>
      )}
      {failed && (
        <p className="notice" role="alert">
          {t('notices.actionFailed')}
        </p>
      )}
    </section>
  );
}
