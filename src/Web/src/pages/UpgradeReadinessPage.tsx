// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useState } from 'react';
import { everyPage, largestPage } from '../api/everyPage';
import type { Membership } from '../api/identity';
import * as productsApi from '../api/products';
import * as upgradesApi from '../api/upgrades';
import { upgradeOutcomes, type InstallationUpgrade, type UpgradeObstacle, type UpgradeOutcome, type UpgradeReadiness } from '../api/upgrades';
import { Pick as PickOne } from '../components/PickField';
import { TargetRelease } from '../components/TargetRelease';
import { TechnicalDetails } from '../components/TechnicalDetails';
import { obstacleText, OutcomeTag, outcomeCount, UpgradeStatement } from '../components/UpgradeParts';
import { useLoaded } from '../components/useLoaded';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, useFilters } from '../router';

export type UpgradeReadinessClient = Pick<typeof upgradesApi, 'getUpgradeReadiness' | 'downloadUpgradeReadiness'> &
  Pick<typeof productsApi, 'listProducts' | 'listReleases'>;

const defaultClient: UpgradeReadinessClient = {
  getUpgradeReadiness: upgradesApi.getUpgradeReadiness,
  downloadUpgradeReadiness: upgradesApi.downloadUpgradeReadiness,
  listProducts: productsApi.listProducts,
  listReleases: productsApi.listReleases,
};

/** Who can go to a chosen release now, who has to do something first, and what nobody knows yet (FR-117, docs/115 §8). */
export function UpgradeReadinessPage({ tenant, client = defaultClient }: { tenant: Membership; client?: UpgradeReadinessClient }) {
  const { t } = useI18n();
  const [filters, setFilters] = useFilters(['product', 'target', 'group', 'unsupported']);
  const [products] = useLoaded(
    useCallback(
      (signal: AbortSignal) => everyPage((c) => client.listProducts(tenant.tenantId, false, c, signal, undefined, largestPage)),
      [client, tenant.tenantId],
    ),
  );
  const only = products.kind === 'ready' && products.value.length === 1 ? (products.value[0]?.id ?? '') : '';
  const productId = filters.product ?? only;
  const target = filters.target ?? '';
  const [releases] = useLoaded(
    useCallback(
      (signal: AbortSignal) => (productId ? everyPage((c) => client.listReleases(tenant.tenantId, productId, c, signal)) : Promise.resolve([])),
      [client, tenant.tenantId, productId],
    ),
  );
  const group = upgradeOutcomes.find((g) => g === filters.group) ?? '';
  const allowUnsupported = !!filters.unsupported;
  const [readiness] = useLoaded(
    useCallback(
      (signal: AbortSignal) =>
        productId && target
          ? client.getUpgradeReadiness(tenant.tenantId, productId, { targetReleaseId: target, allowUnsupported, group }, null, signal)
          : Promise.resolve(null),
      [client, tenant.tenantId, productId, target, allowUnsupported, group],
    ),
  );
  const refused = readiness.kind === 'failed' && readiness.status === 409;

  return (
    <>
      <header className="page-header">
        <h1>{t('readiness.title')}</h1>
        <p className="lead">{t('readiness.lead')}</p>
      </header>
      <section className="panel" aria-labelledby="readiness-question">
        <h2 id="readiness-question">{t('readiness.question')}</h2>
        {(products.kind === 'failed' || releases.kind === 'failed') && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {products.kind === 'ready' && products.value.length === 0 && <p className="hint">{t('products.empty')}</p>}
        {products.kind === 'ready' && products.value.length > 0 && (
          <div className="form-inline">
            <label className="field">
              <span>{t('base.product')}</span>
              <PickOne
                value={productId}
                all={t('readiness.chooseProduct')}
                options={products.value.map((p) => ({ value: p.id, label: p.name, hint: p.externalId }))}
                onChange={(product) => setFilters({ product, target: '', group: '', unsupported: '' })}
              />
            </label>
            {productId && releases.kind === 'ready' && releases.value.length > 0 && (
              <TargetRelease
                releases={releases.value}
                value={target}
                allowUnsupported={allowUnsupported}
                refused={refused}
                onChange={(c) => setFilters({ target: c.target, group: '', unsupported: c.allowUnsupported ? '1' : '' })}
              />
            )}
          </div>
        )}
        {productId && releases.kind === 'ready' && releases.value.length === 0 && <p className="hint">{t('product.noReleases')}</p>}
        {productId && (
          <p className="hint">
            <Link href={`/products/${productId}?tab=upgrades`}>{t('readiness.openPolicy')}</Link>
          </p>
        )}
      </section>
      {readiness.kind === 'loading' && productId && target && <p className="hint">{t('products.loading')}</p>}
      {readiness.kind === 'failed' && !refused && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {readiness.kind === 'ready' && readiness.value && (
        <Readiness
          tenant={tenant}
          productId={productId}
          target={target}
          allowUnsupported={allowUnsupported}
          group={group}
          onGroup={(g) => setFilters({ group: g })}
          readiness={readiness.value}
          client={client}
        />
      )}
    </>
  );
}

/** One count per result; a click narrows the list to it. */
export function UpgradeGroups({
  groups,
  group,
  onGroup,
}: {
  groups: Record<string, number>;
  group?: UpgradeOutcome | '';
  onGroup?: (group: UpgradeOutcome | '') => void;
}) {
  const { t } = useI18n();
  return (
    <div className="count-filters" role="group" aria-label={t('upgrade.result')}>
      {upgradeOutcomes.map((g) => {
        const n = groups[g] ?? 0;
        const inside = (
          <>
            <span className="count-filter__n">{n}</span>
            {t(`upgrade.outcome.${g}`)}
          </>
        );
        const className = `count-filter${onGroup ? '' : ' count-filter--still'} count-filter--${outcomeCount[g]}${n === 0 ? ' is-zero' : ''}`;
        return onGroup ? (
          <button key={g} type="button" className={className} aria-pressed={group === g} onClick={() => onGroup(group === g ? '' : g)}>
            {inside}
          </button>
        ) : (
          <span key={g} className={className}>
            {inside}
          </span>
        );
      })}
    </div>
  );
}

export function Obstacles({ id, title, lead, items }: { id: string; title: string; lead: string; items: UpgradeObstacle[] }) {
  const { t, tn } = useI18n();
  if (items.length === 0) return null;
  return (
    <div>
      <h3 id={id}>{title}</h3>
      <p className="hint">{lead}</p>
      <ul className="upgrade-obstacles" aria-labelledby={id}>
        {items.map((o, n) => (
          <li key={n}>
            <strong>{tn('readiness.installations', o.installations)}</strong> {obstacleText(o, t)}
            {o.gap !== 'none' && o.kind !== 'start' && o.kind !== 'description' && (
              <span className="observation__sub">{t(`fact.gap.${o.gap}` as MessageKey)}</span>
            )}
          </li>
        ))}
      </ul>
    </div>
  );
}

function Readiness({
  tenant,
  productId,
  target,
  allowUnsupported,
  group,
  onGroup,
  readiness: r,
  client,
}: {
  tenant: Membership;
  productId: string;
  target: string;
  allowUnsupported: boolean;
  group: UpgradeOutcome | '';
  onGroup: (group: UpgradeOutcome | '') => void;
  readiness: UpgradeReadiness;
  client: UpgradeReadinessClient;
}) {
  const { t, tn, locale } = useI18n();
  const [exportFailed, setExportFailed] = useState(false);
  const declared = Object.values(r.declaredBasis).reduce((a, b) => a + b, 0);
  const save = (content: 'installations' | 'actions') => {
    setExportFailed(false);
    client
      .downloadUpgradeReadiness(tenant.tenantId, productId, { targetReleaseId: target, allowUnsupported, group, content, lang: locale })
      .catch(() => setExportFailed(true));
  };
  return (
    <>
      <section className="panel" aria-labelledby="readiness-result">
        <div>
          <h2 id="readiness-result">
            {t('readiness.result').replace('{version}', r.answer.target.versionLabel)}
            <span className="count">{r.total}</span>
          </h2>
          <UpgradeStatement />
        </div>
        {r.answer.targetSupportEnded && <p className="notice">{t('upgrade.targetEnded')}</p>}
        {r.answer.policyRevision === null && (
          <p className="notice">
            {t('upgrade.noPolicy')} <Link href={`/products/${productId}?tab=upgrades`}>{t('upgrade.openPolicy')}</Link>
          </p>
        )}
        {r.truncated && <p className="notice">{t('readiness.truncated')}</p>}
        {r.total === 0 ? (
          <p className="hint">{t('issues.noInstallations')}</p>
        ) : (
          <>
            <UpgradeGroups groups={r.groups} group={group} onGroup={onGroup} />
            {declared > 0 && <p className="hint">{tn('readiness.declared', declared)}</p>}
          </>
        )}
        <Obstacles id="readiness-obstacles" title={t('readiness.obstacles')} lead={t('readiness.obstaclesLead')} items={r.obstacles} />
        <Obstacles id="readiness-gaps" title={t('readiness.gaps')} lead={t('readiness.gapsLead')} items={r.gaps} />
      </section>

      {r.total > 0 && (
        <section className="panel" aria-labelledby="readiness-list">
          <div className="panel-head">
            <h2 id="readiness-list">
              {t('readiness.list')}
              <span className="count">{r.matching}</span>
            </h2>
            <div className="actions-row">
              <button type="button" className="button-secondary" onClick={() => save('installations')}>
                {t('readiness.exportInstallations')}
              </button>
              <button type="button" className="button-secondary" onClick={() => save('actions')}>
                {t('readiness.exportActions')}
              </button>
            </div>
          </div>
          {exportFailed && (
            <p className="notice" role="alert">
              {t('env.failed')}
            </p>
          )}
          <Rows
            key={`${target}:${group}`}
            first={r}
            target={target}
            load={(cursor) => client.getUpgradeReadiness(tenant.tenantId, productId, { targetReleaseId: target, allowUnsupported, group }, cursor)}
          />
          <TechnicalDetails
            items={[
              { label: t('details.policy'), value: r.answer.policyRevision ?? '—' },
              { label: t('details.algorithm'), value: <span className="mono">{r.answer.algorithm}</span> },
            ]}
          />
        </section>
      )}
    </>
  );
}

const way = (i: InstallationUpgrade) =>
  i.paths
    .filter((p) => p.steps.length > 0)
    .map((p) => [p.from.versionLabel, ...p.steps.map((s) => s.to.versionLabel)].join(' → '))
    .concat(i.paths.filter((p) => p.steps.length === 0).map((p) => p.from.versionLabel));

function Rows({ first, target, load }: { first: UpgradeReadiness; target: string; load: (cursor: string) => Promise<UpgradeReadiness> }) {
  const { t } = useI18n();
  const [rows, setRows] = useState(first.items);
  const [next, setNext] = useState(first.nextCursor);
  const [busy, setBusy] = useState(false);
  if (rows.length === 0) return <p className="hint">{t('readiness.noneInGroup')}</p>;
  const more = (cursor: string) => {
    setBusy(true);
    load(cursor)
      .then(
        (p) => {
          setRows((r) => [...r, ...p.items]);
          setNext(p.nextCursor);
        },
        () => undefined,
      )
      .finally(() => setBusy(false));
  };
  return (
    <>
      <div className="table-wrap">
        <table className="table table--stack">
          <thead>
            <tr>
              <th scope="col">{t('base.installation')}</th>
              <th scope="col">{t('base.customer')}</th>
              <th scope="col">{t('upgrade.result')}</th>
              <th scope="col">{t('readiness.way')}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((i) => (
              <tr key={i.installationId}>
                <th scope="row">
                  <Link href={`/installations/${i.installationId}?tab=updates&target=${target}`} className="mono">
                    {i.installationExternalId}
                  </Link>
                  <span className="observation__sub">{t(`environment.${i.environment}` as MessageKey)}</span>
                </th>
                <td data-label={t('base.customer')}>
                  <Link href={`/customers/${i.customerId}?tab=plans`}>{i.customerName}</Link>
                </td>
                <td data-label={t('upgrade.result')}>
                  <OutcomeTag outcome={i.outcome} basis={i.basis} />
                </td>
                <td data-label={t('readiness.way')}>
                  {i.outcome === 'no_confirmed_path' && <span className="hint">{t(i.noPath === 'forbidden' ? 'upgrade.noPath.forbidden' : 'upgrade.noPath.not_described')}</span>}
                  {i.startUnknown && (
                    <span className="hint">
                      {t(i.serverList === 'confirmed' || i.unconfirmedNodes.length > 0 ? 'upgrade.startUnknown' : `upgrade.servers.${i.serverList}`)}
                    </span>
                  )}
                  {way(i).map((w) => (
                    <span key={w} className="mono upgrade-chain">
                      {w}
                    </span>
                  ))}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {next && (
        <div className="show-more">
          <button type="button" className="button-secondary" disabled={busy} onClick={() => more(next)}>
            {t('dash.more')}
          </button>
          <span className="hint" role="status">
            {t('list.shown').replace('{shown}', String(rows.length)).replace('{all}', String(first.matching))}
          </span>
        </div>
      )}
    </>
  );
}
