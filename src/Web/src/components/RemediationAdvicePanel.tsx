// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useId, useState } from 'react';
import type { Membership } from '../api/identity';
import * as reportingApi from '../api/reporting';
import type { AdviceStep, RemediationAdvice } from '../api/reporting';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { AiAssist, AnswerList, AnswerPoints, type AiAssistClient } from './AiAssist';
import { RecordLink, coded } from './DataRows';

export type AdviceClient = Pick<typeof reportingApi, 'getCampaignAdvice' | 'getVulnerabilityAdvice'>;

export type AdviceScope = { campaignId: string } | { vulnerabilityId: string; productId?: string };

const stepId = (action: string) => action.replaceAll('_', '-');

/** The screen where a person does the step, when it is another one than the page the advice stands on. */
function stepHref(step: AdviceStep, scope: AdviceScope, vulnerabilityId: string | undefined): string | null {
  const v = encodeURIComponent(vulnerabilityId ?? '');
  switch (step.action) {
    case 'open_campaign':
      return `/campaigns?vulnerabilityId=${v}${step.records[0] ? `&productId=${encodeURIComponent(step.records[0].id)}` : ''}`;
    case 'compute_plan':
      return 'campaignId' in scope ? `/planner?campaignId=${encodeURIComponent(scope.campaignId)}` : null;
    case 'check_reporting':
      return '/cra';
    default:
      return null;
  }
}

/**
 * The Remediation Advisor (FR-100, docs/76 §4): steps the rules propose from the records, with the reason and the records
 * each one concerns. Nothing here carries a step out; it disappears when the records change. With the AI feature on, a
 * model can explain the same steps; the list stays complete whatever it says.
 */
export function RemediationAdvicePanel({
  tenant,
  scope,
  version,
  client = reportingApi,
  aiClient,
  aiPollMs,
}: {
  tenant: Membership;
  scope: AdviceScope;
  /** Changes when the page's record changed, so the steps are read again. */
  version?: string | number;
  client?: AdviceClient;
  aiClient?: AiAssistClient;
  aiPollMs?: number;
}) {
  const { t, locale, formatDateTime } = useI18n();
  const headingId = useId();
  const [advice, setAdvice] = useState<RemediationAdvice | 'failed' | null>(null);
  const campaignId = 'campaignId' in scope ? scope.campaignId : undefined;
  const vulnerabilityId = 'vulnerabilityId' in scope ? scope.vulnerabilityId : undefined;
  const productId = 'productId' in scope ? scope.productId : undefined;

  useEffect(() => {
    const controller = new AbortController();
    const { signal } = controller;
    (campaignId
      ? client.getCampaignAdvice(tenant.tenantId, campaignId, signal)
      : client.getVulnerabilityAdvice(tenant.tenantId, vulnerabilityId ?? '', productId, signal)
    ).then(setAdvice, () => !signal.aborted && setAdvice('failed'));
    return () => controller.abort();
  }, [client, tenant.tenantId, campaignId, vulnerabilityId, productId, version]);

  const ready = advice !== null && advice !== 'failed' ? advice : null;
  const named = ready?.scope.find((r) => r.kind === 'vulnerability')?.id;
  const refs: Record<string, string> = campaignId ? { campaignId } : { vulnerabilityId: vulnerabilityId ?? '', ...(productId ? { productId } : {}) };
  return (
    <>
      <section className="panel" aria-labelledby={headingId} aria-busy={advice === null}>
        <div>
          <h2 id={headingId}>{t('advice.title')}</h2>
          <p className="hint">{t('advice.lead')}</p>
        </div>
        {advice === 'failed' && <p className="hint">{t('product.failed')}</p>}
        {ready && ready.steps.length === 0 && <p>{t(ready.inScope === 0 ? 'advice.nothingInScope' : 'advice.none')}</p>}
        {ready && ready.steps.length > 0 && (
          <ul className="advice-steps">
            {ready.steps.map((s) => {
              const href = stepHref(s, scope, named);
              return (
                <li key={s.action}>
                  <p className="advice-steps__title">
                    <strong>{coded(t, s.action, 'advice.action.')}</strong>
                    {s.count !== null && s.unit && (
                      <span className="tag">
                        {coded(t, s.unit, 'advice.unit.')}: {s.count}
                      </span>
                    )}
                  </p>
                  <p>{s.reasons.map((r) => coded(t, r, 'advice.reason.')).join(' ')}</p>
                  {(href || s.records.some((r) => r.kind !== 'vulnerability' && r.id !== campaignId)) && (
                    <p className="hint">
                      {s.records
                        .filter((r) => r.kind !== 'vulnerability' && r.id !== campaignId)
                        .map((r, i) => (
                          <span key={`${r.kind}:${r.id}`}>
                            {i > 0 && ', '}
                            <RecordLink record={r} />
                          </span>
                        ))}
                      {s.total > s.records.length && ` ${t('advice.more').replace('{n}', String(s.total - s.records.length))}`}{' '}
                      {href && (
                        <>
                          {s.records.some((r) => r.kind !== 'vulnerability' && r.id !== campaignId) && '· '}
                          <Link href={href}>{t(`advice.open.${s.action}` as MessageKey)}</Link>
                        </>
                      )}
                    </p>
                  )}
                </li>
              );
            })}
          </ul>
        )}
        {ready?.limits.map((l) => (
          <p key={l.code} className="hint">
            {coded(t, l.code, 'questions.limit.').replace('{n}', String(l.count ?? ''))}
          </p>
        ))}
        {ready && (
          <p className="hint">
            {(ready.policyRevision === null ? t('questions.basisNoPolicy') : t('questions.basis').replace('{policy}', String(ready.policyRevision)))
              .replace('{algorithm}', ready.algorithm)
              .replace('{time}', formatDateTime(new Date(ready.asOf)))}
          </p>
        )}
      </section>
      {ready && ready.steps.length > 0 && (
        <AiAssist
          key={JSON.stringify(refs)}
          tenant={tenant}
          feature="remediation_advice"
          refs={refs}
          language={locale}
          title={t('advice.ai')}
          lead={t('advice.ai.lead')}
          runLabel={t('advice.ai.run')}
          client={aiClient}
          pollMs={aiPollMs}
        >
          {(detail) => (
            <>
              <p>{typeof detail.result?.summary === 'string' ? detail.result.summary : ''}</p>
              <AnswerPoints
                points={detail.result?.points}
                cited={(id) => {
                  const step = ready.steps.find((s) => stepId(s.action) === id);
                  if (step) return <span>{coded(t, step.action, 'advice.action.')}</span>;
                  return detail.sources.some((s) => s.id === id) ? <span>{t('advice.source.situation')}</span> : null;
                }}
              />
              <AnswerList title={t('questions.ai.unknowns')} items={detail.result?.unknowns} />
              <AnswerList title={t('questions.ai.limitations')} items={detail.result?.limitations} />
            </>
          )}
        </AiAssist>
      )}
    </>
  );
}
