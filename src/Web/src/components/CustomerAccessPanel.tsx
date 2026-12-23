// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import * as viewApi from '../api/customerView';
import { customerViewAddress, type AccessLink, type AccessLinkInput, type AccessLinkList } from '../api/customerView';
import type { Membership } from '../api/identity';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { hasAnyRole } from '../session/SessionProvider';
import { AddForm } from './AddForm';

export type CustomerAccessClient = Pick<typeof viewApi, 'listAccessLinks' | 'createAccessLink' | 'revokeAccessLink'>;

function linkState(l: AccessLink): { tag: string; key: MessageKey } {
  if (l.revokedAt)
    return { tag: 'tag tag--flush tag--unknown', key: l.revokedReason === 'customer_archived' ? 'caccess.state.archived' : 'caccess.state.revoked' };
  return l.active ? { tag: 'tag tag--flush tag--verified', key: 'caccess.state.active' } : { tag: 'tag tag--flush tag--unknown', key: 'caccess.state.expired' };
}

/** Links that let this customer read its own view (PSCP-103, docs/84 §2). Aftory never sends one: a person passes it on. */
export function CustomerAccessPanel({
  tenant,
  customerId,
  archived = false,
  client = viewApi,
}: {
  tenant: Membership;
  customerId: string;
  archived?: boolean;
  client?: CustomerAccessClient;
}) {
  const { t, formatDate, formatDateTime } = useI18n();
  const mayIssue = hasAnyRole(tenant, 'administrator', 'security-manager');
  const [list, setList] = useState<AccessLinkList | null>(null);
  const [version, setVersion] = useState(0);
  const [issued, setIssued] = useState<{ label: string; address: string } | null>(null);
  const [copied, setCopied] = useState(false);
  const [confirm, setConfirm] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.listAccessLinks(tenant.tenantId, customerId, controller.signal).then(setList, () => !controller.signal.aborted && setError(t('caccess.failed')));
    return () => controller.abort();
  }, [client, tenant.tenantId, customerId, version, t]);

  const revoke = (id: string) => {
    setBusy(true);
    setError(null);
    client
      .revokeAccessLink(tenant.tenantId, id)
      .then(
        () => {
          setConfirm(null);
          setIssued(null);
          setVersion((v) => v + 1);
        },
        () => setError(t('caccess.actionFailed')),
      )
      .finally(() => setBusy(false));
  };

  const active = list?.items.filter((l) => l.active).length ?? 0;
  return (
    <section className="panel" aria-labelledby="customer-access">
      <div>
        <h2 id="customer-access">
          {t('caccess.title')}
          {list && <span className="count">{active}</span>}
        </h2>
        <p className="hint">{t('caccess.lead')}</p>
      </div>
      <p>
        <Link href={`/customers/${customerId}/customer-view`}>{t('caccess.preview')}</Link>
      </p>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      {list && !list.enabled && <p className="notice">{t('caccess.off')}</p>}

      {issued && (
        <div className="issued" role="status">
          <p>{t('caccess.once').replace('{label}', issued.label)}</p>
          <div className="issued__row">
            <input className="mono" readOnly value={issued.address} aria-label={t('caccess.address')} onFocus={(e) => e.target.select()} />
            <button
              type="button"
              className="button-secondary"
              onClick={() =>
                navigator.clipboard?.writeText(issued.address).then(
                  () => setCopied(true),
                  () => setCopied(false),
                )
              }
            >
              {t(copied ? 'invite.copied' : 'caccess.copy')}
            </button>
          </div>
        </div>
      )}

      {list && list.items.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <caption className="visually-hidden">{t('caccess.title')}</caption>
            <thead>
              <tr>
                <th scope="col">{t('caccess.for')}</th>
                <th scope="col">{t('caccess.state')}</th>
                <th scope="col">{t('caccess.files')}</th>
                <th scope="col">{t('caccess.expires')}</th>
                <th scope="col">{t('caccess.lastUsed')}</th>
                {mayIssue && (
                  <th scope="col">
                    <span className="visually-hidden">{t('tokens.actions')}</span>
                  </th>
                )}
              </tr>
            </thead>
            <tbody>
              {list.items.map((l) => {
                const s = linkState(l);
                const files = [l.includeSbom && 'SBOM', l.includeVex && 'VEX'].filter(Boolean).join(', ');
                return (
                  <tr key={l.id}>
                    <td data-label={t('caccess.for')}>
                      {l.label}
                      <span className="observation__sub mono">{l.prefix}…</span>
                    </td>
                    <td data-label={t('caccess.state')}>
                      <span className={s.tag}>{t(s.key)}</span>
                    </td>
                    <td data-label={t('caccess.files')}>{files || t('cview.none')}</td>
                    <td data-label={t('caccess.expires')}>
                      <time dateTime={l.expiresAt}>{formatDate(new Date(l.expiresAt))}</time>
                    </td>
                    <td data-label={t('caccess.lastUsed')}>
                      {l.lastUsedAt ? <time dateTime={l.lastUsedAt}>{formatDateTime(new Date(l.lastUsedAt))}</time> : t('caccess.neverUsed')}
                    </td>
                    {mayIssue && (
                      <td data-label={l.active ? t('tokens.actions') : undefined}>
                        {l.active &&
                          (confirm === l.id ? (
                            <span className="actions-row">
                              <button type="button" className="button-danger" disabled={busy} onClick={() => revoke(l.id)}>
                                {t('caccess.revokeConfirm')}
                              </button>
                              <button type="button" className="button-quiet" onClick={() => setConfirm(null)}>
                                {t('tokens.cancel')}
                              </button>
                            </span>
                          ) : (
                            <button type="button" className="button-quiet" onClick={() => setConfirm(l.id)} aria-label={`${t('caccess.revoke')}: ${l.label}`}>
                              {t('caccess.revoke')}
                            </button>
                          ))}
                      </td>
                    )}
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}

      {list?.enabled && !archived && !mayIssue && <p className="hint">{t('caccess.whoIssues')}</p>}
      {list?.enabled && !archived && mayIssue && active >= list.maxActive && (
        <p className="hint">{t('caccess.limit').replace('{n}', String(list.maxActive))}</p>
      )}
      {list?.enabled && !archived && mayIssue && active < list.maxActive && (
        <NewLink
          key={version}
          list={list}
          onCreate={(input) =>
            client.createAccessLink(tenant.tenantId, customerId, input).then((r) => {
              setCopied(false);
              setIssued({ label: r.link.label, address: customerViewAddress(r.code) });
              setVersion((v) => v + 1);
            })
          }
        />
      )}
    </section>
  );
}

function NewLink({ list, onCreate }: { list: AccessLinkList; onCreate: (input: AccessLinkInput) => Promise<void> }) {
  const { t } = useI18n();
  const [label, setLabel] = useState('');
  const [days, setDays] = useState(list.defaultLifetimeDays);
  const [sbom, setSbom] = useState(false);
  const [vex, setVex] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    onCreate({ label: label.trim(), lifetimeDays: days, includeSbom: sbom, includeVex: vex }).catch((err: unknown) => {
      setBusy(false);
      setError(t(err instanceof ApiError && err.status === 409 ? 'caccess.refused' : 'caccess.actionFailed'));
    });
  };

  return (
    <AddForm label={t('caccess.new')}>
      <form className="form" onSubmit={submit}>
        <div className="form-row">
          <label className="field">
            <span>{t('caccess.label')}</span>
            <input value={label} required maxLength={100} placeholder={t('caccess.labelExample')} onChange={(e) => setLabel(e.target.value)} />
          </label>
          <label className="field">
            <span>{t('caccess.lifetime')}</span>
            <select value={days} onChange={(e) => setDays(Number(e.target.value))}>
              {list.lifetimeDays.map((d) => (
                <option key={d} value={d}>
                  {t('caccess.days').replace('{n}', String(d))}
                </option>
              ))}
            </select>
          </label>
        </div>
        <label className="check">
          <input type="checkbox" checked={vex} onChange={(e) => setVex(e.target.checked)} />
          <span>{t('caccess.withVex')}</span>
        </label>
        <label className="check">
          <input type="checkbox" checked={sbom} onChange={(e) => setSbom(e.target.checked)} />
          <span>{t('caccess.withSbom')}</span>
        </label>
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
        <div>
          <button type="submit" className="button-primary" disabled={busy || label.trim() === ''}>
            {t('caccess.create')}
          </button>
        </div>
      </form>
    </AddForm>
  );
}
