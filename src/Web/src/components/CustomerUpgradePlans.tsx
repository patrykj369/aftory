// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import { everyPage } from '../api/everyPage';
import type { Membership } from '../api/identity';
import type { Installation } from '../api/installedBase';
import * as productsApi from '../api/products';
import * as upgradesApi from '../api/upgrades';
import { useI18n } from '../i18n/I18nProvider';
import { Link, navigate } from '../router';
import { AddForm } from './AddForm';
import { useShown } from './ShowMore';
import { TargetRelease } from './TargetRelease';
import { problemText, useLoaded } from './useLoaded';

export type CustomerPlansClient = Pick<typeof upgradesApi, 'listUpgradePlans' | 'createUpgradePlan'> & Pick<typeof productsApi, 'listReleases'>;

const defaultClient: CustomerPlansClient = {
  listUpgradePlans: upgradesApi.listUpgradePlans,
  createUpgradePlan: upgradesApi.createUpgradePlan,
  listReleases: productsApi.listReleases,
};

/** Plans to hand over to one customer: what to do, in which order, to get to a release (FR-119, docs/115 §9). A plan never changes; a new one is a new entry. */
export function CustomerUpgradePlans({
  tenant,
  customerId,
  installations,
  editable,
  client = defaultClient,
}: {
  tenant: Membership;
  customerId: string;
  installations: Installation[];
  editable: boolean;
  client?: CustomerPlansClient;
}) {
  const { t, formatDateTime } = useI18n();
  const [loaded] = useLoaded(
    useCallback((signal: AbortSignal) => client.listUpgradePlans(tenant.tenantId, customerId, signal), [client, tenant.tenantId, customerId]),
  );
  const plans = loaded.kind === 'ready' ? loaded.value : [];
  const { shown, more } = useShown(plans, customerId);
  const inUse = installations.filter((i) => i.status !== 'decommissioned');
  const products = [...new Map(inUse.map((i) => [i.productId, i.productName])).entries()].map(([id, name]) => ({ id, name }));
  return (
    <section className="panel" aria-labelledby="customer-plans" aria-busy={loaded.kind === 'loading'}>
      <div>
        <h2 id="customer-plans">
          {t('plans.title')}
          {plans.length > 0 && <span className="count">{plans.length}</span>}
        </h2>
        <p className="hint">{t('plans.lead')}</p>
      </div>
      {loaded.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {loaded.kind === 'ready' && plans.length === 0 && <p className="hint">{t('plans.none')}</p>}
      {plans.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('plans.plan')}</th>
                <th scope="col">{t('base.installations')}</th>
                <th scope="col">{t('plans.created')}</th>
                <th scope="col">{t('plans.state')}</th>
              </tr>
            </thead>
            <tbody>
              {shown.map((p) => (
                <tr key={p.id}>
                  <th scope="row">
                    {p.readable ? (
                      <Link href={`/upgrade-plans/${p.id}`}>{`${p.productName} ${p.target.versionLabel}`}</Link>
                    ) : (
                      <>
                        {`${p.productName} ${p.target.versionLabel}`}
                        <span className="observation__sub">{t('plans.notReadable')}</span>
                      </>
                    )}
                  </th>
                  <td data-label={t('base.installations')}>{p.installations}</td>
                  <td data-label={t('plans.created')}>
                    <time dateTime={p.createdAt}>{formatDateTime(new Date(p.createdAt))}</time>
                    {p.createdByName && <span className="observation__sub">{p.createdByName}</span>}
                  </td>
                  <td data-label={t('plans.state')}>
                    <PlanState changed={p.dataChanged} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {more}
      {editable && products.length === 0 && <p className="hint">{t('plans.noProducts')}</p>}
      {editable && products.length > 0 && (
        <AddForm label={t('plans.new')} defaultOpen={loaded.kind === 'ready' && plans.length === 0}>
          <NewPlan tenant={tenant} customerId={customerId} products={products} client={client} />
        </AddForm>
      )}
    </section>
  );
}

export function PlanState({ changed }: { changed: boolean | null }) {
  const { t } = useI18n();
  return changed === null ? (
    <span className="tag tag--flush tag--unknown">{t('plans.changedUnknown')}</span>
  ) : changed ? (
    <span className="tag tag--flush tag--review">{t('plans.changed')}</span>
  ) : (
    <span className="tag tag--flush tag--verified">{t('plans.current')}</span>
  );
}

function NewPlan({
  tenant,
  customerId,
  products,
  client,
}: {
  tenant: Membership;
  customerId: string;
  products: { id: string; name: string }[];
  client: CustomerPlansClient;
}) {
  const { t } = useI18n();
  const [productId, setProductId] = useState(products.length === 1 ? (products[0]?.id ?? '') : '');
  const [choice, setChoice] = useState({ target: '', allowUnsupported: false });
  const [refused, setRefused] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [releases] = useLoaded(
    useCallback(
      (signal: AbortSignal) => (productId ? everyPage((c) => client.listReleases(tenant.tenantId, productId, c, signal)) : Promise.resolve([])),
      [client, tenant.tenantId, productId],
    ),
  );
  const submit = (e: FormEvent) => {
    e.preventDefault();
    if (!choice.target) return;
    setBusy(true);
    setError(null);
    client.createUpgradePlan(tenant.tenantId, customerId, { targetReleaseId: choice.target, allowUnsupported: choice.allowUnsupported }).then(
      (plan) => navigate(`/upgrade-plans/${plan.summary.id}`),
      (err: unknown) => {
        setBusy(false);
        if (err instanceof ApiError && err.code === 'target_support_ended') setRefused(true);
        else setError(problemText(err, t('env.failed')));
      },
    );
  };
  return (
    <form className="form-inline" onSubmit={submit}>
      {products.length > 1 && (
        <label className="field">
          <span>{t('base.product')}</span>
          <select
            value={productId}
            required
            onChange={(e) => {
              setProductId(e.target.value);
              setChoice({ target: '', allowUnsupported: false });
              setRefused(false);
            }}
          >
            <option value="">{t('readiness.chooseProduct')}</option>
            {products.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </select>
        </label>
      )}
      {releases.kind === 'ready' && releases.value.length > 0 && (
        <TargetRelease
          releases={releases.value}
          value={choice.target}
          allowUnsupported={choice.allowUnsupported}
          refused={refused}
          onChange={(c) => {
            setRefused(refused && c.target === choice.target);
            setChoice(c);
          }}
        />
      )}
      {error && (
        <p className="notice form-inline__full" role="alert">
          {error}
        </p>
      )}
      <button type="submit" className="button-primary" disabled={busy || !choice.target || (refused && !choice.allowUnsupported)}>
        {t('plans.create')}
      </button>
    </form>
  );
}
