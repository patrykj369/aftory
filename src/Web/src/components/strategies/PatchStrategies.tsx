// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useState, type FormEvent } from 'react';
import { ApiError } from '../../api/client';
import * as environmentApi from '../../api/environment';
import type { Membership } from '../../api/identity';
import * as strategiesApi from '../../api/patchStrategies';
import type { PatchApproved, PatchComparison, PatchComparisonDocument, PatchDecision, PatchStrategyRequest } from '../../api/patchStrategies';
import * as upgradesApi from '../../api/upgrades';
import type { TaskDraftPreview } from '../../api/upgrades';
import { useI18n } from '../../i18n/I18nProvider';
import { canDecide } from '../../pages/CampaignClosure';
import { canEditRegistry } from '../../pages/Products';
import { Link, navigate, useFilters } from '../../router';
import { AddForm } from '../AddForm';
import { PlanState } from '../CustomerUpgradePlans';
import { useShown } from '../ShowMore';
import { TaskDrafts } from '../TaskDrafts';
import { problemText, useLoaded, type Loaded } from '../useLoaded';
import { ComparisonView, useStrategyName } from './ComparisonView';
import { draftOf, localDay, requestOf, type Draft, type Subject } from './request';
import { StrategyForm } from './StrategyForm';

export type PatchStrategiesClient = Pick<
  typeof strategiesApi,
  | 'previewPatchStrategies'
  | 'savePatchComparison'
  | 'listPatchComparisons'
  | 'getPatchComparison'
  | 'downloadPatchComparison'
  | 'approvePatchStrategy'
  | 'listPatchDecisions'
  | 'addPatchDecisionTasks'
> &
  Pick<typeof upgradesApi, 'getUpgradePolicy'> &
  Pick<typeof environmentApi, 'getEnvironmentComponents'>;

const defaultClient: PatchStrategiesClient = {
  ...strategiesApi,
  getUpgradePolicy: upgradesApi.getUpgradePolicy,
  getEnvironmentComponents: environmentApi.getEnvironmentComponents,
};

/** The campaign the strategies belong to, when there is one already. */
export interface StrategyCampaign {
  id: string;
  dueAt: string | null;
  running: boolean;
  /** `done`: the release with the fix is already confirmed there, or the running one never had the problem. */
  installations: { id: string; externalId: string; customerName: string; done: boolean }[];
}

/** Where to release the fix and whom it reaches: compare, decide, turn the decision into tasks (FR-122 to FR-130, docs/116). */
export function PatchStrategies({
  tenant,
  productId,
  subject,
  campaign,
  onDecided,
  onTasks,
  client = defaultClient,
}: {
  tenant: Membership;
  productId: string;
  subject: Subject;
  campaign?: StrategyCampaign;
  onDecided?: () => void;
  onTasks?: () => void;
  client?: PatchStrategiesClient;
}) {
  const { t, tn, formatDateTime } = useI18n();
  const [filters, setFilters] = useFilters(['comparison']);
  const [asking, setAsking] = useState<{ request: PatchStrategyRequest | null } | null>(null);
  const [done, setDone] = useState<PatchApproved | null>(null);
  const writes = canEditRegistry(tenant);
  const { kind, id, identifier } = subject;
  const [saved, reloadSaved] = useLoaded(
    useCallback(
      (signal: AbortSignal) => client.listPatchComparisons(tenant.tenantId, productId, { kind, id, identifier, title: null }, signal),
      [client, tenant.tenantId, productId, kind, id, identifier],
    ),
  );
  const campaignId = campaign?.id;
  const [decisions, reloadDecisions] = useLoaded(
    useCallback(
      (signal: AbortSignal) => (campaignId ? client.listPatchDecisions(tenant.tenantId, campaignId, signal) : Promise.resolve([])),
      [client, tenant.tenantId, campaignId],
    ),
  );
  const list = saved.kind === 'ready' ? saved.value : [];
  const { shown, more } = useShown(list, productId);
  const decided = decisions.kind === 'ready' ? decisions.value : [];

  return (
    <>
      {decided.length > 0 && campaign && <Decisions tenant={tenant} decisions={decided} campaign={campaign} onTasks={onTasks} client={client} />}
      {done && (
        <p className="notice" role="status">
          {[
            tn('strategy.doneTargets', done.targetsSet),
            done.waiting > 0 && tn('strategy.doneWaiting', done.waiting),
            done.outsideCampaign > 0 && tn('strategy.doneOutside', done.outsideCampaign),
          ]
            .filter(Boolean)
            .join(' ')}
        </p>
      )}

      {asking ? (
        <NewComparison
          tenant={tenant}
          productId={productId}
          subject={subject}
          from={asking.request}
          deadline={campaign?.dueAt ?? null}
          client={client}
          onCancel={() => setAsking(null)}
          onSaved={(comparison) => {
            setAsking(null);
            reloadSaved();
            setFilters({ comparison: comparison.summary.id });
          }}
        />
      ) : (
        <section className="panel" aria-labelledby="strategies-list" aria-busy={saved.kind === 'loading'}>
          <div>
            <h2 id="strategies-list">
              {t('strategy.title')}
              {list.length > 0 && <span className="count">{list.length}</span>}
            </h2>
            <p className="hint">{t('strategy.lead')}</p>
          </div>
          {(saved.kind === 'failed' || decisions.kind === 'failed') && (
            <p className="notice" role="alert">
              {t('product.failed')}
            </p>
          )}
          {saved.kind === 'ready' && list.length === 0 && <p className="hint">{t('strategy.none')}</p>}
          {list.length > 0 && (
            <div className="table-wrap">
              <table className="table table--stack">
                <thead>
                  <tr>
                    <th scope="col">{t('strategy.comparison')}</th>
                    <th scope="col">{t('plans.created')}</th>
                    <th scope="col">{t('plans.state')}</th>
                  </tr>
                </thead>
                <tbody>
                  {shown.map((c) => (
                    <tr key={c.id} aria-current={filters.comparison === c.id ? 'true' : undefined}>
                      <th scope="row">
                        <button type="button" className="text-button" onClick={() => setFilters({ comparison: filters.comparison === c.id ? '' : c.id })}>
                          {c.title}
                        </button>
                      </th>
                      <td data-label={t('plans.created')}>
                        <time dateTime={c.createdAt}>{formatDateTime(new Date(c.createdAt))}</time>
                        {c.createdByName && <span className="observation__sub">{c.createdByName}</span>}
                      </td>
                      <td data-label={t('plans.state')}>
                        <PlanState changed={c.dataChanged} />
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          {more}
          {writes && (
            <div>
              <button type="button" className={list.length === 0 ? 'button-primary' : 'button-secondary'} onClick={() => setAsking({ request: null })}>
                {t('strategy.new')}
              </button>
            </div>
          )}
        </section>
      )}

      {!asking && filters.comparison && (
        <SavedComparison
          key={filters.comparison}
          tenant={tenant}
          comparisonId={filters.comparison}
          onAgain={writes ? (request) => setAsking({ request }) : undefined}
          onApproved={(approved) => {
            setDone(approved);
            reloadSaved();
            reloadDecisions();
            onDecided?.();
            if (approved.campaignId !== campaignId) navigate(`/campaigns/${approved.campaignId}?tab=strategies`);
          }}
          client={client}
        />
      )}
    </>
  );
}

/** The two refusals that lead somewhere: no channels, and a known issue nobody approved. */
function Refusal({ loaded, productId, subject }: { loaded: { code?: string; text: string }; productId: string; subject: Subject }) {
  const { t } = useI18n();
  return (
    <p className="notice" role="alert">
      {loaded.code === 'no_branches' ? (
        <>
          {t('strategy.noChannels')} <Link href={`/products/${productId}`}>{t('strategy.openLifecycle')}</Link>
        </>
      ) : loaded.code === 'known_issue_not_approved' ? (
        <>
          {loaded.text} <Link href={`/known-issues/${subject.id}`}>{subject.identifier}</Link>
        </>
      ) : (
        loaded.text
      )}
    </p>
  );
}

type Answer = { document: PatchComparisonDocument } | { refused: { code?: string; text: string } };

function NewComparison({
  tenant,
  productId,
  subject,
  from,
  deadline,
  client,
  onCancel,
  onSaved,
}: {
  tenant: Membership;
  productId: string;
  subject: Subject;
  from: PatchStrategyRequest | null;
  deadline: string | null;
  client: PatchStrategiesClient;
  onCancel: () => void;
  onSaved: (comparison: PatchComparison) => void;
}) {
  const { t } = useI18n();
  const [draft, setDraft] = useState<Draft>(() => draftOf(from, localDay(new Date()), deadline));
  const [asked, setAsked] = useState<{ draft: Draft; request: PatchStrategyRequest; document: PatchComparisonDocument } | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const { kind, id, identifier } = subject;
  const failed = t('env.failed');
  // The first answer says which channels there are and what runs in them; the form is built on it.
  const [first]: [Loaded<Answer>, unknown] = useLoaded(
    useCallback(
      (signal: AbortSignal): Promise<Answer> =>
        client
          .previewPatchStrategies(tenant.tenantId, { productId, ...(kind === 'known_issue' ? { knownIssueId: id } : { vulnerabilityId: identifier }) }, signal)
          .then(
            (document) => ({ document }),
            (err: unknown) => {
              if (err instanceof ApiError && err.status < 500) return { refused: { code: err.code, text: problemText(err, failed) } };
              throw err;
            },
          ),
      [client, tenant.tenantId, productId, kind, id, identifier, failed],
    ),
  );
  const [rules] = useLoaded(
    useCallback(
      async (signal: AbortSignal) => {
        const [{ policy }, { components }] = await Promise.all([
          client.getUpgradePolicy(tenant.tenantId, productId, undefined, signal),
          client.getEnvironmentComponents(tenant.tenantId, signal),
        ]);
        return { policy, components };
      },
      [client, tenant.tenantId, productId],
    ),
  );
  const base = first.kind === 'ready' && 'document' in first.value ? first.value.document : null;
  const compare = () => {
    if (!base) return;
    setBusy(true);
    setError(null);
    // Next to a person's own strategies the server takes the ready ones as given, so they are first built for the form as it is now.
    const ready =
      draft.own.length === 0
        ? Promise.resolve(base)
        : client.previewPatchStrategies(tenant.tenantId, requestOf({ ...draft, own: [] }, productId, subject, base));
    ready
      .then((built) => {
        const request = requestOf(draft, productId, subject, built);
        return client.previewPatchStrategies(tenant.tenantId, request).then((document) => ({ request, document }));
      })
      .then(
        (answer) => setAsked({ draft, ...answer }),
        (err: unknown) => setError(problemText(err, failed)),
      )
      .finally(() => setBusy(false));
  };
  const save = () => {
    if (!asked) return;
    setBusy(true);
    setError(null);
    client.savePatchComparison(tenant.tenantId, asked.request).then(onSaved, (err: unknown) => {
      setError(problemText(err, failed));
      setBusy(false);
    });
  };
  const old = asked !== null && asked.draft !== draft;
  return (
    <section className="panel" aria-labelledby="strategies-new">
      <div className="panel-head">
        <h2 id="strategies-new">{t('strategy.new')}</h2>
        <button type="button" className="button-quiet" onClick={onCancel}>
          {t('monitoring.cancel')}
        </button>
      </div>
      {first.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
      {(first.kind === 'failed' || rules.kind === 'failed') && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {first.kind === 'ready' && 'refused' in first.value && <Refusal loaded={first.value.refused} productId={productId} subject={subject} />}
      {base && (
        <StrategyForm
          document={asked?.document ?? base}
          rules={rules.kind === 'ready' ? rules.value : null}
          draft={draft}
          busy={busy}
          onChange={setDraft}
          onCompare={compare}
        />
      )}
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      {asked && (
        <div className="subsection">
          <h3>{t('strategy.result')}</h3>
          {old && <p className="notice">{t('strategy.resultOld')}</p>}
          <ComparisonView document={asked.document} />
          <div className="actions-row">
            <button type="button" className="button-primary" disabled={busy || old || asked.document.strategies.length < 2} onClick={save}>
              {t('strategy.save')}
            </button>
            <span className="hint">{t(asked.document.strategies.length < 2 ? 'strategy.saveTwo' : 'strategy.saveHint')}</span>
          </div>
        </div>
      )}
    </section>
  );
}

const formats = ['pdf', 'html', 'csv', 'json'] as const;

function SavedComparison({
  tenant,
  comparisonId,
  onAgain,
  onApproved,
  client,
}: {
  tenant: Membership;
  comparisonId: string;
  onAgain?: (request: PatchStrategyRequest) => void;
  onApproved: (approved: PatchApproved) => void;
  client: PatchStrategiesClient;
}) {
  const { t, locale } = useI18n();
  const [loaded, reload] = useLoaded(
    useCallback((signal: AbortSignal) => client.getPatchComparison(tenant.tenantId, comparisonId, signal), [client, tenant.tenantId, comparisonId]),
  );
  const [exportFailed, setExportFailed] = useState(false);
  if (loaded.kind === 'loading') return <p className="hint">{t('products.loading')}</p>;
  if (loaded.kind === 'failed')
    return (
      <p className="notice" role="alert">
        {t(loaded.status === 404 ? 'strategy.missing' : 'product.failed')}
      </p>
    );
  const { summary: s, document: d } = loaded.value;
  const save = (format: (typeof formats)[number]) => {
    setExportFailed(false);
    client.downloadPatchComparison(tenant.tenantId, s.id, format, locale).catch(() => setExportFailed(true));
  };
  return (
    <section className="panel" aria-labelledby="strategies-saved">
      <div className="panel-head">
        <h2 id="strategies-saved">{s.title}</h2>
        <div className="actions-row">
          {formats.map((f) => (
            <button key={f} type="button" className="button-quiet" onClick={() => save(f)}>
              {t('plans.download').replace('{format}', f.toUpperCase())}
            </button>
          ))}
        </div>
      </div>
      {exportFailed && (
        <p className="notice" role="alert">
          {t('env.failed')}
        </p>
      )}
      {s.dataChanged && <p className="notice">{t('strategy.changed')}</p>}
      <ComparisonView document={d} />
      {onAgain && (
        <div>
          <button type="button" className="button-secondary" onClick={() => onAgain(d.request)}>
            {t('strategy.again')}
          </button>
        </div>
      )}
      {canDecide(tenant) && !s.dataChanged && (
        <AddForm label={t('strategy.approve')}>
          <Approve
            comparison={loaded.value}
            onApprove={(body) =>
              client.approvePatchStrategy(tenant.tenantId, s.id, body).then(
                (r) => {
                  reload();
                  onApproved(r);
                },
                (err: unknown) => {
                  reload();
                  throw err;
                },
              )
            }
          />
        </AddForm>
      )}
    </section>
  );
}

function Approve({ comparison: c, onApprove }: { comparison: PatchComparison; onApprove: (body: strategiesApi.PatchApprovalInput) => Promise<void> }) {
  const { t, tn } = useI18n();
  const nameOf = useStrategyName();
  const [key, setKey] = useState(c.document.recommended ?? '');
  const [reason, setReason] = useState('');
  const [owner, setOwner] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const strategy = c.document.strategies.find((s) => s.key === key);
  const before = c.decisions[0];
  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    onApprove({
      strategyKey: key,
      reason: reason.trim(),
      inputSha256: c.summary.inputSha256,
      replacesDecisionId: before?.id ?? null,
      ...(c.runningCampaignId ? {} : { campaignOwnerRef: owner.trim() }),
    })
      .then(
        () => setReason(''),
        (err: unknown) => setError(problemText(err, t('env.failed'))),
      )
      .finally(() => setBusy(false));
  };
  return (
    <form className="form" onSubmit={submit}>
      {before && <p className="hint">{t('strategy.replaces')}</p>}
      <label className="field">
        <span>{t('strategy.chosen')}</span>
        <select value={key} onChange={(e) => setKey(e.target.value)} required>
          <option value="">{t('strategy.chooseOne')}</option>
          {c.document.strategies.map((s) => (
            <option key={s.key} value={s.key}>
              {nameOf(s)}
            </option>
          ))}
        </select>
      </label>
      {strategy?.time.deadline === 'misses' && <p className="notice">{t('strategy.warnDeadline')}</p>}
      {strategy && strategy.productionLeft > 0 && <p className="notice">{tn('strategy.warnProduction', strategy.productionLeft)}</p>}
      <label className="field">
        <span>{t('strategy.decisionReason')}</span>
        <textarea rows={3} maxLength={2000} value={reason} onChange={(e) => setReason(e.target.value)} required />
      </label>
      {!c.runningCampaignId && (
        <label className="field">
          <span>{t('strategy.campaignOwner')}</span>
          <input value={owner} onChange={(e) => setOwner(e.target.value)} maxLength={200} required />
          <span className="hint">{t('strategy.campaignOwnerHint')}</span>
        </label>
      )}
      <p className="hint">{t('strategy.approveHint')}</p>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <div>
        <button type="submit" className="button-primary" disabled={busy || !key}>
          {t('strategy.approve')}
        </button>
      </div>
    </form>
  );
}

function Decisions({
  tenant,
  decisions,
  campaign,
  onTasks,
  client,
}: {
  tenant: Membership;
  decisions: PatchDecision[];
  campaign: StrategyCampaign;
  onTasks?: () => void;
  client: PatchStrategiesClient;
}) {
  const { t, formatDateTime } = useI18n();
  const nameOf = useStrategyName();
  const [now, ...earlier] = decisions;
  if (!now) return null;
  const item = (d: PatchDecision) => (
    <>
      <p className="hint">
        {t('strategy.decidedBy')
          .replace('{name}', d.createdByName ?? '—')
          .replace('{time}', formatDateTime(new Date(d.createdAt)))}{' '}
        {!d.wasRecommended && t('strategy.notRecommended')}
      </p>
      <p>{d.reason}</p>
    </>
  );
  const named = (d: PatchDecision) => nameOf({ key: d.strategyKey, name: d.strategyName, template: d.template });
  return (
    <section className="panel" aria-labelledby="strategies-decision">
      <div className="panel-head">
        <h2 id="strategies-decision">{t('strategy.decision').replace('{name}', named(now))}</h2>
        <Link href={`/campaigns/${campaign.id}?tab=strategies&comparison=${now.comparisonId}`}>{t('strategy.openComparison')}</Link>
      </div>
      {item(now)}
      {canEditRegistry(tenant) && campaign.running && (
        <AddForm label={t('strategy.tasks')}>
          <DecisionTasks key={now.id} tenant={tenant} decision={now} campaign={campaign} onTasks={onTasks} client={client} />
        </AddForm>
      )}
      {earlier.length > 0 && (
        <details className="details">
          <summary>{t('strategy.earlier').replace('{count}', String(earlier.length))}</summary>
          <ol className="history">
            {earlier.map((d) => (
              <li key={d.id} className="history__item">
                <strong>{named(d)}</strong>
                {item(d)}
              </li>
            ))}
          </ol>
        </details>
      )}
    </section>
  );
}

const maxTasks = 200;

/** Releasing the fix in each channel, and the update of the installations a person picks. Only those the strategy reaches are offered. */
function DecisionTasks({
  tenant,
  decision,
  campaign,
  onTasks,
  client,
}: {
  tenant: Membership;
  decision: PatchDecision;
  campaign: StrategyCampaign;
  onTasks?: () => void;
  client: PatchStrategiesClient;
}) {
  const { t, locale } = useI18n();
  const [comparison] = useLoaded(
    useCallback(
      (signal: AbortSignal) => client.getPatchComparison(tenant.tenantId, decision.comparisonId, signal),
      [client, tenant.tenantId, decision.comparisonId],
    ),
  );
  const [backports, setBackports] = useState(true);
  const [picked, setPicked] = useState<ReadonlySet<string>>(new Set());
  const [preview, setPreview] = useState<TaskDraftPreview | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const document = comparison.kind === 'ready' ? comparison.value.document : null;
  const strategy = document?.strategies.find((s) => s.key === decision.strategyKey);
  const goes = new Map(strategy?.reached.flatMap((r) => r.installationIds.map((i) => [i, r.label])));
  const reached = campaign.installations.filter((i) => goes.has(i.id) && !i.done);
  const { shown, more } = useShown(reached, decision.id);
  if (comparison.kind === 'loading') return <p className="hint">{t('products.loading')}</p>;
  if (comparison.kind === 'failed')
    return (
      <p className="notice" role="alert">
        {t(comparison.status === 404 ? 'strategy.missing' : 'product.failed')}
      </p>
    );
  const toMake = document?.branches.some((b) => b.target?.planned && strategy?.branches.some((p) => p.branch === b.name && p.action === 'fix_here')) ?? false;
  const change = (next: ReadonlySet<string>) => {
    setPicked(next);
    setPreview(null);
  };
  const ask = (previewSha256?: string) => {
    setBusy(true);
    setError(null);
    client
      .addPatchDecisionTasks(tenant.tenantId, decision.id, { backports: backports && toMake, installationIds: [...picked], lang: locale, previewSha256 })
      .then(
        (next) => {
          setPreview(next);
          if (previewSha256) onTasks?.();
        },
        (err: unknown) => {
          if (err instanceof ApiError && err.status === 409) setPreview(null);
          setError(problemText(err, t('env.failed')));
        },
      )
      .finally(() => setBusy(false));
  };
  const every = reached.slice(0, maxTasks);
  return (
    <>
      <form
        className="form"
        onSubmit={(e) => {
          e.preventDefault();
          ask();
        }}
      >
        {toMake && (
          <label className="check">
            <input
              type="checkbox"
              checked={backports}
              onChange={(e) => {
                setBackports(e.target.checked);
                setPreview(null);
              }}
            />
            <span>{t('strategy.taskBackports')}</span>
          </label>
        )}
        {reached.length > 0 && (
          <fieldset className="roles">
            <legend>{t('strategy.taskInstallations')}</legend>
            {reached.length > 1 && (
              <label className="check">
                <input
                  type="checkbox"
                  checked={every.every((i) => picked.has(i.id))}
                  onChange={(e) => change(new Set(e.target.checked ? every.map((i) => i.id) : []))}
                />
                <span>{t('strategy.taskAll').replace('{n}', String(every.length))}</span>
              </label>
            )}
            {shown.map((i) => (
              <label key={i.id} className="check">
                <input
                  type="checkbox"
                  checked={picked.has(i.id)}
                  onChange={(e) => {
                    const next = new Set(picked);
                    if (e.target.checked) next.add(i.id);
                    else next.delete(i.id);
                    change(next);
                  }}
                />
                <span>
                  <span className="mono">{i.externalId}</span>{' '}
                  <span className="hint">
                    {i.customerName}, {goes.get(i.id)}
                  </span>
                </span>
              </label>
            ))}
            {more}
          </fieldset>
        )}
        {!toMake && reached.length === 0 && <p className="hint">{t('drafts.nothing')}</p>}
        <div>
          <button type="submit" className="button-secondary" disabled={busy || (!(backports && toMake) && picked.size === 0)}>
            {t('drafts.show')}
          </button>
        </div>
      </form>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      {preview && <TaskDrafts preview={preview} busy={busy} onConfirm={() => ask(preview.previewSha256)} />}
    </>
  );
}
