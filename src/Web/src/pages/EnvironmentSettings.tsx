// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import * as environmentApi from '../api/environment';
import { componentKinds, versionComparisons, type EnvironmentComponent, type EnvironmentDictionary } from '../api/environment';
import type { Membership } from '../api/identity';
import { AddForm } from '../components/AddForm';
import { ConfirmButton } from '../components/ConfirmButton';
import { identifierFrom } from '../components/identifier';
import { problemText, useLoaded } from '../components/useLoaded';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { canDecide } from './CampaignClosure';

export type EnvironmentSettingsClient = Pick<typeof environmentApi, 'getEnvironmentComponents' | 'replaceEnvironmentComponents'>;

type Entry = Omit<EnvironmentComponent, 'id'>;

const maxKey = 64;
const maxDays = 1825;

/** The components installations are compared with and how long a fact about them counts (FR-113, docs/115 §4). Every change is saved at once. */
export function EnvironmentSettings({ tenant, client = environmentApi }: { tenant: Membership; client?: EnvironmentSettingsClient }) {
  const { t } = useI18n();
  const editable = canDecide(tenant) && !tenant.products;
  const [loaded, reload] = useLoaded(useCallback((signal: AbortSignal) => client.getEnvironmentComponents(tenant.tenantId, signal), [client, tenant.tenantId]));
  const [message, setMessage] = useState<{ role: 'alert' | 'status'; text: string } | null>(null);
  const [editing, setEditing] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const dictionary = loaded.kind === 'ready' ? loaded.value : null;

  /** The API takes the dictionary as a whole, so each change sends all of it with the revision it was read with. */
  const save = (
    current: EnvironmentDictionary,
    { components = current.components, ...days }: { components?: Entry[]; sourceDays?: number; declaredDays?: number },
  ) => {
    setBusy(true);
    return client
      .replaceEnvironmentComponents(tenant.tenantId, current.revision, {
        components: components.map(({ key, name, kind, comparison }) => ({ key, name, kind, comparison })),
        sourceDays: current.sourceDays,
        declaredDays: current.declaredDays,
        ...days,
      })
      .then(
        () => {
          setMessage({ role: 'status', text: t('env.saved') });
          setEditing(null);
          return true;
        },
        (err: unknown) => {
          setMessage({ role: 'alert', text: err instanceof ApiError && err.status === 412 ? t('env.changedMeanwhile') : problemText(err, t('env.failed')) });
          return false;
        },
      )
      .finally(() => {
        setBusy(false);
        reload();
      });
  };

  return (
    <>
      <header className="page-header">
        <h1>{t('env.title')}</h1>
        <p className="lead">{t('env.lead')}</p>
      </header>

      {message && (
        <p className="notice" role={message.role}>
          {message.text}
        </p>
      )}
      {loaded.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
      {loaded.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}

      {dictionary && (
        <>
          <section className="panel" aria-labelledby="env-components">
            <div>
              <h2 id="env-components">
                {t('env.components')}
                {dictionary.components.length > 0 && <span className="count">{dictionary.components.length}</span>}
              </h2>
              {!editable && <p className="hint">{t('env.readOnly')}</p>}
            </div>
            {dictionary.components.length === 0 && <p className="hint">{t('env.none')}</p>}
            {dictionary.components.length > 0 && (
              <div className="table-wrap">
                <table className="table table--stack">
                  <thead>
                    <tr>
                      <th scope="col">{t('env.name')}</th>
                      <th scope="col">{t('env.kind')}</th>
                      <th scope="col">{t('env.comparison')}</th>
                      {editable && <th scope="col">{t('base.actions')}</th>}
                    </tr>
                  </thead>
                  <tbody>
                    {dictionary.components.map((c) =>
                      editing === c.key ? (
                        <tr key={c.key}>
                          <td colSpan={4}>
                            <ComponentForm
                              entry={c}
                              taken={[]}
                              busy={busy}
                              onSave={(entry) => save(dictionary, { components: dictionary.components.map((x) => (x.key === c.key ? entry : x)) })}
                              onCancel={() => setEditing(null)}
                            />
                          </td>
                        </tr>
                      ) : (
                        <tr key={c.key}>
                          <th scope="row">
                            {c.name}
                            <span className="observation__sub mono">{c.key}</span>
                          </th>
                          <td data-label={t('env.kind')}>{t(`env.kind.${c.kind}` as MessageKey)}</td>
                          <td data-label={t('env.comparison')}>{t(`env.comparison.${c.comparison}` as MessageKey)}</td>
                          {editable && (
                            <td data-label={t('base.actions')}>
                              <div className="actions-row">
                                <button
                                  type="button"
                                  className="button-quiet"
                                  aria-label={t('env.editName').replace('{name}', c.name)}
                                  disabled={busy}
                                  onClick={() => setEditing(c.key)}
                                >
                                  {t('env.edit')}
                                </button>
                                <ConfirmButton
                                  label={t('env.remove')}
                                  name={t('env.removeName').replace('{name}', c.name)}
                                  question={t('env.removeQuestion').replace('{name}', c.name)}
                                  consequence={t('env.removeConsequence')}
                                  disabled={busy}
                                  onConfirm={() => void save(dictionary, { components: dictionary.components.filter((x) => x.key !== c.key) })}
                                />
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
            {editable && (
              <AddForm label={t('env.add')} defaultOpen={dictionary.components.length === 0}>
                <ComponentForm
                  key={dictionary.revision}
                  taken={dictionary.components.map((c) => c.key)}
                  busy={busy}
                  onSave={(entry) => save(dictionary, { components: [...dictionary.components, entry] })}
                />
              </AddForm>
            )}
          </section>

          <section className="panel" aria-labelledby="env-validity">
            <div>
              <h2 id="env-validity">{t('env.validity')}</h2>
              <p className="hint">{t('env.daysHint')}</p>
            </div>
            {editable ? (
              <ValidityForm key={dictionary.revision} dictionary={dictionary} busy={busy} onSave={(days) => save(dictionary, days)} />
            ) : (
              <dl className="facts">
                <div>
                  <dt>{t('env.sourceDays')}</dt>
                  <dd>{dictionary.sourceDays}</dd>
                </div>
                <div>
                  <dt>{t('env.declaredDays')}</dt>
                  <dd>{dictionary.declaredDays}</dd>
                </div>
              </dl>
            )}
          </section>
        </>
      )}
    </>
  );
}

function ComponentForm({
  entry,
  taken,
  busy,
  onSave,
  onCancel,
}: {
  entry?: Entry;
  taken: string[];
  busy: boolean;
  onSave: (entry: Entry) => Promise<boolean>;
  onCancel?: () => void;
}) {
  const { t } = useI18n();
  const [name, setName] = useState(entry?.name ?? '');
  const [typed, setTyped] = useState<string | null>(entry?.key ?? null);
  const [kind, setKind] = useState<Entry['kind']>(entry?.kind ?? 'database');
  const [comparison, setComparison] = useState<Entry['comparison']>(entry?.comparison ?? 'dotted');
  const key = (typed ?? identifierFrom(name).slice(0, maxKey)).trim();
  const twice = !entry && taken.includes(key);
  const submit = (e: FormEvent) => {
    e.preventDefault();
    if (!twice) void onSave({ key, name: name.trim(), kind, comparison });
  };
  return (
    <form className="form" onSubmit={submit}>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('env.name')}</span>
          <input value={name} onChange={(e) => setName(e.target.value)} maxLength={100} autoComplete="off" required />
        </label>
        {!entry && (
          <label className="field">
            <span>{t('env.key')}</span>
            <input
              className="mono"
              value={typed ?? key}
              onChange={(e) => setTyped(e.target.value)}
              maxLength={maxKey}
              pattern="[a-z0-9][a-z0-9._\-]*"
              title={t('env.keyHint')}
              autoComplete="off"
              spellCheck={false}
              required
            />
            <span className="hint">{t('env.keyHint')}</span>
          </label>
        )}
      </div>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('env.kind')}</span>
          <select value={kind} onChange={(e) => setKind(e.target.value as Entry['kind'])}>
            {componentKinds.map((k) => (
              <option key={k} value={k}>
                {t(`env.kind.${k}` as MessageKey)}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('env.comparison')}</span>
          <select value={comparison} onChange={(e) => setComparison(e.target.value as Entry['comparison'])}>
            {versionComparisons.map((c) => (
              <option key={c} value={c}>
                {t(`env.comparison.${c}` as MessageKey)}
              </option>
            ))}
          </select>
        </label>
      </div>
      {twice && (
        <p className="notice" role="alert">
          {t('env.duplicateKey')}
        </p>
      )}
      <div className="actions-row">
        <button type="submit" className="button-primary" disabled={busy || twice}>
          {t(entry ? 'env.save' : 'env.add')}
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

function ValidityForm({
  dictionary,
  busy,
  onSave,
}: {
  dictionary: EnvironmentDictionary;
  busy: boolean;
  onSave: (days: { sourceDays: number; declaredDays: number }) => void;
}) {
  const { t } = useI18n();
  const [source, setSource] = useState(String(dictionary.sourceDays));
  const [declared, setDeclared] = useState(String(dictionary.declaredDays));
  const same = Number(source) === dictionary.sourceDays && Number(declared) === dictionary.declaredDays;
  return (
    <form
      className="form-inline"
      onSubmit={(e) => {
        e.preventDefault();
        onSave({ sourceDays: Number(source), declaredDays: Number(declared) });
      }}
    >
      <label className="field field--narrow">
        <span>{t('env.sourceDays')}</span>
        <input type="number" min={1} max={maxDays} value={source} onChange={(e) => setSource(e.target.value)} required />
      </label>
      <label className="field field--narrow">
        <span>{t('env.declaredDays')}</span>
        <input type="number" min={1} max={maxDays} value={declared} onChange={(e) => setDeclared(e.target.value)} required />
      </label>
      <button type="submit" className="button-primary" disabled={busy || same}>
        {t('env.save')}
      </button>
    </form>
  );
}
