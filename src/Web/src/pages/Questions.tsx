// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { everyPage, largestPage } from '../api/everyPage';
import { Pick as PickOne } from '../components/PickField';
import { useEffect, useMemo, useState, type FormEvent } from 'react';
import type { AiTaskDetail } from '../api/ai';
import * as campaignsApi from '../api/campaigns';
import type { CampaignSummary } from '../api/campaigns';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as baseApi from '../api/installedBase';
import type { Customer } from '../api/installedBase';
import * as productsApi from '../api/products';
import type { Product } from '../api/products';
import * as questionsApi from '../api/questions';
import {
  questionFields,
  questionHref,
  questionKeys,
  scopeFields,
  type DataAnswer,
  type DataRow,
  type QuestionKey,
  type QuestionScope,
  type ScopeField,
} from '../api/questions';
import { AiAssist, AnswerList, AnswerPoints, type AiAssistClient } from '../components/AiAssist';
import { DataRows, RecordLink, coded, questionColumns, recordHref, reportColumns } from '../components/DataRows';
import { MetricStrip } from '../components/Metric';
import { scopeWords } from '../components/subjectWords';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { currentSearch, Link, navigate } from '../router';

export type QuestionsClient = Pick<typeof questionsApi, 'answerQuestion'> &
  Pick<typeof productsApi, 'listProducts'> &
  Pick<typeof baseApi, 'listCustomers' | 'getInstallation'> &
  Pick<typeof campaignsApi, 'listCampaigns'>;

const defaultClient: QuestionsClient = {
  answerQuestion: questionsApi.answerQuestion,
  listProducts: productsApi.listProducts,
  listCustomers: baseApi.listCustomers,
  getInstallation: baseApi.getInstallation,
  listCampaigns: campaignsApi.listCampaigns,
};

interface Asked {
  question: QuestionKey;
  scope: QuestionScope;
}

/** The question in the address, with only the fields it takes. */
export function readQuestion(search: string): { question: QuestionKey; scope: QuestionScope; given: boolean } {
  const q = new URLSearchParams(search);
  const named = questionKeys.find((k) => k === q.get('question'));
  const question = named ?? 'affected_customers';
  const { needs, takes } = questionFields[question];
  const scope: QuestionScope = {};
  for (const f of scopeFields) {
    const v = q.get(f);
    if (v && (needs.includes(f) || takes.includes(f))) scope[f] = v;
  }
  return { question, scope, given: named !== undefined };
}

const complete = ({ question, scope }: Asked) => questionFields[question].needs.every((f) => scope[f]);

const unitKey = (a: DataAnswer) => `questions.unit.${a.unit}` as MessageKey;

/**
 * Questions about the organisation's own data (FR-097–098, docs/75). The answer is worked out by rules on the server and
 * stands on its own: scope, matches, what is undecided, the time and a link to every record. With the AI feature on, a
 * local model can put it into words and take a follow-up; that text is kept apart from the answer and changes nothing.
 */
export function Questions({
  tenant,
  client = defaultClient,
  aiClient,
  aiPollMs,
}: {
  tenant: Membership;
  client?: QuestionsClient;
  aiClient?: AiAssistClient;
  aiPollMs?: number;
}) {
  const { t } = useI18n();
  const initial = useMemo(() => readQuestion(currentSearch()), []);
  const [draft, setDraft] = useState<Asked>({ question: initial.question, scope: initial.scope });
  const [asked, setAsked] = useState<Asked | null>(initial.given && complete(initial) ? { question: initial.question, scope: initial.scope } : null);
  const [loaded, setLoaded] = useState<{ asked: Asked; outcome: DataAnswer | 'missing' | 'failed' } | null>(null);
  const [products, setProducts] = useState<Product[]>([]);
  const [customers, setCustomers] = useState<Customer[]>([]);
  const [campaigns, setCampaigns] = useState<CampaignSummary[]>([]);
  const [installation, setInstallation] = useState<string | null>(null);
  const installationId = initial.scope.installationId;

  useEffect(() => {
    const controller = new AbortController();
    const { signal } = controller;
    everyPage((c) => client.listProducts(tenant.tenantId, false, c, signal, undefined, largestPage)).then(setProducts, () => undefined);
    everyPage((c) => client.listCustomers(tenant.tenantId, false, c, signal, undefined, largestPage)).then(setCustomers, () => undefined);
    client.listCampaigns(tenant.tenantId, signal).then(
      (p) => setCampaigns(p.items),
      () => undefined,
    );
    if (installationId)
      client.getInstallation(tenant.tenantId, installationId, signal).then(
        (i) => setInstallation(i.externalId),
        () => undefined,
      );
    return () => controller.abort();
  }, [client, tenant.tenantId, installationId]);

  useEffect(() => {
    if (!asked) return;
    const controller = new AbortController();
    client.answerQuestion(tenant.tenantId, asked.question, asked.scope, controller.signal).then(
      (outcome) => setLoaded({ asked, outcome }),
      (err: unknown) => !controller.signal.aborted && setLoaded({ asked, outcome: err instanceof ApiError && err.status === 404 ? 'missing' : 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, asked]);

  const choose = (question: QuestionKey) => {
    const { needs, takes } = questionFields[question];
    // Keep what the new question takes too; the installation and report come from the page that opened this one.
    const from = { ...initial.scope, ...draft.scope };
    const scope: QuestionScope = {};
    for (const f of [...needs, ...takes]) if (from[f]) scope[f] = from[f];
    setDraft({ question, scope });
  };

  const set = (field: ScopeField, value: string) =>
    setDraft((d) => {
      // An empty value means the field is not part of the question.
      return { ...d, scope: { ...d.scope, [field]: value || undefined } };
    });

  const submit = (e: FormEvent) => {
    e.preventDefault();
    const next: Asked = { question: draft.question, scope: { ...draft.scope } };
    if (next.scope.vulnerabilityId) next.scope.vulnerabilityId = next.scope.vulnerabilityId.trim();
    if (!complete(next)) return;
    navigate(questionHref(next.question, next.scope), { replace: true });
    setAsked(next);
  };

  const { needs, takes } = questionFields[draft.question];
  const has = (f: ScopeField) => needs.includes(f) || takes.includes(f);
  const fromPage = (draft.question === 'installation_state' && !draft.scope.installationId) || (draft.question === 'report_review' && !draft.scope.reportId);
  const outcome = asked && loaded?.asked === asked ? loaded.outcome : null;

  return (
    <>
      <header className="page-header">
        <h1>{t('questions.title')}</h1>
        <p className="lead">{t('questions.lead')}</p>
      </header>

      <section className="panel" aria-labelledby="questions-ask">
        <h2 id="questions-ask" className="visually-hidden">
          {t('questions.ask')}
        </h2>
        <form className="question-form" onSubmit={submit}>
          <label className="field question-form__question">
            <span>{t('questions.choose')}</span>
            <select value={draft.question} onChange={(e) => choose(e.target.value as QuestionKey)}>
              {questionKeys.map((k) => (
                <option key={k} value={k}>
                  {t(`questions.q.${k}`)}
                </option>
              ))}
            </select>
          </label>
          {has('campaignId') && (
            <label className="field">
              <span>{t('questions.campaign')}</span>
              <select value={draft.scope.campaignId ?? ''} onChange={(e) => set('campaignId', e.target.value)}>
                <option value="">{t('questions.pick')}</option>
                {campaigns.map((c) => (
                  <option key={c.campaign.id} value={c.campaign.id}>
                    {c.campaign.title}
                  </option>
                ))}
              </select>
            </label>
          )}
          {has('vulnerabilityId') && (
            <label className="field">
              <span>{needs.includes('vulnerabilityId') ? t('exposure.vulnerability') : t('questions.vulnerabilityOptional')}</span>
              <input
                className="mono"
                value={draft.scope.vulnerabilityId ?? ''}
                onChange={(e) => set('vulnerabilityId', e.target.value)}
                placeholder="CVE-2026-12345"
                maxLength={100}
                spellCheck={false}
                autoComplete="off"
              />
            </label>
          )}
          {has('productId') && (
            <label className="field">
              <span>{t('base.product')}</span>
              <PickOne
                value={draft.scope.productId ?? ''}
                all={needs.includes('productId') ? t('questions.pick') : t('impact.allProducts')}
                options={products.map((p) => ({ value: p.id, label: p.name }))}
                onChange={(v) => set('productId', v)}
              />
            </label>
          )}
          {has('customerId') && (
            <label className="field">
              <span>{t('base.customer')}</span>
              <PickOne
                value={draft.scope.customerId ?? ''}
                all={t('impact.allCustomers')}
                options={customers.map((c) => ({ value: c.id, label: c.name, hint: c.externalId }))}
                onChange={(v) => set('customerId', v)}
              />
            </label>
          )}
          {has('installationId') && draft.scope.installationId && (
            <p className="question-form__fixed">
              {t('questions.installation')} <Link href={`/installations/${draft.scope.installationId}`}>{installation ?? t('questions.opened')}</Link>
              {takes.includes('installationId') && (
                <button type="button" className="button-quiet" onClick={() => set('installationId', '')}>
                  {t('questions.allInstallations')}
                </button>
              )}
            </p>
          )}
          {fromPage ? (
            <p className="hint">
              {t(draft.question === 'installation_state' ? 'questions.fromInstallation' : 'questions.fromReport')}{' '}
              <Link href={draft.question === 'installation_state' ? '/installations' : '/fleet/reports'}>
                {t(draft.question === 'installation_state' ? 'nav.installations' : 'freports.link')}
              </Link>
            </p>
          ) : (
            <button type="submit" className="button-secondary" disabled={!complete(draft)}>
              {t('questions.answer')}
            </button>
          )}
        </form>
        {asked && outcome === null && <p className="hint">{t('questions.working')}</p>}
        {(outcome === 'missing' || outcome === 'failed') && (
          <p className="notice" role="alert">
            {t(outcome === 'missing' ? 'questions.missing' : 'product.failed')}
          </p>
        )}
      </section>

      {asked && outcome !== null && typeof outcome === 'object' && (
        <>
          <Answer answer={outcome} />
          {outcome.outcome !== 'no_data' && (
            <Wording key={questionHref(asked.question, asked.scope)} tenant={tenant} asked={asked} answer={outcome} client={aiClient} pollMs={aiPollMs} />
          )}
        </>
      )}
    </>
  );
}

function Answer({ answer: a }: { answer: DataAnswer }) {
  const { t, formatDateTime } = useI18n();
  const words = scopeWords(a.scope, t);
  const named = new Set(a.scope.map((r) => r.kind));
  // A column whose record the question already names would repeat the same value in every row.
  const cols = (a.question === 'report_review' ? (reportColumns[a.facts.reportKind ?? ''] ?? []) : questionColumns[a.question]).filter(
    (c) => !(['customer', 'installation', 'vulnerability'].includes(c) && named.has(c)),
  );
  const facts = Object.entries(a.facts).filter((f): f is [string, string] => f[1] !== null && f[0] !== 'reportKind');
  const factText = (name: string, value: string) =>
    name === 'dueAt'
      ? formatDateTime(new Date(value))
      : name === 'state'
        ? coded(words, value, 'exposure.state.')
        : name === 'reason'
          ? coded(words, value, 'exposure.reason.')
          : name === 'topology'
            ? coded(t, value, 'topology.')
            : name === 'closure'
              ? coded(t, value, 'questions.closure.')
              : name === 'status'
                ? coded(t, value, 'campaign.status.')
                : value;
  return (
    <section className="panel" aria-labelledby="questions-answer">
      <div>
        <h2 id="questions-answer">{t(`questions.q.${a.question}`)}</h2>
        {a.scope.length > 0 && (
          <p className="hint">
            {a.scope.map((r, i) => (
              <span key={`${r.kind}:${r.id}`}>
                {i > 0 && ' · '}
                {coded(t, r.kind, 'questions.record.')} <RecordLink record={r} />
              </span>
            ))}
          </p>
        )}
      </div>
      <p>
        {t(a.outcome === 'undecided' && a.undecided === 0 ? 'questions.outcome.undecidedScope' : `questions.outcome.${a.outcome}`)
          .replace('{found}', String(a.found))
          .replace('{undecided}', String(a.undecided))
          .replace('{inScope}', String(a.inScope))
          .replace('{unit}', t(unitKey(a)))}
      </p>
      {a.inScope > 0 && (
        <MetricStrip
          label={t('questions.counts')}
          items={[
            { key: 'found', label: words(`questions.found.${a.question}`), value: a.found, of: a.inScope, attention: 'affected' },
            { key: 'undecided', label: t('questions.undecided'), value: a.undecided, of: a.inScope, attention: 'review' },
            { key: 'clear', label: t('questions.clear'), value: a.clear, of: a.inScope },
          ]}
        />
      )}
      {facts.length > 0 && (
        <dl className="facts">
          {facts.map(([name, value]) => (
            <div key={name}>
              <dt>{coded(t, name, 'questions.fact.')}</dt>
              <dd className={name === 'sha256' ? 'mono' : undefined} title={name === 'sha256' ? value : undefined}>
                {name === 'sha256' ? `${value.slice(0, 16)}…` : factText(name, value)}
              </dd>
            </div>
          ))}
        </dl>
      )}
      {a.limits.length > 0 && (
        <div className="question-limits">
          <h3>{t('questions.limits')}</h3>
          <ul className="plain-list">
            {a.limits.map((l) => (
              <li key={l.code}>{coded(t, l.code, 'questions.limit.').replace('{n}', String(l.count ?? ''))}</li>
            ))}
          </ul>
        </div>
      )}
      {a.rows.length > 0 && <DataRows rows={a.rows} columns={cols} scope={a.scope} />}
      {a.totalRows > a.rows.length && (
        <p className="hint">{t('questions.moreRows').replace('{shown}', String(a.rows.length)).replace('{total}', String(a.totalRows))}</p>
      )}
      <p className="hint">
        {(a.policyRevision === null ? t('questions.basisNoPolicy') : t('questions.basis').replace('{policy}', String(a.policyRevision)))
          .replace('{algorithm}', a.algorithm)
          .replace('{time}', formatDateTime(new Date(a.asOf)))}
      </p>
    </section>
  );
}

/** The answer put into words by the local model, with a follow-up question of the person's own. */
function Wording({
  tenant,
  asked,
  answer,
  client,
  pollMs,
}: {
  tenant: Membership;
  asked: Asked;
  answer: DataAnswer;
  client?: AiAssistClient;
  pollMs?: number;
}) {
  const { t, locale } = useI18n();
  const [text, setText] = useState('');
  const refs: Record<string, string> = { question: asked.question };
  for (const [k, v] of Object.entries(asked.scope)) if (v) refs[k] = v;
  if (text.trim()) refs.text = text.trim();
  return (
    <AiAssist
      tenant={tenant}
      feature="data_answer"
      refs={refs}
      language={locale}
      title={t('questions.ai')}
      lead={t('questions.ai.lead')}
      runLabel={t('questions.ai.run')}
      client={client}
      pollMs={pollMs}
      form={
        <label className="field">
          <span>{t('questions.ai.text')}</span>
          <input value={text} onChange={(e) => setText(e.target.value)} maxLength={300} autoComplete="off" placeholder={t('questions.ai.placeholder')} />
        </label>
      }
    >
      {(detail) => <Words detail={detail} rows={answer.rows} />}
    </AiAssist>
  );
}

function Words({ detail, rows }: { detail: AiTaskDetail; rows: DataRow[] }) {
  const { t } = useI18n();
  const result = detail.result ?? {};
  if (result.answered !== true) return <p>{t('questions.ai.notInData')}</p>;
  // Citations are checked against the answer's own source list; a row that is no longer there has no link.
  const cited = (id: string) => {
    const source = detail.sources.find((s) => s.id === id);
    if (!source) return null;
    const row = rows.find((r) => r.ref === id);
    // Name what the row is about: a node or a reported vulnerability before the record it belongs to.
    const name = row && (row.cells.node ?? (row.cells.component === undefined ? null : row.cells.vulnerability) ?? row.records[0]?.name);
    const href = source.record ? recordHref(source.record) : null;
    const label = name ?? coded(t, source.kind, 'questions.source.');
    return href ? <Link href={href}>{label}</Link> : <span>{label}</span>;
  };
  return (
    <>
      <p>{typeof result.summary === 'string' ? result.summary : ''}</p>
      <AnswerPoints points={result.points} cited={cited} />
      <AnswerList title={t('questions.ai.unknowns')} items={result.unknowns} />
      <AnswerList title={t('questions.ai.limitations')} items={result.limitations} />
      {detail.truncated.includes('rows') && <p className="hint">{t('questions.ai.partial')}</p>}
    </>
  );
}
