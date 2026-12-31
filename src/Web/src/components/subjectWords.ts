// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { SubjectRef } from '../api/knownIssues';
import type { MessageKey } from '../i18n/messages';

/** What a campaign or its rows say when they are about a fault and not about a vulnerability (docs/114 §2). */
const aboutIssue: Partial<Record<MessageKey, MessageKey>> = {
  'exposure.state.affected': 'issues.state.in_scope',
  'exposure.state.fixed': 'issues.exposure.fixed',
  'exposure.state.not_affected': 'issues.exposure.not_affected',
  'exposure.reason.node_affected': 'issues.reason.release_with_issue',
  'exposure.reason.all_nodes_resolved': 'issues.reason.all_nodes_resolved',
  'campaign.group.affected': 'issues.campaign.affected',
  'campaign.group.resolved': 'issues.campaign.resolved',
  'campaign.group.resolvedOrNot': 'issues.campaign.resolvedOrNot',
  'closure.lead': 'issues.closure.lead',
  'closure.cause.installation_not_resolved': 'issues.closure.not_resolved',
  'campaign.targetHint': 'issues.campaign.targetHint',
  'campaign.targetEmpty': 'issues.campaign.targetEmpty',
  'advice.action.update_installations': 'issues.advice.update_installations',
  'advice.reason.runs_affected_release': 'issues.advice.runs_release',
  'summary.found.campaign_report': 'issues.campaign.affected',
  'summary.fact.customers': 'issues.summary.customers',
  'questions.found.report_review': 'issues.campaign.affected',
  'questions.reason.assessment_affected': 'issues.reason.release_with_issue',
  'questions.reason.assessment_not_affected': 'issues.reason.release_without_issue',
  'notices.detailLead': 'issues.notice.detailLead',
  'notices.recipientsLead': 'issues.notice.recipientsLead',
  'notices.approveNobody': 'issues.notice.approveNobody',
  'notices.noCampaign': 'issues.notice.noCampaign',
  'notices.reason.affected': 'issues.state.in_scope',
  'notices.reason.potentially_affected': 'issues.state.possibly_in_scope',
  'notices.reason.resolved_by_evidence': 'issues.notice.resolved',
  'notices.inclusion.affected': 'issues.notice.affected',
  'notices.inclusion.evidence_not_affected': 'issues.notice.notAffected',
};

export const subjectWords =
  (kind: SubjectRef['kind'], t: (key: MessageKey) => string) =>
  (key: MessageKey): string =>
    t(kind === 'known_issue' ? (aboutIssue[key] ?? key) : key);

/** The same for an answer that names its records: a campaign or its report about a known issue. */
export const scopeWords = (scope: { kind: string }[], t: (key: MessageKey) => string) =>
  subjectWords(scope.some((r) => r.kind === 'known_issue') ? 'known_issue' : 'vulnerability', t);
