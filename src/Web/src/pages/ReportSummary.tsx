// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useMemo, useState } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import type { DataRecord } from '../api/questions';
import * as reportingApi from '../api/reporting';
import { audiences, readSummary, summaryHref, type Audience, type ReportBrief, type SummaryFact, type SummaryScope } from '../api/reporting';
import { AiAssist, AnswerList, AnswerPoints, type AiAssistClient } from '../components/AiAssist';
import { CopyText } from '../components/CopyText';
import { DataRows, RecordLink, coded, questionColumns, recordHref, reportColumns } from '../components/DataRows';
import { MetricStrip } from '../components/Metric';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, navigate } from '../router';

export type SummaryClient = Pick<typeof reportingApi, 'getReportBrief'>;

type T = (k: MessageKey) => string;

/** The counts have their own strip, and the time and rules their own line. */
const shownElsewhere = ['scope', 'found', 'undecided', 'settled', 'as_of', 'basis'];

const statePrefixes = ['exposure.state.', 'support.update.', 'nodeEvidence.state.'];

/** A fact as a label and a value, both from the same snapshot; the reader's language, never a sentence built from parts. */
export function factText(t: T, date: (iso: string) => string, f: SummaryFact): [string, string] {
  const v = f.values;
  const fill = (key: MessageKey) =>
    Object.entries(v).reduce(
      (text, [name, value]) => text.replace(`{${name}}`, name === 'at' || name === 'until' || name === 'oldest' ? date(value) : value),
      t(key),
    );
  const label = t(`summary.fact.${f.code}` as MessageKey);
  switch (f.code) {
    case 'state':
      return [`${label}: ${coded(t, v.state ?? '', ...statePrefixes)}`, v.count ?? ''];
    case 'gap_reason':
      return [`${label}: ${coded(t, v.reason ?? '', 'gap.reason.').replace(/\.$/, '')}`, v.count ?? ''];
    case 'adoption':
      return [label.replace('{product}', v.product ?? ''), fill(v.release ? 'summary.value.adoption' : 'summary.value.adoptionNoRelease')];
    case 'closure':
      return [label, v.result === 'blocked' ? fill('summary.value.closureBlocked') : coded(t, v.result ?? '', 'questions.closure.')];
    case 'due':
    case 'deadline':
      return [label, fill(v.passed === 'yes' ? 'summary.value.datePassed' : 'summary.value.date')];
    case 'exceptions':
      return [label, fill(v.until ? 'summary.value.exceptionsUntil' : 'summary.value.count')];
    case 'evidence':
      return [label, fill(v.oldest ? 'summary.value.evidence' : 'summary.value.count')];
    case 'target_release':
      return [label, v.release ?? t('campaign.targetNone')];
    case 'tasks':
    case 'support_ended':
    case 'nodes':
    case 'releases':
      return [label, fill(`summary.value.${f.code}`)];
    default:
      return [label, v.count ?? ''];
  }
}

const columnsOf = (b: ReportBrief) => {
  const named = new Set(b.scope.map((r) => r.kind));
  const all =
    b.subject === 'vulnerability'
      ? questionColumns.affected_customers
      : b.subject === 'evidence_gaps'
        ? questionColumns.stale_evidence
        : (reportColumns[b.subject] ?? []);
  return all.filter((c) => !(['customer', 'installation', 'vulnerability'].includes(c) && named.has(c)));
};

/**
 * A summary of a report or a view for one kind of reader (FR-099, docs/76). The numbers and dates are the rules' own and
 * the same for every reader and with AI off. With the feature on, a model can word them; that text stands apart, is not
 * part of the report's files, and a person decides whether to use it.
 */
export function ReportSummary({
  tenant,
  client = reportingApi,
  aiClient,
  aiPollMs,
}: {
  tenant: Membership;
  client?: SummaryClient;
  aiClient?: AiAssistClient;
  aiPollMs?: number;
}) {
  const { t } = useI18n();
  const initial = useMemo(() => readSummary(window.location.search), []);
  const [audience, setAudience] = useState<Audience>(initial?.audience ?? 'management');
  const [loaded, setLoaded] = useState<{ audience: Audience; outcome: ReportBrief | 'missing' | 'failed' } | null>(null);
  const scope = initial?.scope;

  useEffect(() => {
    if (!scope) return;
    const controller = new AbortController();
    client.getReportBrief(tenant.tenantId, scope, audience, controller.signal).then(
      (outcome) => setLoaded({ audience, outcome }),
      (err: unknown) =>
        !controller.signal.aborted &&
        setLoaded({ audience, outcome: err instanceof ApiError && (err.status === 404 || err.status === 400) ? 'missing' : 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, scope, audience]);

  const choose = (next: Audience) => {
    if (!scope) return;
    setAudience(next);
    navigate(summaryHref(scope, next), { replace: true });
  };

  const outcome = loaded?.audience === audience ? loaded.outcome : null;
  return (
    <>
      <header className="page-header">
        <h1>{scope ? t(`summary.title.${scope.subject}`) : t('summary.title')}</h1>
        <p className="lead">{t('summary.lead')}</p>
      </header>
      {!scope ? (
        <p>
          {t('summary.choose')} <Link href="/fleet/reports">{t('freports.title')}</Link>, <Link href="/campaigns">{t('campaigns.title')}</Link>
        </p>
      ) : (
        <>
          <div className="segmented" role="group" aria-label={t('summary.audience')}>
            {audiences.map((a) => (
              <button key={a} type="button" className="segmented__option" aria-pressed={audience === a} onClick={() => choose(a)}>
                {t(`summary.audience.${a}`)}
              </button>
            ))}
          </div>
          {outcome === null && <p className="hint">{t('questions.working')}</p>}
          {(outcome === 'missing' || outcome === 'failed') && (
            <p className="notice" role="alert">
              {t(outcome === 'missing' ? 'questions.missing' : 'product.failed')}
            </p>
          )}
          {outcome !== null && typeof outcome === 'object' && (
            <>
              <Brief brief={outcome} />
              {outcome.outcome !== 'no_data' && <Narrative key={audience} tenant={tenant} scope={scope} brief={outcome} client={aiClient} pollMs={aiPollMs} />}
            </>
          )}
        </>
      )}
    </>
  );
}

function Brief({ brief: b }: { brief: ReportBrief }) {
  const { t, formatDateTime, formatDate } = useI18n();
  const date = (iso: string) => formatDate(new Date(iso));
  const facts = b.facts.filter((f) => !shownElsewhere.includes(f.code)).map((f) => ({ id: f.id, text: factText(t, date, f) }));
  const found = t(`summary.found.${b.subject}`);
  const basis = (b.policyRevision === null ? t('questions.basisNoPolicy') : t('questions.basis').replace('{policy}', String(b.policyRevision)))
    .replace('{algorithm}', b.algorithm)
    .replace('{time}', formatDateTime(new Date(b.asOf)));
  const limits = b.limits.map((l) => coded(t, l.code, 'questions.limit.').replace('{n}', String(l.count ?? '')));
  const plain = [
    t(`summary.title.${b.subject}`),
    b.scope.map((r) => r.name).join(' · '),
    `${t('summary.inScope')}: ${b.inScope}`,
    `${found}: ${b.found}`,
    `${t('questions.undecided')}: ${b.undecided}`,
    `${t('questions.clear')}: ${b.settled}`,
    ...facts.map((f) => `${f.text[0]}: ${f.text[1]}`),
    ...limits,
    basis,
    b.sha256 ? `SHA-256 ${b.sha256}` : '',
  ]
    .filter(Boolean)
    .join('\n');
  return (
    <section className="panel" aria-labelledby="summary-facts">
      <div className="panel-head">
        <div>
          <h2 id="summary-facts">{t('summary.facts')}</h2>
          {b.scope.length > 0 && (
            <p className="hint">
              {b.scope.map((r, i) => (
                <span key={`${r.kind}:${r.id}`}>
                  {i > 0 && ' · '}
                  {coded(t, r.kind, 'questions.record.')} <RecordLink record={r} />
                </span>
              ))}
            </p>
          )}
        </div>
        {b.outcome !== 'no_data' && <CopyText text={plain} label={t('summary.copy')} />}
      </div>
      {b.outcome === 'no_data' ? (
        <p>{t('questions.outcome.no_data')}</p>
      ) : (
        <MetricStrip
          label={t('questions.counts')}
          items={[
            { key: 'found', label: found, value: b.found, of: b.inScope, attention: b.subject === 'evidence_gaps' ? 'review' : 'affected' },
            { key: 'undecided', label: t('questions.undecided'), value: b.undecided, of: b.inScope, attention: 'review' },
            { key: 'settled', label: t('questions.clear'), value: b.settled, of: b.inScope },
          ]}
        />
      )}
      {facts.length > 0 && (
        <dl className="summary-facts">
          {facts.map((f) => (
            <div key={f.id}>
              <dt>{f.text[0]}</dt>
              <dd>{f.text[1]}</dd>
            </div>
          ))}
        </dl>
      )}
      {limits.length > 0 && (
        <div className="question-limits">
          <h3 className="subhead">{t('summary.limits')}</h3>
          <ul className="plain-list">
            {limits.map((l) => (
              <li key={l}>{l}</li>
            ))}
          </ul>
        </div>
      )}
      {b.rows.length > 0 && (
        <>
          <h3 className="subhead">{t('summary.rows')}</h3>
          <DataRows rows={b.rows} columns={columnsOf(b)} />
        </>
      )}
      <p className="hint">
        {basis}
        {b.sha256 && (
          <>
            {' '}
            SHA-256{' '}
            <span className="mono" title={b.sha256}>
              {b.sha256.slice(0, 16)}…
            </span>
          </>
        )}
      </p>
    </section>
  );
}

function Narrative({
  tenant,
  scope,
  brief,
  client,
  pollMs,
}: {
  tenant: Membership;
  scope: SummaryScope;
  brief: ReportBrief;
  client?: AiAssistClient;
  pollMs?: number;
}) {
  const { t, locale, formatDate } = useI18n();
  const refs: Record<string, string> = { audience: brief.audience };
  for (const [k, v] of Object.entries(scope)) if (v) refs[k] = v;
  const label = (id: string) => {
    if (id === 'counts') return t('summary.source.counts');
    const fact = brief.facts.find((f) => f.id === id);
    return fact ? factText(t, (iso) => formatDate(new Date(iso)), fact)[0] : (brief.rows.find((r) => r.ref === id)?.records[0]?.name ?? null);
  };
  return (
    <AiAssist
      tenant={tenant}
      feature="report_narrative"
      refs={refs}
      language={locale}
      title={t('summary.ai')}
      lead={t('summary.ai.lead')}
      runLabel={t('summary.ai.run')}
      client={client}
      pollMs={pollMs}
    >
      {(detail) => {
        const r = detail.result ?? {};
        const summary = typeof r.summary === 'string' ? r.summary : '';
        const texts = (list: unknown) =>
          (Array.isArray(list) ? list : []).map((p: unknown) => (typeof p === 'string' ? p : ((p as { text?: string }).text ?? '')));
        const cited = (id: string) => {
          const source = detail.sources.find((s) => s.id === id);
          if (!source) return null;
          const href = source.record ? recordHref(source.record as DataRecord) : null;
          const name = label(id) ?? coded(t, source.kind, 'summary.source.');
          return href ? <Link href={href}>{name}</Link> : <span>{name}</span>;
        };
        return (
          <>
            <p>{summary}</p>
            <AnswerPoints points={r.points} cited={cited} />
            <AnswerList title={t('questions.ai.unknowns')} items={r.unknowns} />
            <AnswerList title={t('questions.ai.limitations')} items={r.limitations} />
            <CopyText
              text={[summary, ...texts(r.points), ...texts(r.unknowns), ...texts(r.limitations)].filter(Boolean).join('\n')}
              label={t('summary.ai.copy')}
            />
          </>
        );
      }}
    </AiAssist>
  );
}
