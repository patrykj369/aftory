// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// An optional AI help on a record's page (PSCP-096, docs/74): shown only when the organisation switched the feature on
// and the person's role includes it. It asks the gateway, waits for the answer and shows it as plain text, marked as
// written by AI, with its sources, the time of its data and anything that stayed out. It never changes the record: what
// a page does with an answer (e.g. copy a draft into an editor) is the person's own next step.
import { useEffect, useId, useRef, useState, type ReactNode } from 'react';
import * as aiApi from '../api/ai';
import { finished, type AiFeatureKey, type AiTask, type AiTaskDetail } from '../api/ai';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { hasAnyRole } from '../session/SessionProvider';

export type AiAssistClient = Pick<typeof aiApi, 'getAiStatus' | 'requestAiTask' | 'getAiTask' | 'cancelAiTask'>;

type T = (k: MessageKey) => string;

export const aiStateTag = (state: AiTask['state']) =>
  state === 'completed'
    ? 'tag tag--verified'
    : state === 'failed'
      ? 'tag tag--affected'
      : state === 'queued' || state === 'running'
        ? 'tag tag--info'
        : 'tag tag--review';

const knownReasons = [
  'timeout',
  'rate_limited',
  'provider_error',
  'provider_refused',
  'auth_failed',
  'model_missing',
  'redirect_refused',
  'egress_refused',
  'bad_response',
  'policy_changed',
  'access_revoked',
  'cancelled_by_person',
  'feature_changed',
  'ai_disabled',
  'circuit_open',
  'budget_exhausted',
  'no_data',
];

const knownChecks = [
  'state_claim',
  'unknown_identifier',
  'unknown_number',
  'contact_data',
  'unknown_link',
  'unknown_source',
  'missing_source',
  'notice_rules',
  'active_content',
  'unexpected_field',
  'coverage_claim',
  'undecided_claim',
  'wrong_count',
  'no_content',
  'compliance_claim',
  'safety_claim',
  'action_claim',
  'command',
  'unknown_step',
];

export const aiReasonText = (t: T, reason: string | null) => {
  if (!reason) return t('ai.reason.none');
  if (reason.startsWith('invalid_output:')) {
    const check = reason.slice('invalid_output:'.length);
    return `${t('ai.reason.invalid_output')} (${knownChecks.includes(check) ? t(`ai.check.${check}` as MessageKey) : check})`;
  }
  return knownReasons.includes(reason) ? t(`ai.reason.${reason}` as MessageKey) : reason;
};

const blockedCodes = [
  'provider_missing',
  'provider_not_local',
  'local_only_feature',
  'no_data',
  'budget_needed',
  'consent_needed',
  'budget_exhausted',
  'circuit_open',
  'queue_full',
  'role',
];

type Availability = { kind: 'hidden' } | { kind: 'ready' } | { kind: 'blocked'; code: string };

export function AiAssist({
  tenant,
  feature,
  refs,
  language,
  title,
  lead,
  runLabel,
  client = aiApi,
  pollMs = 1500,
  form,
  children,
}: {
  tenant: Membership;
  feature: AiFeatureKey;
  refs: Record<string, string>;
  language: 'en' | 'pl';
  title: string;
  lead: string;
  runLabel: string;
  client?: AiAssistClient;
  pollMs?: number;
  /** Fields that belong to the request, above its button. */
  form?: ReactNode;
  children: (detail: AiTaskDetail) => ReactNode;
}) {
  const { t, formatDateTime } = useI18n();
  const headingId = useId();
  const [availability, setAvailability] = useState<Availability>({ kind: 'hidden' });
  const [busy, setBusy] = useState(false);
  const [task, setTask] = useState<AiTask | null>(null);
  const [detail, setDetail] = useState<AiTaskDetail | null>(null);
  const [error, setError] = useState<string | null>(null);
  const alive = useRef(true);
  const mayAsk = hasAnyRole(tenant, 'administrator', 'security-manager', 'operator');

  useEffect(() => {
    alive.current = true;
    return () => {
      alive.current = false;
    };
  }, []);

  useEffect(() => {
    if (!mayAsk) return;
    const controller = new AbortController();
    client.getAiStatus(tenant.tenantId, controller.signal).then(
      (status) => {
        const f = status.features.find((x) => x.key === feature);
        if (!status.instanceEnabled || !f || !f.enabled || f.unavailableReason === 'ai_disabled' || f.unavailableReason === 'feature_disabled') {
          setAvailability({ kind: 'hidden' });
        } else if (f.unavailableReason) {
          setAvailability({ kind: 'blocked', code: f.unavailableReason });
        } else {
          setAvailability({ kind: 'ready' });
        }
      },
      () => !controller.signal.aborted && setAvailability({ kind: 'hidden' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, feature, mayAsk]);

  if (!mayAsk || availability.kind === 'hidden') return null;

  const codeText = (code: string | undefined) => (code && blockedCodes.includes(code) ? t(`ai.code.${code}` as MessageKey) : t('assist.failed'));

  const run = async () => {
    setBusy(true);
    setError(null);
    setDetail(null);
    try {
      const queued = await client.requestAiTask(tenant.tenantId, feature, refs, language);
      setTask(queued);
      let current = await client.getAiTask(tenant.tenantId, queued.id);
      for (let i = 0; i < 200 && !finished(current.task.state) && alive.current; i++) {
        await new Promise((r) => setTimeout(r, pollMs));
        current = await client.getAiTask(tenant.tenantId, queued.id);
      }
      if (!alive.current) return;
      setDetail(current);
    } catch (err) {
      if (!alive.current) return;
      setError(codeText(err instanceof ApiError ? err.code : undefined));
    } finally {
      if (alive.current) {
        setBusy(false);
        setTask(null);
      }
    }
  };

  const stop = () => {
    if (task) void client.cancelAiTask(tenant.tenantId, task.id).catch(() => undefined);
  };

  const answer = detail && detail.task.state === 'completed' && detail.result && !detail.withheld ? detail : null;
  const when = (v: string | null) => (v ? formatDateTime(new Date(v)) : '—');

  return (
    <section className="panel ai-assist" aria-labelledby={headingId}>
      <div>
        <h2 id={headingId}>{title}</h2>
        <p className="hint">{lead}</p>
      </div>
      {availability.kind === 'blocked' ? (
        <p className="hint">{codeText(availability.code)}</p>
      ) : (
        <>
          {form}
          <div className="actions-row">
            <button type="button" className="button-secondary" disabled={busy} onClick={() => void run()}>
              {busy ? t('assist.working') : detail ? t('assist.again') : runLabel}
            </button>
            {busy && task && (
              <button type="button" className="button-quiet" onClick={stop}>
                {t('assist.stop')}
              </button>
            )}
          </div>
        </>
      )}
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      {detail && !answer && (
        <p role="status">
          <span className={aiStateTag(detail.task.state)}>{t(`ai.taskState.${detail.task.state}` as MessageKey)}</span>{' '}
          {detail.withheld ? t('assist.withheld') : aiReasonText(t, detail.task.reason)}
        </p>
      )}
      {answer && (
        <div className="ai-assist__answer" role="status">
          <p className="ai-assist__meta">
            <span className="tag tag--info">{answer.generatedByAi ? t('assist.byAi') : t('assist.bySynthetic')}</span>
            <span className="hint">
              {t('assist.meta')
                .replace('{model}', answer.task.model ?? answer.task.provider)
                .replace('{asOf}', when(answer.task.dataAsOf ?? answer.task.createdAt))
                .replace('{at}', when(answer.task.finishedAt))}
            </span>
          </p>
          {answer.stale && (
            <p className="notice" role="alert">
              {t('assist.stale')}
            </p>
          )}
          {children(answer)}
          {answer.sources.some((s) => s.url) && (
            <p className="hint">
              {t('assist.sourceLinks')}{' '}
              {answer.sources
                .filter((s) => s.url)
                .map((s, i) => (
                  <span key={s.id}>
                    {i > 0 && ', '}
                    <a href={s.url ?? undefined} target="_blank" rel="noreferrer noopener">
                      {s.id}
                    </a>
                  </span>
                ))}
            </p>
          )}
          {(answer.omitted?.length ?? 0) > 0 && <p className="hint">{t('assist.omitted').replace('{fields}', (answer.omitted ?? []).join(', '))}</p>}
          <p className="hint">{t('assist.disclaimer')}</p>
        </div>
      )}
    </section>
  );
}

/** A list of the answer's texts under a heading; nothing when it is empty. */
export function AnswerList({ title, items }: { title: string; items: unknown }) {
  const list = Array.isArray(items) ? items.filter((x): x is string => typeof x === 'string') : [];
  if (list.length === 0) return null;
  return (
    <>
      <h3>{title}</h3>
      <ul className="ai-assist__list">
        {list.map((x, i) => (
          <li key={i}>{x}</li>
        ))}
      </ul>
    </>
  );
}

/**
 * The points of an answer with what each one cites. A point whose number is not in its own source is kept by the server
 * and marked, so a person checks it against the record first (docs/76 §6).
 */
export function AnswerPoints({ points, cited }: { points: unknown; cited: (id: string) => ReactNode }) {
  const { t } = useI18n();
  const list = Array.isArray(points) ? (points as { text?: unknown; sources?: unknown; review?: unknown }[]).filter((p) => typeof p.text === 'string') : [];
  if (list.length === 0) return null;
  return (
    <ul className="ai-assist__list">
      {list.map((p, i) => (
        <li key={i}>
          {p.text as string}{' '}
          <span className="ai-assist__source">
            {(Array.isArray(p.sources) ? p.sources : [])
              .filter((s): s is string => typeof s === 'string')
              .map((s, n) => (
                <span key={s}>
                  {n > 0 && ', '}
                  {cited(s)}
                </span>
              ))}
          </span>
          {p.review !== undefined && <span className="tag tag--review ai-assist__review">{t('assist.checkNumber')}</span>}
        </li>
      ))}
    </ul>
  );
}
