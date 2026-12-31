// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type {
  IssueGroup,
  IssueOutcome,
  IssueSeverity,
  KnownIssue,
  KnownIssueConditionResult,
  KnownIssueContent,
  KnownIssueInstallation,
} from '../api/knownIssues';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { rangeText } from './ComponentRanges';

/** Red stays for vulnerabilities and for a critical fault that spoils data (docs/114 §9); the word says how severe it is. */
const severityLook = (severity: IssueSeverity, category: KnownIssueContent['category']) =>
  severity === 'critical' ? (category === 'data_integrity' ? 'critical' : 'fault') : severity === 'high' ? 'medium' : 'low';

export function IssueSeverityMark({ content }: { content: Pick<KnownIssueContent, 'severity' | 'category'> }) {
  const { t } = useI18n();
  return <span className={`sev sev--${severityLook(content.severity, content.category)}`}>{t(`issues.severity.${content.severity}` as MessageKey)}</span>;
}

const statusTags: Record<KnownIssue['status'], string> = { draft: 'tag tag--review', approved: 'tag tag--verified', withdrawn: 'tag tag--info' };

export function IssueStatusTag({ issue }: { issue: Pick<KnownIssue, 'status'> }) {
  const { t } = useI18n();
  return <span className={`${statusTags[issue.status]} tag--flush`}>{t(`issues.status.${issue.status}` as MessageKey)}</span>;
}

export const groupTags: Record<IssueGroup, string> = {
  in_scope: 'tag tag--fault',
  possibly_in_scope: 'tag tag--review',
  insufficient_data: 'tag tag--unknown',
  out_of_scope: 'tag tag--info',
};

/** The colour of a count that is not zero; the word beside it says the same. */
export const groupLook: Record<IssueGroup, string> = {
  in_scope: 'fault',
  possibly_in_scope: 'undecided',
  insufficient_data: 'undecided',
  out_of_scope: 'resolved',
};

export const outcomeTags: Record<IssueOutcome, string> = {
  affected: 'tag tag--fault',
  fixed: 'tag tag--verified',
  not_affected: 'tag tag--verified',
  unknown: 'tag tag--unknown',
};

/** The number and title of an issue, the way every list names it. */
export function IssueName({ issue }: { issue: KnownIssue }) {
  const { t } = useI18n();
  return (
    <>
      <Link href={`/known-issues/${issue.id}`}>
        <span className="mono">{issue.externalId}</span> {issue.content.title}
      </Link>
      <span className="observation__sub">
        <IssueSeverityMark content={issue.content} /> {t(`issues.category.${issue.content.category}` as MessageKey)}
      </span>
    </>
  );
}

const reasonText = (reason: string, t: (key: MessageKey) => string) => {
  const own = `issues.reason.${reason}` as MessageKey;
  const text = t(own);
  return text === own ? t(`exposure.reason.${reason}` as MessageKey) : text;
};

/** One condition and how it came out there, with what is missing when it is not settled. */
export function ConditionLine({ result: r }: { result: KnownIssueConditionResult }) {
  const { t } = useI18n();
  const known = r.values.length > 0 ? ` (${r.values.map((v) => v || t('env.absent')).join(', ')})` : '';
  const gap = r.gap === 'none' ? '' : `: ${t(`fact.gap.${r.gap}` as MessageKey)}`;
  return (
    <span className="hint observation__sub">
      {rangeText(r.condition, t)}: {t(`issues.condition.${r.result}` as MessageKey)}
      {gap}
      {known}
    </span>
  );
}

/** The result of one installation with its reason; never a bare state (docs/114 §5). */
export function IssueResult({ state }: { state: KnownIssueInstallation }) {
  const { t } = useI18n();
  return (
    <>
      <span className={`${groupTags[state.group]} tag--flush`}>{t(`issues.state.${state.group}` as MessageKey)}</span>
      <span className="observation__sub">{reasonText(state.reason, t)}</span>
      {state.conditions.map((c) => (
        <ConditionLine key={`${c.condition.key}:${c.condition.from ?? ''}:${c.condition.below ?? ''}`} result={c} />
      ))}
      {state.declaredVersions.length > 0 && (
        <span className="hint observation__sub">{t('issues.declared').replace('{versions}', state.declaredVersions.join(', '))}</span>
      )}
    </>
  );
}
