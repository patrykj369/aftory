// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useMemo, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import * as environmentApi from '../api/environment';
import type { EnvironmentComponent } from '../api/environment';
import { everyPage } from '../api/everyPage';
import type { Membership } from '../api/identity';
import * as lifecycleApi from '../api/lifecycle';
import * as productsApi from '../api/products';
import type { Release } from '../api/products';
import * as upgradesApi from '../api/upgrades';
import { upgradeOutcomes, type UpgradePolicyInput, type UpgradeRequirements, type UpgradeSimulation, type UpgradeTransition } from '../api/upgrades';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { canEditRegistry } from '../pages/Products';
import { AddForm } from './AddForm';
import { rangeText } from './ComponentRanges';
import { FilterSelect, ListTools } from './ListTools';
import { Pick as PickOne } from './PickField';
import { releaseNames, releaseOptions } from './releaseNames';
import { canApprovePolicy } from './ReleaseLifecycle';
import { useShown } from './ShowMore';
import { TargetRelease } from './TargetRelease';
import { RequirementsForm, type RequirementsClient } from './UpgradeRequirementsForm';
import { OutcomeTag, UpgradeStatement } from './UpgradeParts';
import { problemText, useLoaded } from './useLoaded';

export type UpgradePolicyClient = Pick<typeof upgradesApi, 'getUpgradePolicy' | 'reviseUpgradePolicy' | 'simulateUpgradePolicy'> &
  Pick<typeof environmentApi, 'getEnvironmentComponents'> &
  Pick<typeof lifecycleApi, 'getLifecyclePolicy'> &
  RequirementsClient;

const defaultClient: UpgradePolicyClient = {
  getUpgradePolicy: upgradesApi.getUpgradePolicy,
  reviseUpgradePolicy: upgradesApi.reviseUpgradePolicy,
  simulateUpgradePolicy: upgradesApi.simulateUpgradePolicy,
  getEnvironmentComponents: environmentApi.getEnvironmentComponents,
  getLifecyclePolicy: lifecycleApi.getLifecyclePolicy,
  listProducts: productsApi.listProducts,
  listReleases: productsApi.listReleases,
};

/** The policy while somebody changes it. Nothing is saved until the whole of it is. */
interface Work {
  releases: UpgradeRequirements[];
  transitions: UpgradeTransition[];
}

const policyInput = (w: Work, note: string): UpgradePolicyInput => ({
  releases: w.releases.map((r) => ({
    releaseId: r.releaseId,
    complete: r.complete,
    needs: r.needs.map((n) => ({
      role: n.role,
      anyOf: n.anyOf.map(({ componentKey, from, below, versions }) => ({ componentKey, from, below, versions })),
    })),
    products: r.products.map(({ productId, releaseIds }) => ({ productId, releaseIds })),
  })),
  transitions: w.transitions,
  note: note.trim() || null,
});

const shippedAt = (r: Release) => r.publishedAt ?? r.registeredAt;
const pairKey = (t: Pick<UpgradeTransition, 'fromReleaseId' | 'toReleaseId'>) => `${t.fromReleaseId}:${t.toReleaseId}`;

/** What releases need and which ways between them the producer allowed (FR-114, FR-115, docs/115 §5). */
export function UpgradePolicyPanel({ tenant, productId, client = defaultClient }: { tenant: Membership; productId: string; client?: UpgradePolicyClient }) {
  const { t, formatDateTime } = useI18n();
  const [loaded, reload] = useLoaded(
    useCallback(
      async (signal: AbortSignal) => {
        const [view, releases, dictionary, lifecycle] = await Promise.all([
          client.getUpgradePolicy(tenant.tenantId, productId, undefined, signal),
          everyPage((c) => client.listReleases(tenant.tenantId, productId, c, signal)),
          client.getEnvironmentComponents(tenant.tenantId, signal),
          client.getLifecyclePolicy(tenant.tenantId, productId, signal),
        ]);
        return {
          view,
          releases: [...releases].sort((a, b) => shippedAt(b).localeCompare(shippedAt(a))),
          components: dictionary.components,
          channels: (lifecycle.inEffect?.channels ?? []).map((c) => ({ name: c.name, releaseIds: c.releases.map((r) => r.releaseId) })),
        };
      },
      [client, tenant.tenantId, productId],
    ),
  );
  const [work, setWork] = useState<Work | null>(null);
  const [message, setMessage] = useState<{ role: 'alert' | 'status'; text: string } | null>(null);
  const [busy, setBusy] = useState(false);

  if (loaded.kind === 'loading') return <p className="hint">{t('products.loading')}</p>;
  if (loaded.kind === 'failed')
    return (
      <p className="notice" role="alert">
        {t('product.failed')}
      </p>
    );
  const { view, releases, components, channels } = loaded.value;
  const { policy } = view;
  const current: Work = work ?? { releases: policy.releases, transitions: policy.transitions };
  const editable = canEditRegistry(tenant);
  const change = (next: Partial<Work>) => {
    setMessage(null);
    setWork({ ...current, ...next });
  };
  /** The server names the place of a mistake by its position; here it gets the name of the release. */
  const why = (err: unknown) => {
    if (!(err instanceof ApiError && err.errors)) return problemText(err, t('env.failed'));
    const names = releaseNames(releases);
    return Object.entries(err.errors)
      .map(([at, texts]) => {
        const place = /^releases\[(\d+)\]/.exec(at)?.[1];
        const name = place && names.get(current.releases[Number(place)]?.releaseId ?? '');
        return (name ? `${name}: ` : '') + texts.join(' ');
      })
      .join(' ');
  };
  const save = (note: string) => {
    setBusy(true);
    client
      .reviseUpgradePolicy(tenant.tenantId, productId, policy.revision, policyInput(current, note))
      .then(
        (saved) => {
          setWork(null);
          setMessage({ role: 'status', text: t('upgradePolicy.saved').replace('{revision}', String(saved.revision)) });
          reload();
        },
        (err: unknown) => {
          const stale = err instanceof ApiError && err.status === 412;
          if (stale) {
            setWork(null);
            reload();
          }
          setMessage({ role: 'alert', text: stale ? t('env.changedMeanwhile') : why(err) });
        },
      )
      .finally(() => setBusy(false));
  };

  return (
    <>
      {message && (
        <p className="notice" role={message.role}>
          {message.text}
        </p>
      )}
      {releases.length === 0 ? (
        <section className="panel" aria-labelledby="policy-requirements">
          <h2 id="policy-requirements">{t('upgradePolicy.requirements')}</h2>
          <p className="hint">{t('product.noReleases')}</p>
        </section>
      ) : (
        <>
          <Requirements
            tenant={tenant}
            productId={productId}
            releases={releases}
            components={components}
            rows={current.releases}
            editable={editable}
            client={client}
            onChange={(rows) => change({ releases: rows })}
          />
          <Transitions
            releases={releases}
            channels={channels}
            rows={current.transitions}
            editable={editable}
            onChange={(rows) => change({ transitions: rows })}
          />
          {work && (
            <Pending
              tenant={tenant}
              productId={productId}
              releases={releases}
              work={work}
              mayApprove={canApprovePolicy(tenant)}
              busy={busy}
              client={client}
              onSave={save}
              onDiscard={() => {
                setWork(null);
                setMessage(null);
              }}
            />
          )}
        </>
      )}
      <section className="panel" aria-labelledby="policy-history">
        <h2 id="policy-history">{t('upgradePolicy.history')}</h2>
        {view.revisions.length === 0 ? (
          <p className="hint">{t('upgradePolicy.none')}</p>
        ) : (
          <ol className="history">
            {view.revisions.map((r) => (
              <li key={r.revision} className="history__item">
                <div className="history__head">
                  <strong>{t('support.revisionShort').replace('{revision}', String(r.revision))}</strong>
                  <time dateTime={r.createdAt}>{formatDateTime(new Date(r.createdAt))}</time>
                  {r.approvedByName && <span className="hint">{r.approvedByName}</span>}
                </div>
                {r.note && <p>{r.note}</p>}
              </li>
            ))}
          </ol>
        )}
      </section>
    </>
  );
}

function Requirements({
  tenant,
  productId,
  releases,
  components,
  rows,
  editable,
  client,
  onChange,
}: {
  tenant: Membership;
  productId: string;
  releases: Release[];
  components: EnvironmentComponent[];
  rows: UpgradeRequirements[];
  editable: boolean;
  client: UpgradePolicyClient;
  onChange: (rows: UpgradeRequirements[]) => void;
}) {
  const { t, tn } = useI18n();
  const [editing, setEditing] = useState<string | null>(null);
  const { shown, more } = useShown(releases, productId);
  const of = new Map(rows.map((r) => [r.releaseId, r]));
  const names = releaseNames(releases);
  return (
    <section className="panel" aria-labelledby="policy-requirements">
      <div>
        <h2 id="policy-requirements">{t('upgradePolicy.requirements')}</h2>
        <p className="hint">{t('upgradePolicy.requirementsLead')}</p>
      </div>
      <div className="table-wrap">
        <table className="table table--stack">
          <thead>
            <tr>
              <th scope="col">{t('release.id')}</th>
              <th scope="col">{t('upgradePolicy.needs')}</th>
              <th scope="col">{t('upgradePolicy.state')}</th>
              {editable && <th scope="col">{t('base.actions')}</th>}
            </tr>
          </thead>
          <tbody>
            {shown.map((release) => {
              const r = of.get(release.id);
              if (editing === release.id)
                return (
                  <tr key={release.id}>
                    <td colSpan={4}>
                      <h3>{t('upgradePolicy.editOf').replace('{version}', names.get(release.id) ?? '')}</h3>
                      <RequirementsForm
                        tenant={tenant}
                        productId={productId}
                        releaseId={release.id}
                        requirements={r}
                        others={rows
                          .filter((x) => x.releaseId !== release.id && x.needs.length + x.products.length > 0)
                          .map((x) => ({ requirements: x, version: names.get(x.releaseId) ?? '' }))}
                        components={components}
                        client={client}
                        onSave={(next) => {
                          onChange([...rows.filter((x) => x.releaseId !== release.id), next]);
                          setEditing(null);
                        }}
                        onCancel={() => setEditing(null)}
                      />
                    </td>
                  </tr>
                );
              const nothing = !r || r.needs.length + r.products.length + r.hiddenProducts === 0;
              return (
                <tr key={release.id}>
                  <th scope="row">
                    <span className="mono">{names.get(release.id)}</span>
                  </th>
                  <td data-label={t('upgradePolicy.needs')}>
                    {nothing ? (
                      <span className="hint">{t(r?.complete ? 'upgradePolicy.noNeeds' : 'upgradePolicy.notDescribed')}</span>
                    ) : (
                      <ul className="upgrade-needs">
                        {r.needs.map((n, k) => (
                          <li key={k}>
                            {n.anyOf
                              .map((a) => rangeText({ name: a.componentName, from: a.from, below: a.below, versions: a.versions }, t))
                              .join(t('upgrade.or'))}
                            {n.role && <span className="observation__sub">{t('upgrade.onRole').replace('{role}', n.role)}</span>}
                          </li>
                        ))}
                        {r.products.map((p) => (
                          <li key={p.productId}>{tn('upgradePolicy.productNeed', p.releaseIds.length).replace('{product}', p.productName)}</li>
                        ))}
                        {r.hiddenProducts > 0 && <li className="hint">{tn('upgradePolicy.hidden', r.hiddenProducts)}</li>}
                      </ul>
                    )}
                  </td>
                  <td data-label={t('upgradePolicy.state')}>
                    {r?.complete ? (
                      <span className="tag tag--flush tag--verified">{t('upgradePolicy.complete')}</span>
                    ) : (
                      <span className="tag tag--flush tag--unknown">{t('upgradePolicy.incomplete')}</span>
                    )}
                  </td>
                  {editable && (
                    <td data-label={t('base.actions')}>
                      <button
                        type="button"
                        className="button-quiet"
                        aria-label={t('upgradePolicy.editOf').replace('{version}', names.get(release.id) ?? '')}
                        onClick={() => setEditing(release.id)}
                      >
                        {t('env.edit')}
                      </button>
                    </td>
                  )}
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
      {more}
    </section>
  );
}

interface Channel {
  name: string;
  releaseIds: string[];
}

function Transitions({
  releases,
  channels,
  rows,
  editable,
  onChange,
}: {
  releases: Release[];
  channels: Channel[];
  rows: UpgradeTransition[];
  editable: boolean;
  onChange: (rows: UpgradeTransition[]) => void;
}) {
  const { t } = useI18n();
  const [about, setAbout] = useState('');
  const order = useMemo(() => new Map(releases.map((r, n) => [r.id, n])), [releases]);
  const name = releaseNames(releases);
  const at = (id: string) => order.get(id) ?? releases.length;
  const sorted = [...rows]
    .filter((x) => !about || x.fromReleaseId === about || x.toReleaseId === about)
    .sort((a, b) => at(a.toReleaseId) - at(b.toReleaseId) || at(a.fromReleaseId) - at(b.fromReleaseId));
  const { shown, more } = useShown(sorted, about);
  const [editing, setEditing] = useState<string | null>(null);
  /** New pairs take the place of the ones they repeat. */
  const put = (pairs: UpgradeTransition[]) => {
    const keys = new Set(pairs.map(pairKey));
    onChange([...rows.filter((x) => !keys.has(pairKey(x))), ...pairs]);
  };
  const versions = (x: UpgradeTransition) =>
    t('upgrade.fromTo')
      .replace('{from}', name.get(x.fromReleaseId) ?? '—')
      .replace('{to}', name.get(x.toReleaseId) ?? '—');
  return (
    <section className="panel" aria-labelledby="policy-transitions">
      <div>
        <h2 id="policy-transitions">
          {t('upgradePolicy.transitions')}
          {rows.length > 0 && <span className="count">{rows.length}</span>}
        </h2>
        <p className="hint">{t('upgradePolicy.transitionsLead')}</p>
      </div>
      {rows.length > 5 && (
        <ListTools>
          <FilterSelect
            label={t('upgradePolicy.aboutRelease')}
            all={t('upgradePolicy.allReleases')}
            value={about}
            options={releaseOptions(releases)}
            onChange={setAbout}
          />
        </ListTools>
      )}
      {rows.length === 0 && <p className="hint">{t('upgradePolicy.noTransitions')}</p>}
      {sorted.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('upgradePolicy.transition')}</th>
                <th scope="col">{t('upgradePolicy.rule')}</th>
                <th scope="col">{t('upgradePolicy.schema')}</th>
                <th scope="col">{t('upgradePolicy.reversible')}</th>
                {editable && <th scope="col">{t('base.actions')}</th>}
              </tr>
            </thead>
            <tbody>
              {shown.map((x) =>
                editing === pairKey(x) ? (
                  <tr key={pairKey(x)}>
                    <td colSpan={5}>
                      <TransitionForm
                        releases={releases}
                        transition={x}
                        onSave={(next) => {
                          onChange([...rows.filter((y) => pairKey(y) !== pairKey(x) && pairKey(y) !== pairKey(next)), next]);
                          setEditing(null);
                        }}
                        onCancel={() => setEditing(null)}
                      />
                    </td>
                  </tr>
                ) : (
                  <tr key={pairKey(x)}>
                    <th scope="row">
                      <span className="mono">{versions(x)}</span>
                      {x.note && <span className="observation__sub">{x.note}</span>}
                    </th>
                    <td data-label={t('upgradePolicy.rule')}>
                      <span className={`tag tag--flush ${x.rule === 'allowed' ? 'tag--verified' : 'tag--review'}`}>{t(`upgradePolicy.rule.${x.rule}`)}</span>
                    </td>
                    <td data-label={t('upgradePolicy.schema')}>{x.rule === 'allowed' ? t(`upgradePolicy.schema.${x.schemaMigration}`) : '—'}</td>
                    <td data-label={t('upgradePolicy.reversible')}>{x.rule === 'allowed' ? t(`upgradePolicy.reversible.${x.reversible}`) : '—'}</td>
                    {editable && (
                      <td data-label={t('base.actions')}>
                        <div className="actions-row">
                          <button
                            type="button"
                            className="button-quiet"
                            aria-label={t('upgradePolicy.editTransition').replace('{pair}', versions(x))}
                            onClick={() => setEditing(pairKey(x))}
                          >
                            {t('env.edit')}
                          </button>
                          <button
                            type="button"
                            className="button-quiet"
                            aria-label={t('upgradePolicy.removeTransition').replace('{pair}', versions(x))}
                            onClick={() => onChange(rows.filter((y) => y !== x))}
                          >
                            {t('env.remove')}
                          </button>
                        </div>
                      </td>
                    )}
                  </tr>
                ),
              )}
            </tbody>
          </table>
        </div>
      )}
      {more}
      {editable && releases.length > 1 && (
        <>
          <AddForm label={t('upgradePolicy.addTransition')}>
            <TransitionForm releases={releases} onSave={(x) => put([x])} />
          </AddForm>
          {channels.some((c) => c.releaseIds.length > 0) && (
            <AddForm label={t('upgradePolicy.allowChannel')}>
              <AllowChannel releases={releases} channels={channels} rows={rows} versions={versions} onAdd={put} />
            </AddForm>
          )}
          {releases.length > 2 && (
            <AddForm label={t('upgradePolicy.requireStop')}>
              <RequireStop releases={releases} rows={rows} versions={versions} onAdd={put} />
            </AddForm>
          )}
        </>
      )}
    </section>
  );
}

const schemas: UpgradeTransition['schemaMigration'][] = ['unknown', 'none', 'automatic', 'manual'];
const reversibles: UpgradeTransition['reversible'][] = ['unknown', 'yes', 'no'];

function Change({
  schemaMigration,
  reversible,
  onChange,
}: Pick<UpgradeTransition, 'schemaMigration' | 'reversible'> & {
  onChange: (change: Partial<Pick<UpgradeTransition, 'schemaMigration' | 'reversible'>>) => void;
}) {
  const { t } = useI18n();
  return (
    <>
      <label className="field">
        <span>{t('upgradePolicy.schema')}</span>
        <select value={schemaMigration} onChange={(e) => onChange({ schemaMigration: e.target.value as UpgradeTransition['schemaMigration'] })}>
          {schemas.map((s) => (
            <option key={s} value={s}>
              {t(`upgradePolicy.schema.${s}`)}
            </option>
          ))}
        </select>
      </label>
      <label className="field">
        <span>{t('upgradePolicy.reversible')}</span>
        <select value={reversible} onChange={(e) => onChange({ reversible: e.target.value as UpgradeTransition['reversible'] })}>
          {reversibles.map((s) => (
            <option key={s} value={s}>
              {t(`upgradePolicy.reversible.${s}`)}
            </option>
          ))}
        </select>
      </label>
    </>
  );
}

const blank: UpgradeTransition = { fromReleaseId: '', toReleaseId: '', rule: 'allowed', schemaMigration: 'unknown', reversible: 'unknown', note: null };

function TransitionForm({
  releases,
  transition,
  onSave,
  onCancel,
}: {
  releases: Release[];
  transition?: UpgradeTransition;
  onSave: (transition: UpgradeTransition) => void;
  onCancel?: () => void;
}) {
  const { t } = useI18n();
  const [x, setX] = useState(transition ?? blank);
  const options = (without: string) => releaseOptions(releases).filter((r) => r.value !== without);
  const submit = (e: FormEvent) => {
    e.preventDefault();
    if (!x.fromReleaseId || !x.toReleaseId) return;
    onSave({ ...x, note: x.note?.trim() || null, ...(x.rule === 'forbidden' ? { schemaMigration: 'unknown', reversible: 'unknown' } : {}) });
    if (!transition) setX({ ...blank, toReleaseId: x.toReleaseId });
  };
  return (
    <form className="form" onSubmit={submit}>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('upgradePolicy.from')}</span>
          <PickOne
            value={x.fromReleaseId}
            required
            all={t('upgradePolicy.chooseRelease')}
            options={options(x.toReleaseId)}
            onChange={(v) => setX({ ...x, fromReleaseId: v })}
          />
        </label>
        <label className="field">
          <span>{t('upgradePolicy.to')}</span>
          <PickOne
            value={x.toReleaseId}
            required
            all={t('upgradePolicy.chooseRelease')}
            options={options(x.fromReleaseId)}
            onChange={(v) => setX({ ...x, toReleaseId: v })}
          />
        </label>
      </div>
      <div className="field">
        <span>{t('upgradePolicy.rule')}</span>
        <div className="segmented" role="group" aria-label={t('upgradePolicy.rule')}>
          {(['allowed', 'forbidden'] as const).map((r) => (
            <button key={r} type="button" className="segmented__option" aria-pressed={x.rule === r} onClick={() => setX({ ...x, rule: r })}>
              {t(`upgradePolicy.rule.${r}`)}
            </button>
          ))}
        </div>
      </div>
      {x.rule === 'allowed' && (
        <div className="form-row form-row--even">
          <Change schemaMigration={x.schemaMigration} reversible={x.reversible} onChange={(c) => setX({ ...x, ...c })} />
        </div>
      )}
      <label className="field">
        <span>{t('upgradePolicy.note')}</span>
        <textarea rows={2} maxLength={2000} value={x.note ?? ''} onChange={(e) => setX({ ...x, note: e.target.value })} />
        <span className="hint">{t('upgradePolicy.noteHint')}</span>
      </label>
      <div className="actions-row">
        <button type="submit" className="button-primary">
          {t(transition ? 'upgradePolicy.apply' : 'upgradePolicy.addTransition')}
        </button>
        {onCancel && (
          <button type="button" className="button-secondary" onClick={onCancel}>
            {t('monitoring.cancel')}
          </button>
        )}
      </div>
    </form>
  );
}

/** What a shortcut is about to write, pair by pair: nothing is added that nobody has seen. */
function Pairs({ pairs, versions, left, onAdd }: { pairs: UpgradeTransition[]; versions: (x: UpgradeTransition) => string; left?: string; onAdd: () => void }) {
  const { t, tn } = useI18n();
  const { shown, more } = useShown(pairs, pairs.map(pairKey).join());
  return (
    <>
      {pairs.length === 0 && <p className="hint">{t('upgradePolicy.noPairs')}</p>}
      {pairs.length > 0 && (
        <div>
          <p>{tn(pairs[0]?.rule === 'allowed' ? 'upgradePolicy.pairsAllowed' : 'upgradePolicy.pairsForbidden', pairs.length)}</p>
          <ul className="upgrade-pairs mono">
            {shown.map((x) => (
              <li key={pairKey(x)}>{versions(x)}</li>
            ))}
          </ul>
          {more}
        </div>
      )}
      {left && <p className="hint">{left}</p>}
      <div>
        <button type="button" className="button-primary" disabled={pairs.length === 0} onClick={onAdd}>
          {t('upgradePolicy.addPairs')}
        </button>
      </div>
    </>
  );
}

interface ShortcutProps {
  releases: Release[];
  rows: UpgradeTransition[];
  versions: (x: UpgradeTransition) => string;
  onAdd: (pairs: UpgradeTransition[]) => void;
}

function AllowChannel({ releases, channels, rows, versions, onAdd }: ShortcutProps & { channels: Channel[] }) {
  const { t, tn } = useI18n();
  const [channel, setChannel] = useState(channels.length === 1 ? (channels[0]?.name ?? '') : '');
  const [target, setTarget] = useState('');
  const [facts, setFacts] = useState<Pick<UpgradeTransition, 'schemaMigration' | 'reversible'>>({ schemaMigration: 'unknown', reversible: 'unknown' });
  const old = new Map(rows.map((x) => [pairKey(x), x.rule]));
  const place = releases.findIndex((r) => r.id === target);
  const inChannel = channels.find((c) => c.name === channel)?.releaseIds ?? [];
  // Newer releases come first on the list, so what stands after the target is older than it.
  const all: UpgradeTransition[] =
    place < 0
      ? []
      : releases
          .slice(place + 1)
          .filter((r) => inChannel.includes(r.id))
          .map((r) => ({ ...blank, ...facts, fromReleaseId: r.id, toReleaseId: target }));
  const forbidden = all.filter((x) => old.get(pairKey(x)) === 'forbidden').length;
  const pairs = all.filter((x) => !old.has(pairKey(x)));
  return (
    <div className="form">
      <p className="hint">{t('upgradePolicy.allowChannelLead')}</p>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('upgradePolicy.channel')}</span>
          <select value={channel} onChange={(e) => setChannel(e.target.value)}>
            <option value="">{t('upgradePolicy.chooseChannel')}</option>
            {channels.map((c) => (
              <option key={c.name} value={c.name}>
                {c.name}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('upgradePolicy.to')}</span>
          <PickOne value={target} all={t('upgradePolicy.chooseRelease')} options={releaseOptions(releases)} onChange={setTarget} />
        </label>
        <Change {...facts} onChange={(c) => setFacts({ ...facts, ...c })} />
      </div>
      {channel && target && (
        <Pairs pairs={pairs} versions={versions} left={forbidden > 0 ? tn('upgradePolicy.staysForbidden', forbidden) : undefined} onAdd={() => onAdd(pairs)} />
      )}
    </div>
  );
}

function RequireStop({ releases, rows, versions, onAdd }: ShortcutProps) {
  const { t, tn } = useI18n();
  const [stop, setStop] = useState('');
  const old = new Map(rows.map((x) => [pairKey(x), x.rule]));
  const place = releases.findIndex((r) => r.id === stop);
  const all: UpgradeTransition[] =
    place < 0
      ? []
      : releases
          .slice(0, place)
          .flatMap((to) => releases.slice(place + 1).map((from) => ({ ...blank, rule: 'forbidden' as const, fromReleaseId: from.id, toReleaseId: to.id })));
  const pairs = all.filter((x) => old.get(pairKey(x)) !== 'forbidden');
  const replaced = pairs.filter((x) => old.has(pairKey(x))).length;
  return (
    <div className="form">
      <p className="hint">{t('upgradePolicy.requireStopLead')}</p>
      <label className="field">
        <span>{t('upgradePolicy.stop')}</span>
        <PickOne value={stop} all={t('upgradePolicy.chooseRelease')} options={releaseOptions(releases).slice(1, -1)} onChange={setStop} />
      </label>
      {stop && (
        <Pairs pairs={pairs} versions={versions} left={replaced > 0 ? tn('upgradePolicy.replacesAllowed', replaced) : undefined} onAdd={() => onAdd(pairs)} />
      )}
    </div>
  );
}

/** Changes nobody has saved yet: what they would do to the customers, and the save that approves them. */
function Pending({
  tenant,
  productId,
  releases,
  work,
  mayApprove,
  busy,
  client,
  onSave,
  onDiscard,
}: {
  tenant: Membership;
  productId: string;
  releases: Release[];
  work: Work;
  mayApprove: boolean;
  busy: boolean;
  client: UpgradePolicyClient;
  onSave: (note: string) => void;
  onDiscard: () => void;
}) {
  const { t } = useI18n();
  const [note, setNote] = useState('');
  const [choice, setChoice] = useState({ target: '', allowUnsupported: false });
  const [refused, setRefused] = useState(false);
  const [simulated, setSimulated] = useState<{ of: Work; result: UpgradeSimulation } | null>(null);
  const [asking, setAsking] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const simulate = () => {
    setAsking(true);
    setError(null);
    client
      .simulateUpgradePolicy(tenant.tenantId, productId, {
        targetReleaseId: choice.target,
        allowUnsupported: choice.allowUnsupported,
        policy: policyInput(work, ''),
      })
      .then(
        (result) => setSimulated({ of: work, result }),
        (err: unknown) => {
          if (err instanceof ApiError && err.code === 'target_support_ended') setRefused(true);
          else setError(problemText(err, t('env.failed')));
        },
      )
      .finally(() => setAsking(false));
  };
  return (
    <section className="panel" aria-labelledby="policy-pending">
      <div>
        <h2 id="policy-pending">{t('upgradePolicy.pending')}</h2>
        <p className="hint">{t('upgradePolicy.pendingLead')}</p>
      </div>
      <div className="form-inline">
        <TargetRelease
          releases={releases}
          value={choice.target}
          allowUnsupported={choice.allowUnsupported}
          refused={refused}
          onChange={(c) => {
            setRefused(refused && c.target === choice.target);
            setChoice(c);
          }}
        />
        <button type="button" className="button-secondary" disabled={asking || !choice.target || (refused && !choice.allowUnsupported)} onClick={simulate}>
          {t('upgradePolicy.simulate')}
        </button>
      </div>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      {simulated && (
        <>
          {simulated.of !== work && <p className="notice">{t('upgradePolicy.simulationOld')}</p>}
          <Simulation result={simulated.result} />
        </>
      )}
      <form
        className="form"
        onSubmit={(e) => {
          e.preventDefault();
          onSave(note);
        }}
      >
        {mayApprove && (
          <label className="field">
            <span>{t('upgradePolicy.revisionNote')}</span>
            <input value={note} onChange={(e) => setNote(e.target.value)} maxLength={1000} />
          </label>
        )}
        {!mayApprove && <p className="hint">{t('upgradePolicy.onlyApprovers')}</p>}
        <div className="actions-row">
          {mayApprove && (
            <button type="submit" className="button-primary" disabled={busy}>
              {t('upgradePolicy.save')}
            </button>
          )}
          <button type="button" className="button-secondary" onClick={onDiscard}>
            {t('upgradePolicy.discard')}
          </button>
        </div>
      </form>
    </section>
  );
}

function Simulation({ result: r }: { result: UpgradeSimulation }) {
  const { t, tn } = useI18n();
  const { shown, more } = useShown(r.changed, `${r.answer.target.id}:${r.answer.evaluatedAt}`);
  return (
    <div className="form" role="status">
      <div className="table-wrap">
        <table className="table table--stack">
          <thead>
            <tr>
              <th scope="col">{t('upgrade.result')}</th>
              <th scope="col">{t('upgradePolicy.before')}</th>
              <th scope="col">{t('upgradePolicy.after')}</th>
            </tr>
          </thead>
          <tbody>
            {upgradeOutcomes.map((o) => (
              <tr key={o}>
                <th scope="row">{t(`upgrade.outcome.${o}` as MessageKey)}</th>
                <td data-label={t('upgradePolicy.before')}>{r.before[o] ?? 0}</td>
                <td data-label={t('upgradePolicy.after')}>
                  {(r.before[o] ?? 0) === (r.after[o] ?? 0) ? (r.after[o] ?? 0) : <strong>{r.after[o] ?? 0}</strong>}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {r.truncated && <p className="notice">{t('readiness.truncated')}</p>}
      <p>{r.changed.length === 0 ? t('upgradePolicy.nothingChanges') : tn('upgradePolicy.changes', r.changed.length)}</p>
      {r.changed.length > 0 && (
        <ul className="upgrade-needs">
          {shown.map((c) => (
            <li key={c.installationId}>
              <span className="mono">{c.installationExternalId}</span> <span className="hint">{c.customerName}</span>{' '}
              <OutcomeTag outcome={c.from} basis="confirmed" /> → <OutcomeTag outcome={c.to} basis="confirmed" />
            </li>
          ))}
        </ul>
      )}
      {more}
      <UpgradeStatement />
    </div>
  );
}
