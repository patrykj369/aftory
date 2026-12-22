// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { AddForm } from '../components/AddForm';
import { useEffect, useState, type FormEvent, type ReactNode } from 'react';
import * as campaignsApi from '../api/campaigns';
import { finalTaskStatuses, taskTypes, type CampaignDetail as Detail, type CampaignExceptionRecord, type CampaignTask, type TaskType } from '../api/campaigns';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import { decidedStates, undecidedStates, type ExposureRow } from '../api/impact';
import * as productsApi from '../api/products';
import * as reportsApi from '../api/reports';
import type { Release } from '../api/products';
import { stateTag } from '../components/Exposure';
import type { AiAssistClient } from '../components/AiAssist';
import { RemediationAdvicePanel, type AdviceClient } from '../components/RemediationAdvicePanel';
import { CustomerNoticeLink } from '../components/CustomerNoticeLink';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { ClosurePanel, CommunicationsPanel, ExceptionsPanel, type ClosureClient } from './CampaignClosure';
import { ReportsPanel, type ReportsClient } from './CampaignReports';
import { campaignStatusTag } from './Campaigns';
import * as jiraApi from '../api/jira';
import { questionHref } from '../api/questions';
import { TaskJira, useCampaignJira, type JiraClient } from './Jira';
import { canEditRegistry } from './Products';

export type CampaignClient = Pick<typeof campaignsApi, 'getCampaign' | 'updateCampaign' | 'changeScope' | 'createTask' | 'updateTask'> &
  ClosureClient &
  ReportsClient &
  Pick<typeof productsApi, 'listReleases'>;

const defaultClient: CampaignClient = {
  ...campaignsApi,
  ...reportsApi,
  listReleases: productsApi.listReleases,
};

type Load = { kind: 'loading' } | { kind: 'missing' } | { kind: 'failed' } | { kind: 'ready'; value: Detail };

/**
 * One campaign (FR-060/061): the live state of every installation in scope, new installations waiting for a
 * decision, excluded ones with their reasons, the target release and the tasks. The page never sets a state.
 */
export function CampaignDetail({
  tenant,
  campaignId,
  client = defaultClient,
  jira = jiraApi,
  reporting,
  aiClient,
}: {
  tenant: Membership;
  campaignId: string;
  client?: CampaignClient;
  jira?: JiraClient;
  reporting?: AdviceClient;
  aiClient?: AiAssistClient;
}) {
  const { t, formatDateTime, formatDate } = useI18n();
  const [load, setLoad] = useState<Load>({ kind: 'loading' });
  const [version, setVersion] = useState(0);
  const [advised, setAdvised] = useState(0);
  const [message, setMessage] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const canEdit = canEditRegistry(tenant);
  const jiraLinks = useCampaignJira(tenant, campaignId, jira);

  useEffect(() => {
    const controller = new AbortController();
    client.getCampaign(tenant.tenantId, campaignId, controller.signal).then(
      (value) => setLoad({ kind: 'ready', value }),
      (e: unknown) =>
        !controller.signal.aborted &&
        setLoad({
          kind: e instanceof ApiError && e.status === 404 ? 'missing' : 'failed',
        }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, campaignId, version]);

  if (load.kind === 'loading') return <p className="hint">{t('products.loading')}</p>;
  if (load.kind !== 'ready') {
    return (
      <p className="notice" role="alert">
        {t(load.kind === 'missing' ? 'campaign.missing' : 'product.failed')}
      </p>
    );
  }

  const detail = load.value;
  const c = detail.campaign;

  /** Runs a change; a fresh detail replaces the view, a stale revision reloads it. */
  const run = (work: Promise<Detail | CampaignTask | CampaignExceptionRecord>) => {
    setBusy(true);
    setMessage(null);
    return work.then(
      (result) => {
        setBusy(false);
        setAdvised((v) => v + 1);
        if ('campaign' in result) setLoad({ kind: 'ready', value: result });
        else setVersion((v) => v + 1);
        return true;
      },
      (err: unknown) => {
        setBusy(false);
        if (err instanceof ApiError && err.status === 409) {
          setMessage(t('campaign.stale'));
          setVersion((v) => v + 1);
        } else {
          setMessage(err instanceof ApiError && err.errors ? Object.values(err.errors).flat().join(' ') : t('campaign.failed'));
        }
        return false;
      },
    );
  };

  const scope = (action: 'include' | 'exclude', ids: string[], reason?: string) =>
    run(client.changeScope(tenant.tenantId, c.id, action, c.scopeRevision, ids, reason));

  const sum = (states: string[]) => states.reduce((n, s) => n + (detail.totals[s as keyof typeof detail.totals] ?? 0), 0);
  const installationNames = new Map(detail.installations.map((r) => [r.exposure.installationId, r.exposure.installationExternalId]));

  return (
    <>
      <header className="page-header">
        <p className="hint">
          <Link href="/campaigns">{t('campaigns.title')}</Link>
        </p>
        <h1>{c.title}</h1>
        <p className="lead">
          <Link href={`/vulnerabilities?vulnerabilityId=${encodeURIComponent(c.vulnerabilityId)}`} className="mono">
            {c.vulnerabilityId}
          </Link>{' '}
          · <Link href={`/products/${c.productId}`}>{c.productName}</Link>
        </p>
      </header>

      {message && (
        <p className="notice" role="alert">
          {message}
        </p>
      )}

      <section className="panel" aria-labelledby="campaign-facts">
        <h2 id="campaign-facts" className="visually-hidden">
          {t('campaigns.status')}
        </h2>
        <dl className="facts">
          <div>
            <dt>{t('campaigns.status')}</dt>
            <dd>
              <span className={campaignStatusTag(c.status)}>{t(`campaign.status.${c.status}` as MessageKey)}</span>
            </dd>
          </div>
          <div>
            <dt>{t('campaigns.owner')}</dt>
            <dd>{c.ownerRef}</dd>
          </div>
          <div>
            <dt>{t('campaigns.due')}</dt>
            <dd>{c.dueAt ? <time dateTime={c.dueAt}>{formatDate(new Date(c.dueAt))}</time> : '—'}</dd>
          </div>
          <div>
            <dt>{t('campaign.target')}</dt>
            <dd>
              {detail.targetRelease ? (
                <Link href={`/releases/${detail.targetRelease.id}`} className="mono">
                  {detail.targetRelease.externalId}
                </Link>
              ) : (
                t('campaign.targetNone')
              )}
            </dd>
          </div>
          <div>
            <dt>{t('campaign.revision')}</dt>
            <dd>{c.scopeRevision}</dd>
          </div>
        </dl>
        {canEdit && (
          <TargetRelease
            tenant={tenant}
            client={client}
            productId={c.productId}
            current={detail.targetRelease?.id ?? ''}
            busy={busy}
            onSave={(id) =>
              run(
                client.updateCampaign(tenant.tenantId, c.id, {
                  targetReleaseId: id,
                }),
              )
            }
          />
        )}
      </section>

      <ClosurePanel tenant={tenant} client={client} detail={detail} busy={busy} run={run} />
      <RemediationAdvicePanel tenant={tenant} scope={{ campaignId: c.id }} version={advised} client={reporting} aiClient={aiClient} />

      {detail.newInstallations.length > 0 && (
        <section className="panel campaign-new" aria-labelledby="campaign-new">
          <h2 id="campaign-new">{t('campaign.new.title')}</h2>
          <p>{t('campaign.new.lead').replace('{count}', String(detail.newInstallations.length))}</p>
          <ScopeTable
            rows={detail.newInstallations.map((exposure) => ({ exposure }))}
            canEdit={canEdit}
            busy={busy}
            onInclude={(id) => scope('include', [id])}
            onExclude={(id, reason) => scope('exclude', [id], reason)}
          />
        </section>
      )}

      <section className="panel" aria-labelledby="campaign-scope">
        <div className="panel-head">
          <h2 id="campaign-scope">{t('campaign.inScope')}</h2>
          <Link href={`/vulnerabilities?vulnerabilityId=${encodeURIComponent(c.vulnerabilityId)}`} className="exposure__all">
            {t('campaign.impact')}
          </Link>
          <Link href={`/planner?campaignId=${c.id}`} className="exposure__all campaign-plan-link">
            {t('campaign.planCoverage')}
          </Link>
          <Link href={questionHref('campaign_blockers', { campaignId: c.id })} className="exposure__all campaign-plan-link">
            {t('questions.q.campaign_blockers')}
          </Link>
        </div>
        <p>
          {t('campaign.inScopeLead')
            .replace('{count}', String(detail.installations.length))
            .replace('{decided}', String(sum(decidedStates)))
            .replace('{undecided}', String(sum(undecidedStates)))}
        </p>
        <div className="impact-totals">
          {[
            { label: 'impact.decided', states: decidedStates },
            { label: 'impact.undecided', states: undecidedStates },
          ].map((group) => (
            <div key={group.label} className="impact-totals__group" role="group" aria-label={t(group.label as MessageKey)}>
              <span className="hint">{t(group.label as MessageKey)}</span>
              <div className="impact-totals__row">
                {group.states.map((s) => (
                  <span key={s} className="impact-total impact-total--static">
                    <span className="impact-total__count">{detail.totals[s] ?? 0}</span>
                    <span className={stateTag(s)}>{t(`exposure.state.${s}` as MessageKey)}</span>
                  </span>
                ))}
              </div>
            </div>
          ))}
        </div>
        {detail.installations.length === 0 ? (
          <p className="hint">{t('campaign.noScope')}</p>
        ) : (
          <ScopeTable
            rows={detail.installations.map((r) => ({
              exposure: r.exposure,
              note: r.inclusionReason === 'added_by_user' ? t('campaign.addedIn').replace('{revision}', String(r.includedInRevision)) : null,
            }))}
            canEdit={canEdit}
            busy={busy}
            onExclude={(id, reason) => scope('exclude', [id], reason)}
          />
        )}

        {detail.excluded.length > 0 && (
          <div className="subsection">
            <h3>{t('campaign.excluded')}</h3>
            <ul className="campaign-excluded">
              {detail.excluded.map((x) => (
                <li key={x.installationId}>
                  <span>
                    <Link href={`/installations/${x.installationId}`} className="mono">
                      {x.installationExternalId}
                    </Link>
                    <span className="observation__sub">{x.reason}</span>
                    <span className="hint observation__sub">{t('campaign.excludedOn').replace('{time}', formatDateTime(new Date(x.excludedAt)))}</span>
                  </span>
                  {canEdit && (
                    <button type="button" className="button-quiet" disabled={busy} onClick={() => scope('include', [x.installationId])}>
                      {t('campaign.restore')}
                    </button>
                  )}
                </li>
              ))}
            </ul>
          </div>
        )}
        <p className="hint exposure__basis">
          {t('impact.basis')
            .replace('{policy}', String(detail.policyRevision))
            .replace('{time}', formatDateTime(new Date(detail.evaluatedAt)))}
        </p>
      </section>

      <section className="panel" aria-labelledby="campaign-tasks">
        <h2 id="campaign-tasks">{t('campaign.tasks')}</h2>
        <p className="hint">{t('campaign.tasksLead')}</p>
        {detail.tasks.length === 0 ? (
          <p className="hint">{t('campaign.noTasks')}</p>
        ) : (
          <ul className="campaign-tasks">
            {detail.tasks.map((task) => (
              <TaskItem
                key={task.id}
                task={task}
                installation={task.installationId ? (installationNames.get(task.installationId) ?? null) : null}
                canEdit={canEdit}
                busy={busy}
                onChange={(changes) => run(client.updateTask(tenant.tenantId, task.id, changes))}
              >
                <TaskJira
                  tenant={tenant}
                  client={jira}
                  taskId={task.id}
                  link={jiraLinks.links.get(task.id)}
                  canLink={jiraLinks.canLink}
                  canEdit={canEdit}
                  onChanged={jiraLinks.reload}
                />
              </TaskItem>
            ))}
          </ul>
        )}
        {canEdit && (
          <NewTask
            installations={detail.installations.map((r) => r.exposure)}
            busy={busy}
            onAdd={(input) => run(client.createTask(tenant.tenantId, c.id, input))}
          />
        )}
      </section>

      <ExceptionsPanel tenant={tenant} client={client} detail={detail} busy={busy} run={run} />
      <CustomerNoticeLink tenant={tenant} productId={c.productId} vulnerabilityId={c.vulnerabilityId} />
      <CommunicationsPanel tenant={tenant} client={client} detail={detail} canEdit={canEdit} />
      <ReportsPanel tenant={tenant} campaignId={c.id} client={client} />
    </>
  );
}

function TargetRelease({
  tenant,
  client,
  productId,
  current,
  busy,
  onSave,
}: {
  tenant: Membership;
  client: CampaignClient;
  productId: string;
  current: string;
  busy: boolean;
  onSave: (releaseId: string) => Promise<boolean>;
}) {
  const { t } = useI18n();
  const [releases, setReleases] = useState<Release[]>([]);
  const [chosen, setChosen] = useState(current);

  useEffect(() => {
    const controller = new AbortController();
    client.listReleases(tenant.tenantId, productId, null, controller.signal).then(
      (p) => setReleases(p.items),
      () => undefined,
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, productId]);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    void onSave(chosen);
  };

  return (
    <form className="form-inline campaign-target" onSubmit={submit}>
      <label className="field field--narrow">
        <span>{t('campaign.target')}</span>
        <select value={chosen} onChange={(e) => setChosen(e.target.value)}>
          <option value="">{t('campaign.targetNone')}</option>
          {releases.map((r) => (
            <option key={r.id} value={r.id}>
              {r.releaseExternalId} ({r.versionLabel})
            </option>
          ))}
        </select>
      </label>
      <button type="submit" className="button-secondary" disabled={busy || chosen === current}>
        {chosen === '' && current !== '' ? t('campaign.targetClear') : t('campaign.targetSave')}
      </button>
      <p className="hint form-inline__full">{t('campaign.targetHint')}</p>
    </form>
  );
}

function ScopeTable({
  rows,
  canEdit,
  busy,
  onInclude,
  onExclude,
}: {
  rows: { exposure: ExposureRow; note?: string | null }[];
  canEdit: boolean;
  busy: boolean;
  onInclude?: (installationId: string) => void;
  onExclude: (installationId: string, reason: string) => Promise<boolean>;
}) {
  const { t, formatDateTime } = useI18n();
  const [excluding, setExcluding] = useState<string | null>(null);
  const [reason, setReason] = useState('');

  const confirm = (e: FormEvent, id: string) => {
    e.preventDefault();
    void onExclude(id, reason.trim()).then((ok) => {
      if (ok) {
        setExcluding(null);
        setReason('');
      }
    });
  };

  return (
    <div className="table-wrap">
      <table className="table table--stack">
        <thead>
          <tr>
            <th scope="col">{t('base.installation')}</th>
            <th scope="col">{t('impact.state')}</th>
            <th scope="col">{t('exposure.gaps')}</th>
            <th scope="col">{t('topology.validUntil')}</th>
            {canEdit && (
              <th scope="col">
                <span className="visually-hidden">{t('campaigns.scope')}</span>
              </th>
            )}
          </tr>
        </thead>
        <tbody>
          {rows.map(({ exposure: r, note }) => (
            <tr key={r.installationId}>
              <td data-label={t('base.installation')}>
                <Link href={`/installations/${r.installationId}`} className="mono">
                  {r.installationExternalId}
                </Link>
                <span className="hint observation__sub">
                  {r.customer.name} · {t(`environment.${r.environment}` as MessageKey)}
                </span>
                {note && <span className="hint observation__sub">{note}</span>}
              </td>
              <td data-label={t('impact.state')}>
                <span className={stateTag(r.state)}>{t(`exposure.state.${r.state}` as MessageKey)}</span>
                <span className="observation__sub">{t(`exposure.reason.${r.reason}` as MessageKey)}</span>
              </td>
              <td data-label={t('exposure.gaps')}>{r.gaps}</td>
              <td data-label={t('topology.validUntil')}>
                {r.validUntil ? <time dateTime={r.validUntil}>{formatDateTime(new Date(r.validUntil))}</time> : '—'}
              </td>
              {canEdit && (
                <td data-label={t('campaigns.scope')}>
                  {excluding === r.installationId ? (
                    <form className="campaign-exclude" onSubmit={(e) => confirm(e, r.installationId)}>
                      <label className="field">
                        <span>{t('campaign.excludeReason')}</span>
                        <input value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} required autoFocus />
                      </label>
                      <div className="actions-row">
                        <button type="submit" className="button-secondary" disabled={busy || !reason.trim()}>
                          {t('campaign.excludeConfirm')}
                        </button>
                        <button type="button" className="button-quiet" onClick={() => setExcluding(null)}>
                          {t('campaign.cancel')}
                        </button>
                      </div>
                    </form>
                  ) : (
                    <div className="actions-row">
                      {onInclude && (
                        <button type="button" className="button-secondary" disabled={busy} onClick={() => onInclude(r.installationId)}>
                          {t('campaign.include')}
                        </button>
                      )}
                      <button
                        type="button"
                        className="button-quiet"
                        disabled={busy}
                        onClick={() => {
                          setExcluding(r.installationId);
                          setReason('');
                        }}
                      >
                        {t('campaign.exclude')}
                      </button>
                    </div>
                  )}
                </td>
              )}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function TaskItem({
  task,
  installation,
  canEdit,
  busy,
  onChange,
  children,
}: {
  task: CampaignTask;
  installation: string | null;
  canEdit: boolean;
  busy: boolean;
  onChange: (changes: { status: CampaignTask['status']; result?: string }) => Promise<boolean>;
  children?: ReactNode;
}) {
  const { t, formatDateTime } = useI18n();
  const [finishing, setFinishing] = useState(false);
  const [outcome, setOutcome] = useState<'done' | 'failed'>('done');
  const [result, setResult] = useState('');
  const final = finalTaskStatuses.includes(task.status);

  const finish = (e: FormEvent) => {
    e.preventDefault();
    void onChange({ status: outcome, result: result.trim() }).then((ok) => ok && setFinishing(false));
  };

  return (
    <li className="campaign-task">
      <div className="campaign-task__head">
        <span className="tag tag--flush">{t(`campaign.task.type.${task.type}` as MessageKey)}</span>
        <strong>{task.title}</strong>
        {task.planId && <span className="tag tag--info">{t('campaign.task.fromPlan')}</span>}
        <span className={task.status === 'done' ? 'tag tag--verified' : task.status === 'failed' ? 'tag tag--review' : 'tag'}>
          {t(`campaign.task.status.${task.status}` as MessageKey)}
        </span>
      </div>
      <span className="hint observation__sub">
        {installation ?? t('campaign.task.any')}
        {task.ownerRef && ` · ${task.ownerRef}`}
        {task.completedAt && ` · ${formatDateTime(new Date(task.completedAt))}`}
      </span>
      {task.result && <p className="campaign-task__result">{task.result}</p>}
      {children}
      {canEdit && !final && !finishing && (
        <div className="actions-row">
          {task.status === 'open' && (
            <button type="button" className="button-quiet" disabled={busy} onClick={() => void onChange({ status: 'in_progress' })}>
              {t('campaign.task.start')}
            </button>
          )}
          <button type="button" className="button-secondary" disabled={busy} onClick={() => setFinishing(true)}>
            {t('campaign.task.finish')}
          </button>
          <button type="button" className="button-quiet" disabled={busy} onClick={() => void onChange({ status: 'cancelled' })}>
            {t('campaign.task.cancelTask')}
          </button>
        </div>
      )}
      {finishing && (
        <form className="form-inline" onSubmit={finish}>
          <label className="field field--narrow">
            <span>{t('campaigns.status')}</span>
            <select value={outcome} onChange={(e) => setOutcome(e.target.value as 'done' | 'failed')}>
              <option value="done">{t('campaign.task.done')}</option>
              <option value="failed">{t('campaign.task.failed')}</option>
            </select>
          </label>
          <label className="field">
            <span>{t('campaign.task.result')}</span>
            <input value={result} onChange={(e) => setResult(e.target.value)} maxLength={2000} required />
          </label>
          <button type="submit" disabled={busy || !result.trim()}>
            {t('campaign.task.save')}
          </button>
          <button type="button" className="button-quiet" onClick={() => setFinishing(false)}>
            {t('campaign.cancel')}
          </button>
        </form>
      )}
    </li>
  );
}

function NewTask({
  installations,
  busy,
  onAdd,
}: {
  installations: ExposureRow[];
  busy: boolean;
  onAdd: (input: { type: TaskType; title: string; installationId?: string; ownerRef?: string }) => Promise<boolean>;
}) {
  const { t } = useI18n();
  const [type, setType] = useState<TaskType>('update');
  const [title, setTitle] = useState('');
  const [installationId, setInstallationId] = useState('');
  const [owner, setOwner] = useState('');

  const submit = (e: FormEvent) => {
    e.preventDefault();
    void onAdd({
      type,
      title: title.trim(),
      ...(installationId ? { installationId } : {}),
      ...(owner.trim() ? { ownerRef: owner.trim() } : {}),
    }).then((ok) => {
      if (ok) {
        setTitle('');
        setOwner('');
      }
    });
  };

  return (
    <div className="subsection">
      <AddForm label={t('campaign.task.add')}>
        <form className="form-inline" onSubmit={submit}>
          <label className="field field--narrow">
            <span>{t('campaign.task.type')}</span>
            <select value={type} onChange={(e) => setType(e.target.value as TaskType)}>
              {taskTypes.map((k) => (
                <option key={k} value={k}>
                  {t(`campaign.task.type.${k}` as MessageKey)}
                </option>
              ))}
            </select>
          </label>
          <label className="field">
            <span>{t('campaign.task.title')}</span>
            <input value={title} onChange={(e) => setTitle(e.target.value)} maxLength={200} required />
          </label>
          <label className="field field--narrow">
            <span>{t('campaign.task.installation')}</span>
            <select value={installationId} onChange={(e) => setInstallationId(e.target.value)}>
              <option value="">{t('campaign.task.any')}</option>
              {installations.map((i) => (
                <option key={i.installationId} value={i.installationId}>
                  {i.installationExternalId}
                </option>
              ))}
            </select>
          </label>
          <label className="field field--narrow">
            <span>{t('campaign.task.owner')}</span>
            <input value={owner} onChange={(e) => setOwner(e.target.value)} maxLength={200} />
          </label>
          <button type="submit" className="button-secondary" disabled={busy || !title.trim()}>
            {t('campaign.task.add')}
          </button>
        </form>
      </AddForm>
    </div>
  );
}
