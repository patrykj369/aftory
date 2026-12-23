// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import type { Membership } from '../api/identity';
import * as technicalApi from '../api/technicalFile';
import type { ReadinessItem } from '../api/technicalFile';
import { useI18n } from '../i18n/I18nProvider';
import { Link } from '../router';

/** Where the release stands with its technical documentation (PSCP-102), in one line, and the way to the full list. */
export function TechnicalFileLink({
  tenant,
  releaseId,
  client = technicalApi,
}: {
  tenant: Membership;
  releaseId: string;
  client?: Pick<typeof technicalApi, 'getTechnicalFile'>;
}) {
  const { t } = useI18n();
  const [items, setItems] = useState<ReadinessItem[] | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.getTechnicalFile(tenant.tenantId, releaseId, controller.signal).then(
      (o) => setItems(o.items),
      () => !controller.signal.aborted && setItems(null),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, releaseId]);

  const count = (state: ReadinessItem['state']) => String((items ?? []).filter((i) => i.state === state).length);
  return (
    <section className="panel" aria-labelledby="techfile-link">
      <h2 id="techfile-link">{t('techfile.title')}</h2>
      <p className="hint">{t('techfile.linkLead')}</p>
      <p>
        <Link href={`/releases/${releaseId}/technical-file`}>{t('techfile.open')}</Link>
        {items && (
          <span className="hint block">
            {t('techfile.linkCounts').replace('{missing}', count('missing')).replace('{attention}', count('attention')).replace('{of}', String(items.length))}
          </span>
        )}
      </p>
    </section>
  );
}
