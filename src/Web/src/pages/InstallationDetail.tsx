// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { everyPage } from '../api/everyPage';
import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import * as fleetApi from '../api/fleet';
import type { Standing } from '../api/fleet';
import type { Membership } from '../api/identity';
import * as baseApi from '../api/installedBase';
import * as productsApi from '../api/products';
import { questionHref } from '../api/questions';
import {
  nodeTypes,
  topologySources,
  type DeclaredVersion,
  type Environment,
  type HistoryEvent,
  type Installation,
  type InstalledNode,
  type NodeEvidence,
  type NodeEvidenceState,
  type NodeType,
  type TopologyObservation,
  type TopologySource,
} from '../api/installedBase';
import { AddForm } from '../components/AddForm';
import { DeclaredVersionNote, DeclareVersionForm, type ReleasesClient } from '../components/DeclaredVersion';
import { ExposurePanel } from '../components/Exposure';
import { FleetPanel, type FleetClient } from '../components/FleetPanel';
import { MeasureVersion, type MeasurementClient } from '../components/MeasureVersion';
import { InstallationLifecyclePanel, type LifecycleClient } from '../components/ReleaseLifecycle';
import { HistoryList, ReasonForm, TopologyBadge, UnitStatusBadge } from '../components/InstalledBase';
import { MissingData } from '../components/MissingData';
import { StandingPanel } from '../components/Standing';
import { InstallationEnvironmentPanel } from '../components/InstallationEnvironment';
import { InstallationLinksPanel } from '../components/InstallationLinksPanel';
import { UpgradePathPanel } from '../components/UpgradePathPanel';
import { InstallationIssuesPanel } from '../components/KnownIssuePanels';
import { Tabs } from '../components/Tabs';
import { TechnicalDetails } from '../components/TechnicalDetails';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, useSearchParam } from '../router';
import { EnvironmentField, OwnerField } from './AddInstallation';
import { canEditRegistry } from './Products';

type Api = Pick<
  typeof baseApi,
  | 'getInstallation'
  | 'listNodes'
  | 'listNodeEvidence'
  | 'listDeclaredVersions'
  | 'declareVersion'
  | 'getInstallationExposure'
  | 'listTopology'
  | 'installationHistory'
  | 'createNode'
  | 'updateNode'
  | 'updateInstallation'
  | 'decommissionNode'
  | 'reinstateNode'
  | 'recordTopology'
  | 'decommissionInstallation'
  | 'reinstateInstallation'
> &
  ReleasesClient;

const defaultClient: Api = { ...baseApi, listReleases: productsApi.listReleases };

type Load<T> = { kind: 'loading' } | { kind: 'missing' } | { kind: 'failed' } | { kind: 'ready'; value: T };

const tabs = ['servers', 'issues', 'updates', 'environment', 'history'] as const;
type Tab = (typeof tabs)[number];

/** Value for a datetime-local input, in the browser's time zone. */
const localInput = (d: Date) => {
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
};

/**
 * One installation: topology scope (FR-022), nodes (FR-021), withdrawal with evidence (FR-024) and history. The first tab
 * says what runs on every server; whether that is up to date is the second one (docs/63 §11).
 */
export function InstallationDetail({
  tenant,
  installationId,
  client = defaultClient,
  lifecycle,
  fleet = fleetApi,
  measurement,
}: {
  tenant: Membership;
  installationId: string;
  client?: Api;
  lifecycle?: LifecycleClient;
  fleet?: FleetClient;
  measurement?: MeasurementClient;
}) {
  const { t, formatDateTime } = useI18n();
  const asked = useSearchParam('tab');
  const tab: Tab = tabs.find((x) => x === asked) ?? 'servers';
  const editable = canEditRegistry(tenant);
  const [installation, setInstallation] = useState<Load<Installation>>({ kind: 'loading' });
  const [nodes, setNodes] = useState<InstalledNode[] | null>(null);
  const [evidence, setEvidence] = useState<Map<string, NodeEvidence> | null>(null);
  const [declared, setDeclared] = useState<Map<string, DeclaredVersion>>(new Map());
  const [observations, setObservations] = useState<TopologyObservation[] | null>(null);
  const [history, setHistory] = useState<HistoryEvent[] | null>(null);
  const [standing, setStanding] = useState<Standing | null>(null);
  const [editing, setEditing] = useState(false);
  const [version, setVersion] = useState(0);
  const reload = useCallback(() => setVersion((v) => v + 1), []);

  useEffect(() => {
    const controller = new AbortController();
    const { signal } = controller;
    client.getInstallation(tenant.tenantId, installationId, signal).then(
      (value) => setInstallation({ kind: 'ready', value }),
      (e: unknown) => !signal.aborted && setInstallation({ kind: e instanceof ApiError && e.status === 404 ? 'missing' : 'failed' }),
    );
    everyPage((c) => client.listNodes(tenant.tenantId, installationId, c, signal)).then(setNodes, () => undefined);
    client.listNodeEvidence(tenant.tenantId, installationId, signal).then(
      (items) => setEvidence(new Map(items.map((e) => [e.nodeId, e]))),
      () => undefined,
    );
    client.listDeclaredVersions(tenant.tenantId, installationId, signal).then(
      (items) => setDeclared(new Map(items.map((d) => [d.nodeId, d]))),
      () => undefined,
    );
    fleet.getInstallationFleet(tenant.tenantId, installationId, signal).then(
      (x) => setStanding(x.vulnerabilities),
      () => undefined,
    );
    client.listTopology(tenant.tenantId, installationId, signal).then(setObservations, () => undefined);
    client.installationHistory(tenant.tenantId, installationId, signal).then(
      (p) => setHistory(p.items),
      () => undefined,
    );
    return () => controller.abort();
  }, [client, fleet, tenant.tenantId, installationId, version]);

  if (installation.kind === 'missing') {
    return (
      <section className="panel">
        <h1>{t('base.installationMissing')}</h1>
        <Link href="/installations">{t('base.back')}</Link>
      </section>
    );
  }
  if (installation.kind !== 'ready') {
    return installation.kind === 'failed' ? (
      <p className="notice" role="alert">
        {t('product.failed')}
      </p>
    ) : (
      <p className="hint">{t('products.loading')}</p>
    );
  }

  const i = installation.value;
  const decommissioned = i.status === 'decommissioned';
  const latest = observations?.[0] ?? null;
  return (
    <>
      <header className="page-header">
        <nav aria-label={t('product.breadcrumb')} className="breadcrumb">
          <Link href="/installations">{t('base.title')}</Link>
          <span aria-hidden="true"> / </span>
          <Link href={`/customers/${i.customerId}`}>{i.customerName}</Link>
        </nav>
        <h1 className="mono-title">{i.externalId}</h1>
        <dl className="facts">
          <div>
            <dt>{t('base.product')}</dt>
            <dd>
              <Link href={`/products/${i.productId}`}>{i.productName}</Link>
            </dd>
          </div>
          <div>
            <dt>{t('base.environment')}</dt>
            <dd>{t(`environment.${i.environment}` as MessageKey)}</dd>
          </div>
          <div>
            <dt>{t('base.processOwner')}</dt>
            <dd>{i.processOwnerRef ?? '—'}</dd>
          </div>
          <div>
            <dt>{t('products.status')}</dt>
            <dd>
              <UnitStatusBadge status={i.status} of="installation" />
            </dd>
          </div>
          <div>
            <dt>{t('base.nodesInScope')}</dt>
            <dd>{i.nodesInScope}</dd>
          </div>
        </dl>
        <p>
          <Link href={questionHref('installation_state', { installationId: i.id })}>{t('questions.linkInstallation')}</Link> ·{' '}
          <Link href={questionHref('stale_evidence', { installationId: i.id })}>{t('questions.linkEvidence')}</Link>
        </p>
        {editable && !decommissioned && !editing && <MissingData installation={i} onAddOwner={() => setEditing(true)} />}
        {editing && (
          <EditInstallation
            tenant={tenant}
            installation={i}
            client={client}
            onDone={(changed) => {
              setEditing(false);
              if (changed) reload();
            }}
          />
        )}
        {editable && !editing && <Lifecycle tenant={tenant} installation={i} client={client} onChanged={reload} onEdit={() => setEditing(true)} />}
      </header>

      {i.status === 'withdrawal_pending' && <p className="notice">{t('base.withdrawalPendingNotice')}</p>}
      {decommissioned && <p className="notice">{t('base.decommissionedNotice')}</p>}

      <Tabs
        label={i.externalId}
        items={tabs.map((x) => ({
          href: x === 'servers' ? `/installations/${i.id}` : `/installations/${i.id}?tab=${x}`,
          label: t(`installation.tab.${x}` as MessageKey),
          current: x === tab,
        }))}
      />

      {tab === 'servers' && (
        <>
          {!decommissioned && standing && <StandingPanel standing={standing} />}

          <section className="panel" aria-labelledby="nodes-title" aria-busy={nodes === null}>
            <div>
              <h2 id="nodes-title">
                {t('base.nodes')}
                {nodes !== null && <span className="count">{nodes.length}</span>}
              </h2>
              <p className="hint">{t('base.nodesLead')}</p>
            </div>
            {nodes !== null && nodes.length === 0 && <p className="hint">{t('base.noNodes')}</p>}
            {nodes !== null && nodes.length > 0 && (
              <NodeTable
                productId={i.productId}
                nodes={nodes}
                evidence={evidence}
                declared={declared}
                editable={editable && !decommissioned}
                tenant={tenant}
                installationExternalId={i.externalId}
                client={client}
                measurement={measurement}
                onChanged={reload}
              />
            )}
            {editable && !decommissioned && <AddNode tenant={tenant} installationId={i.id} client={client} onDone={reload} />}
          </section>

          <section className="panel" aria-labelledby="topology-title">
            <div className="panel-head">
              <h2 id="topology-title">{t('base.topology')}</h2>
              <TopologyBadge topology={i.topology} />
            </div>
            <p className={i.topology.blocksFixConfirmation ? 'notice' : 'hint'}>{t(`topology.${i.topology.state}Lead` as MessageKey)}</p>
            {i.topology.revision !== null && (
              <dl className="facts">
                <div>
                  <dt>{t('topology.confirmedAt')}</dt>
                  <dd>{i.topology.confirmedAt && <time dateTime={i.topology.confirmedAt}>{formatDateTime(new Date(i.topology.confirmedAt))}</time>}</dd>
                </div>
                <div>
                  <dt>{t('topology.validUntil')}</dt>
                  <dd>
                    {i.topology.validUntil ? (
                      <time dateTime={i.topology.validUntil}>{formatDateTime(new Date(i.topology.validUntil))}</time>
                    ) : (
                      t('topology.noExpiry')
                    )}
                  </dd>
                </div>
                <div>
                  <dt>{t('topology.source')}</dt>
                  <dd>{i.topology.source && t(`source.${i.topology.source}` as MessageKey)}</dd>
                </div>
              </dl>
            )}
            {i.topology.missingNodeExternalIds.length > 0 && (
              <p>
                <span className="hint">{t('topology.missing')}:</span>{' '}
                {i.topology.missingNodeExternalIds.map((id, n) => (
                  <span key={id}>
                    {n > 0 && ', '}
                    <span className="mono">{id}</span>
                  </span>
                ))}
              </p>
            )}
            {latest?.note && (
              <p>
                <span className="hint">{t('topology.note')}:</span> {latest.note}
              </p>
            )}
            {i.topology.revision !== null && <TechnicalDetails items={[{ label: t('topology.revision'), value: i.topology.revision }]} />}
            {editable && !decommissioned && nodes !== null && (
              <ConfirmTopology tenant={tenant} installationId={i.id} nodes={nodes.filter((n) => n.inScope)} client={client} onDone={reload} />
            )}
          </section>

          {!decommissioned && <ExposurePanel tenant={tenant} installationId={i.id} client={client} />}
        </>
      )}

      {tab === 'issues' && <InstallationIssuesPanel tenant={tenant} installationId={i.id} />}

      {tab === 'updates' &&
        (decommissioned ? (
          <p className="hint">{t('installation.noUpdates')}</p>
        ) : (
          <>
            <InstallationLifecyclePanel tenant={tenant} installationId={i.id} editable={editable} client={lifecycle} />
            <FleetPanel tenant={tenant} installationId={i.id} client={fleet} />
            <UpgradePathPanel tenant={tenant} installation={i} />
          </>
        ))}

      {tab === 'environment' && (
        <>
          <InstallationEnvironmentPanel tenant={tenant} installationId={i.id} nodes={nodes ?? []} editable={editable && !decommissioned} />
          <InstallationLinksPanel tenant={tenant} installation={i} editable={editable && !decommissioned} />
        </>
      )}

      {tab === 'history' && (
        <section className="panel" aria-labelledby="installation-history-title">
          <h2 id="installation-history-title">{t('history.title')}</h2>
          {history !== null && <HistoryList events={history} />}
        </section>
      )}
    </>
  );
}

const evidenceTag: Record<NodeEvidenceState, string> = {
  verified_observation: 'tag tag--verified',
  review_required: 'tag tag--review',
  invalidated: 'tag tag--review',
  conflict: 'tag tag--review',
  unverified: 'tag',
  stale: 'tag',
  missing: 'tag',
  decommissioned: 'tag',
};

/** What the evidence says runs on one node (FR-044–046): state, release, validity and the reasons in words. */
function NodeEvidenceCell({ evidence }: { evidence: NodeEvidence | undefined }) {
  const { t, formatDateTime } = useI18n();
  if (!evidence) return <span className="hint">—</span>;
  const reasons = evidence.reasons.filter((r) => r !== 'current_verified_observation');
  return (
    <div className="node-evidence">
      <span className={evidenceTag[evidence.state]}>{t(`nodeEvidence.state.${evidence.state}` as MessageKey)}</span>
      {evidence.release && (
        <span className="observation__sub mono">
          {evidence.release.externalId} · {evidence.release.versionLabel}
        </span>
      )}
      {evidence.validUntil && evidence.state === 'verified_observation' && (
        <span className="observation__sub">{t('nodeEvidence.validUntil').replace('{time}', formatDateTime(new Date(evidence.validUntil)))}</span>
      )}
      {reasons.length > 0 && (
        <ul className="observation__reasons">
          {reasons.map((r) => (
            <li key={r}>{t(`nodeEvidence.reason.${r}` as MessageKey)}</li>
          ))}
        </ul>
      )}
    </div>
  );
}

/** Environment and owner; the identifier, customer and product of an installation never change. */
function EditInstallation({
  tenant,
  installation,
  client,
  onDone,
}: {
  tenant: Membership;
  installation: Installation;
  client: Api;
  onDone: (changed: boolean) => void;
}) {
  const { t } = useI18n();
  const [environment, setEnvironment] = useState<Environment>(installation.environment);
  const [owner, setOwner] = useState(installation.processOwnerRef ?? '');
  const [failed, setFailed] = useState(false);
  const [busy, setBusy] = useState(false);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setFailed(false);
    setBusy(true);
    try {
      await client.updateInstallation(tenant.tenantId, installation.id, { environment, processOwnerRef: owner.trim() });
      onDone(true);
    } catch {
      setFailed(true);
      setBusy(false);
    }
  };

  return (
    <section className="panel" aria-labelledby="edit-installation-title">
      <h2 id="edit-installation-title">{t('edit.installation')}</h2>
      <form className="form" onSubmit={(e) => void submit(e)}>
        <div className="form-row form-row--even">
          <EnvironmentField value={environment} onChange={setEnvironment} />
          <OwnerField value={owner} onChange={setOwner} />
        </div>
        <EditActions failed={failed} busy={busy} onCancel={() => onDone(false)} />
      </form>
    </section>
  );
}

function EditActions({ failed, busy, onCancel }: { failed: boolean; busy: boolean; onCancel: () => void }) {
  const { t } = useI18n();
  return (
    <>
      {failed && (
        <p className="notice" role="alert">
          {t('products.actionFailed')}
        </p>
      )}
      <div className="actions-row">
        <button type="submit" className="button-primary" disabled={busy}>
          {t('base.save')}
        </button>
        <button type="button" className="button-quiet" onClick={onCancel}>
          {t('members.cancel')}
        </button>
      </div>
    </>
  );
}

function EditNode({ tenant, node, client, onDone }: { tenant: Membership; node: InstalledNode; client: Api; onDone: (changed: boolean) => void }) {
  const { t } = useI18n();
  const [nodeType, setNodeType] = useState<NodeType>(node.nodeType);
  const [role, setRole] = useState(node.role ?? '');
  const [failed, setFailed] = useState(false);
  const [busy, setBusy] = useState(false);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setFailed(false);
    setBusy(true);
    try {
      await client.updateNode(tenant.tenantId, node.id, { nodeType, role: role.trim() });
      onDone(true);
    } catch {
      setFailed(true);
      setBusy(false);
    }
  };

  return (
    <form className="form" onSubmit={(e) => void submit(e)}>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('base.nodeType')}</span>
          <select value={nodeType} onChange={(e) => setNodeType(e.target.value as NodeType)}>
            {nodeTypes.map((type) => (
              <option key={type} value={type}>
                {t(`nodeType.${type}` as MessageKey)}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('add.serverRole')}</span>
          <input value={role} onChange={(e) => setRole(e.target.value)} maxLength={64} placeholder={t('base.roleExample')} />
        </label>
      </div>
      <EditActions failed={failed} busy={busy} onCancel={() => onDone(false)} />
    </form>
  );
}

function NodeTable({
  productId,
  nodes,
  evidence,
  declared,
  editable,
  tenant,
  installationExternalId,
  client,
  measurement,
  onChanged,
}: {
  productId: string;
  nodes: InstalledNode[];
  evidence: Map<string, NodeEvidence> | null;
  declared: Map<string, DeclaredVersion>;
  editable: boolean;
  tenant: Membership;
  installationExternalId: string;
  client: Api;
  measurement?: MeasurementClient;
  onChanged: () => void;
}) {
  const { t } = useI18n();
  const [acting, setActing] = useState<{ node: InstalledNode; action: 'measure' | 'edit' | 'version' | 'withdraw' | 'reinstate' } | null>(null);
  return (
    <>
      <div className="table-wrap">
        <table className="table table--stack">
          <thead>
            <tr>
              <th scope="col">{t('base.node')}</th>
              <th scope="col">{t('base.nodeType')}</th>
              <th scope="col">{t('base.role')}</th>
              <th scope="col">{t('products.status')}</th>
              <th scope="col">{t('nodeEvidence.column')}</th>
              {editable && (
                <th scope="col">
                  <span className="visually-hidden">{t('base.actions')}</span>
                </th>
              )}
            </tr>
          </thead>
          <tbody>
            {nodes.map((n) => {
              const given = declared.get(n.id);
              return (
                <tr key={n.id} className={n.inScope ? undefined : 'is-muted'}>
                  <td data-label={t('base.node')} className="mono">
                    {n.externalId}
                  </td>
                  <td data-label={t('base.nodeType')}>{t(`nodeType.${n.nodeType}` as MessageKey)}</td>
                  <td data-label={t('base.role')}>{n.role ?? '—'}</td>
                  <td data-label={t('products.status')}>
                    <UnitStatusBadge status={n.status} />
                  </td>
                  <td data-label={t('nodeEvidence.column')}>
                    <NodeEvidenceCell evidence={evidence?.get(n.id)} />
                    {given && <DeclaredVersionNote declared={given} />}
                    {editable && n.status !== 'decommissioned' && (
                      <button type="button" className="link-button declare-version" onClick={() => setActing({ node: n, action: 'version' })}>
                        {t(given ? 'declared.change' : 'declared.add')}
                        <span className="visually-hidden"> {n.externalId}</span>
                      </button>
                    )}
                  </td>
                  {editable && (
                    <td className="cell-actions">
                      {n.status !== 'decommissioned' && (
                        <button type="button" className="button-quiet" onClick={() => setActing({ node: n, action: 'measure' })}>
                          {t('measureServer.open')}
                          <span className="visually-hidden"> {n.externalId}</span>
                        </button>
                      )}
                      {n.status !== 'decommissioned' && (
                        <button type="button" className="button-quiet" onClick={() => setActing({ node: n, action: 'edit' })}>
                          {t('edit.node')}
                          <span className="visually-hidden"> {n.externalId}</span>
                        </button>
                      )}
                      {n.status !== 'decommissioned' && (
                        <button type="button" className="button-quiet" onClick={() => setActing({ node: n, action: 'withdraw' })}>
                          {t(n.status === 'withdrawal_pending' ? 'lifecycle.addEvidence' : 'lifecycle.withdraw')}
                          <span className="visually-hidden"> {n.externalId}</span>
                        </button>
                      )}
                      {n.status !== 'active' && (
                        <button type="button" className="button-quiet" onClick={() => setActing({ node: n, action: 'reinstate' })}>
                          {t('lifecycle.reinstate')}
                          <span className="visually-hidden"> {n.externalId}</span>
                        </button>
                      )}
                    </td>
                  )}
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
      {acting?.action === 'measure' && (
        <div className="subsection">
          <MeasureVersion
            key={acting.node.id}
            tenant={tenant}
            installationExternalId={installationExternalId}
            nodeExternalId={acting.node.externalId}
            client={measurement}
            onSent={onChanged}
            onClose={() => setActing(null)}
          />
        </div>
      )}
      {acting?.action === 'version' && (
        <div className="subsection">
          <h3>
            {t('declared.title')} <span className="mono">{acting.node.externalId}</span>
          </h3>
          <DeclareVersionForm
            key={acting.node.id}
            tenant={tenant}
            productId={productId}
            node={acting.node}
            declared={declared.get(acting.node.id)}
            client={client}
            onDone={(changed) => {
              setActing(null);
              if (changed) onChanged();
            }}
          />
        </div>
      )}
      {acting?.action === 'edit' && (
        <div className="subsection">
          <h3>
            {t('edit.nodeTitle')} <span className="mono">{acting.node.externalId}</span>
          </h3>
          <EditNode
            key={acting.node.id}
            tenant={tenant}
            node={acting.node}
            client={client}
            onDone={(changed) => {
              setActing(null);
              if (changed) onChanged();
            }}
          />
        </div>
      )}
      {(acting?.action === 'withdraw' || acting?.action === 'reinstate') && (
        <div className="subsection">
          <h3>
            {t(acting.action === 'withdraw' ? 'lifecycle.withdrawNode' : 'lifecycle.reinstateNode')} <span className="mono">{acting.node.externalId}</span>
          </h3>
          <ReasonForm
            key={`${acting.node.id}:${acting.action}`}
            withEvidence={acting.action === 'withdraw'}
            submitLabel={(evidence) =>
              acting.action === 'reinstate' ? t('lifecycle.reinstate') : evidence ? t('lifecycle.decommission') : t('lifecycle.markPending')
            }
            onCancel={() => setActing(null)}
            onSubmit={async (reason, evidence) => {
              if (acting.action === 'withdraw') await client.decommissionNode(tenant.tenantId, acting.node.id, reason, evidence);
              else await client.reinstateNode(tenant.tenantId, acting.node.id, reason);
              setActing(null);
              onChanged();
            }}
          />
        </div>
      )}
    </>
  );
}

function AddNode({ tenant, installationId, client, onDone }: { tenant: Membership; installationId: string; client: Api; onDone: () => void }) {
  const { t } = useI18n();
  const [externalId, setExternalId] = useState('');
  const [nodeType, setNodeType] = useState<NodeType>('server');
  const [role, setRole] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    setBusy(true);
    try {
      await client.createNode(tenant.tenantId, installationId, { externalId: externalId.trim(), nodeType, role: role.trim() || undefined });
      setExternalId('');
      setRole('');
      onDone();
    } catch (err) {
      setError(err instanceof ApiError && err.status === 409 ? t('base.duplicateNode') : t('products.actionFailed'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <AddForm label={t('base.addNode')}>
      <form className="form subsection" onSubmit={(e) => void submit(e)} aria-labelledby="add-node-title">
        <h3 id="add-node-title">{t('base.addNode')}</h3>
        <div className="form-row form-row--even">
          <label className="field">
            <span>{t('base.nodeId')}</span>
            <input
              className="mono"
              value={externalId}
              onChange={(e) => setExternalId(e.target.value)}
              maxLength={128}
              pattern="[A-Za-z0-9][A-Za-z0-9._:/\-]*"
              title={t('products.externalIdHint')}
              required
            />
          </label>
          <label className="field">
            <span>{t('base.nodeType')}</span>
            <select value={nodeType} onChange={(e) => setNodeType(e.target.value as NodeType)}>
              {nodeTypes.map((type) => (
                <option key={type} value={type}>
                  {t(`nodeType.${type}` as MessageKey)}
                </option>
              ))}
            </select>
          </label>
          <label className="field">
            <span>{t('base.role')}</span>
            <input value={role} onChange={(e) => setRole(e.target.value)} maxLength={64} placeholder={t('base.roleExample')} />
          </label>
        </div>
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
        <div>
          <button type="submit" className="button-secondary" disabled={busy}>
            {t('base.addNodeSubmit')}
          </button>
        </div>
      </form>
    </AddForm>
  );
}

function ConfirmTopology({
  tenant,
  installationId,
  nodes,
  client,
  onDone,
}: {
  tenant: Membership;
  installationId: string;
  nodes: InstalledNode[];
  client: Api;
  onDone: () => void;
}) {
  const { t } = useI18n();
  const [open, setOpen] = useState(false);
  const [selected, setSelected] = useState<Set<string>>(() => new Set(nodes.map((n) => n.externalId)));
  const [source, setSource] = useState<TopologySource>('customer-confirmation');
  const [confirmedAt, setConfirmedAt] = useState(() => localInput(new Date()));
  const [validUntil, setValidUntil] = useState('');
  const [note, setNote] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  if (nodes.length === 0) return <p className="hint">{t('topology.needNodes')}</p>;
  if (!open)
    return (
      <div>
        <button
          type="button"
          className="button-secondary"
          onClick={() => {
            setSelected(new Set(nodes.map((n) => n.externalId)));
            setOpen(true);
          }}
        >
          {t('topology.confirm')}
        </button>
      </div>
    );

  const toggle = (id: string) => {
    const next = new Set(selected);
    if (next.has(id)) next.delete(id);
    else next.add(id);
    setSelected(next);
  };

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    setBusy(true);
    try {
      await client.recordTopology(tenant.tenantId, installationId, {
        nodeExternalIds: [...selected],
        confirmedAt: new Date(confirmedAt).toISOString(),
        validUntil: validUntil ? new Date(`${validUntil}T23:59:59`).toISOString() : undefined,
        source,
        note: note.trim() || undefined,
      });
      setOpen(false);
      onDone();
    } catch (err) {
      const fields = err instanceof ApiError && err.errors ? Object.values(err.errors).flat().join(' ') : '';
      setError(fields || t('products.actionFailed'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <form className="form subsection" onSubmit={(e) => void submit(e)} aria-labelledby="confirm-topology-title">
      <h3 id="confirm-topology-title">{t('topology.confirm')}</h3>
      <p className="hint">{t('topology.confirmLead')}</p>
      <fieldset className="node-picks">
        <legend>{t('topology.nodesConfirmed')}</legend>
        {nodes.map((n) => (
          <label key={n.id} className="check">
            <input type="checkbox" checked={selected.has(n.externalId)} onChange={() => toggle(n.externalId)} />
            <span className="mono">{n.externalId}</span>
          </label>
        ))}
      </fieldset>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('topology.source')}</span>
          <select value={source} onChange={(e) => setSource(e.target.value as TopologySource)}>
            {topologySources.map((s) => (
              <option key={s} value={s}>
                {t(`source.${s}` as MessageKey)}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('topology.confirmedAt')}</span>
          <input type="datetime-local" value={confirmedAt} onChange={(e) => setConfirmedAt(e.target.value)} required />
        </label>
        <label className="field">
          <span>{t('topology.validUntil')}</span>
          <input type="date" value={validUntil} onChange={(e) => setValidUntil(e.target.value)} />
        </label>
      </div>
      <label className="field">
        <span>{t('topology.note')}</span>
        <input value={note} onChange={(e) => setNote(e.target.value)} maxLength={500} placeholder={t('topology.noteExample')} />
      </label>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <div className="cell-actions">
        <button type="submit" className="button-primary" disabled={busy || selected.size === 0}>
          {t('topology.record')}
        </button>
        <button type="button" className="button-quiet" onClick={() => setOpen(false)}>
          {t('members.cancel')}
        </button>
      </div>
    </form>
  );
}

function Lifecycle({
  tenant,
  installation,
  client,
  onChanged,
  onEdit,
}: {
  tenant: Membership;
  installation: Installation;
  client: Api;
  onChanged: () => void;
  onEdit: () => void;
}) {
  const { t } = useI18n();
  const [acting, setActing] = useState<'withdraw' | 'reinstate' | null>(null);
  const [error, setError] = useState<string | null>(null);
  const s = installation.status;

  return (
    <>
      {acting === null && (
        <div className="cell-actions withdraw-actions">
          {s !== 'decommissioned' && (
            <button type="button" className="button-secondary" onClick={onEdit}>
              {t('edit.installation')}
            </button>
          )}
          {s !== 'decommissioned' && (
            <button type="button" className="button-quiet" onClick={() => setActing('withdraw')}>
              {t(s === 'withdrawal_pending' ? 'lifecycle.addEvidence' : 'lifecycle.withdrawInstallation')}
            </button>
          )}
          {s !== 'active' && (
            <button type="button" className="button-secondary" onClick={() => setActing('reinstate')}>
              {t('lifecycle.reinstate')}
            </button>
          )}
        </div>
      )}
      {acting !== null && (
        <section className="panel" aria-labelledby="lifecycle-title">
          <h2 id="lifecycle-title">{t(acting === 'withdraw' ? 'lifecycle.withdrawInstallation' : 'lifecycle.reinstate')}</h2>
          {acting === 'withdraw' && <p className="hint">{t('lifecycle.lead')}</p>}
          <ReasonForm
            withEvidence={acting === 'withdraw'}
            submitLabel={(evidence) =>
              acting === 'reinstate' ? t('lifecycle.reinstate') : evidence ? t('lifecycle.decommission') : t('lifecycle.markPending')
            }
            onCancel={() => setActing(null)}
            onSubmit={async (reason, evidence) => {
              setError(null);
              try {
                if (acting === 'withdraw') await client.decommissionInstallation(tenant.tenantId, installation.id, reason, evidence);
                else await client.reinstateInstallation(tenant.tenantId, installation.id, reason);
                setActing(null);
                onChanged();
              } catch (err) {
                setActing(null);
                setError(err instanceof ApiError && err.status === 409 ? t('base.archivedParent') : t('products.actionFailed'));
              }
            }}
          />
        </section>
      )}
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
    </>
  );
}
