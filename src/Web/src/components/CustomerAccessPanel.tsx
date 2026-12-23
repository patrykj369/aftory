// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import * as viewApi from '../api/customerView';
import type { AccessLink, AccessLinkInput, AccessLinkList } from '../api/customerView';
import type { Membership } from '../api/identity';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { hasAnyRole } from '../session/SessionProvider';
import { AddForm } from './AddForm';

export type CustomerAccessClient = Pick<typeof viewApi, 'listAccessLinks' | 'createAccessLink' | 'revokeAccessLink' | 'downloadSealedView'>;

/** How often the list is read again while Aftory waits for the portal. */
const WAIT_MS = 5000;

const errors = ['unreachable', 'timeout', 'token', 'not_a_portal', 'too_large', 'closed', 'key_lost'];
const errorKey = (code: string) => `caccess.error.${errors.includes(code) ? code : 'other'}` as MessageKey;

/** Only what a person waits for: an expired link has already stopped by itself, on the portal too. */
const unsettled = (l: AccessLink) => (l.active && l.publishedAt === null) || (l.revokedAt !== null && l.portal === 'removing');

function LinkState({ link: l }: { link: AccessLink }) {
  const { t, formatDateTime } = useI18n();
  const [tag, key]: [string, MessageKey] =
    l.revokedAt && l.portal === 'removing'
      ? ['tag--review', 'caccess.state.removing']
      : l.revokedAt
        ? ['tag--unknown', l.revokedReason === 'customer_archived' ? 'caccess.state.archived' : 'caccess.state.revoked']
        : !l.active
          ? ['tag--unknown', 'caccess.state.expired']
          : l.publishedAt
            ? ['tag--verified', 'caccess.state.active']
            : l.portal === 'failed'
              ? ['tag--affected', 'caccess.state.notSent']
              : ['tag--info', 'caccess.state.waiting'];
  const sent = l.publishedAt && formatDateTime(new Date(l.publishedAt));
  return (
    <>
      <span className={`tag tag--flush ${tag}`}>{t(key)}</span>
      {l.active && sent && (
        <span className="observation__sub">{t(l.portal === 'failed' ? 'caccess.olderData' : 'caccess.sentAt').replace('{time}', sent)}</span>
      )}
      {key === 'caccess.state.removing' && <span className="observation__sub">{t('caccess.removingHint')}</span>}
      {l.lastError && (l.active || key === 'caccess.state.removing') && <span className="observation__sub">{t(errorKey(l.lastError))}</span>}
    </>
  );
}

/** Something shown once: a link or a code, with a button that copies it. */
function Issued({ text, value, label, copy }: { text: string; value: string; label: string; copy: MessageKey }) {
  const { t } = useI18n();
  const [copied, setCopied] = useState(false);
  return (
    <div className="issued" role="status">
      <p>{text}</p>
      <div className="issued__row">
        <input className="mono" readOnly value={value} aria-label={label} onFocus={(e) => e.target.select()} />
        <button
          type="button"
          className="button-secondary"
          onClick={() =>
            navigator.clipboard?.writeText(value).then(
              () => setCopied(true),
              () => setCopied(false),
            )
          }
        >
          {t(copied ? 'invite.copied' : copy)}
        </button>
      </div>
    </div>
  );
}

/**
 * How this customer gets its own view (PSCP-103, docs/84): links to the customer portal and encrypted files. Aftory sends
 * neither to the customer: a person passes them on.
 */
export function CustomerAccessPanel({
  tenant,
  customerId,
  customerExternalId,
  archived = false,
  client = viewApi,
}: {
  tenant: Membership;
  customerId: string;
  customerExternalId: string;
  archived?: boolean;
  client?: CustomerAccessClient;
}) {
  const { t, formatDate, formatDateTime } = useI18n();
  const mayIssue = hasAnyRole(tenant, 'administrator', 'security-manager');
  const [list, setList] = useState<AccessLinkList | null>(null);
  const [version, setVersion] = useState(0);
  const [issued, setIssued] = useState<{ label: string; address: string } | null>(null);
  const [file, setFile] = useState<{ name: string; code: string } | null>(null);
  const [confirm, setConfirm] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.listAccessLinks(tenant.tenantId, customerId, controller.signal).then(setList, () => !controller.signal.aborted && setError(t('caccess.failed')));
    return () => controller.abort();
  }, [client, tenant.tenantId, customerId, version, t]);

  const waiting = list?.items.some(unsettled) ?? false;
  useEffect(() => {
    if (!waiting) return;
    const timer = window.setInterval(() => void client.listAccessLinks(tenant.tenantId, customerId).then(setList, () => undefined), WAIT_MS);
    return () => window.clearInterval(timer);
  }, [client, tenant.tenantId, customerId, waiting]);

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
      {list && list.portalUrl === null && <p className="notice">{t('caccess.off')}</p>}

      {issued && (
        <Issued
          key={issued.address}
          text={t('caccess.once').replace('{label}', issued.label)}
          value={issued.address}
          label={t('caccess.address')}
          copy="caccess.copy"
        />
      )}
      {file && (
        <Issued
          key={file.code}
          text={t('caccess.fileOnce').replace('{file}', file.name)}
          value={file.code}
          label={t('caccess.fileCode')}
          copy="caccess.copyCode"
        />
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
                <th scope="col">{t('caccess.opened')}</th>
                {mayIssue && (
                  <th scope="col">
                    <span className="visually-hidden">{t('tokens.actions')}</span>
                  </th>
                )}
              </tr>
            </thead>
            <tbody>
              {list.items.map((l) => {
                const files = [l.includeSbom && 'SBOM', l.includeVex && 'VEX'].filter(Boolean).join(', ');
                return (
                  <tr key={l.id}>
                    <td data-label={t('caccess.for')}>{l.label}</td>
                    <td data-label={t('caccess.state')}>
                      <LinkState link={l} />
                    </td>
                    <td data-label={t('caccess.files')}>{files || t('cview.none')}</td>
                    <td data-label={t('caccess.expires')}>
                      <time dateTime={l.expiresAt}>{formatDate(new Date(l.expiresAt))}</time>
                    </td>
                    <td data-label={t('caccess.opened')}>
                      {l.opens === 0 ? t('caccess.neverOpened') : t('caccess.openedTimes').replace('{n}', String(l.opens))}
                      {l.lastOpenedAt && (
                        <span className="observation__sub">{t('caccess.openedLast').replace('{time}', formatDateTime(new Date(l.lastOpenedAt)))}</span>
                      )}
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

      {list && !archived && !mayIssue && <p className="hint">{t('caccess.whoIssues')}</p>}
      {list && list.portalUrl !== null && !archived && mayIssue && active >= list.maxActive && (
        <p className="hint">{t('caccess.limit').replace('{n}', String(list.maxActive))}</p>
      )}
      {list && list.portalUrl !== null && !archived && mayIssue && active < list.maxActive && (
        <NewLink
          key={`link:${version}`}
          list={list}
          onCreate={(input) =>
            client.createAccessLink(tenant.tenantId, customerId, input).then((r) => {
              setFile(null);
              setIssued({ label: r.link.label, address: r.address });
              setVersion((v) => v + 1);
            })
          }
        />
      )}
      {list && !archived && mayIssue && (
        <NewFile
          key={file?.code ?? 'file'}
          onCreate={(input) => {
            const name = `${customerExternalId}-${new Date().toISOString().slice(0, 10)}.html`.replace(/[^A-Za-z0-9._-]/g, '_');
            return client.downloadSealedView(tenant.tenantId, customerId, name, input).then((code) => {
              setIssued(null);
              setFile({ name, code });
            });
          }}
        />
      )}
    </section>
  );
}

type Files = Pick<AccessLinkInput, 'includeSbom' | 'includeVex'>;

/** An SBOM lists the exact components of a product, so it goes out only when someone asks for it. */
const defaultFiles: Files = { includeSbom: false, includeVex: true };

function FileChoice({ files, onChange }: { files: Files; onChange: (files: Files) => void }) {
  const { t } = useI18n();
  return (
    <>
      <label className="check">
        <input type="checkbox" checked={files.includeVex} onChange={(e) => onChange({ ...files, includeVex: e.target.checked })} />
        <span>{t('caccess.withVex')}</span>
      </label>
      <label className="check">
        <input type="checkbox" checked={files.includeSbom} onChange={(e) => onChange({ ...files, includeSbom: e.target.checked })} />
        <span>{t('caccess.withSbom')}</span>
      </label>
    </>
  );
}

function NewFile({ onCreate }: { onCreate: (input: Files) => Promise<void> }) {
  const { t } = useI18n();
  const [files, setFiles] = useState<Files>(defaultFiles);
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setFailed(false);
    onCreate(files).catch(() => {
      setBusy(false);
      setFailed(true);
    });
  };

  return (
    <AddForm label={t('caccess.file')}>
      <form className="form" onSubmit={submit}>
        <p className="hint">{t('caccess.fileLead')}</p>
        <FileChoice files={files} onChange={setFiles} />
        {failed && (
          <p className="notice" role="alert">
            {t('caccess.actionFailed')}
          </p>
        )}
        <div>
          <button type="submit" className="button-primary" disabled={busy}>
            {t('caccess.fileCreate')}
          </button>
        </div>
      </form>
    </AddForm>
  );
}

function NewLink({ list, onCreate }: { list: AccessLinkList; onCreate: (input: AccessLinkInput) => Promise<void> }) {
  const { t } = useI18n();
  const [label, setLabel] = useState('');
  const [days, setDays] = useState(list.defaultLifetimeDays);
  const [files, setFiles] = useState<Files>(defaultFiles);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    onCreate({ label: label.trim(), lifetimeDays: days, ...files }).catch((err: unknown) => {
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
        <FileChoice files={files} onChange={setFiles} />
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
