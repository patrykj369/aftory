// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useId, useState, type FormEvent } from 'react';
import * as environmentApi from '../api/environment';
import type { Membership } from '../api/identity';
import * as issuesApi from '../api/knownIssues';
import {
  issueCategories,
  issueSeverities,
  type IssueCategory,
  type IssueSeverity,
  type KnownIssueContent,
  type KnownIssueContentInput,
  type RelatedKnownIssue,
} from '../api/knownIssues';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { hasAnyRole } from '../session/SessionProvider';
import { Link } from '../router';
import { emptyRange, RangeFields, rangeDraft, rangeInput, type RangeDraft } from './ComponentRanges';
import { Pick as PickOne } from './PickField';
import { useLoaded } from './useLoaded';

export type IssueFormClient = Pick<typeof issuesApi, 'listKnownIssues'> & Pick<typeof environmentApi, 'getEnvironmentComponents'>;

export const defaultFormClient: IssueFormClient = {
  listKnownIssues: issuesApi.listKnownIssues,
  getEnvironmentComponents: environmentApi.getEnvironmentComponents,
};

const maxConditions = 5;

type Named = Pick<RelatedKnownIssue, 'id' | 'externalId' | 'title'>;

/** What a fault is, in the words that later go to customers, with what limits it to some environments (docs/114 §4.1, §4.3). */
export function IssueContentForm({
  tenant,
  issueId,
  content,
  related = [],
  submitLabel,
  busy,
  onSubmit,
  onCancel,
  client = defaultFormClient,
}: {
  tenant: Membership;
  /** The issue being changed: it is not offered as related to itself. */
  issueId?: string;
  content?: KnownIssueContent;
  related?: RelatedKnownIssue[];
  submitLabel: string;
  busy: boolean;
  onSubmit: (content: KnownIssueContentInput) => void;
  onCancel?: () => void;
  client?: IssueFormClient;
}) {
  const { t } = useI18n();
  const id = useId();
  const [title, setTitle] = useState(content?.title ?? '');
  const [category, setCategory] = useState<IssueCategory>(content?.category ?? 'regression');
  const [severity, setSeverity] = useState<IssueSeverity>(content?.severity ?? 'medium');
  const [symptoms, setSymptoms] = useState(content?.symptoms ?? '');
  const [impact, setImpact] = useState(content?.businessImpact ?? '');
  const [workaround, setWorkaround] = useState(content?.workaround ?? 'unknown');
  const [workaroundText, setWorkaroundText] = useState(content?.workaroundText ?? '');
  const [purls, setPurls] = useState(content?.componentPurls.join('\n') ?? '');
  const [note, setNote] = useState(content?.conditionNote ?? '');
  const [conditions, setConditions] = useState<(RangeDraft & { row: number })[]>(() =>
    (content?.conditions ?? []).map((c, row) => ({ ...rangeDraft(c), row })),
  );
  const [links, setLinks] = useState<Named[]>(related.filter((r) => r.own));
  // Written on the other issue: taking it off here would change nothing.
  const elsewhere = related.filter((r) => !r.own);
  const limited = conditions.length > 0 || note !== '' || purls !== '' || links.length > 0;

  const [components] = useLoaded(useCallback((signal: AbortSignal) => client.getEnvironmentComponents(tenant.tenantId, signal), [client, tenant.tenantId]));
  const [others] = useLoaded(
    useCallback((signal: AbortSignal) => client.listKnownIssues(tenant.tenantId, {}, null, signal).then((p) => p.items), [client, tenant.tenantId]),
  );
  const known = components.kind === 'ready' ? components.value.components : [];

  const submit = (e: FormEvent) => {
    e.preventDefault();
    onSubmit({
      title: title.trim(),
      category,
      severity,
      symptoms: symptoms.trim(),
      businessImpact: impact.trim() || null,
      workaround,
      workaroundText: workaround === 'available' ? workaroundText.trim() : null,
      componentPurls: purls
        .split('\n')
        .map((p) => p.trim())
        .filter(Boolean),
      conditionNote: note.trim() || null,
      conditions: conditions.map(rangeInput),
      relatedIssueIds: links.map((l) => l.id),
    });
  };

  const change = (row: number, draft: RangeDraft) => setConditions(conditions.map((c) => (c.row === row ? { ...draft, row } : c)));
  const relatable =
    others.kind === 'ready'
      ? others.value
          .filter(({ issue }) => issue.id !== issueId && !links.some((l) => l.id === issue.id))
          .map(({ issue }) => ({ value: issue.id, label: `${issue.externalId} ${issue.content.title} (${issue.product.name})` }))
      : [];

  return (
    <form className="form" onSubmit={submit}>
      <label className="field">
        <span>{t('issues.titleField')}</span>
        <input value={title} onChange={(e) => setTitle(e.target.value)} maxLength={200} required />
      </label>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('issues.category')}</span>
          <select value={category} onChange={(e) => setCategory(e.target.value as IssueCategory)}>
            {issueCategories.map((c) => (
              <option key={c} value={c}>
                {t(`issues.category.${c}` as MessageKey)}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('issues.severity')}</span>
          <select value={severity} onChange={(e) => setSeverity(e.target.value as IssueSeverity)}>
            {issueSeverities.map((s) => (
              <option key={s} value={s}>
                {t(`issues.severity.${s}` as MessageKey)}
              </option>
            ))}
          </select>
        </label>
      </div>
      <label className="field">
        <span>{t('issues.symptoms')}</span>
        <textarea value={symptoms} onChange={(e) => setSymptoms(e.target.value)} rows={4} maxLength={4000} aria-describedby={`${id}-symptoms`} required />
        <span className="hint" id={`${id}-symptoms`}>
          {t('issues.symptomsHint')}
        </span>
      </label>
      <label className="field">
        <span>{t('issues.impact')}</span>
        <textarea value={impact} onChange={(e) => setImpact(e.target.value)} rows={2} maxLength={4000} aria-describedby={`${id}-impact`} />
        <span className="hint" id={`${id}-impact`}>
          {t('issues.impactHint')}
        </span>
      </label>
      <label className="field field--narrow">
        <span>{t('issues.workaround')}</span>
        <select value={workaround} onChange={(e) => setWorkaround(e.target.value as KnownIssueContent['workaround'])}>
          {(['unknown', 'none', 'available'] as const).map((w) => (
            <option key={w} value={w}>
              {t(`issues.workaround.${w}`)}
            </option>
          ))}
        </select>
      </label>
      {workaround === 'available' && (
        <label className="field">
          <span>{t('issues.workaroundText')}</span>
          <textarea value={workaroundText} onChange={(e) => setWorkaroundText(e.target.value)} rows={3} maxLength={4000} required />
        </label>
      )}

      <details className="details" open={limited || undefined}>
        <summary>{t('issues.optional')}</summary>
        <div className="form">
          <fieldset className="form__set">
            <legend>{t('issues.conditions')}</legend>
            <p className="hint">{t('issues.conditionsHint')}</p>
            {components.kind === 'ready' && known.length === 0 && (
              <p className="hint">
                {t('issues.noComponents')}{' '}
                {hasAnyRole(tenant, 'administrator', 'security-manager') && <Link href="/settings/environment">{t('env.openSettings')}</Link>}
              </p>
            )}
            {conditions.map((c) => (
              <div key={c.row} className="form-inline">
                <RangeFields components={known} draft={c} onChange={(draft) => change(c.row, draft)} />
                <button
                  type="button"
                  className="button-quiet"
                  aria-label={t('issues.removeCondition').replace('{component}', known.find((k) => k.key === c.componentKey)?.name ?? '')}
                  onClick={() => setConditions(conditions.filter((x) => x.row !== c.row))}
                >
                  {t('env.remove')}
                </button>
              </div>
            ))}
            {known.length > 0 && conditions.length < maxConditions && (
              <button
                type="button"
                className="button-secondary"
                onClick={() => setConditions([...conditions, { ...emptyRange, row: Math.max(-1, ...conditions.map((c) => c.row)) + 1 }])}
              >
                {t('issues.addCondition')}
              </button>
            )}
            <label className="field">
              <span>{t('issues.conditionNote')}</span>
              <input value={note} onChange={(e) => setNote(e.target.value)} maxLength={1000} aria-describedby={`${id}-note`} />
              <span className="hint" id={`${id}-note`}>
                {t('issues.conditionNoteHint')}
              </span>
            </label>
          </fieldset>

          <label className="field">
            <span>{t('issues.component')}</span>
            <textarea
              className="mono"
              value={purls}
              onChange={(e) => setPurls(e.target.value)}
              rows={2}
              placeholder="pkg:nuget/Npgsql"
              spellCheck={false}
              aria-describedby={`${id}-purls`}
            />
            <span className="hint" id={`${id}-purls`}>
              {t('issues.componentHint')}
            </span>
          </label>

          <div className="field">
            <span>{t('issues.related')}</span>
            {links.length > 0 && (
              <ul className="plain-list">
                {links.map((l) => (
                  <li key={l.id}>
                    <span className="mono">{l.externalId}</span> {l.title}{' '}
                    <button
                      type="button"
                      className="text-button"
                      aria-label={t('issues.relatedRemove').replace('{issue}', l.externalId)}
                      onClick={() => setLinks(links.filter((x) => x.id !== l.id))}
                    >
                      {t('env.remove')}
                    </button>
                  </li>
                ))}
              </ul>
            )}
            {relatable.length > 0 && (
              <label className="field">
                <span className="visually-hidden">{t('issues.relatedAdd')}</span>
                <PickOne
                  value=""
                  all={t('issues.relatedAdd')}
                  options={relatable}
                  onChange={(value) => {
                    const found = others.kind === 'ready' ? others.value.find(({ issue }) => issue.id === value) : undefined;
                    if (found) setLinks([...links, { id: found.issue.id, externalId: found.issue.externalId, title: found.issue.content.title }]);
                  }}
                />
              </label>
            )}
            {elsewhere.length > 0 && <span className="hint">{t('issues.relatedOther').replace('{list}', elsewhere.map((r) => r.externalId).join(', '))}</span>}
            <span className="hint">{t('issues.relatedHint')}</span>
          </div>
        </div>
      </details>

      <div className="actions-row">
        <button type="submit" className="button-primary" disabled={busy}>
          {submitLabel}
        </button>
        {onCancel && (
          <button type="button" className="button-quiet" onClick={onCancel}>
            {t('issues.cancel')}
          </button>
        )}
      </div>
    </form>
  );
}
