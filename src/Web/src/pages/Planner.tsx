// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type FormEvent } from 'react';
import * as campaignsApi from '../api/campaigns';
import type { CampaignSummary } from '../api/campaigns';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as baseApi from '../api/installedBase';
import type { Customer } from '../api/installedBase';
import * as plannerApi from '../api/planner';
import {
  actionTypes,
  resolutions,
  suggestedResolutions,
  type ActionType,
  type CatalogAction,
  type ConstraintKind,
  type CostMode,
  type Coverage,
  type GapResolution,
  type PlanningConstraint,
} from '../api/planner';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { currentSearch, Link, navigate } from '../router';
import { PlanPanel } from './PlanPanel';
import { canEditRegistry } from './Products';

export type PlannerClient = Omit<typeof plannerApi, 'actionTypes' | 'resolutions' | 'suggestedResolutions'> &
  Pick<typeof campaignsApi, 'listCampaigns'> &
  Pick<typeof baseApi, 'listCustomers'>;

const defaultClient: PlannerClient = { ...plannerApi, listCampaigns: campaignsApi.listCampaigns, listCustomers: baseApi.listCustomers };

type Catalog = { actions: CatalogAction[]; constraints: PlanningConstraint[] };

/**
 * Gap Planner (FR-051–055): the gaps of a campaign against the action catalogue, with costs, exclusions and what
 * stays uncovered; the plan chosen within a budget and its approval; the catalogue and the constraints.
 */
export function Planner({ tenant, client = defaultClient }: { tenant: Membership; client?: PlannerClient }) {
  const { t } = useI18n();
  const canEdit = canEditRegistry(tenant);
  const [campaigns, setCampaigns] = useState<CampaignSummary[] | null>(null);
  const [customers, setCustomers] = useState<Customer[]>([]);
  const [campaignId, setCampaignId] = useState(new URLSearchParams(currentSearch()).get('campaignId') ?? '');
  const [catalog, setCatalog] = useState<Catalog | 'failed' | null>(null);
  const [version, setVersion] = useState(0);
  const [message, setMessage] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.listCampaigns(tenant.tenantId, controller.signal).then(
      (p) => setCampaigns(p.items),
      () => setCampaigns([]),
    );
    client.listCustomers(tenant.tenantId, false, null, controller.signal).then(
      (p) => setCustomers(p.items),
      () => undefined,
    );
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  useEffect(() => {
    const controller = new AbortController();
    Promise.all([client.listActions(tenant.tenantId, controller.signal), client.listConstraints(tenant.tenantId, controller.signal)]).then(
      ([a, c]) => setCatalog({ actions: a.items, constraints: c.items }),
      () => !controller.signal.aborted && setCatalog('failed'),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, version]);

  /** Runs a change and reloads the catalogue and the coverage, which depend on it. */
  const run = (work: Promise<unknown>) =>
    work.then(
      () => {
        setMessage(null);
        setVersion((v) => v + 1);
        return true;
      },
      (err: unknown) => {
        if (err instanceof ApiError && err.status === 409) {
          setMessage(t('planner.stale'));
          setVersion((v) => v + 1);
        } else setMessage(err instanceof ApiError && err.errors ? Object.values(err.errors).flat().join(' ') : t('planner.failed'));
        return false;
      },
    );

  const choose = (id: string) => {
    setCampaignId(id);
    navigate(id ? `/planner?campaignId=${id}` : '/planner', { replace: true });
  };

  const actions = catalog && catalog !== 'failed' ? catalog.actions : [];
  const customerName = new Map(customers.map((c) => [c.id, c.name]));

  return (
    <>
      <header className="page-header">
        <h1>{t('planner.title')}</h1>
        <p className="lead">{t('planner.lead')}</p>
      </header>

      {message && (
        <p className="notice" role="alert">
          {message}
        </p>
      )}

      <section className="panel" aria-labelledby="planner-coverage">
        <h2 id="planner-coverage">{t('planner.coverage')}</h2>
        {campaigns !== null && campaigns.length === 0 ? (
          <p className="hint">
            {t('planner.noCampaigns')} <Link href="/campaigns">{t('campaigns.title')}</Link>
          </p>
        ) : (
          <label className="field field--narrow planner-campaign">
            <span>{t('planner.campaign')}</span>
            <select value={campaignId} onChange={(e) => choose(e.target.value)}>
              <option value="">{t('planner.chooseCampaign')}</option>
              {(campaigns ?? []).map((c) => (
                <option key={c.campaign.id} value={c.campaign.id}>
                  {c.campaign.title}
                </option>
              ))}
            </select>
          </label>
        )}
        {campaignId && <CoverageView key={`${campaignId}:${version}`} tenant={tenant} client={client} campaignId={campaignId} />}
      </section>

      {campaignId && (
        <section className="panel" aria-labelledby="planner-plan">
          <h2 id="planner-plan">{t('plan.title')}</h2>
          <PlanPanel key={campaignId} tenant={tenant} client={client} campaignId={campaignId} canEdit={canEdit} />
        </section>
      )}

      <section className="panel" aria-labelledby="planner-catalog">
        <h2 id="planner-catalog">{t('planner.catalog')}</h2>
        <p className="hint">{t('planner.catalogLead')}</p>
        {catalog === null && <p className="hint">{t('products.loading')}</p>}
        {catalog === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {catalog && catalog !== 'failed' && catalog.actions.length === 0 && <p className="hint">{t('planner.noActions')}</p>}
        {actions.length > 0 && (
          <ul className="catalog">
            {actions.map((a) => (
              <ActionItem
                key={`${a.id}:${a.revision}`}
                action={a}
                canEdit={canEdit}
                onSave={(changes) => run(client.updateAction(tenant.tenantId, a.id, a.revision, changes))}
              />
            ))}
          </ul>
        )}
        {canEdit && <NewAction onAdd={(input) => run(client.createAction(tenant.tenantId, input))} />}
      </section>

      <section className="panel" aria-labelledby="planner-constraints">
        <h2 id="planner-constraints">{t('planner.constraints')}</h2>
        <p className="hint">{t('planner.constraintsLead')}</p>
        {catalog && catalog !== 'failed' && catalog.constraints.length === 0 && <p className="hint">{t('planner.noConstraints')}</p>}
        {catalog && catalog !== 'failed' && catalog.constraints.length > 0 && (
          <ul className="catalog">
            {catalog.constraints.map((c) => (
              <ConstraintItem
                key={c.id}
                constraint={c}
                target={c.customerId ? (customerName.get(c.customerId) ?? '—') : '—'}
                action={c.actionId ? actions.find((a) => a.id === c.actionId)?.name : undefined}
                canEdit={canEdit}
                onLift={(reason) => run(client.removeConstraint(tenant.tenantId, c.id, reason))}
              />
            ))}
          </ul>
        )}
        {canEdit && <NewConstraint customers={customers} actions={actions} onAdd={(input) => run(client.createConstraint(tenant.tenantId, input))} />}
      </section>
    </>
  );
}

function CoverageView({ tenant, client, campaignId }: { tenant: Membership; client: PlannerClient; campaignId: string }) {
  const { t, formatDateTime } = useI18n();
  const [coverage, setCoverage] = useState<Coverage | 'failed' | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.getCoverage(tenant.tenantId, campaignId, controller.signal).then(setCoverage, () => !controller.signal.aborted && setCoverage('failed'));
    return () => controller.abort();
  }, [client, tenant.tenantId, campaignId]);

  if (coverage === null) return <p className="hint">{t('products.loading')}</p>;
  if (coverage === 'failed')
    return (
      <p className="notice" role="alert">
        {t('product.failed')}
      </p>
    );
  if (coverage.totals.gaps === 0) return <p className="hint">{t('planner.noGaps')}</p>;

  const uncovered = coverage.gaps.filter((g) => coverage.uncoveredGapIds.includes(g.id));
  return (
    <div className="coverage">
      <p>
        {t('planner.totals')
          .replace('{gaps}', String(coverage.totals.gaps))
          .replace('{coverable}', String(coverage.totals.coverable))
          .replace('{uncovered}', String(coverage.totals.uncovered))}
      </p>

      {coverage.candidates.length > 0 && (
        <div className="subsection">
          <h3>{t('planner.candidates')}</h3>
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('planner.action')}</th>
                  <th scope="col">{t('planner.for')}</th>
                  <th scope="col">{t('planner.cost')}</th>
                  <th scope="col">{t('planner.gapsCovered')}</th>
                </tr>
              </thead>
              <tbody>
                {coverage.candidates.map((c) => (
                  <tr key={c.id}>
                    <td data-label={t('planner.action')}>
                      {c.action.name}
                      <span className="hint observation__sub">{t(`planner.type.${c.action.type}` as MessageKey)}</span>
                    </td>
                    <td data-label={t('planner.for')}>
                      {c.installationExternalId ? <span className="mono">{c.installationExternalId}</span> : t('planner.allMatching')}
                    </td>
                    <td data-label={t('planner.cost')}>{t('planner.minutes').replace('{minutes}', String(c.minutes))}</td>
                    <td data-label={t('planner.gapsCovered')}>{c.gapIds.length}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {coverage.exclusions.length > 0 && (
        <div className="subsection">
          <h3>{t('planner.excluded')}</h3>
          <ul className="catalog">
            {coverage.exclusions.map((e) => (
              <li key={`${e.action.id}:${e.installationId ?? ''}`} className="catalog__item">
                <span>
                  {e.action.name}
                  {e.installationExternalId && (
                    <>
                      {' · '}
                      <span className="mono">{e.installationExternalId}</span>
                    </>
                  )}
                </span>
                <span className="observation__sub">
                  {t(`planner.exclusion.${e.reason}` as MessageKey)} {t('planner.gapsCovered')}: {e.gapIds.length}
                </span>
              </li>
            ))}
          </ul>
        </div>
      )}

      {uncovered.length > 0 && (
        <div className="subsection">
          <h3>{t('planner.uncovered')}</h3>
          <p className="hint">{t('planner.uncoveredHint')}</p>
          <ul className="catalog">
            {uncovered.map((g) => (
              <li key={g.id} className="catalog__item">
                <span>
                  <Link href={`/installations/${g.installationId}`} className="mono">
                    {g.installationExternalId}
                  </Link>
                  {g.nodeExternalId && <span className="mono"> · {g.nodeExternalId}</span>}
                </span>
                <span className="observation__sub">
                  {t(`gap.reason.${g.reason}` as MessageKey)}{' '}
                  {t('planner.needs').replace('{resolution}', t(`planner.resolution.${g.resolution}` as MessageKey).toLowerCase())}
                </span>
              </li>
            ))}
          </ul>
        </div>
      )}
      <p className="hint exposure__basis">
        {t('planner.nextStep')}{' '}
        {t('impact.basis')
          .replace('{policy}', String(coverage.policyRevision))
          .replace('{time}', formatDateTime(new Date(coverage.evaluatedAt)))}
      </p>
    </div>
  );
}

function ActionItem({
  action: a,
  canEdit,
  onSave,
}: {
  action: CatalogAction;
  canEdit: boolean;
  onSave: (changes: { expectedMinutes?: number; active?: boolean }) => Promise<boolean>;
}) {
  const { t } = useI18n();
  const [minutes, setMinutes] = useState(String(a.expectedMinutes));
  const [busy, setBusy] = useState(false);
  const parsed = Number.parseInt(minutes, 10);
  const valid = /^\d+$/.test(minutes) && parsed <= 100000;

  const save = (changes: { expectedMinutes?: number; active?: boolean }) => {
    setBusy(true);
    void onSave(changes).then(() => setBusy(false));
  };

  const submit = (e: FormEvent) => {
    e.preventDefault();
    if (valid) save({ expectedMinutes: parsed });
  };

  return (
    <li className={a.active ? 'catalog__item' : 'catalog__item catalog__item--off'}>
      <div className="catalog__head">
        <strong>{a.name}</strong>
        <span className="tag tag--flush">{t(`planner.type.${a.type}` as MessageKey)}</span>
        {!a.active && <span className="tag tag--review">{t('planner.inactive')}</span>}
        {a.requiresCustomerContact && <span className="tag">{t('planner.contact')}</span>}
        {a.offlineReport && <span className="tag">{t('planner.offline')}</span>}
      </div>
      <span className="hint observation__sub">
        {t('planner.resolves')}: {a.resolutions.map((r) => t(`planner.resolution.${r}` as MessageKey)).join(', ')} · {a.ownerRef} ·{' '}
        {t('planner.revision').replace('{revision}', String(a.revision))}
      </span>
      {canEdit ? (
        <form className="form-inline catalog__cost" onSubmit={submit}>
          <label className="field field--narrow">
            <span>
              {t('planner.cost')} ({t(`planner.costMode.${a.costMode}` as MessageKey)})
            </span>
            <input inputMode="numeric" value={minutes} onChange={(e) => setMinutes(e.target.value.trim())} aria-invalid={!valid} />
          </label>
          <button type="submit" className="button-secondary" disabled={busy || !valid || parsed === a.expectedMinutes}>
            {t('planner.saveCost')}
          </button>
          <button type="button" className="button-quiet" disabled={busy} onClick={() => save({ active: !a.active })}>
            {a.active ? t('planner.deactivate') : t('planner.activate')}
          </button>
        </form>
      ) : (
        <span>
          {t('planner.minutes').replace('{minutes}', String(a.expectedMinutes))}, {t(`planner.costMode.${a.costMode}` as MessageKey)}
        </span>
      )}
    </li>
  );
}

function NewAction({ onAdd }: { onAdd: (input: plannerApi.ActionInput) => Promise<boolean> }) {
  const { t } = useI18n();
  const [name, setName] = useState('');
  const [type, setType] = useState<ActionType>('monitoring_read');
  const [owner, setOwner] = useState('');
  const [minutes, setMinutes] = useState('');
  const [costMode, setCostMode] = useState<CostMode>('per_installation');
  const [chosen, setChosen] = useState<GapResolution[]>(suggestedResolutions.monitoring_read);
  const [contact, setContact] = useState(false);
  const valid = name.trim() !== '' && owner.trim() !== '' && /^\d+$/.test(minutes) && Number(minutes) <= 100000 && chosen.length > 0;

  const pickType = (next: ActionType) => {
    setType(next);
    setChosen(suggestedResolutions[next]);
    setContact(next === 'customer_report');
  };

  const submit = (e: FormEvent) => {
    e.preventDefault();
    void onAdd({
      name: name.trim(),
      type,
      ownerRef: owner.trim(),
      resolutions: chosen,
      costMode,
      expectedMinutes: Number(minutes),
      requiresCustomerContact: contact,
    }).then((ok) => {
      if (ok) {
        setName('');
        setMinutes('');
      }
    });
  };

  return (
    <form className="subsection" onSubmit={submit} aria-label={t('planner.newAction')}>
      <h3>{t('planner.newAction')}</h3>
      <div className="form-inline">
        <label className="field">
          <span>{t('planner.name')}</span>
          <input value={name} onChange={(e) => setName(e.target.value)} maxLength={200} />
        </label>
        <label className="field field--select">
          <span>{t('planner.type')}</span>
          <select value={type} onChange={(e) => pickType(e.target.value as ActionType)}>
            {actionTypes.map((k) => (
              <option key={k} value={k}>
                {t(`planner.type.${k}` as MessageKey)}
              </option>
            ))}
          </select>
        </label>
        <label className="field field--narrow">
          <span>{t('planner.owner')}</span>
          <input value={owner} onChange={(e) => setOwner(e.target.value)} maxLength={200} />
        </label>
        <label className="field field--narrow">
          <span>{t('planner.expectedMinutes')}</span>
          <input inputMode="numeric" value={minutes} onChange={(e) => setMinutes(e.target.value.trim())} />
        </label>
        <label className="field field--select">
          <span>{t('planner.costModeLabel')}</span>
          <select value={costMode} onChange={(e) => setCostMode(e.target.value as CostMode)}>
            <option value="per_installation">{t('planner.costMode.per_installation')}</option>
            <option value="once">{t('planner.costMode.once')}</option>
          </select>
        </label>
      </div>
      <fieldset className="scope-list">
        <legend className="hint">{t('planner.resolves')}</legend>
        <div className="check-row">
          {resolutions.map((r) => (
            <label key={r} className="check">
              <input
                type="checkbox"
                checked={chosen.includes(r)}
                onChange={(e) => setChosen(e.target.checked ? [...chosen, r] : chosen.filter((x) => x !== r))}
              />
              {t(`planner.resolution.${r}` as MessageKey)}
            </label>
          ))}
        </div>
        <label className="check">
          <input type="checkbox" checked={contact} onChange={(e) => setContact(e.target.checked)} />
          {t('planner.contact')}
        </label>
      </fieldset>
      <div className="actions-row">
        <button type="submit" className="button-secondary" disabled={!valid}>
          {t('planner.add')}
        </button>
      </div>
    </form>
  );
}

function ConstraintItem({
  constraint: c,
  target,
  action,
  canEdit,
  onLift,
}: {
  constraint: PlanningConstraint;
  target: string;
  action?: string;
  canEdit: boolean;
  onLift: (reason: string) => Promise<boolean>;
}) {
  const { t } = useI18n();
  const [lifting, setLifting] = useState(false);
  const [reason, setReason] = useState('');

  const submit = (e: FormEvent) => {
    e.preventDefault();
    void onLift(reason.trim());
  };

  return (
    <li className="catalog__item">
      <div className="catalog__head">
        <span className="tag tag--info">{t(`planner.kind.${c.kind}` as MessageKey)}</span>
        <strong>{target}</strong>
        {action && <span>· {action}</span>}
      </div>
      <span className="observation__sub">{c.reason}</span>
      {canEdit &&
        (lifting ? (
          <form className="form-inline" onSubmit={submit}>
            <label className="field">
              <span>{t('planner.liftReason')}</span>
              <input value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} autoFocus />
            </label>
            <button type="submit" className="button-secondary" disabled={!reason.trim()}>
              {t('planner.lift')}
            </button>
            <button type="button" className="button-quiet" onClick={() => setLifting(false)}>
              {t('campaign.cancel')}
            </button>
          </form>
        ) : (
          <div className="actions-row">
            <button type="button" className="button-quiet" onClick={() => setLifting(true)}>
              {t('planner.lift')}
            </button>
          </div>
        ))}
    </li>
  );
}

function NewConstraint({
  customers,
  actions,
  onAdd,
}: {
  customers: Customer[];
  actions: CatalogAction[];
  onAdd: (input: { kind: ConstraintKind; customerId: string; actionId?: string; reason: string }) => Promise<boolean>;
}) {
  const { t } = useI18n();
  const [kind, setKind] = useState<ConstraintKind>('no_customer_contact');
  const [customerId, setCustomerId] = useState('');
  const [actionId, setActionId] = useState('');
  const [reason, setReason] = useState('');
  const valid = customerId !== '' && reason.trim() !== '' && (kind === 'no_customer_contact' || actionId !== '');

  const submit = (e: FormEvent) => {
    e.preventDefault();
    void onAdd({ kind, customerId, ...(kind === 'action_unavailable' ? { actionId } : {}), reason: reason.trim() }).then((ok) => {
      if (ok) setReason('');
    });
  };

  return (
    <form className="subsection" onSubmit={submit} aria-label={t('planner.addConstraint')}>
      <h3>{t('planner.addConstraint')}</h3>
      <div className="form-inline">
        <label className="field field--select">
          <span>{t('planner.kind')}</span>
          <select value={kind} onChange={(e) => setKind(e.target.value as ConstraintKind)}>
            <option value="no_customer_contact">{t('planner.kind.no_customer_contact')}</option>
            <option value="action_unavailable">{t('planner.kind.action_unavailable')}</option>
          </select>
        </label>
        <label className="field field--select">
          <span>{t('base.customer')}</span>
          <select value={customerId} onChange={(e) => setCustomerId(e.target.value)}>
            <option value="">{t('planner.chooseCustomer')}</option>
            {customers.map((c) => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
          </select>
        </label>
        {kind === 'action_unavailable' && (
          <label className="field field--select">
            <span>{t('planner.action')}</span>
            <select value={actionId} onChange={(e) => setActionId(e.target.value)}>
              <option value="">{t('planner.chooseAction')}</option>
              {actions.map((a) => (
                <option key={a.id} value={a.id}>
                  {a.name}
                </option>
              ))}
            </select>
          </label>
        )}
        <label className="field">
          <span>{t('planner.reason')}</span>
          <input value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} />
        </label>
        <button type="submit" className="button-secondary" disabled={!valid}>
          {t('planner.add')}
        </button>
      </div>
    </form>
  );
}
