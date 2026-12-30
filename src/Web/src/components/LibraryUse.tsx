// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import type { Membership } from '../api/identity';
import * as impactApi from '../api/impact';
import type { LibraryUse, LibraryUseState, LibraryUseSummary } from '../api/installedBase';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';

/** In the order of the backend: what to look at first comes first. */
export const libraryUseStates: LibraryUseState[] = ['loaded', 'unknown', 'too_early', 'not_seen'];

/** Plain words with a mark: red belongs to the state of the installation, which stands above (docs/63 §13). "Not seen" is no good news in green: a library may load at the first rare request (docs/108). */
export const libraryUseTag = (state: LibraryUseState) => `use-mark${state === 'loaded' ? ' use-mark--loaded' : ''}`;

/** Whether the vulnerable library was seen loaded, with the reason or the measurement that shows it. */
export function LibraryUseLine({ use }: { use: LibraryUse }) {
  const { t, formatDateTime } = useI18n();
  return (
    <>
      <span className={libraryUseTag(use.state)}>{t(`use.state.${use.state}` as MessageKey)}</span>
      <span className="observation__sub">
        {t(`use.reason.${use.reason}` as MessageKey).replace('{n}', String(use.watchedDays))}
        {use.state === 'loaded' && use.observationId && use.seenAt && (
          <>
            {' '}
            <Link href={`/evidence/${use.observationId}`}>{t('use.seenAt').replace('{time}', formatDateTime(new Date(use.seenAt)))}</Link>
          </>
        )}
      </span>
    </>
  );
}

/** How many installations may still be affected and have an answer at all; without any there is nothing to show. */
export const hasLibraryUse = (summary: LibraryUseSummary | undefined): summary is LibraryUseSummary =>
  summary !== undefined && libraryUseStates.some((s) => (summary.totals[s] ?? 0) > 0);

/** In an alert: at how many customers the library runs, so the answer to "how urgent is it" is on the first screen. */
export function AlertLibraryUse({
  tenant,
  vulnerabilityId,
  productId,
  client = impactApi,
}: {
  tenant: Membership;
  vulnerabilityId: string;
  productId: string;
  client?: Pick<typeof impactApi, 'listExposures'>;
}) {
  const { t } = useI18n();
  const [summary, setSummary] = useState<LibraryUseSummary>();
  useEffect(() => {
    const controller = new AbortController();
    client.listExposures(tenant.tenantId, { vulnerabilityId, productId, concerned: true }, null, controller.signal).then(
      (page) => !controller.signal.aborted && setSummary(page.libraryUse),
      // The alert is complete without it, and the list of installations says what went wrong.
      () => undefined,
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, vulnerabilityId, productId]);

  if (!hasLibraryUse(summary)) return null;
  const count = (s: LibraryUseState) => String(summary.totals[s] ?? 0);
  return (
    <div className="library-use" role="group" aria-label={t('use.title')}>
      <strong>{t('use.title')}</strong>
      <p>
        {t((summary.totals.loaded ?? 0) > 0 ? 'use.alertLoaded' : 'use.alertNone')
          .replace('{loaded}', count('loaded'))
          .replace('{customers}', String(summary.loadedCustomers))
          .replace('{unknown}', count('unknown'))
          .replace('{early}', count('too_early'))
          .replace('{notSeen}', count('not_seen'))}
      </p>
      {summary.libraries.length > 0 && <p className="hint mono">{summary.libraries.join(', ')}</p>}
    </div>
  );
}
