// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback } from 'react';
import type { Membership } from '../api/identity';
import * as issuesApi from '../api/knownIssues';
import { subjectHref, type ListedKnownIssue, type SubjectRef } from '../api/knownIssues';
import { useI18n } from '../i18n/I18nProvider';
import { Link } from '../router';
import { Pick as PickOne } from './PickField';
import { useLoaded } from './useLoaded';

/** What a new campaign or notice will be about: a vulnerability by its identifier or an approved known issue by its id. */
export interface SubjectChoice {
  kind: SubjectRef['kind'];
  value: string;
}

export type SubjectClient = Pick<typeof issuesApi, 'listKnownIssues'>;

/** A new record says which of the two it is about, never both (docs/114 §6). */
export const subjectBody = ({ kind, value }: SubjectChoice) => (kind === 'known_issue' ? { knownIssueId: value } : { vulnerabilityId: value.trim() });

/** Every approved known issue of a product; nothing until a product is chosen. */
function useApprovedIssues(tenant: Membership, productId: string, wanted: boolean, client: SubjectClient) {
  const load = useCallback(
    async (signal: AbortSignal) => {
      const found: ListedKnownIssue[] = [];
      let cursor: string | null = null;
      if (!wanted || !productId) return found;
      do {
        const page = await client.listKnownIssues(tenant.tenantId, { productId, status: 'approved' }, cursor, signal);
        found.push(...page.items);
        cursor = page.nextCursor;
      } while (cursor);
      return found;
    },
    [client, tenant.tenantId, productId, wanted],
  );
  return useLoaded(load)[0];
}

/** The fields that say what a new campaign or notice is about; the product stands beside them in the form. */
export function SubjectField({
  tenant,
  productId,
  choice,
  onChange,
  vulnerabilityLabel,
  client = issuesApi,
}: {
  tenant: Membership;
  productId: string;
  choice: SubjectChoice;
  onChange: (choice: SubjectChoice, issue?: ListedKnownIssue) => void;
  vulnerabilityLabel: string;
  client?: SubjectClient;
}) {
  const { t } = useI18n();
  const about = choice.kind === 'known_issue';
  const issues = useApprovedIssues(tenant, productId, about, client);
  const found = issues.kind === 'ready' ? issues.value : [];
  const options = found.map(({ issue }) => ({ value: issue.id, label: `${issue.externalId} ${issue.content.title}` }));
  return (
    <>
      <label className="field field--narrow">
        <span>{t('subject.about')}</span>
        <select value={choice.kind} onChange={(e) => onChange({ kind: e.target.value as SubjectRef['kind'], value: '' })}>
          <option value="vulnerability">{t('subject.vulnerability')}</option>
          <option value="known_issue">{t('subject.known_issue')}</option>
        </select>
      </label>
      {about ? (
        <label className="field">
          <span>{t('subject.issue')}</span>
          <PickOne
            value={choice.value}
            required
            all={t(productId ? 'subject.chooseIssue' : 'subject.productFirst')}
            options={options}
            onChange={(value) =>
              onChange(
                { kind: 'known_issue', value },
                found.find((i) => i.issue.id === value),
              )
            }
          />
          {issues.kind === 'failed' && <span className="hint">{t('subject.failed')}</span>}
          {productId && issues.kind === 'ready' && found.length === 0 && <span className="hint">{t('subject.noIssues')}</span>}
        </label>
      ) : (
        <label className="field">
          <span>{vulnerabilityLabel}</span>
          <input
            className="mono"
            value={choice.value}
            onChange={(e) => onChange({ kind: 'vulnerability', value: e.target.value })}
            placeholder="CVE-2026-12345"
            maxLength={100}
            spellCheck={false}
            autoComplete="off"
            required
          />
        </label>
      )}
    </>
  );
}

/** The identifier of what a record is about, as a link to it; the title of a known issue stands beside it. */
export function SubjectLink({ subject }: { subject: SubjectRef }) {
  return (
    <>
      <Link href={subjectHref(subject)} className="mono">
        {subject.identifier}
      </Link>
      {subject.title && ` ${subject.title}`}
    </>
  );
}
