// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useState, type FormEvent } from 'react';
import { everyPage, largestPage } from '../api/everyPage';
import type { Membership } from '../api/identity';
import * as baseApi from '../api/installedBase';
import type { Installation } from '../api/installedBase';
import * as upgradesApi from '../api/upgrades';
import type { InstallationLink } from '../api/upgrades';
import { useI18n } from '../i18n/I18nProvider';
import { Link } from '../router';
import { AddForm } from './AddForm';
import { ConfirmButton } from './ConfirmButton';
import { Pick as PickOne } from './PickField';
import { problemText, useLoaded } from './useLoaded';

export type InstallationLinksClient = Pick<typeof upgradesApi, 'getInstallationLinks' | 'addInstallationLink' | 'removeInstallationLink'> &
  Pick<typeof baseApi, 'listInstallations'>;

const defaultClient: InstallationLinksClient = {
  getInstallationLinks: upgradesApi.getInstallationLinks,
  addInstallationLink: upgradesApi.addInstallationLink,
  removeInstallationLink: upgradesApi.removeInstallationLink,
  listInstallations: baseApi.listInstallations,
};

/** Which other installations of the same customer this one works with: a release can need a release of another product there (docs/115 §4). */
export function InstallationLinksPanel({
  tenant,
  installation: i,
  editable,
  client = defaultClient,
}: {
  tenant: Membership;
  installation: Installation;
  editable: boolean;
  client?: InstallationLinksClient;
}) {
  const { t } = useI18n();
  const [loaded, reload] = useLoaded(
    useCallback((signal: AbortSignal) => client.getInstallationLinks(tenant.tenantId, i.id, signal), [client, tenant.tenantId, i.id]),
  );
  const [error, setError] = useState<string | null>(null);
  const links = loaded.kind === 'ready' ? loaded.value : null;
  const run = (work: Promise<unknown>) =>
    work.then(
      () => {
        setError(null);
        reload();
        return true;
      },
      (err: unknown) => {
        setError(problemText(err, t('env.failed')));
        return false;
      },
    );
  const name = (l: InstallationLink) =>
    l.externalId && l.usesInstallationId ? (
      <>
        <Link href={`/installations/${l.usesInstallationId}`} className="mono">
          {l.externalId}
        </Link>{' '}
        <span className="hint">{l.productName}</span>
      </>
    ) : (
      <span className="hint">{t('links.hidden')}</span>
    );

  return (
    <section className="panel" aria-labelledby="installation-links" aria-busy={loaded.kind === 'loading'}>
      <div>
        <h2 id="installation-links">{t('links.title')}</h2>
        <p className="hint">{t('links.lead')}</p>
      </div>
      {loaded.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      {links?.dependencyCycle && <p className="notice">{t('links.cycle')}</p>}
      {links && links.uses.length === 0 && links.usedBy.length === 0 && <p className="hint">{t('links.none')}</p>}
      {links && links.uses.length > 0 && (
        <div>
          <h3>{t('links.uses')}</h3>
          <ul className="link-list">
            {links.uses.map((l) => (
              <li key={l.id}>
                <span>
                  {name(l)} {l.decommissioned && <span className="tag tag--flush tag--unknown">{t('links.withdrawn')}</span>}
                </span>
                {editable && (
                  <ConfirmButton
                    label={t('env.remove')}
                    name={t('links.removeName').replace('{name}', l.externalId ?? t('links.hidden'))}
                    question={t('links.removeQuestion')}
                    consequence={t('links.removeConsequence')}
                    onConfirm={() => void run(client.removeInstallationLink(tenant.tenantId, i.id, l.id))}
                  />
                )}
              </li>
            ))}
          </ul>
        </div>
      )}
      {links && links.usedBy.length > 0 && (
        <div>
          <h3>{t('links.usedBy')}</h3>
          <ul className="link-list">
            {links.usedBy.map((l) => (
              <li key={l.id}>
                <span>{name(l)}</span>
              </li>
            ))}
          </ul>
        </div>
      )}
      {editable && links && (
        <AddForm label={t('links.add')}>
          <AddLink
            tenant={tenant}
            installation={i}
            taken={links.uses.map((l) => l.usesInstallationId)}
            client={client}
            onAdd={(id) => run(client.addInstallationLink(tenant.tenantId, i.id, id))}
          />
        </AddForm>
      )}
    </section>
  );
}

function AddLink({
  tenant,
  installation: i,
  taken,
  client,
  onAdd,
}: {
  tenant: Membership;
  installation: Installation;
  taken: (string | null)[];
  client: InstallationLinksClient;
  onAdd: (id: string) => Promise<boolean>;
}) {
  const { t } = useI18n();
  const [chosen, setChosen] = useState('');
  const [busy, setBusy] = useState(false);
  const [loaded] = useLoaded(
    useCallback(
      (signal: AbortSignal) => everyPage((c) => client.listInstallations(tenant.tenantId, { customerId: i.customerId, limit: largestPage }, c, signal)),
      [client, tenant.tenantId, i.customerId],
    ),
  );
  const options =
    loaded.kind === 'ready'
      ? loaded.value
          .filter((x) => x.id !== i.id && x.status !== 'decommissioned' && !taken.includes(x.id))
          .map((x) => ({ value: x.id, label: `${x.externalId} (${x.productName})` }))
      : [];
  if (loaded.kind === 'ready' && options.length === 0) return <p className="hint">{t('links.nothingToAdd')}</p>;
  const submit = (e: FormEvent) => {
    e.preventDefault();
    if (!chosen) return;
    setBusy(true);
    void onAdd(chosen).then(() => {
      setChosen('');
      setBusy(false);
    });
  };
  return (
    <form className="form-inline" onSubmit={submit}>
      <label className="field">
        <span>{t('links.which')}</span>
        <PickOne value={chosen} required all={t('links.choose')} options={options} onChange={setChosen} />
      </label>
      <button type="submit" className="button-primary" disabled={busy || !chosen}>
        {t('links.add')}
      </button>
    </form>
  );
}
