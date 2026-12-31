// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useState, type FormEvent } from 'react';
import type { EnvironmentComponent } from '../api/environment';
import { everyPage, largestPage } from '../api/everyPage';
import type { Membership } from '../api/identity';
import type * as productsApi from '../api/products';
import type { UpgradePolicyNeed, UpgradeProductNeed, UpgradeRequirements } from '../api/upgrades';
import { useI18n } from '../i18n/I18nProvider';
import { Link } from '../router';
import { emptyRange, RangeFields, rangeDraft, rangeInput, type RangeDraft } from './ComponentRanges';
import { useLoaded } from './useLoaded';

export type RequirementsClient = Pick<typeof productsApi, 'listProducts' | 'listReleases'>;

interface NeedDraft {
  row: number;
  role: string;
  anyOf: RangeDraft[];
}

const maxNeeds = 30;
const maxAlternatives = 10;
const maxProducts = 10;

const needDrafts = (needs: UpgradePolicyNeed[], from = 0): NeedDraft[] =>
  needs.map((n, k) => ({
    row: from + k,
    role: n.role ?? '',
    anyOf: n.anyOf.map((a) => rangeDraft({ componentId: '', key: a.componentKey, name: a.componentName, from: a.from, below: a.below, versions: a.versions })),
  }));

/** What one release needs. The list counts as whole only when a person says so; an empty list alone means that nobody knows (docs/115 §5). */
export function RequirementsForm({
  tenant,
  productId,
  releaseId,
  requirements,
  others,
  components,
  client,
  onSave,
  onCancel,
}: {
  tenant: Membership;
  productId: string;
  releaseId: string;
  requirements?: UpgradeRequirements;
  /** Requirements of other releases, to start from. */
  others: { requirements: UpgradeRequirements; version: string }[];
  components: EnvironmentComponent[];
  client: RequirementsClient;
  onSave: (requirements: UpgradeRequirements) => void;
  onCancel: () => void;
}) {
  const { t } = useI18n();
  const [needs, setNeeds] = useState(() => needDrafts(requirements?.needs ?? []));
  const [products, setProducts] = useState<UpgradeProductNeed[]>(requirements?.products ?? []);
  const [complete, setComplete] = useState(requirements?.complete ?? false);
  const [adding, setAdding] = useState('');
  const [all] = useLoaded(
    useCallback(
      (signal: AbortSignal) => everyPage((c) => client.listProducts(tenant.tenantId, false, c, signal, undefined, largestPage)),
      [client, tenant.tenantId],
    ),
  );
  const nextRow = needs.reduce((n, x) => Math.max(n, x.row + 1), 0);
  const change = (row: number, next: Partial<NeedDraft>) => setNeeds(needs.map((n) => (n.row === row ? { ...n, ...next } : n)));
  const names = new Map(components.map((c) => [c.key, c.name]));
  const choices = all.kind === 'ready' ? all.value.filter((p) => p.id !== productId && !products.some((x) => x.productId === p.id)) : [];
  const nothing = needs.length === 0 && products.length === 0;

  const submit = (e: FormEvent) => {
    e.preventDefault();
    onSave({
      releaseId,
      complete,
      needs: needs.map((n) => ({
        role: n.role.trim() || null,
        anyOf: n.anyOf.map((d) => {
          const r = rangeInput(d);
          return {
            componentKey: d.componentKey,
            componentName: names.get(d.componentKey) ?? d.componentKey,
            from: r.from ?? null,
            below: r.below ?? null,
            versions: r.versions ?? null,
          };
        }),
      })),
      products,
      hiddenProducts: requirements?.hiddenProducts ?? 0,
    });
  };

  return (
    <form className="form" onSubmit={submit}>
      {nothing && others.length > 0 && (
        <label className="field field--narrow">
          <span>{t('upgradePolicy.copyFrom')}</span>
          <select
            value=""
            onChange={(e) => {
              const from = others.find((o) => o.requirements.releaseId === e.target.value)?.requirements;
              if (!from) return;
              setNeeds(needDrafts(from.needs, nextRow));
              setProducts(from.products);
            }}
          >
            <option value="">{t('upgradePolicy.chooseRelease')}</option>
            {others.map((o) => (
              <option key={o.requirements.releaseId} value={o.requirements.releaseId}>
                {o.version}
              </option>
            ))}
          </select>
        </label>
      )}
      {components.length === 0 && (
        <p className="hint">
          {t('env.noDictionary')} <Link href="/settings/environment">{t('env.openSettings')}</Link>
        </p>
      )}
      {needs.map((n, k) => (
        <fieldset key={n.row} className="roles">
          <legend>{t('upgradePolicy.need').replace('{n}', String(k + 1))}</legend>
          {n.anyOf.map((d, a) => (
            <div key={a}>
              {a > 0 && <p className="hint">{t('upgradePolicy.orElse')}</p>}
              <div className="form-inline">
                <RangeFields components={components} draft={d} onChange={(next) => change(n.row, { anyOf: n.anyOf.map((x, m) => (m === a ? next : x)) })} />
                {n.anyOf.length > 1 && (
                  <button type="button" className="button-quiet" onClick={() => change(n.row, { anyOf: n.anyOf.filter((_, m) => m !== a) })}>
                    {t('upgradePolicy.removeAlternative')}
                  </button>
                )}
              </div>
            </div>
          ))}
          <label className="field field--narrow">
            <span>{t('upgradePolicy.role')}</span>
            <input value={n.role} onChange={(e) => change(n.row, { role: e.target.value })} maxLength={64} />
            <span className="hint">{t('upgradePolicy.roleHint')}</span>
          </label>
          <div className="actions-row">
            {n.anyOf.length < maxAlternatives && (
              <button type="button" className="button-quiet" onClick={() => change(n.row, { anyOf: [...n.anyOf, emptyRange] })}>
                {t('upgradePolicy.addAlternative')}
              </button>
            )}
            <button type="button" className="button-quiet" onClick={() => setNeeds(needs.filter((x) => x.row !== n.row))}>
              {t('upgradePolicy.removeNeed')}
            </button>
          </div>
        </fieldset>
      ))}
      {components.length > 0 && needs.length < maxNeeds && (
        <div>
          <button type="button" className="button-secondary" onClick={() => setNeeds([...needs, { row: nextRow, role: '', anyOf: [emptyRange] }])}>
            {t('upgradePolicy.addNeed')}
          </button>
        </div>
      )}
      {products.map((p) => (
        <ProductNeed
          key={p.productId}
          tenant={tenant}
          need={p}
          client={client}
          onChange={(releaseIds) => setProducts(products.map((x) => (x.productId === p.productId ? { ...x, releaseIds } : x)))}
          onRemove={() => setProducts(products.filter((x) => x.productId !== p.productId))}
        />
      ))}
      {choices.length > 0 && products.length < maxProducts && (
        <label className="field field--narrow">
          <span>{t('upgradePolicy.addProduct')}</span>
          <select
            value={adding}
            onChange={(e) => {
              const p = choices.find((x) => x.id === e.target.value);
              if (p) setProducts([...products, { productId: p.id, productName: p.name, releaseIds: [] }]);
              setAdding('');
            }}
          >
            <option value="">{t('upgradePolicy.chooseProduct')}</option>
            {choices.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </select>
        </label>
      )}
      <label className="check">
        <input type="checkbox" checked={complete} onChange={(e) => setComplete(e.target.checked)} />
        <span>{t(nothing ? 'upgradePolicy.completeEmpty' : 'upgradePolicy.completeCheck')}</span>
      </label>
      <p className="hint">{t('upgradePolicy.completeHint')}</p>
      <div className="actions-row">
        <button type="submit" disabled={products.some((p) => p.releaseIds.length === 0)}>
          {t('upgradePolicy.apply')}
        </button>
        <button type="button" className="button-secondary" onClick={onCancel}>
          {t('monitoring.cancel')}
        </button>
      </div>
    </form>
  );
}

function ProductNeed({
  tenant,
  need,
  client,
  onChange,
  onRemove,
}: {
  tenant: Membership;
  need: UpgradeProductNeed;
  client: RequirementsClient;
  onChange: (releaseIds: string[]) => void;
  onRemove: () => void;
}) {
  const { t } = useI18n();
  const [releases] = useLoaded(
    useCallback(
      (signal: AbortSignal) => everyPage((c) => client.listReleases(tenant.tenantId, need.productId, c, signal)),
      [client, tenant.tenantId, need.productId],
    ),
  );
  return (
    <fieldset className="roles">
      <legend>{t('upgradePolicy.productReleases').replace('{product}', need.productName)}</legend>
      {releases.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
      {releases.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {releases.kind === 'ready' && releases.value.length === 0 && <p className="hint">{t('product.noReleases')}</p>}
      {releases.kind === 'ready' &&
        releases.value.map((r) => (
          <label key={r.id} className="check">
            <input
              type="checkbox"
              checked={need.releaseIds.includes(r.id)}
              onChange={(e) => onChange(e.target.checked ? [...need.releaseIds, r.id] : need.releaseIds.filter((x) => x !== r.id))}
            />
            <span className="mono">{r.versionLabel}</span>
          </label>
        ))}
      <div>
        <button type="button" className="button-quiet" onClick={onRemove}>
          {t('upgradePolicy.removeNeed')}
        </button>
      </div>
    </fieldset>
  );
}
