// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { describe, expect, it } from 'vitest';
import { messages, type MessageKey } from '../i18n/messages';
import { scopeWords, subjectWords } from './subjectWords';

/** Screens a campaign, its report, the proposed steps and a notice share; each of their words has to fit a fault too. */
const shared = [
  'exposure.state.',
  'exposure.reason.',
  'campaign.group.',
  'campaign.target',
  'advice.action.update_installations',
  'advice.reason.runs_affected_release',
  'summary.found.campaign_report',
  'summary.fact.',
  'questions.found.report_review',
  'questions.reason.assessment_',
  'notices.detailLead',
  'notices.recipientsLead',
  'notices.approveNobody',
  'notices.reason.',
  'notices.inclusion.',
  'notices.contactProblem.',
  'communications.notice.',
];

describe('subjectWords', () => {
  it.each(['en', 'pl'] as const)('never calls a known issue a vulnerability (%s)', (lang) => {
    const words = subjectWords('known_issue', (key) => messages[lang][key]);
    const keys = (Object.keys(messages.en) as MessageKey[]).filter((k) => shared.some((s) => k.startsWith(s)));
    expect(keys.length).toBeGreaterThan(40);
    expect(keys.map((k) => `${k}: ${words(k)}`).filter((x) => /vulnerab|podatn|bezpiecze|security/i.test(x.slice(x.indexOf(':'))))).toEqual([]);
  });

  it('takes the subject from the records of an answer', () => {
    const t = (key: MessageKey) => messages.en[key];
    expect(scopeWords([{ kind: 'campaign' }, { kind: 'known_issue' }], t)('summary.found.campaign_report')).toBe('With the fault');
    expect(scopeWords([{ kind: 'campaign' }, { kind: 'vulnerability' }], t)('summary.found.campaign_report')).toBe('Affected');
  });
});
