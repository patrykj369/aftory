// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useState } from 'react';
import type { Membership } from '../api/identity';
import * as issuesApi from '../api/knownIssues';
import { issueGroups } from '../api/knownIssues';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { IssueName, IssueResult, outcomeTags } from './KnownIssueParts';
import { useShown } from './ShowMore';
import { useLoaded } from './useLoaded';

/** Known issues with a decision about one release: what it still has and what it fixed. */
export function ReleaseIssuesPanel({
  tenant,
  releaseId,
  client = issuesApi,
}: {
  tenant: Membership;
  releaseId: string;
  client?: Pick<typeof issuesApi, 'listReleaseIssues'>;
}) {
  const { t } = useI18n();
  const [loaded] = useLoaded(
    useCallback(
      (signal: AbortSignal) => client.listReleaseIssues(tenant.tenantId, releaseId, signal).then((r) => r.items),
      [client, tenant.tenantId, releaseId],
    ),
  );
  const items = loaded.kind === 'ready' ? loaded.value : [];
  const { shown, more } = useShown(items, releaseId);
  return (
    <section className="panel" aria-labelledby="release-issues" aria-busy={loaded.kind === 'loading'}>
      <div>
        <h2 id="release-issues">
          {t('issues.panelRelease')}
          {items.length > 0 && <span className="count">{items.length}</span>}
        </h2>
        <p className="hint">{t('issues.panelReleaseLead')}</p>
      </div>
      {loaded.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {loaded.kind === 'ready' && items.length === 0 && <p className="hint">{t('issues.panelReleaseNone')}</p>}
      {items.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('issues.issue')}</th>
                <th scope="col">{t('issues.decision')}</th>
                <th scope="col">{t('issues.basis')}</th>
              </tr>
            </thead>
            <tbody>
              {shown.map(({ issue, assessment: a }) => (
                <tr key={issue.id}>
                  <td data-label={t('issues.issue')}>
                    <IssueName issue={issue} />
                  </td>
                  <td data-label={t('issues.decision')}>
                    {a.status === 'review_required' ? (
                      <span className="tag tag--review tag--flush">{t('issues.assessment.review_required')}</span>
                    ) : (
                      <span className={`${outcomeTags[a.outcome]} tag--flush`}>{t(`issues.outcome.${a.outcome}` as MessageKey)}</span>
                    )}
                  </td>
                  <td data-label={t('issues.basis')}>{a.reviewReason ?? a.reason}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {more}
    </section>
  );
}

/** Faults of the product and whether they concern this installation; those out of scope are folded away. */
export function InstallationIssuesPanel({
  tenant,
  installationId,
  client = issuesApi,
}: {
  tenant: Membership;
  installationId: string;
  client?: Pick<typeof issuesApi, 'listInstallationIssues'>;
}) {
  const { t } = useI18n();
  const [showOut, setShowOut] = useState(false);
  const [loaded] = useLoaded(
    useCallback(
      (signal: AbortSignal) => client.listInstallationIssues(tenant.tenantId, installationId, signal).then((r) => r.items),
      [client, tenant.tenantId, installationId],
    ),
  );
  const all = loaded.kind === 'ready' ? [...loaded.value].sort((a, b) => issueGroups.indexOf(a.state.group) - issueGroups.indexOf(b.state.group)) : [];
  const concerned = all.filter((x) => x.state.group !== 'out_of_scope');
  const out = all.length - concerned.length;
  const rows = showOut ? all : concerned;
  const { shown, more } = useShown(rows, String(showOut));
  return (
    <section className="panel" aria-labelledby="installation-issues" aria-busy={loaded.kind === 'loading'}>
      <div>
        <h2 id="installation-issues">
          {t('issues.panelInstallation')}
          {concerned.length > 0 && <span className="count">{concerned.length}</span>}
        </h2>
        <p className="hint">{t('issues.panelInstallationLead')}</p>
      </div>
      {loaded.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {loaded.kind === 'ready' && all.length === 0 && <p className="hint">{t('issues.panelInstallationNone')}</p>}
      {loaded.kind === 'ready' && all.length > 0 && concerned.length === 0 && !showOut && <p className="hint">{t('issues.panelInstallationClear')}</p>}
      {rows.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('issues.issue')}</th>
                <th scope="col">{t('issues.result')}</th>
              </tr>
            </thead>
            <tbody>
              {shown.map(({ issue, state }) => (
                <tr key={issue.id}>
                  <td data-label={t('issues.issue')}>
                    <IssueName issue={issue} />
                  </td>
                  <td data-label={t('issues.result')}>
                    <IssueResult state={state} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {more}
      {out > 0 && (
        <div>
          <button type="button" className="text-button" aria-expanded={showOut} onClick={() => setShowOut(!showOut)}>
            {showOut ? t('issues.hideOut') : t('issues.showOut').replace('{count}', String(out))}
          </button>
        </div>
      )}
    </section>
  );
}
