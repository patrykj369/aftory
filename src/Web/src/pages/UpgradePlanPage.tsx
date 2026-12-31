// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useState } from 'react';
import { ApiError } from '../api/client';
import * as campaignsApi from '../api/campaigns';
import type { Membership } from '../api/identity';
import * as upgradesApi from '../api/upgrades';
import type { InstallationUpgrade, TaskDraftPreview, UpgradePlan, UpgradePlanStepInput } from '../api/upgrades';
import { AddForm } from '../components/AddForm';
import { PlanState } from '../components/CustomerUpgradePlans';
import { Pick as PickOne } from '../components/PickField';
import { useShown } from '../components/ShowMore';
import { TaskDrafts } from '../components/TaskDrafts';
import { TechnicalDetails } from '../components/TechnicalDetails';
import { OutcomeTag, UpgradeStatement, UpgradeWay, Versions } from '../components/UpgradeParts';
import { problemText, useLoaded } from '../components/useLoaded';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { canEditRegistry } from './Products';
import { UpgradeGroups } from './UpgradeReadinessPage';

export type UpgradePlanClient = Pick<typeof upgradesApi, 'getUpgradePlan' | 'downloadUpgradePlan' | 'addUpgradePlanTasks'> &
  Pick<typeof campaignsApi, 'listCampaigns'>;

const defaultClient: UpgradePlanClient = {
  getUpgradePlan: upgradesApi.getUpgradePlan,
  downloadUpgradePlan: upgradesApi.downloadUpgradePlan,
  addUpgradePlanTasks: upgradesApi.addUpgradePlanTasks,
  listCampaigns: campaignsApi.listCampaigns,
};

const formats = ['pdf', 'html', 'csv', 'json'] as const;

/** One customer's way to a release as it stood when it was written down, to read, hand over and turn into tasks (FR-119, docs/115 §9). */
export function UpgradePlanPage({ tenant, planId, client = defaultClient }: { tenant: Membership; planId: string; client?: UpgradePlanClient }) {
  const { t, formatDateTime, locale } = useI18n();
  const [loaded] = useLoaded(useCallback((signal: AbortSignal) => client.getUpgradePlan(tenant.tenantId, planId, signal), [client, tenant.tenantId, planId]));
  const [exportFailed, setExportFailed] = useState(false);
  if (loaded.kind === 'loading') return <p className="hint">{t('products.loading')}</p>;
  if (loaded.kind === 'failed')
    return loaded.status === 404 ? (
      <section className="panel">
        <h1>{t('plans.missing')}</h1>
        <Link href="/customers">{t('customers.back')}</Link>
      </section>
    ) : (
      <p className="notice" role="alert">
        {t('product.failed')}
      </p>
    );
  const { summary: s, document: d } = loaded.value;
  const save = (format: (typeof formats)[number]) => {
    setExportFailed(false);
    client.downloadUpgradePlan(tenant.tenantId, s.id, format, locale).catch(() => setExportFailed(true));
  };
  return (
    <>
      <header className="page-header">
        <nav aria-label={t('product.breadcrumb')} className="breadcrumb">
          <Link href={`/customers/${s.customerId}`}>{s.customerName}</Link>
          <span aria-hidden="true"> / </span>
          <Link href={`/customers/${s.customerId}?tab=plans`}>{t('plans.title')}</Link>
        </nav>
        <h1>{t('plans.heading').replace('{product}', s.productName).replace('{version}', s.target.versionLabel)}</h1>
        <dl className="facts">
          <div>
            <dt>{t('plans.created')}</dt>
            <dd>
              <time dateTime={s.createdAt}>{formatDateTime(new Date(s.createdAt))}</time>
              {s.createdByName && `, ${s.createdByName}`}
            </dd>
          </div>
          <div>
            <dt>{t('plans.state')}</dt>
            <dd>
              <PlanState changed={s.dataChanged} />
            </dd>
          </div>
          <div>
            <dt>{t('base.installations')}</dt>
            <dd>{s.installations}</dd>
          </div>
        </dl>
        <div className="actions-row actions-row--middle">
          {formats.map((f) => (
            <button key={f} type="button" className="button-secondary" onClick={() => save(f)}>
              {t('plans.download').replace('{format}', f.toUpperCase())}
            </button>
          ))}
        </div>
      </header>
      {exportFailed && (
        <p className="notice" role="alert">
          {t('env.failed')}
        </p>
      )}
      {s.dataChanged && (
        <p className="notice">
          {t('plans.changedHint')} <Link href={`/customers/${s.customerId}?tab=plans`}>{t('plans.new')}</Link>
        </p>
      )}
      {d.answer.targetSupportEnded && <p className="notice">{t('upgrade.targetEnded')}</p>}

      <section className="panel" aria-labelledby="plan-installations">
        <div>
          <h2 id="plan-installations">
            {t('plans.installations')}
            <span className="count">{d.installations.length}</span>
          </h2>
          <UpgradeStatement />
        </div>
        <UpgradeGroups groups={d.groups} />
        <Installations rows={d.installations} />
        <TechnicalDetails
          items={[
            { label: t('details.policy'), value: d.answer.policyRevision ?? '—' },
            { label: t('details.algorithm'), value: <span className="mono">{d.answer.algorithm}</span> },
            { label: t('details.evaluatedAt'), value: formatDateTime(new Date(d.answer.evaluatedAt)) },
            { label: t('plans.hash'), value: <span className="mono">{s.sha256}</span> },
          ]}
        />
      </section>

      {canEditRegistry(tenant) && <PlanTasks tenant={tenant} plan={loaded.value} client={client} />}
    </>
  );
}

function Installations({ rows }: { rows: InstallationUpgrade[] }) {
  const { t } = useI18n();
  const { shown, more } = useShown(rows, '');
  return (
    <>
      <ul className="catalog">
        {shown.map((i) => (
          <li key={i.installationId} className="catalog__item">
            <div className="catalog__head">
              <h3>
                <Link href={`/installations/${i.installationId}?tab=updates`} className="mono">
                  {i.installationExternalId}
                </Link>
              </h3>
              <span className="hint">{t(`environment.${i.environment}` as MessageKey)}</span>
              <OutcomeTag outcome={i.outcome} basis={i.basis} />
            </div>
            <UpgradeWay row={i} />
          </li>
        ))}
      </ul>
      {more}
    </>
  );
}

interface Choice extends UpgradePlanStepInput {
  key: string;
  row: InstallationUpgrade;
  step: InstallationUpgrade['paths'][number]['steps'][number];
}

/** The steps a person picks become ordinary tasks of a running campaign about the same product. A finished task proves nothing. */
function PlanTasks({ tenant, plan, client }: { tenant: Membership; plan: UpgradePlan; client: UpgradePlanClient }) {
  const { t, locale } = useI18n();
  const { summary: s, document: d } = plan;
  const [campaigns] = useLoaded(
    useCallback(
      (signal: AbortSignal) =>
        client
          .listCampaigns(tenant.tenantId, signal)
          .then((c) => c.items.map((x) => x.campaign).filter((x) => x.productId === s.productId && (x.status === 'open' || x.status === 'reopened'))),
      [client, tenant.tenantId, s.productId],
    ),
  );
  const [campaignId, setCampaignId] = useState('');
  const [picked, setPicked] = useState<ReadonlySet<string>>(new Set());
  const [preview, setPreview] = useState<TaskDraftPreview | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const choices: Choice[] = d.installations.flatMap((row) =>
    row.paths.flatMap((p) =>
      p.steps.flatMap((step) =>
        (step.work.length > 0 ? (['contact', 'update'] as const) : (['update'] as const)).map((type) => ({
          key: `${row.installationId}:${step.from.id}:${step.to.id}:${type}`,
          row,
          step,
          installationId: row.installationId,
          fromReleaseId: step.from.id,
          toReleaseId: step.to.id,
          type,
        })),
      ),
    ),
  );
  const { shown, more } = useShown(choices, s.id);
  if (choices.length === 0) return null;
  const ask = (previewSha256?: string) => {
    setBusy(true);
    setError(null);
    const steps = choices
      .filter((c) => picked.has(c.key))
      .map(({ installationId, fromReleaseId, toReleaseId, type }) => ({ installationId, fromReleaseId, toReleaseId, type }));
    client
      .addUpgradePlanTasks(tenant.tenantId, s.id, { campaignId, steps, lang: locale, previewSha256 })
      .then(setPreview, (err: unknown) => {
        if (err instanceof ApiError && err.code === 'preview_changed') setPreview(null);
        setError(problemText(err, t('env.failed')));
      })
      .finally(() => setBusy(false));
  };
  const toggle = (key: string, on: boolean) => {
    const next = new Set(picked);
    if (on) next.add(key);
    else next.delete(key);
    setPicked(next);
    setPreview(null);
  };
  const list = campaigns.kind === 'ready' ? campaigns.value : [];
  return (
    <section className="panel" aria-labelledby="plan-tasks">
      <div>
        <h2 id="plan-tasks">{t('plans.tasks')}</h2>
        <p className="hint">{t('plans.tasksLead')}</p>
      </div>
      {campaigns.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {campaigns.kind === 'ready' && list.length === 0 && <p className="hint">{t('plans.noCampaign')}</p>}
      {list.length > 0 && (
        <AddForm label={t('plans.chooseSteps')}>
          <form
            className="form"
            onSubmit={(e) => {
              e.preventDefault();
              ask();
            }}
          >
            <label className="field">
              <span>{t('plans.campaign')}</span>
              <PickOne
                value={campaignId}
                required
                all={t('plans.chooseCampaign')}
                options={list.map((c) => ({ value: c.id, label: `${c.subject.identifier} ${c.title}` }))}
                onChange={(v) => {
                  setCampaignId(v);
                  setPreview(null);
                }}
              />
            </label>
            <fieldset className="roles">
              <legend>{t('plans.steps')}</legend>
              {shown.map((c) => (
                <label key={c.key} className="check">
                  <input type="checkbox" checked={picked.has(c.key)} onChange={(e) => toggle(c.key, e.target.checked)} />
                  <span>
                    {t(c.type === 'contact' ? 'plans.stepContact' : 'plans.stepUpdate')} <Versions from={c.step.from} to={c.step.to} />{' '}
                    <span className="hint mono">{c.row.installationExternalId}</span>
                  </span>
                </label>
              ))}
              {more}
            </fieldset>
            <div>
              <button type="submit" className="button-secondary" disabled={busy || picked.size === 0 || !campaignId}>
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
        </AddForm>
      )}
    </section>
  );
}
