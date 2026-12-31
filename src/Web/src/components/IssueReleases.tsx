// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useState, type FormEvent } from 'react';
import type { Membership } from '../api/identity';
import * as issuesApi from '../api/knownIssues';
import { issueOutcomes, type IssueOutcome, type KnownIssue, type KnownIssueRelease } from '../api/knownIssues';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { outcomeTags } from './KnownIssueParts';
import { holds } from './listOrder';
import { ShortListSearch } from './ListTools';
import { useShown } from './ShowMore';
import { problemText, useLoaded } from './useLoaded';

export type IssueReleasesClient = Pick<typeof issuesApi, 'listIssueReleases' | 'assessIssueReleases' | 'approveIssueAssessments' | 'reviewIssueAssessment'>;

const atOnce = 200;

/** The drafts of decisions about releases that wait for approval. */
export const draftsOf = (releases: KnownIssueRelease[]) =>
  releases.flatMap((r) => (r.draft?.status === 'draft' ? [{ releaseId: r.releaseId, revision: r.draft.revision }] : []));

/** Which releases have the fault, which have the fix (docs/114 §4.2): a person selects them, nothing is read from version numbers. */
export function IssueReleases({
  tenant,
  issue,
  canEdit: mayEdit,
  canApprove,
  onChanged,
  client = issuesApi,
}: {
  tenant: Membership;
  issue: KnownIssue;
  canEdit: boolean;
  canApprove: boolean;
  onChanged?: () => void;
  client?: IssueReleasesClient;
}) {
  const { t, formatDate } = useI18n();
  // A withdrawn issue takes no decisions; approving it again comes first.
  const canEdit = mayEdit && issue.status !== 'withdrawn';
  const [loaded, reload] = useLoaded(
    useCallback((signal: AbortSignal) => client.listIssueReleases(tenant.tenantId, issue.id, signal).then((r) => r.items), [client, tenant.tenantId, issue.id]),
  );
  const [q, setQ] = useState('');
  const [chosen, setChosen] = useState<ReadonlySet<string>>(new Set());
  const [outcome, setOutcome] = useState<IssueOutcome>('affected');
  const [reason, setReason] = useState('');
  const [reviewing, setReviewing] = useState<string | null>(null);
  const [why, setWhy] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState(false);

  const all = loaded.kind === 'ready' ? loaded.value : [];
  const found = q ? all.filter((r) => holds(q, r.releaseExternalId, r.versionLabel)) : all;
  const { shown, more } = useShown(found, q);
  const drafts = draftsOf(all);
  const withLibrary = found.filter((r) => r.containsComponent);

  const run = (request: Promise<unknown>, after: () => void) => {
    setBusy(true);
    setError(null);
    setDone(false);
    request
      .then(
        () => {
          after();
          setDone(true);
          onChanged?.();
        },
        (err: unknown) => setError(problemText(err, t('issues.actionFailed'))),
      )
      .finally(() => {
        setBusy(false);
        reload();
      });
  };

  const save = (approve: boolean) => {
    const items = all
      .filter((r) => chosen.has(r.releaseId))
      .map((r) => ({ releaseId: r.releaseId, revision: r.latestRevision, outcome, reason: reason.trim() }));
    run(client.assessIssueReleases(tenant.tenantId, issue.id, items, approve, issue.revision), () => {
      setChosen(new Set());
      setReason('');
    });
  };

  const submitReview = (e: FormEvent, r: KnownIssueRelease) => {
    e.preventDefault();
    if (!r.counting) return;
    run(client.reviewIssueAssessment(tenant.tenantId, issue.id, { releaseId: r.releaseId, revision: r.counting.revision, reason: why.trim() }), () => {
      setReviewing(null);
      setWhy('');
    });
  };

  const toggle = (id: string) => {
    const next = new Set(chosen);
    if (!next.delete(id)) next.add(id);
    setChosen(next);
  };

  if (loaded.kind === 'loading') return <p className="hint">{t('products.loading')}</p>;
  if (loaded.kind === 'failed')
    return (
      <p className="notice" role="alert">
        {t('product.failed')}
      </p>
    );
  if (all.length === 0)
    return (
      <p className="hint">
        {t('issues.noReleases')} <Link href={`/products/${issue.product.id}`}>{issue.product.name}</Link>
      </p>
    );

  return (
    <>
      <ShortListSearch label={t('issues.release')} value={q} rows={all.length} onChange={setQ} />
      {canEdit && (
        <div className="actions-row">
          <button type="button" className="text-button" onClick={() => setChosen(new Set([...chosen, ...found.map((r) => r.releaseId)]))}>
            {t('issues.selectAll')}
          </button>
          {withLibrary.length > 0 && (
            <button type="button" className="text-button" onClick={() => setChosen(new Set(withLibrary.map((r) => r.releaseId)))}>
              {t('issues.selectComponent')}
            </button>
          )}
          {chosen.size > 0 && (
            <button type="button" className="text-button" onClick={() => setChosen(new Set())}>
              {t('issues.selectNone')}
            </button>
          )}
          <span className="hint" role="status">
            {chosen.size > 0 && t('issues.selected').replace('{count}', String(chosen.size))}
          </span>
        </div>
      )}
      {found.length === 0 && <p className="hint">{t('list.none')}</p>}
      {found.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('issues.release')}</th>
                <th scope="col">{t('issues.decision')}</th>
                <th scope="col">{t('issues.basis')}</th>
                {canApprove && (
                  <th scope="col">
                    <span className="visually-hidden">{t('issues.reviewAssessment')}</span>
                  </th>
                )}
              </tr>
            </thead>
            <tbody>
              {shown.map((r) => (
                <tr key={r.releaseId}>
                  <td data-label={t('issues.release')}>
                    <span className="check">
                      {canEdit && (
                        <input
                          type="checkbox"
                          checked={chosen.has(r.releaseId)}
                          onChange={() => toggle(r.releaseId)}
                          aria-label={t('issues.selectRelease').replace('{release}', r.releaseExternalId)}
                        />
                      )}
                      <span>
                        <Link href={`/releases/${r.releaseId}`} className="mono">
                          {r.versionLabel}
                        </Link>
                        <span className="hint observation__sub">
                          {r.releaseExternalId} · {formatDate(new Date(r.publishedAt ?? r.registeredAt))}
                        </span>
                        {r.containsComponent && <span className="hint observation__sub">{t('issues.hasComponent')}</span>}
                      </span>
                    </span>
                  </td>
                  <td data-label={t('issues.decision')}>
                    <Decision release={r} />
                  </td>
                  <td data-label={t('issues.basis')}>{(r.draft ?? r.counting)?.reason ?? '—'}</td>
                  {canApprove && (
                    <td className="cell-actions">
                      {reviewing === r.releaseId ? (
                        <form className="campaign-exclude" onSubmit={(e) => submitReview(e, r)}>
                          <label className="field">
                            <span>{t('issues.reviewReason')}</span>
                            <input value={why} onChange={(e) => setWhy(e.target.value)} maxLength={1000} required autoFocus />
                          </label>
                          <p className="hint">{t('issues.reviewHint')}</p>
                          <div className="actions-row">
                            <button type="submit" className="button-secondary" disabled={busy || !why.trim()}>
                              {t('issues.reviewAssessment')}
                            </button>
                            <button type="button" className="button-quiet" onClick={() => setReviewing(null)}>
                              {t('issues.cancel')}
                            </button>
                          </div>
                        </form>
                      ) : (
                        r.counting?.status === 'approved' && (
                          <button
                            type="button"
                            className="button-quiet"
                            onClick={() => {
                              setReviewing(r.releaseId);
                              setWhy('');
                            }}
                          >
                            {t('issues.reviewAssessment')}
                          </button>
                        )
                      )}
                    </td>
                  )}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {more}

      {canEdit && chosen.size > 0 && (
        <form
          className="form add-form__body"
          onSubmit={(e) => {
            e.preventDefault();
            save(false);
          }}
        >
          <fieldset className="roles">
            <legend>{t('issues.setOutcome')}</legend>
            {issueOutcomes.map((o) => (
              <label key={o} className="check">
                <input type="radio" name="issue-outcome" value={o} checked={outcome === o} onChange={() => setOutcome(o)} />
                {t(`issues.outcome.${o}` as MessageKey)}
              </label>
            ))}
          </fieldset>
          <label className="field">
            <span>{t('issues.basis')}</span>
            <textarea value={reason} onChange={(e) => setReason(e.target.value)} rows={2} minLength={10} maxLength={2000} required />
            <span className="hint">{t('issues.basisHint')}</span>
          </label>
          {chosen.size > atOnce && (
            <p className="notice" role="alert">
              {t('issues.tooMany')}
            </p>
          )}
          <div className="actions-row">
            {canApprove && (
              <button type="button" className="button-primary" disabled={busy || reason.trim().length < 10 || chosen.size > atOnce} onClick={() => save(true)}>
                {t(issue.status === 'approved' ? 'issues.saveApproved' : 'issues.saveApprovedAll')}
              </button>
            )}
            <button type="submit" className={canApprove ? 'button-secondary' : 'button-primary'} disabled={busy || chosen.size > atOnce}>
              {t('issues.saveDraft')}
            </button>
          </div>
        </form>
      )}
      {canApprove && issue.status === 'approved' && drafts.length > 0 && chosen.size === 0 && (
        <div>
          <button
            type="button"
            className="button-primary"
            disabled={busy}
            onClick={() => run(client.approveIssueAssessments(tenant.tenantId, issue.id, drafts.slice(0, atOnce)), () => undefined)}
          >
            {t('issues.approveDrafts').replace('{count}', String(Math.min(drafts.length, atOnce)))}
          </button>
        </div>
      )}
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      {done && !error && (
        <p className="hint" role="status">
          {t('issues.assessed')}
        </p>
      )}
    </>
  );
}

function Decision({ release: r }: { release: KnownIssueRelease }) {
  const { t } = useI18n();
  const word = (o: IssueOutcome) => t(`issues.outcome.${o}` as MessageKey);
  return (
    <>
      {r.counting ? (
        r.counting.status === 'review_required' ? (
          <>
            <span className="tag tag--review tag--flush">{t('issues.assessment.review_required')}</span>
            {r.counting.reviewReason && <span className="observation__sub">{r.counting.reviewReason}</span>}
          </>
        ) : (
          <span className={`${outcomeTags[r.counting.outcome]} tag--flush`}>{word(r.counting.outcome)}</span>
        )
      ) : (
        !r.draft && <span className="tag tag--unknown tag--flush">{t('issues.noDecision')}</span>
      )}
      {r.draft && <span className={r.counting ? 'observation__sub' : ''}>{t('issues.draftOf').replace('{outcome}', word(r.draft.outcome))}</span>}
    </>
  );
}
