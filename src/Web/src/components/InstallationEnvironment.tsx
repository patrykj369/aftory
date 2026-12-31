// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useState, type FormEvent } from 'react';
import * as environmentApi from '../api/environment';
import type { EnvironmentComponent, EnvironmentFact, EnvironmentReading, FactClass } from '../api/environment';
import type { Membership } from '../api/identity';
import type { InstalledNode } from '../api/installedBase';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { AddForm } from './AddForm';
import { useShown } from './ShowMore';
import { problemText, useLoaded } from './useLoaded';

export type InstallationEnvironmentClient = Pick<typeof environmentApi, 'getInstallationEnvironment' | 'addInstallationEnvironment'>;

const classTag: Record<FactClass, string> = {
  confirmed: 'tag tag--flush tag--verified',
  declared: 'tag tag--flush tag--info',
  stale: 'tag tag--flush tag--review',
  conflicting: 'tag tag--flush tag--review',
  unknown: 'tag tag--flush tag--unknown',
};

/** What runs around the product at one customer: what counts now, how sure it is, and what was recorded before (FR-113, docs/115 §4). */
export function InstallationEnvironmentPanel({
  tenant,
  installationId,
  nodes,
  editable,
  client = environmentApi,
}: {
  tenant: Membership;
  installationId: string;
  nodes: InstalledNode[];
  editable: boolean;
  client?: InstallationEnvironmentClient;
}) {
  const { t, formatDateTime } = useI18n();
  const [loaded, reload] = useLoaded(
    useCallback((signal: AbortSignal) => client.getInstallationEnvironment(tenant.tenantId, installationId, signal), [client, tenant.tenantId, installationId]),
  );
  const [saved, setSaved] = useState(false);
  const view = loaded.kind === 'ready' ? loaded.value : null;
  const { shown, more } = useShown(view?.items ?? [], installationId);

  const value = (f: Pick<EnvironmentFact, 'value' | 'absent'>) => (f.absent ? t('env.absent') : <span className="mono">{f.value}</span>);
  const origin = (f: EnvironmentFact) => {
    const from =
      f.origin === 'source'
        ? f.sourceName
          ? t('env.origin.source').replace('{name}', f.sourceName)
          : t('env.origin.sourceUnknown')
        : t(`env.origin.${f.origin}`);
    return f.recordedByName ? t('env.originBy').replace('{origin}', from).replace('{name}', f.recordedByName) : from;
  };
  const time = (iso: string) => <time dateTime={iso}>{formatDateTime(new Date(iso))}</time>;
  /** Without a time from the source only the moment of recording is known, and the screen says which one it is. */
  const since = (f: EnvironmentFact) =>
    f.observedAt ? (
      <>
        {t('env.observed')} {time(f.observedAt)}
      </>
    ) : (
      <time dateTime={f.recordedAt}>{t('env.recordedAt').replace('{time}', formatDateTime(new Date(f.recordedAt)))}</time>
    );
  const inDictionary = view ? view.items.map((r) => r.component).concat(view.unknown) : [];
  const components = inDictionary.filter((c, n) => inDictionary.findIndex((x) => x.id === c.id) === n);

  return (
    <section className="panel" aria-labelledby="installation-environment" aria-busy={loaded.kind === 'loading'}>
      <div>
        <h2 id="installation-environment">{t('env.panel')}</h2>
        <p className="hint">{t('env.tab.lead')}</p>
      </div>
      {loaded.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {saved && (
        <p className="notice" role="status">
          {t('env.recorded')}
        </p>
      )}
      {view && components.length === 0 && (
        <p className="hint">
          {t('env.noDictionary')} <Link href="/settings/environment">{t('env.openSettings')}</Link>
        </p>
      )}
      {view && components.length > 0 && view.items.length === 0 && <p className="hint">{t('env.noFacts')}</p>}
      {view && view.items.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('env.component')}</th>
                <th scope="col">{t('env.value')}</th>
                <th scope="col">{t('env.known')}</th>
                <th scope="col">{t('env.origin')}</th>
                <th scope="col">{t('env.validUntil')}</th>
              </tr>
            </thead>
            <tbody>
              {shown.map((r) => (
                <tr key={`${r.component.id}:${r.nodeId ?? ''}`}>
                  <th scope="row">
                    {r.component.name}
                    <span className="observation__sub">{r.nodeExternalId ? <span className="mono">{r.nodeExternalId}</span> : t('env.wholeInstallation')}</span>
                  </th>
                  <td data-label={t('env.value')}>{value(r.fact)}</td>
                  <td data-label={t('env.known')}>
                    <span className={classTag[r.class]}>{t(`fact.class.${r.class}`)}</span>
                    {r.reason !== 'none' && <span className="observation__sub">{t(`fact.gap.${r.reason}` as MessageKey)}</span>}
                    {r.others.length > 0 && <span className="observation__sub">{t('env.others').replace('{list}', otherValues(r, t))}</span>}
                  </td>
                  <td data-label={t('env.origin')}>
                    {origin(r.fact)}
                    <span className="observation__sub">{since(r.fact)}</span>
                  </td>
                  <td data-label={t('env.validUntil')}>{time(r.validUntil)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {more}
      {view && view.items.length > 0 && view.unknown.length > 0 && (
        <p className="hint">{t('env.unknown').replace('{list}', view.unknown.map((c) => c.name).join(', '))}</p>
      )}
      {view?.incomplete.map((x) => (
        <p key={x.component.id} className="hint">
          {t('env.incomplete').replace('{component}', x.component.name).replace('{list}', x.servers.join(', '))}
        </p>
      ))}
      {editable && components.length > 0 && (
        <AddForm label={t('env.enter')}>
          <EnterFact
            components={components}
            nodes={nodes}
            onSave={(item) =>
              client.addInstallationEnvironment(tenant.tenantId, installationId, [item]).then(() => {
                setSaved(true);
                reload();
              })
            }
          />
        </AddForm>
      )}
      {view && view.history.length > 0 && (
        <details className="details">
          <summary>{t('env.history').replace('{count}', String(view.history.length))}</summary>
          <ol className="history">
            {view.history.map((f) => (
              <li key={f.id} className="history__item">
                <div className="history__head">
                  <strong>
                    {f.componentName} {value(f)}
                  </strong>
                  {since(f)}
                </div>
                <span className="observation__sub">
                  {f.nodeExternalId ?? t('env.wholeInstallation')}, {origin(f)}
                </span>
              </li>
            ))}
          </ol>
        </details>
      )}
    </section>
  );
}

const otherValues = (r: EnvironmentReading, t: (key: MessageKey) => string) =>
  r.others
    .map((f) => `${f.absent ? t('env.absent') : f.value} (${f.sourceName ?? t(`env.origin.${f.origin === 'source' ? 'sourceUnknown' : f.origin}`)})`)
    .join(', ');

function EnterFact({
  components,
  nodes,
  onSave,
}: {
  components: EnvironmentComponent[];
  nodes: InstalledNode[];
  onSave: (item: environmentApi.EnvironmentFactInput) => Promise<unknown>;
}) {
  const { t } = useI18n();
  const [key, setKey] = useState('');
  const [node, setNode] = useState('');
  const [value, setValue] = useState('');
  const [absent, setAbsent] = useState(false);
  const [at, setAt] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    onSave({
      componentKey: key,
      nodeId: node || null,
      value: absent ? null : value.trim(),
      absent,
      observedAt: at ? new Date(at).toISOString() : null,
    })
      .then(
        () => {
          setValue('');
          setAbsent(false);
        },
        (err: unknown) => setError(problemText(err, t('env.failed'))),
      )
      .finally(() => setBusy(false));
  };
  return (
    <form className="form" onSubmit={submit}>
      <p className="hint">{t('env.enterLead')}</p>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('env.component')}</span>
          <select value={key} onChange={(e) => setKey(e.target.value)} required>
            <option value="">{t('range.choose')}</option>
            {components.map((c) => (
              <option key={c.id} value={c.key}>
                {c.name}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('env.where')}</span>
          <select value={node} onChange={(e) => setNode(e.target.value)}>
            <option value="">{t('env.wholeInstallation')}</option>
            {nodes
              .filter((n) => n.status !== 'decommissioned')
              .map((n) => (
                <option key={n.id} value={n.id}>
                  {n.externalId}
                </option>
              ))}
          </select>
        </label>
      </div>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('env.value')}</span>
          <input
            className="mono"
            value={absent ? '' : value}
            onChange={(e) => setValue(e.target.value)}
            maxLength={100}
            autoComplete="off"
            disabled={absent}
            required={!absent}
          />
        </label>
        <label className="field">
          <span>{t('env.asOf')}</span>
          <input type="datetime-local" value={at} onChange={(e) => setAt(e.target.value)} />
        </label>
      </div>
      <label className="check">
        <input type="checkbox" checked={absent} onChange={(e) => setAbsent(e.target.checked)} />
        <span>{t('env.isAbsent')}</span>
      </label>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <div className="actions-row">
        <button type="submit" className="button-primary" disabled={busy}>
          {t('env.enter')}
        </button>
      </div>
    </form>
  );
}
