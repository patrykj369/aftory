// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Shared pieces of the installed-base pages: status words, topology state and the history list.
import { useState, type FormEvent } from 'react';
import type { HistoryEvent, Topology, UnitStatus } from '../api/installedBase';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';

const unitClass: Record<UnitStatus, string> = {
  active: 'status status-ok',
  withdrawal_pending: 'status status-review',
  decommissioned: 'status status-unknown',
};

export function UnitStatusBadge({ status, of = 'server' }: { status: UnitStatus; of?: 'server' | 'installation' }) {
  const { t } = useI18n();
  // Polish words agree with what they describe.
  return <span className={unitClass[status]}>{t(`${of === 'installation' ? 'installation.unit' : 'unit'}.${status}` as MessageKey)}</span>;
}

/** Topology state as a word; only "confirmed" lets a fix be confirmed for the whole installation (FR-022). */
export function TopologyBadge({ topology }: { topology: Topology }) {
  const { t } = useI18n();
  const cls = topology.state === 'confirmed' ? 'status status-ok' : topology.state === 'unconfirmed' ? 'status status-unknown' : 'status status-review';
  return <span className={cls}>{t(`topology.${topology.state}` as MessageKey)}</span>;
}

const changeText = (value: unknown) => (value === null || value === undefined || value === '' ? '—' : String(value));

/** Append-only history, newest first: what changed, why, and on what evidence. */
export function HistoryList({ events }: { events: HistoryEvent[] }) {
  const { t, formatDateTime } = useI18n();
  if (events.length === 0) return <p className="hint">{t('history.empty')}</p>;
  return (
    <ol className="history">
      {events.map((e) => (
        <li key={e.id} className="history__item">
          <div className="history__head">
            <strong>{t(`history.${e.kind}` as MessageKey)}</strong>
            {e.subjectType === 'node' && e.subjectExternalId && <span className="mono"> {e.subjectExternalId}</span>}
            <time dateTime={e.occurredAt} className="hint">
              {formatDateTime(new Date(e.occurredAt))}
            </time>
          </div>
          {e.reason && (
            <p>
              <span className="hint">{t('history.reason')}:</span> {e.reason}
            </p>
          )}
          {e.evidence && (
            <p>
              <span className="hint">{t('history.evidence')}:</span> {e.evidence}
            </p>
          )}
          {e.kind === 'version_declared' && e.changes && (
            <ul className="plain-list">
              {(['version', 'installedOn'] as const)
                .filter((field) => field in (e.changes ?? {}))
                .map((field) => {
                  const c = (e.changes as Record<string, { from: unknown; to: unknown }>)[field];
                  return (
                    <li key={field}>
                      {t(`history.declared.${field}`)}: {changeText(c?.from)} → {changeText(c?.to)}
                    </li>
                  );
                })}
            </ul>
          )}
          {e.kind === 'updated' && e.changes && (
            <ul className="plain-list">
              {Object.entries(e.changes).map(([field, change]) => {
                const c = change as { from?: unknown; to?: unknown };
                return (
                  <li key={field}>
                    <span className="mono">{field}</span>: {changeText(c.from)} → {changeText(c.to)}
                  </li>
                );
              })}
            </ul>
          )}
        </li>
      ))}
    </ol>
  );
}

/**
 * Reason (always) and evidence (for a withdrawal). The submit label tells the user which outcome
 * they get: evidence decommissions, no evidence only marks the withdrawal as pending.
 */
export function ReasonForm({
  withEvidence,
  submitLabel,
  onSubmit,
  onCancel,
}: {
  withEvidence: boolean;
  submitLabel: (evidence: boolean) => string;
  onSubmit: (reason: string, evidence?: string) => Promise<void>;
  onCancel: () => void;
}) {
  const { t } = useI18n();
  const [reason, setReason] = useState('');
  const [evidence, setEvidence] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState(false);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(false);
    try {
      await onSubmit(reason.trim(), evidence.trim() || undefined);
    } catch {
      setError(true);
      setBusy(false);
    }
  };

  return (
    <form className="form reason-form" onSubmit={(e) => void submit(e)}>
      <label className="field">
        <span>{t('lifecycle.reason')}</span>
        <input value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} required />
      </label>
      {withEvidence && (
        <label className="field">
          <span>{t('lifecycle.evidence')}</span>
          <input value={evidence} onChange={(e) => setEvidence(e.target.value)} maxLength={500} placeholder={t('lifecycle.evidenceExample')} />
        </label>
      )}
      {withEvidence && <p className="hint">{t('lifecycle.evidenceHint')}</p>}
      {error && (
        <p className="notice" role="alert">
          {t('products.actionFailed')}
        </p>
      )}
      <div className="cell-actions">
        <button type="submit" className={withEvidence ? 'button-danger' : 'button-secondary'} disabled={busy || reason.trim() === ''}>
          {submitLabel(evidence.trim() !== '')}
        </button>
        <button type="button" className="button-quiet" onClick={onCancel}>
          {t('members.cancel')}
        </button>
      </div>
    </form>
  );
}
