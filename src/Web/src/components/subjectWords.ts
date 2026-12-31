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
};

export const subjectWords =
  (kind: SubjectRef['kind'], t: (key: MessageKey) => string) =>
  (key: MessageKey): string =>
    t(kind === 'known_issue' ? (aboutIssue[key] ?? key) : key);
