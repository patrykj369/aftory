// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Rows of the organisation's records as the rules on the server return them (PSCP-097, PSCP-098): each cell in the
// reader's words, each named record a link to its page.
import type { InstallationState } from '../api/installedBase';
import type { DataRecord, DataRow, QuestionKey } from '../api/questions';
import { useI18n } from '../i18n/I18nProvider';
import { messages, type MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { stateTag } from './Exposure';
import { scopeWords } from './subjectWords';

/** Where a record lives in the app; a report has no page of its own. */
export function recordHref(r: { kind: string; id: string }): string | null {
  const id = encodeURIComponent(r.id);
  switch (r.kind) {
    case 'installation':
      return `/installations/${id}`;
    case 'customer':
      return `/customers/${id}`;
    case 'product':
      return `/products/${id}`;
    case 'release':
      return `/releases/${id}`;
    case 'campaign':
      return `/campaigns/${id}`;
    case 'evidence':
      return `/evidence/${id}`;
    case 'known_issue':
      return `/known-issues/${id}`;
    case 'vulnerability':
      return `/vulnerabilities?vulnerabilityId=${id}`;
    case 'fleet_report':
      return '/fleet/reports';
    default:
      return null;
  }
}

type T = (k: MessageKey) => string;

/** The text for a code under the first prefix that has one; an unknown code is shown as it is, never hidden. */
export const coded = (t: T, value: string, ...prefixes: string[]) => {
  const key = prefixes.map((p) => `${p}${value}`).find((k) => k in messages.en);
  return key ? t(key as MessageKey) : value;
};

export const questionColumns: Record<QuestionKey, string[]> = {
  affected_customers: ['customer', 'installation', 'vulnerability', 'state', 'release', 'fixedRelease'],
  stale_evidence: ['customer', 'installation', 'node', 'evidence', 'observedAt'],
  fleet_backlog: ['customer', 'installation', 'update', 'support', 'dueAt', 'recommendedRelease'],
  campaign_blockers: ['customer', 'installation', 'state', 'verdict'],
  release_assessments: ['release', 'version', 'assessment', 'reportedByScanner'],
  installation_state: ['node', 'state', 'release', 'validUntil', 'resolution'],
  report_review: [],
};

export const reportColumns: Record<string, string[]> = {
  campaign_report: ['customer', 'installation', 'state', 'verdict'],
  fleet_report: ['customer', 'installation', 'update', 'support', 'dueAt', 'recommendedRelease'],
  finding_import: ['vulnerability', 'severity', 'component', 'componentVersion', 'assessment'],
};

const standingTag = { found: 'tag tag--flush tag--affected', undecided: 'tag tag--flush tag--review', clear: 'tag tag--flush tag--verified' } as const;

export function RecordLink({ record }: { record: DataRecord }) {
  const href = recordHref(record);
  return href ? <Link href={href}>{record.name}</Link> : <span className="mono">{record.name}</span>;
}

/** `scope`: the records the answer is about; they decide between the words for a vulnerability and for a known issue. */
export function DataRows({ rows, columns, scope = [] }: { rows: DataRow[]; columns: string[]; scope?: DataRecord[] }) {
  const { t } = useI18n();
  return (
    <div className="table-wrap">
      <table className="table table--stack question-table">
        <thead>
          <tr>
            <th scope="col">{t('questions.standing')}</th>
            {columns.map((c) => (
              <th key={c} scope="col">
                {t(`questions.cell.${c}` as MessageKey)}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.ref}>
              <td data-label={t('questions.standing')}>
                <span className={standingTag[r.standing]}>{t(`questions.standing.${r.standing}`)}</span>
              </td>
              {columns.map((c) => (
                <td key={c} data-label={t(`questions.cell.${c}` as MessageKey)} className={c === 'fixedRelease' && !r.cells[c] ? 'cell-none' : undefined}>
                  <Cell row={r} name={c} scope={scope} />
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/** One cell in the reader's words: a link where it names a record of the row, a code explained, otherwise the text itself. */
function Cell({ row, name, scope }: { row: DataRow; name: string; scope: DataRecord[] }) {
  const { t, formatDateTime } = useI18n();
  const words = scopeWords(scope, t);
  const value = row.cells[name];
  const reasons = (row.cells.reason ?? '').split(', ').filter(Boolean);
  if (value === null || value === undefined) {
    // A gap of the whole node list has no node or state of its own, only its reason.
    return name === 'state' && reasons.length > 0 ? <span className="hint">{reasons.map((r) => coded(t, r, 'gap.reason.')).join(' ')}</span> : '—';
  }
  const record = row.records.find((r) => r.kind === name);
  if (record && ['customer', 'installation', 'vulnerability', 'release'].includes(name)) return <RecordLink record={record} />;
  switch (name) {
    case 'state':
      return (
        <>
          <span className={`${stateTag(value as InstallationState)} tag--flush`}>{coded(words, value, 'exposure.state.')}</span>
          <span className="hint block">
            {reasons.map((r) => coded(words, r, 'questions.reason.', 'exposure.reason.', 'gap.reason.', 'nodeEvidence.reason.')).join(' ')}
          </span>
        </>
      );
    case 'evidence':
      return (
        <>
          {coded(t, value, 'nodeEvidence.state.')}
          <span className="hint block">{reasons.map((r) => coded(t, r, 'nodeEvidence.reason.')).join(' ')}</span>
        </>
      );
    case 'observedAt': {
      const evidence = row.records.find((r) => r.kind === 'evidence');
      const text = <time dateTime={value}>{formatDateTime(new Date(value))}</time>;
      return evidence ? <Link href={`/evidence/${evidence.id}`}>{text}</Link> : text;
    }
    case 'validUntil':
    case 'dueAt':
      return <time dateTime={value}>{formatDateTime(new Date(value))}</time>;
    case 'resolution':
      return <span className="cell-sentence">{coded(t, value, 'gap.resolution.')}</span>;
    case 'update':
      return coded(t, value, 'support.update.');
    case 'support':
      return coded(t, value, 'support.state.');
    case 'verdict':
      return coded(t, value, 'questions.verdict.');
    case 'assessment':
      return coded(t, value, 'questions.assessment.');
    case 'severity':
      return <span className={`sev sev--${value}`}>{coded(t, value, 'severity.')}</span>;
    case 'reportedByScanner':
      return t(value === 'yes' ? 'questions.yes' : 'questions.no');
    default:
      return <span className="mono">{value}</span>;
  }
}
