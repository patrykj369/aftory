// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Personal API tokens (PSCP-087, docs/56). Any member issues tokens for their own scripts; an administrator also sees
// the organisation's tokens and may revoke any. What a token may reach is decided on the server; this page only issues,
// lists and revokes.
import { useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import * as tokensApi from '../api/apiTokens';
import type { ApiToken, ApiTokenList } from '../api/apiTokens';
import type { Membership } from '../api/identity';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { hasAnyRole } from '../session/SessionProvider';

export type ApiTokensClient = Pick<typeof tokensApi, 'listApiTokens' | 'createApiToken' | 'revokeApiToken'>;

type Load = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: ApiTokenList };

const problemText = (err: unknown, fallback: string) =>
  err instanceof ApiError && err.errors ? Object.values(err.errors).flat().join(' ') : err instanceof ApiError && err.detail ? err.detail : fallback;

function useTokens(client: ApiTokensClient, tenantId: string, all: boolean, version: number) {
  const [load, setLoad] = useState<Load>({ kind: 'loading' });
  useEffect(() => {
    const controller = new AbortController();
    client.listApiTokens(tenantId, all, controller.signal).then(
      (value) => setLoad({ kind: 'ready', value }),
      () => !controller.signal.aborted && setLoad({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenantId, all, version]);
  return load;
}

/** Every member: own tokens; administrators also the organisation's. */
export function ApiTokens({ tenant, client = tokensApi }: { tenant: Membership; client?: ApiTokensClient }) {
  const { t } = useI18n();
  const isAdmin = hasAnyRole(tenant, 'administrator');
  const [version, setVersion] = useState(0);
  const own = useTokens(client, tenant.tenantId, false, version);
  const [issued, setIssued] = useState<{ name: string; token: string } | null>(null);
  const [copied, setCopied] = useState(false);
  const refresh = () => setVersion((v) => v + 1);

  const activeCount = own.kind === 'ready' ? own.value.items.filter((x) => x.active).length : 0;

  return (
    <>
      <header className="page-header">
        <h1>{t('tokens.title')}</h1>
        <p className="lead">{t('tokens.lead')}</p>
      </header>

      {own.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
      {own.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('tokens.failed')}
        </p>
      )}

      {issued && (
        <div className="issued" role="status">
          <p>{t('tokens.once').replace('{name}', issued.name)}</p>
          <div className="issued__row">
            <input className="mono" readOnly value={issued.token} aria-label={t('tokens.token')} onFocus={(e) => e.target.select()} />
            <button
              type="button"
              className="button-secondary"
              onClick={() =>
                navigator.clipboard?.writeText(issued.token).then(
                  () => setCopied(true),
                  () => setCopied(false),
                )
              }
            >
              {copied ? t('invite.copied') : t('tokens.copy')}
            </button>
          </div>
        </div>
      )}

      {own.kind === 'ready' && (
        <>
          <section className="panel" aria-labelledby="tokens-mine">
            <h2 id="tokens-mine">{t('tokens.mine')}</h2>
            <TokenTable tenant={tenant} client={client} items={own.value.items} showOwner={false} onChanged={refresh} />
          </section>

          {activeCount < own.value.maxActive ? (
            <IssueToken
              tenant={tenant}
              client={client}
              list={own.value}
              onIssued={(name, token) => {
                setCopied(false);
                setIssued({ name, token });
                refresh();
              }}
            />
          ) : (
            <p className="notice" role="status">
              {t('tokens.limit').replace('{n}', String(own.value.maxActive))}
            </p>
          )}

          <section className="panel" aria-labelledby="tokens-use">
            <h2 id="tokens-use">{t('tokens.useTitle')}</h2>
            <p className="hint">{t('tokens.useHint')}</p>
            <pre className="code-sample" tabIndex={0} role="region" aria-label={t('tokens.useTitle')}>
              <code>{`curl -H "Authorization: Bearer aft_pat_…" \\\n     -H "Accept: application/json" \\\n     ${window.location.origin}/api/v1/products`}</code>
            </pre>
            <p className="hint">{t('tokens.useLimits')}</p>
          </section>

          {isAdmin && <OrganisationTokens tenant={tenant} client={client} version={version} onChanged={refresh} />}
        </>
      )}
    </>
  );
}

function OrganisationTokens({ tenant, client, version, onChanged }: { tenant: Membership; client: ApiTokensClient; version: number; onChanged: () => void }) {
  const { t } = useI18n();
  const all = useTokens(client, tenant.tenantId, true, version);
  return (
    <section className="panel" aria-labelledby="tokens-all">
      <h2 id="tokens-all">{t('tokens.organisation')}</h2>
      <p className="hint">{t('tokens.organisationHint')}</p>
      {all.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('tokens.failed')}
        </p>
      )}
      {all.kind === 'ready' && <TokenTable tenant={tenant} client={client} items={all.value.items} showOwner onChanged={onChanged} />}
    </section>
  );
}

function status(token: ApiToken, now: number): { key: MessageKey; className: string } {
  if (token.revokedAt) return { key: `tokens.revoked.${token.revokedReason ?? 'owner'}` as MessageKey, className: 'tag tag--review' };
  if (!token.active || new Date(token.expiresAt).getTime() <= now) return { key: 'tokens.expired', className: 'tag tag--unknown' };
  return { key: 'tokens.active', className: 'tag' };
}

export function TokenTable({
  tenant,
  client,
  items,
  showOwner,
  onChanged,
}: {
  tenant: Membership;
  client: ApiTokensClient;
  items: ApiToken[];
  showOwner: boolean;
  onChanged: () => void;
}) {
  const { t, formatDateTime } = useI18n();
  const [confirm, setConfirm] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [now] = useState(() => Date.now());

  if (items.length === 0) return <p className="hint">{t(showOwner ? 'tokens.noneOrganisation' : 'tokens.none')}</p>;

  const revoke = (id: string) => {
    setBusy(true);
    setError(null);
    client.revokeApiToken(tenant.tenantId, id).then(
      () => {
        setBusy(false);
        setConfirm(null);
        onChanged();
      },
      (err: unknown) => {
        setBusy(false);
        setError(problemText(err, t('tokens.actionFailed')));
      },
    );
  };

  return (
    <div className="table-wrap">
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <table className="table table--stack">
        <caption className="visually-hidden">{t(showOwner ? 'tokens.organisation' : 'tokens.mine')}</caption>
        <thead>
          <tr>
            <th scope="col">{t('tokens.name')}</th>
            {showOwner && <th scope="col">{t('tokens.owner')}</th>}
            <th scope="col">{t('tokens.state')}</th>
            <th scope="col">{t('tokens.expires')}</th>
            <th scope="col">{t('tokens.lastUsed')}</th>
            <th scope="col">
              <span className="visually-hidden">{t('tokens.actions')}</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {items.map((x) => {
            const s = status(x, now);
            return (
              <tr key={x.id}>
                <td data-label={t('tokens.name')}>
                  {x.name}
                  <span className="observation__sub mono">{x.prefix}…</span>
                  {x.scope === 'assistant' && <span className="observation__sub">{t('tokens.forAssistant')}</span>}
                </td>
                {showOwner && <td data-label={t('tokens.owner')}>{x.ownerName ?? t('tokens.unknownOwner')}</td>}
                <td data-label={t('tokens.state')}>
                  <span className={s.className}>{t(s.key)}</span>
                </td>
                <td data-label={t('tokens.expires')}>
                  <time dateTime={x.expiresAt}>{formatDateTime(new Date(x.expiresAt))}</time>
                </td>
                <td data-label={t('tokens.lastUsed')}>
                  {x.lastUsedAt ? <time dateTime={x.lastUsedAt}>{formatDateTime(new Date(x.lastUsedAt))}</time> : t('tokens.neverUsed')}
                </td>
                <td data-label={x.revokedAt ? undefined : t('tokens.actions')}>
                  {!x.revokedAt &&
                    (confirm === x.id ? (
                      <span className="actions-row">
                        <button type="button" className="button-danger" disabled={busy} onClick={() => revoke(x.id)}>
                          {t('tokens.revokeConfirm')}
                        </button>
                        <button type="button" className="button-quiet" onClick={() => setConfirm(null)}>
                          {t('tokens.cancel')}
                        </button>
                      </span>
                    ) : (
                      <button type="button" className="button-quiet" onClick={() => setConfirm(x.id)} aria-label={`${t('tokens.revoke')}: ${x.name}`}>
                        {t('tokens.revoke')}
                      </button>
                    ))}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

function IssueToken({
  tenant,
  client,
  list,
  onIssued,
}: {
  tenant: Membership;
  client: ApiTokensClient;
  list: ApiTokenList;
  onIssued: (name: string, token: string) => void;
}) {
  const { t } = useI18n();
  const [name, setName] = useState('');
  const [days, setDays] = useState(list.defaultLifetimeDays);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    client.createApiToken(tenant.tenantId, name.trim(), days).then(
      (r) => {
        setBusy(false);
        setName('');
        onIssued(r.apiToken.name, r.token);
      },
      (err: unknown) => {
        setBusy(false);
        setError(problemText(err, t('tokens.actionFailed')));
      },
    );
  };

  return (
    <section className="panel" aria-labelledby="tokens-new">
      <h2 id="tokens-new">{t('tokens.new')}</h2>
      <p className="hint">{t('tokens.newHint')}</p>
      <form className="form" onSubmit={submit}>
        <div className="form-row">
          <label className="field">
            <span>{t('tokens.name')}</span>
            <input value={name} required maxLength={100} placeholder={t('tokens.namePlaceholder')} onChange={(e) => setName(e.target.value)} />
          </label>
          <label className="field">
            <span>{t('tokens.lifetime')}</span>
            <select value={days} onChange={(e) => setDays(Number(e.target.value))}>
              {list.lifetimeDays.map((d) => (
                <option key={d} value={d}>
                  {t('tokens.days').replace('{n}', String(d))}
                </option>
              ))}
            </select>
          </label>
        </div>
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
        <button type="submit" className="button-primary" disabled={busy || name.trim() === ''}>
          {t('tokens.issue')}
        </button>
      </form>
    </section>
  );
}
