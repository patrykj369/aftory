// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { ShortListSearch } from '../components/ListTools';
import { holds } from '../components/listOrder';
import { useShown } from '../components/ShowMore';
import { Pick as PickOne } from '../components/PickField';
import { AddForm } from '../components/AddForm';
import { useEffect, useState, type FormEvent, type ReactNode } from 'react';
import * as campaignsApi from '../api/campaigns';
import { finalTaskStatuses, taskTypes, type CampaignDetail as Detail, type CampaignExceptionRecord, type CampaignTask, type TaskType } from '../api/campaigns';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import { undecidedStates, type ExposureRow } from '../api/impact';
import type { InstallationState } from '../api/installedBase';
import * as reportsApi from '../api/reports';
import { stateTag } from '../components/Exposure';
import { LibraryUseLine } from '../components/LibraryUse';
import type { AiAssistClient } from '../components/AiAssist';
import { RemediationAdvicePanel, type AdviceClient } from '../components/RemediationAdvicePanel';
import type { SubjectRef } from '../api/knownIssues';
import { subjectWords } from '../components/subjectWords';
import { CustomerNoticeLink } from '../components/CustomerNoticeLink';
import { SubjectLink } from '../components/SubjectField';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { PatchStrategies, type PatchStrategiesClient } from '../components/strategies/PatchStrategies';
import { Tabs } from '../components/Tabs';
import { TechnicalDetails } from '../components/TechnicalDetails';
import { Link, useSearchParam } from '../router';
import { ClosureAction, ClosureForm, ClosureHistory, CommunicationsPanel, ExceptionsPanel, type ClosureClient } from './CampaignClosure';
import { CampaignPlan, type PlannerClient } from './CampaignPlan';
import { ReportsPanel, type ReportsClient } from './CampaignReports';
import { campaignStatusTag } from './Campaigns';
import * as jiraApi from '../api/jira';
import { TaskJira, useCampaignJira, type JiraClient } from './Jira';
import { canEditRegistry } from './Products';

export type CampaignClient = Pick<
  typeof campaignsApi,
  'getCampaign' | 'updateCampaign' | 'changeScope' | 'setInstallationTargets' | 'createTask' | 'updateTask'
> &
  ClosureClient &
  ReportsClient;

const defaultClient: CampaignClient = {
  ...campaignsApi,
  ...reportsApi,
};

type Load = { kind: 'loading' } | { kind: 'missing' } | { kind: 'failed' } | { kind: 'ready'; value: Detail };

const tabs = ['installations', 'strategies', 'plan', 'tasks', 'communication', 'exceptions', 'reports'] as const;
type Tab = (typeof tabs)[number];

/** What the list shows: the five undecided states stand together, because each of them asks somebody to check. */
type Group = 'affected' | 'undecided' | 'resolved';
const groupOf = (state: InstallationState): Group => (state === 'affected' ? 'affected' : undecidedStates.includes(state) ? 'undecided' : 'resolved');
const groupOrder: Group[] = ['affected', 'undecided', 'resolved'];

/**
 * One campaign (FR-060/061): how many installations are affected, need checking or are done, and what each of them needs
 * next. Everything else about the campaign is one tab away. The states come from the server; the page never sets one.
 */
export function CampaignDetail({
  tenant,
  campaignId,
  client = defaultClient,
  jira = jiraApi,
  planner,
  reporting,
  aiClient,
  strategies,
}: {
  tenant: Membership;
  campaignId: string;
  client?: CampaignClient;
  jira?: JiraClient;
  planner?: PlannerClient;
  reporting?: AdviceClient;
  aiClient?: AiAssistClient;
  strategies?: PatchStrategiesClient;
}) {
  const { t, formatDateTime, formatDate } = useI18n();
  const asked = useSearchParam('tab');
  const askedInstallation = useSearchParam('installation');
  const tab: Tab = tabs.find((x) => x === asked) ?? 'installations';
  const [panel, setPanel] = useState<'closure' | 'target' | null>(null);
  const [group, setGroup] = useState<Group | 'all'>('all');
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

  const installationNames = new Map(detail.installations.map((r) => [r.exposure.installationId, r.exposure.installationExternalId]));
  const count = (g: Group) => detail.installations.filter((r) => groupOf(r.exposure.state) === g).length;
  const openTasks = detail.tasks.filter((x) => !finalTaskStatuses.includes(x.status)).length;
  const inForce = detail.exceptions.filter((x) => x.inForce);
  const exceptionEnds = new Map(inForce.map((x) => [x.installationId, x.expiresAt]));
  const words = subjectWords(c.subject.kind, t);
  const ownTargets = new Map(detail.installations.flatMap((r) => (r.targetRelease ? [[r.exposure.installationId, r.targetRelease] as const] : [])));
  /** The target of the installation comes before the one of the campaign (docs/116 §8). */
  const targetOf = (r: ExposureRow) => ownTargets.get(r.installationId) ?? detail.targetRelease;
  const suggestedTitle = (installationId: string | null) => {
    const target = (installationId && ownTargets.get(installationId)) || detail.targetRelease;
    return target ? t('campaign.next.install').replace('{release}', target.externalId) : '';
  };
  const nextOf = (r: ExposureRow) => {
    const until = exceptionEnds.get(r.installationId);
    if (until && groupOf(r.state) !== 'resolved') return t('campaign.next.exception').replace('{date}', formatDate(new Date(until)));
    const target = targetOf(r);
    if (r.reason === 'node_affected' && target) return t('campaign.next.install').replace('{release}', target.externalId);
    return t(`campaign.next.${r.reason}` as MessageKey);
  };
  /** The control that starts what comes next; the words beside it say why. */
  const startOf = (r: ExposureRow) => {
    if (groupOf(r.state) === 'resolved' || exceptionEnds.has(r.installationId)) return null;
    const link = (href: string, label: MessageKey) => (
      <Link href={href} className="button-secondary" aria-label={`${t(label)}: ${r.installationExternalId}`}>
        {t(label)}
      </Link>
    );
    if (r.reason === 'node_affected') {
      if (!targetOf(r))
        return (
          <button
            type="button"
            className="button-secondary"
            aria-label={`${t('campaign.start.target')}: ${r.installationExternalId}`}
            onClick={() => setPanel('target')}
          >
            {t('campaign.start.target')}
          </button>
        );
      const planned = detail.tasks.some((x) => x.installationId === r.installationId && x.type === 'update' && !finalTaskStatuses.includes(x.status));
      return planned
        ? link(`/campaigns/${c.id}?tab=tasks`, 'campaign.start.openTask')
        : link(`/campaigns/${c.id}?tab=tasks&installation=${r.installationId}`, 'campaign.start.task');
    }
    if (r.reason.startsWith('node_')) return link(`/campaigns/${c.id}?tab=plan`, 'campaign.start.plan');
    if (r.reason.startsWith('topology_')) return link(`/installations/${r.installationId}`, 'campaign.start.servers');
    if (r.reason === 'no_nodes_in_scope') return link(`/installations/${r.installationId}`, 'campaign.start.addServers');
    return null;
  };
  const toggle = (which: 'closure' | 'target') => setPanel((p) => (p === which ? null : which));

  return (
    <>
      <header className="page-header campaign-head">
        <div>
          <p className="hint">
            <Link href="/campaigns">{t('campaigns.title')}</Link>
          </p>
          <h1>{c.title}</h1>
          <p className="campaign-facts">
            <span className={`${campaignStatusTag(c.status)} tag--flush`}>{t(`campaign.status.${c.status}` as MessageKey)}</span>
            <span>
              {t('campaigns.due')}: {c.dueAt ? <time dateTime={c.dueAt}>{formatDate(new Date(c.dueAt))}</time> : t('campaign.noDue')}
            </span>
            <span>
              {t('campaigns.owner')}: {c.ownerRef}
            </span>
            <span>
              {t('campaign.target')}:{' '}
              {detail.targetRelease ? (
                <Link href={`/releases/${detail.targetRelease.id}`} className="mono">
                  {detail.targetRelease.externalId}
                </Link>
              ) : (
                t('campaign.targetNone')
              )}{' '}
              {canEdit && (
                <button type="button" className="text-button" aria-expanded={panel === 'target'} onClick={() => toggle('target')}>
                  {t(detail.targetRelease ? 'campaign.targetChange' : 'campaign.targetChoose')}
                </button>
              )}
            </span>
          </p>
          <p className="hint">
            <SubjectLink subject={c.subject} /> · <Link href={`/products/${c.productId}`}>{c.productName}</Link>
          </p>
        </div>
        <ClosureAction tenant={tenant} detail={detail} open={panel === 'closure'} onOpen={() => toggle('closure')} />
      </header>

      {message && (
        <p className="notice" role="alert">
          {message}
        </p>
      )}
      {detail.closure.reviewRequired && (
        <p className="notice" role="alert">
          {t('closure.reviewRequired')}
        </p>
      )}
      {panel === 'closure' && <ClosureForm tenant={tenant} client={client} detail={detail} busy={busy} run={run} onDone={() => setPanel(null)} />}
      {panel === 'target' && (
        <section className="panel" aria-labelledby="campaign-target">
          <h2 id="campaign-target">{t('campaign.target')}</h2>
          <TargetRelease
            subject={c.subject.kind}
            candidates={detail.targetCandidates}
            current={detail.targetRelease}
            busy={busy}
            onSave={(id) =>
              run(client.updateCampaign(tenant.tenantId, c.id, { targetReleaseId: id })).then((ok) => {
                if (ok) setPanel(null);
                return ok;
              })
            }
          />
          <OwnTargets
            rows={detail.installations}
            candidates={detail.targetCandidates}
            busy={busy}
            onSave={(ids, releaseId) => run(client.setInstallationTargets(tenant.tenantId, c.id, ids, releaseId))}
          />
        </section>
      )}

      <Tabs
        label={c.title}
        items={tabs.map((x) => ({
          href: x === 'installations' ? `/campaigns/${c.id}` : `/campaigns/${c.id}?tab=${x}`,
          label: t(`campaign.tab.${x}` as MessageKey),
          current: x === tab,
          count: x === 'tasks' ? openTasks : x === 'exceptions' ? inForce.length : undefined,
        }))}
      />

      {tab === 'installations' && (
        <>
          {detail.newInstallations.length > 0 && (
            <section className="panel campaign-new" aria-labelledby="campaign-new">
              <h2 id="campaign-new">{t('campaign.new.title')}</h2>
              <p>{t('campaign.new.lead').replace('{count}', String(detail.newInstallations.length))}</p>
              <ScopeTable
                subject={c.subject.kind}
                rows={detail.newInstallations}
                canEdit={canEdit}
                busy={busy}
                onInclude={(id) => scope('include', [id])}
                onExclude={(id, reason) => scope('exclude', [id], reason)}
              />
            </section>
          )}

          <section className="panel" aria-labelledby="campaign-scope">
            <h2 id="campaign-scope">{t('campaign.inScope')}</h2>
            <div className="count-filters" role="group" aria-label={t('campaign.filter')}>
              {[...groupOrder, 'all' as const].map((g) => (
                <button
                  key={g}
                  type="button"
                  className={`count-filter count-filter--${g === 'affected' && detail.campaign.subject.kind === 'known_issue' ? 'fault' : g}${(g === 'all' ? detail.installations.length : count(g)) === 0 ? ' is-zero' : ''}`}
                  aria-pressed={group === g}
                  onClick={() => setGroup(g)}
                >
                  <span className="count-filter__n">{g === 'all' ? detail.installations.length : count(g)}</span>
                  {words(g === 'resolved' && (detail.totals.not_affected ?? 0) > 0 ? 'campaign.group.resolvedOrNot' : (`campaign.group.${g}` as MessageKey))}
                </button>
              ))}
            </div>
            {detail.installations.length === 0 ? (
              <p className="hint">{t('campaign.noScope')}</p>
            ) : (
              <ScopeTable
                subject={c.subject.kind}
                listKey={group}
                rows={groupOrder
                  .filter((g) => group === 'all' || group === g)
                  .flatMap((g) => detail.installations.map((r) => r.exposure).filter((r) => groupOf(r.state) === g))}
                next={nextOf}
                start={canEdit ? startOf : undefined}
                excepted={exceptionEnds}
                canEdit={canEdit}
                busy={busy}
                onExclude={(id, reason) => scope('exclude', [id], reason)}
              />
            )}

            {detail.excluded.length > 0 && (
              <details className="details">
                <summary>
                  {t('campaign.excluded')} ({detail.excluded.length})
                </summary>
                <ul className="campaign-excluded">
                  {detail.excluded.map((x) => (
                    <li key={x.installationId}>
                      <span>
                        <Link href={`/installations/${x.installationId}`} className="mono">
                          {x.installationExternalId}
                        </Link>
                        <span className="observation__sub">
                          {x.reason && excludedReasons.has(x.reason) ? t(`campaign.excluded.${x.reason}` as MessageKey) : x.reason}
                        </span>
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
              </details>
            )}
            <TechnicalDetails
              items={[
                { label: t('details.evaluatedAt'), value: formatDateTime(new Date(detail.evaluatedAt)) },
                { label: t('campaign.revision'), value: c.scopeRevision },
                { label: t('details.policy'), value: detail.policyRevision },
              ]}
            />
          </section>
        </>
      )}

      {tab === 'strategies' && (
        <PatchStrategies
          tenant={tenant}
          productId={c.productId}
          subject={c.subject}
          campaign={{
            id: c.id,
            dueAt: c.dueAt,
            running: c.status === 'open' || c.status === 'reopened',
            installations: detail.installations.map(({ exposure: r }) => ({
              id: r.installationId,
              externalId: r.installationExternalId,
              customerName: r.customer.name,
              done: groupOf(r.state) === 'resolved',
            })),
          }}
          onDecided={() => setVersion((v) => v + 1)}
          onTasks={() => setVersion((v) => v + 1)}
          client={strategies}
        />
      )}

      {tab === 'plan' && <CampaignPlan tenant={tenant} campaignId={c.id} client={planner} onApproved={() => setVersion((v) => v + 1)} />}

      {tab === 'tasks' && (
        <>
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
                key={askedInstallation ?? 'any'}
                installations={detail.installations.map((r) => r.exposure)}
                forInstallation={askedInstallation}
                suggestedTitle={suggestedTitle(askedInstallation)}
                busy={busy}
                onAdd={(input) => run(client.createTask(tenant.tenantId, c.id, input))}
              />
            )}
          </section>

          <RemediationAdvicePanel tenant={tenant} scope={{ campaignId: c.id }} version={advised} client={reporting} aiClient={aiClient} />
        </>
      )}

      {tab === 'communication' && (
        <>
          <CustomerNoticeLink tenant={tenant} productId={c.productId} subject={c.subject} />
          <CommunicationsPanel tenant={tenant} client={client} detail={detail} canEdit={canEdit} />
        </>
      )}

      {tab === 'exceptions' && <ExceptionsPanel tenant={tenant} client={client} detail={detail} busy={busy} run={run} />}

      {tab === 'reports' && (
        <>
          <ReportsPanel tenant={tenant} campaignId={c.id} client={client} />
          <ClosureHistory tenant={tenant} client={client} detail={detail} />
        </>
      )}
    </>
  );
}

/** Installations that go to another release than the campaign, as after a decision about strategies. */
function OwnTargets({
  rows,
  candidates,
  busy,
  onSave,
}: {
  rows: Detail['installations'];
  candidates: Detail['targetCandidates'];
  busy: boolean;
  onSave: (installationIds: string[], releaseId: string) => Promise<boolean>;
}) {
  const { t } = useI18n();
  const [chosen, setChosen] = useState<string[]>([]);
  const [release, setRelease] = useState('');
  const own = rows.filter((r) => r.targetRelease);
  const { shown, more } = useShown(own, '');
  const left = rows.filter((r) => !chosen.includes(r.exposure.installationId));
  const names = new Map(rows.map((r) => [r.exposure.installationId, r.exposure.installationExternalId]));
  const submit = (e: FormEvent) => {
    e.preventDefault();
    if (chosen.length === 0 || !release) return;
    void onSave(chosen, release).then((ok) => {
      if (ok) setChosen([]);
    });
  };
  if (own.length === 0 && candidates.length === 0) return null;
  return (
    <div className="subsection">
      <h3>{t('campaign.ownTargets')}</h3>
      <p className="hint">{t('campaign.ownTargetsLead')}</p>
      {own.length > 0 && (
        <ul className="campaign-excluded">
          {shown.map((r) => (
            <li key={r.exposure.installationId}>
              <span>
                <Link href={`/installations/${r.exposure.installationId}`} className="mono">
                  {r.exposure.installationExternalId}
                </Link>
                <span className="observation__sub">{t('campaign.ownTarget').replace('{release}', r.targetRelease?.externalId ?? '')}</span>
              </span>
              <button
                type="button"
                className="button-quiet"
                aria-label={`${t('campaign.sameTarget')}: ${r.exposure.installationExternalId}`}
                disabled={busy}
                onClick={() => void onSave([r.exposure.installationId], '')}
              >
                {t('campaign.sameTarget')}
              </button>
            </li>
          ))}
        </ul>
      )}
      {more}
      {candidates.length > 0 && (
        <form className="form-inline" onSubmit={submit}>
          <label className="field">
            <span>{t('campaign.addInstallation')}</span>
            <PickOne
              value=""
              all={t('issues.chooseInstallation')}
              options={left.map(({ exposure: r }) => ({ value: r.installationId, label: r.installationExternalId, hint: r.customer.name }))}
              onChange={(id) => id && setChosen([...chosen, id])}
            />
          </label>
          {left.length > 1 && (
            <button type="button" className="button-quiet" onClick={() => setChosen(rows.map((r) => r.exposure.installationId))}>
              {t('campaign.addAll').replace('{n}', String(rows.length))}
            </button>
          )}
          {chosen.length > 0 && (
            <ul className="chosen-list" aria-label={t('campaign.chosenInstallations')}>
              {chosen.slice(0, 20).map((id) => (
                <li key={id}>
                  <button
                    type="button"
                    className="button-quiet"
                    aria-label={t('campaign.removeChosen').replace('{name}', names.get(id) ?? '')}
                    onClick={() => setChosen(chosen.filter((x) => x !== id))}
                  >
                    <span className="mono">{names.get(id)}</span> ×
                  </button>
                </li>
              ))}
              {chosen.length > 20 && <li className="hint">{t('campaign.chosenMore').replace('{n}', String(chosen.length - 20))}</li>}
            </ul>
          )}
          <label className="field field--select">
            <span>{t('campaign.itsTarget')}</span>
            <select value={release} onChange={(e) => setRelease(e.target.value)} required>
              <option value="">{t('upgradePolicy.chooseRelease')}</option>
              {candidates.map((r) => (
                <option key={r.id} value={r.id}>
                  {r.externalId} ({r.versionLabel})
                </option>
              ))}
            </select>
          </label>
          <button type="submit" className="button-secondary" disabled={busy || chosen.length === 0 || !release}>
            {t('campaign.setItsTarget')}
          </button>
        </form>
      )}
    </div>
  );
}

function TargetRelease({
  subject,
  candidates,
  current,
  busy,
  onSave,
}: {
  subject: Detail['campaign']['subject']['kind'];
  candidates: Detail['targetCandidates'];
  current: Detail['targetRelease'];
  busy: boolean;
  onSave: (releaseId: string) => Promise<boolean>;
}) {
  const { t } = useI18n();
  const words = subjectWords(subject, t);
  const saved = current?.id ?? '';
  const [chosen, setChosen] = useState(saved);
  // The assessment behind a target can be withdrawn later; the current target stays visible until a person changes it.
  const options = current && !candidates.some((r) => r.id === current.id) ? [current, ...candidates] : candidates;

  const submit = (e: FormEvent) => {
    e.preventDefault();
    void onSave(chosen);
  };

  if (options.length === 0) return <p className="hint campaign-target">{words('campaign.targetEmpty')}</p>;
  return (
    <form className="form-inline campaign-target" onSubmit={submit}>
      <label className="field field--select">
        <span>{t('campaign.target')}</span>
        <select value={chosen} onChange={(e) => setChosen(e.target.value)}>
          <option value="">{t('campaign.targetNone')}</option>
          {options.map((r) => (
            <option key={r.id} value={r.id}>
              {r.externalId} ({r.versionLabel})
            </option>
          ))}
        </select>
      </label>
      <button type="submit" className="button-secondary" disabled={busy || chosen === saved}>
        {chosen === '' && saved !== '' ? t('campaign.targetClear') : t('campaign.targetSave')}
      </button>
      <p className="hint form-inline__full">{words('campaign.targetHint')}</p>
    </form>
  );
}

/** Written by Aftory and not by a person: a condition of a known issue that is not met there. */
const excludedReasons = new Set(['condition_not_met', 'condition_no_longer_excludes']);

function ScopeTable({
  subject,
  rows,
  listKey,
  next,
  start,
  excepted,
  canEdit,
  busy,
  onInclude,
  onExclude,
}: {
  subject: SubjectRef['kind'];
  rows: ExposureRow[];
  /** Another list, such as another state, starts from its first rows. */
  listKey?: string;
  /** What this installation needs; left out where the scope itself is still to be decided. */
  next?: (row: ExposureRow) => string;
  /** The button that starts it, for people who may. */
  start?: (row: ExposureRow) => ReactNode;
  /** Installations with an accepted risk in force: they do not hold the closing. */
  excepted?: ReadonlyMap<string, string>;
  canEdit: boolean;
  busy: boolean;
  onInclude?: (installationId: string) => void;
  onExclude: (installationId: string, reason: string) => Promise<boolean>;
}) {
  const { t, formatDateTime } = useI18n();
  const words = subjectWords(subject, t);
  const [excluding, setExcluding] = useState<string | null>(null);
  const [reason, setReason] = useState('');
  const [q, setQ] = useState('');
  const found = q ? rows.filter((r) => holds(q, r.installationExternalId, r.customer.name)) : rows;
  const { shown, more } = useShown(found, `${listKey ?? ''}|${q}`);

  const confirm = (e: FormEvent, id: string) => {
    e.preventDefault();
    void onExclude(id, reason.trim()).then((ok) => {
      if (ok) {
        setExcluding(null);
        setReason('');
      }
    });
  };

  if (rows.length === 0) return <p className="hint">{t('impact.none')}</p>;
  return (
    <>
      <ShortListSearch label={t('campaign.search')} value={q} rows={rows.length} onChange={setQ} />
      {found.length === 0 && <p className="hint">{t('list.none')}</p>}
      {found.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('base.installation')}</th>
                <th scope="col">{t('impact.state')}</th>
                {next && <th scope="col">{t('campaign.next')}</th>}
                <th scope="col">{t('campaign.confirmedUntil')}</th>
                {canEdit && (
                  <th scope="col">
                    <span className="visually-hidden">{t('campaigns.scope')}</span>
                  </th>
                )}
              </tr>
            </thead>
            <tbody>
              {shown.map((r) => (
                <tr key={r.installationId}>
                  <td data-label={t('base.installation')}>
                    <Link href={`/installations/${r.installationId}`} className="mono">
                      {r.installationExternalId}
                    </Link>
                    <span className="hint observation__sub">
                      {r.customer.name} · {t(`environment.${r.environment}` as MessageKey)}
                    </span>
                  </td>
                  <td data-label={t('impact.state')}>
                    {groupOf(r.state) === 'undecided' ? (
                      <span className="tag tag--review tag--flush">{t('impact.undecided')}</span>
                    ) : (
                      <span className={`${subject === 'known_issue' && r.state === 'affected' ? 'tag tag--fault' : stateTag(r.state)} tag--flush`}>
                        {words(`exposure.state.${r.state}` as MessageKey)}
                      </span>
                    )}
                    {excepted?.has(r.installationId) && groupOf(r.state) !== 'resolved' && <span className="tag tag--info">{t('campaign.excepted')}</span>}
                    <span className="observation__sub">{words(`exposure.reason.${r.reason}` as MessageKey)}</span>
                    {/* Only where it helps to choose whom to call first. */}
                    {r.libraryUse?.state === 'loaded' && <LibraryUseLine use={r.libraryUse} />}
                  </td>
                  {next && (
                    <td data-label={t('campaign.next')}>
                      <div className="next-step">
                        <span>{next(r)}</span>
                        {start?.(r)}
                      </div>
                    </td>
                  )}
                  <td data-label={t('campaign.confirmedUntil')}>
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
                            className={onInclude ? 'button-quiet' : 'text-button text-button--quiet'}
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
      )}
      {more}
    </>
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
          <label className="field field--select">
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
          <button type="submit" className="button-primary" disabled={busy || !result.trim()}>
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
  forInstallation,
  suggestedTitle,
  busy,
  onAdd,
}: {
  installations: ExposureRow[];
  /** Set when the person came from the row of one installation: the form is open and filled in for it. */
  forInstallation: string | null;
  suggestedTitle: string;
  busy: boolean;
  onAdd: (input: { type: TaskType; title: string; installationId?: string; ownerRef?: string }) => Promise<boolean>;
}) {
  const { t } = useI18n();
  const [type, setType] = useState<TaskType>('update');
  const chosen = installations.find((i) => i.installationId === forInstallation);
  const [title, setTitle] = useState(chosen ? suggestedTitle : '');
  const [installationId, setInstallationId] = useState(chosen?.installationId ?? '');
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
      <AddForm label={t('campaign.task.add')} defaultOpen={chosen !== undefined}>
        <form className="form-inline" onSubmit={submit}>
          <label className="field field--select">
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
          <label className="field field--select">
            <span>{t('campaign.task.installation')}</span>
            <PickOne
              value={installationId}
              all={t('campaign.task.any')}
              options={installations.map((i) => ({ value: i.installationId, label: i.installationExternalId, hint: i.customer.name }))}
              onChange={(v) => setInstallationId(v)}
            />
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
