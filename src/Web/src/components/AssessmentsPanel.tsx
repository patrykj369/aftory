// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import * as assessmentsApi from '../api/assessments';
import type { Assessment, AssessmentHistory, AssessmentOverview, Outcome } from '../api/assessments';
import { isVulnerabilityId, needsEvidence, outcomes } from '../api/assessments';
import type { ExploitSources } from '../api/exploitData';
import type { Membership } from '../api/identity';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { ExploitBadge, ExploitSourcesLine } from './Exploitation';
import { LinkedIdentifiers } from './LinkedIdentifiers';

export type AssessmentsClient = Pick<typeof assessmentsApi, 'listAssessments' | 'getAssessmentHistory' | 'reviseAssessment' | 'approveAssessment'>;

type Load<T> = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: T };

export const assessmentTag: Record<AssessmentOverview['state'], string> = {
  unassessed: 'tag tag--unknown',
  draft: 'tag tag--review',
  review_required: 'tag tag--review',
  approved: 'tag',
  disagree: 'tag tag--review',
};

/**
 * Impact assessments of a release (FR-031/032). A decision is a revision: anyone who may write can draft one, only a
 * Security Manager can approve it, and until then the release counts as unknown for that vulnerability. A new SBOM or
 * a finding missing from a newer scan sends an approved decision back to review; it never turns into "fixed" by itself.
 */
export function AssessmentsPanel({
  tenant,
  releaseId,
  canEdit,
  canApprove,
  refresh = 0,
  asked = null,
  alertId = null,
  client = assessmentsApi,
}: {
  tenant: Membership;
  releaseId: string;
  canEdit: boolean;
  canApprove: boolean;
  /** Changes when something outside the panel wrote assessments (an import of VEX, findings or an SBOM). */
  refresh?: number;
  /** The vulnerability the address asks to decide on: it is open from the start. */
  asked?: string | null;
  /** The alert the person came from, so they can go back to its other releases. */
  alertId?: string | null;
  client?: AssessmentsClient;
}) {
  const { t } = useI18n();
  const [list, setList] = useState<Load<AssessmentOverview[]>>({ kind: 'loading' });
  const [sources, setSources] = useState<ExploitSources | null>(null);
  const [selected, setSelected] = useState<string | null>(asked);
  const [version, setVersion] = useState(0);
  const reload = useCallback(() => setVersion((v) => v + 1), []);

  useEffect(() => {
    const controller = new AbortController();
    client.listAssessments(tenant.tenantId, releaseId, controller.signal).then(
      (page) => {
        setList({ kind: 'ready', value: page.items });
        setSources(page.exploitSources ?? null);
      },
      () => !controller.signal.aborted && setList({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, releaseId, version, refresh]);

  const open = list.kind === 'ready' ? list.value.filter((o) => o.state !== 'approved').length : 0;
  const row = list.kind === 'ready' ? list.value.find((o) => o.vulnerabilityId === selected) : undefined;
  // A vulnerability opened by its name has no row of its own; the row of the linked identifier knows about it.
  const linked =
    row?.linked ??
    (list.kind === 'ready'
      ? list.value
          .filter((o) => o.linked?.some((l) => l.vulnerabilityId === selected))
          .map((o) => ({ vulnerabilityId: o.vulnerabilityId, approved: o.current?.status === 'approved' ? o.current : null }))
      : []);
  return (
    <section className="panel" aria-labelledby="assessments-title" aria-busy={list.kind === 'loading'}>
      <div>
        <h2 id="assessments-title">
          {t('assessments.title')}
          {list.kind === 'ready' && open > 0 && (
            <span className="count" title={t('assessments.openCount')}>
              {open}
            </span>
          )}
        </h2>
        <p className="hint">{t('assessments.lead')}</p>
      </div>

      {list.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {list.kind === 'ready' && list.value.length === 0 && <p className="hint">{t('assessments.none')}</p>}
      {list.kind === 'ready' && list.value.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('findings.vulnerability')}</th>
                <th scope="col">{t('assessments.findings')}</th>
                <th scope="col">{t('assessments.decision')}</th>
                <th scope="col">{t('assessments.effective')}</th>
                <th scope="col">
                  <span className="visually-hidden">{t('assessments.actions')}</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {list.value.map((o) => (
                <tr key={o.vulnerabilityId} aria-selected={o.vulnerabilityId === selected}>
                  <td data-label={t('findings.vulnerability')}>
                    <span className="mono">{o.vulnerabilityId}</span>
                    {o.highestSeverity && (
                      <span className="block">
                        <span className={`sev sev--${o.highestSeverity}`}>{t(`severity.${o.highestSeverity}` as MessageKey)}</span>
                      </span>
                    )}
                    <LinkedIdentifiers
                      linked={o.linked?.map((l) => ({
                        vulnerabilityId: l.vulnerabilityId,
                        assessedReleases: l.approved && l.approved.outcome !== 'unknown' ? 1 : 0,
                        confirmed: l.confirmed,
                      }))}
                      brief
                    />
                    <ExploitBadge value={o.exploitation} />
                  </td>
                  <td data-label={t('assessments.findings')}>
                    {o.findings.reported + o.findings.notReported === 0
                      ? t('assessments.noFinding')
                      : t('assessments.findingCounts').replace('{reported}', String(o.findings.reported)).replace('{missing}', String(o.findings.notReported))}
                  </td>
                  <td data-label={t('assessments.decision')}>
                    <span className={`${assessmentTag[o.state]} tag--flush`}>{t(`assessments.state.${o.state}` as MessageKey)}</span>
                    {o.state === 'review_required' && o.current?.reviewReason && (
                      <span className="hint block">{t(`assessments.review.${o.current.reviewReason}` as MessageKey)}</span>
                    )}
                    {o.state === 'disagree' && <span className="hint block">{t('identity.disagree')}</span>}
                    {o.current && o.current.vulnerabilityId !== o.vulnerabilityId && (
                      <span className="hint block">{t('identity.basis').replace('{id}', o.current.vulnerabilityId)}</span>
                    )}
                  </td>
                  <td data-label={t('assessments.effective')}>
                    <Effective outcome={o.effectiveOutcome} />
                  </td>
                  <td className="cell-actions">
                    <button
                      type="button"
                      className="button-secondary"
                      aria-expanded={o.vulnerabilityId === selected}
                      onClick={() => setSelected(o.vulnerabilityId === selected ? null : o.vulnerabilityId)}
                    >
                      {t(o.vulnerabilityId === selected ? 'assessments.close' : canEdit && o.state !== 'approved' ? 'assessments.decide' : 'assessments.open')}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          <ExploitSourcesLine sources={sources} />
        </div>
      )}

      {selected && alertId && selected === asked && (
        <p>
          <Link href={`/security-alerts/${alertId}`}>{t('assessments.backToAlert')}</Link>
        </p>
      )}
      {selected && list.kind !== 'loading' && (
        <Detail
          key={selected}
          arrive={selected === asked}
          tenant={tenant}
          releaseId={releaseId}
          vulnerabilityId={selected}
          overview={row}
          linked={linked}
          canEdit={canEdit}
          canApprove={canApprove}
          client={client}
          onChanged={reload}
        />
      )}

      {canEdit && list.kind === 'ready' && <Other known={list.value} onPick={setSelected} />}
    </section>
  );
}

function Effective({ outcome }: { outcome: Outcome }) {
  const { t } = useI18n();
  return <span className={`outcome outcome--${outcome}`}>{t(`assessments.outcome.${outcome}` as MessageKey)}</span>;
}

/** Start a decision for a vulnerability no scanner reported yet, for example one a customer asks about. */
function Other({ known, onPick }: { known: AssessmentOverview[]; onPick: (id: string) => void }) {
  const { t } = useI18n();
  const [value, setValue] = useState('');
  const [invalid, setInvalid] = useState(false);
  const submit = (e: FormEvent) => {
    e.preventDefault();
    const id = value.trim();
    if (!isVulnerabilityId(id)) {
      setInvalid(true);
      return;
    }

    setInvalid(false);
    setValue('');
    onPick(known.find((k) => k.vulnerabilityId.toLowerCase() === id.toLowerCase())?.vulnerabilityId ?? id);
  };
  return (
    <form className="form-inline" onSubmit={submit}>
      <label className="field">
        <span>{t('assessments.other')}</span>
        <input value={value} onChange={(e) => setValue(e.target.value)} maxLength={100} placeholder="CVE-2026-12345" aria-invalid={invalid} />
      </label>
      <button type="submit" className="button-secondary">
        {t('assessments.otherSubmit')}
      </button>
      {invalid && (
        <p className="notice form-inline__full" role="alert">
          {t('assessments.otherInvalid')}
        </p>
      )}
    </form>
  );
}

function Detail({
  arrive,
  tenant,
  releaseId,
  vulnerabilityId,
  overview,
  linked,
  canEdit,
  canApprove,
  client,
  onChanged,
}: {
  /** The address led here, so the form comes into view by itself. */
  arrive: boolean;
  tenant: Membership;
  releaseId: string;
  vulnerabilityId: string;
  overview: AssessmentOverview | undefined;
  linked: NonNullable<AssessmentOverview['linked']>;
  canEdit: boolean;
  canApprove: boolean;
  client: AssessmentsClient;
  onChanged: () => void;
}) {
  const { t } = useI18n();
  const [history, setHistory] = useState<Load<AssessmentHistory>>({ kind: 'loading' });
  const [version, setVersion] = useState(0);
  const [notice, setNotice] = useState<{ error: boolean; text: string } | null>(null);
  const [copied, setCopied] = useState<Assessment | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.getAssessmentHistory(tenant.tenantId, releaseId, vulnerabilityId, controller.signal).then(
      (h) => setHistory({ kind: 'ready', value: h }),
      () => !controller.signal.aborted && setHistory({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, releaseId, vulnerabilityId, version]);

  const heading = useRef<HTMLHeadingElement>(null);
  const ready = history.kind === 'ready';
  useEffect(() => {
    if (arrive && ready) heading.current?.focus();
  }, [arrive, ready]);

  const refresh = (message: { error: boolean; text: string } | null) => {
    setCopied(null);
    setNotice(message);
    setVersion((v) => v + 1);
    onChanged();
  };

  if (history.kind === 'loading') return <p className="hint">{t('products.loading')}</p>;
  if (history.kind === 'failed') {
    return (
      <p className="notice" role="alert">
        {t('product.failed')}
      </p>
    );
  }

  const h = history.value;
  const latest = h.revisions[0];
  const current = h.revisions.find((r) => r.status === 'approved' || r.status === 'review_required');
  const draft = latest?.status === 'draft' ? latest : undefined;
  // What counts is the server's answer: a decision under a confirmed identifier counts here too (PSCP-121).
  const inForce = overview?.effectiveOutcome ?? (current?.status === 'approved' ? current.outcome : 'unknown');
  return (
    <div className="assessment" aria-labelledby="assessment-title">
      <h3 id="assessment-title" className="mono" ref={heading} tabIndex={-1}>
        {vulnerabilityId}
      </h3>
      <p>
        {t('assessments.inForce')} <Effective outcome={inForce} />
        {overview?.state === 'disagree' && <span className="hint block">{t('identity.disagree')}</span>}
        {current?.status === 'review_required' && (
          <span className="tag tag--review block-tag">
            {t('assessments.wasDecided').replace('{outcome}', t(`assessments.outcome.${current.outcome}` as MessageKey))}{' '}
            {current.reviewReason && t(`assessments.review.${current.reviewReason}` as MessageKey)}
          </span>
        )}
      </p>

      {notice && (
        <p className={notice.error ? 'notice' : 'hint'} role={notice.error ? 'alert' : 'status'}>
          {notice.text}
        </p>
      )}

      {draft && <Pending tenant={tenant} draft={draft} from={inForce} overview={overview} canApprove={canApprove} client={client} onDone={refresh} />}

      {canEdit &&
        (current?.status !== 'approved' || overview?.state === 'disagree') &&
        linked.map(
          ({ vulnerabilityId: other, approved, confirmed }) =>
            approved &&
            approved.outcome !== 'unknown' && (
              <div key={other} className="pending">
                <p>
                  {t('linked.decided')
                    .replace('{id}', other)
                    .replace('{outcome}', t(`assessments.outcome.${approved.outcome}` as MessageKey))}
                  <span className="hint block">
                    {t(!confirmed ? 'linked.decidedHint' : overview?.state === 'disagree' ? 'identity.disagree' : 'identity.counts')}
                  </span>
                </p>
                <button type="button" className="button-secondary" onClick={() => setCopied(carriedOver(approved, t('linked.reason')))}>
                  {t('linked.copy')}
                </button>
              </div>
            ),
        )}

      {canEdit && (
        <Editor
          key={`${h.latestRevision}-${copied?.id ?? ''}`}
          tenant={tenant}
          releaseId={releaseId}
          vulnerabilityId={vulnerabilityId}
          basedOn={h.latestRevision}
          start={copied ?? latest}
          client={client}
          onDone={refresh}
        />
      )}

      {h.revisions.length > 0 && (
        <>
          <h4>{t('assessments.history')}</h4>
          <ol className="revisions">
            {h.revisions.map((r) => (
              <Revision key={r.id} revision={r} />
            ))}
          </ol>
        </>
      )}
    </div>
  );
}

/** A decision made under another identifier as the start of a draft: it names where it comes from and still needs approval. */
function carriedOver(from: Assessment, note: string): Assessment {
  const source = `assessment:${from.vulnerabilityId}/r${from.revision}`;
  return {
    ...from,
    reason: `${from.reason}\n${note.replace('{id}', from.vulnerabilityId).replace('{n}', String(from.revision))}`.slice(0, 4000),
    evidenceRefs: [...from.evidenceRefs.filter((e) => e !== source).slice(0, 19), source],
  };
}

/** The draft waiting for approval, with what approving it changes for this release. */
function Pending({
  tenant,
  draft,
  from,
  overview,
  canApprove,
  client,
  onDone,
}: {
  tenant: Membership;
  draft: Assessment;
  from: Outcome;
  overview: AssessmentOverview | undefined;
  canApprove: boolean;
  client: AssessmentsClient;
  onDone: (message: { error: boolean; text: string } | null) => void;
}) {
  const { t } = useI18n();
  const [busy, setBusy] = useState(false);
  const approve = async () => {
    setBusy(true);
    try {
      await client.approveAssessment(tenant.tenantId, draft);
      onDone({ error: false, text: t('assessments.approved') });
    } catch (err) {
      const text =
        err instanceof ApiError && err.status === 412
          ? t('assessments.stale')
          : err instanceof ApiError && err.status === 409
            ? (err.detail ?? t('assessments.stale'))
            : t('products.actionFailed');
      onDone({ error: true, text });
    } finally {
      setBusy(false);
    }
  };
  const label = (o: Outcome) => t(`assessments.outcome.${o}` as MessageKey);
  return (
    <div className="pending">
      <p>
        <strong>{t('assessments.draftWaiting').replace('{n}', String(draft.revision))}</strong>
      </p>
      <p className="impact">
        {(from === draft.outcome ? t('assessments.impactSame') : t('assessments.impact')).replace('{from}', label(from)).replace('{to}', label(draft.outcome))}
        {overview && overview.findings.reported + overview.findings.notReported > 0 && (
          <span className="hint block">
            {t('assessments.impactFindings')
              .replace('{reported}', String(overview.findings.reported))
              .replace('{missing}', String(overview.findings.notReported))}
          </span>
        )}
      </p>
      {canApprove ? (
        <button type="button" className="button-primary" disabled={busy} onClick={() => void approve()}>
          {t('assessments.approve').replace('{n}', String(draft.revision))}
        </button>
      ) : (
        <p className="hint">{t('assessments.needsSecurityManager')}</p>
      )}
    </div>
  );
}

function Editor({
  tenant,
  releaseId,
  vulnerabilityId,
  basedOn,
  start,
  client,
  onDone,
}: {
  tenant: Membership;
  releaseId: string;
  vulnerabilityId: string;
  basedOn: number;
  start: Assessment | undefined;
  client: AssessmentsClient;
  onDone: (message: { error: boolean; text: string } | null) => void;
}) {
  const { t } = useI18n();
  const [outcome, setOutcome] = useState<Outcome>(start?.outcome ?? 'unknown');
  const [reason, setReason] = useState(start?.reason ?? '');
  const [evidence, setEvidence] = useState((start?.evidenceRefs ?? []).join('\n'));
  const [busy, setBusy] = useState(false);
  const [errors, setErrors] = useState<[string, string[]][]>([]);

  const refs = evidence
    .split('\n')
    .map((l) => l.trim())
    .filter(Boolean);
  const missingEvidence = needsEvidence(outcome) && refs.length === 0;

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setErrors([]);
    try {
      await client.reviseAssessment(tenant.tenantId, releaseId, vulnerabilityId, basedOn, { outcome, reason: reason.trim(), evidenceRefs: refs });
      onDone({ error: false, text: t('assessments.saved') });
    } catch (err) {
      if (err instanceof ApiError && err.status === 412) onDone({ error: true, text: t('assessments.stale') });
      else if (err instanceof ApiError && err.status === 400) setErrors(Object.entries(err.errors ?? { '': [t('products.actionFailed')] }));
      else setErrors([['', [t('products.actionFailed')]]]);
    } finally {
      setBusy(false);
    }
  };

  return (
    <form className="form assessment-form" onSubmit={(e) => void submit(e)}>
      <fieldset className="roles">
        <legend>{t('assessments.outcomeLabel')}</legend>
        {outcomes.map((o) => (
          <label key={o} className="check">
            <input type="radio" name="outcome" value={o} checked={outcome === o} onChange={() => setOutcome(o)} />
            {t(`assessments.outcome.${o}` as MessageKey)}
          </label>
        ))}
      </fieldset>
      <label className="field">
        <span>{t('assessments.reason')}</span>
        <textarea rows={3} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={4000} required minLength={10} />
      </label>
      <label className="field">
        <span>{t(needsEvidence(outcome) ? 'assessments.evidenceRequired' : 'assessments.evidence')}</span>
        <textarea
          rows={Math.min(6, Math.max(2, evidence.split('\n').length))}
          value={evidence}
          onChange={(e) => setEvidence(e.target.value)}
          placeholder={t('assessments.evidenceHint')}
        />
      </label>
      {errors.length > 0 && (
        <ul className="field-errors" role="alert">
          {errors.map(([field, messages]) => (
            <li key={field}>
              {field && <span className="mono">{field}</span>}
              {field && ': '}
              {messages.join(' ')}
            </li>
          ))}
        </ul>
      )}
      <div>
        <button type="submit" className="button-secondary" disabled={busy || missingEvidence || reason.trim().length < 10}>
          {t('assessments.saveDraft').replace('{n}', String(basedOn + 1))}
        </button>
      </div>
    </form>
  );
}

function Revision({ revision: r }: { revision: Assessment }) {
  const { t, formatDateTime } = useI18n();
  return (
    <li className={r.status === 'superseded' ? 'revision revision--old' : 'revision'}>
      <div className="revision__head">
        <span className="mono">r{r.revision}</span>
        <Effective outcome={r.outcome} />
        <span className={r.status === 'approved' ? 'tag tag--flush' : 'tag tag--review tag--flush'}>{t(`assessments.status.${r.status}` as MessageKey)}</span>
        <time className="hint" dateTime={r.createdAt}>
          {formatDateTime(new Date(r.createdAt))}
        </time>
      </div>
      <p>{r.reason}</p>
      {r.evidenceRefs.length > 0 && (
        <ul className="evidence">
          {r.evidenceRefs.map((e) => (
            <li key={e} className="mono break">
              {e}
            </li>
          ))}
        </ul>
      )}
      {r.approvedAt && <p className="hint">{t('assessments.approvedAt').replace('{time}', formatDateTime(new Date(r.approvedAt)))}</p>}
      {r.reviewRequiredAt && r.reviewReason && (
        <p className="hint">
          {t('assessments.reviewAt').replace('{time}', formatDateTime(new Date(r.reviewRequiredAt)))} {t(`assessments.review.${r.reviewReason}` as MessageKey)}
        </p>
      )}
    </li>
  );
}
