// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { AddForm } from '../components/AddForm';
import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import * as identityApi from '../api/identity';
import { roles as allRoles, type IssuedInvitation, type Member, type Membership, type PendingInvitation, type Role } from '../api/identity';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { hasAnyRole } from '../session/SessionProvider';
import { IdpMapping, type IdpMappingApi } from './IdpMapping';

type Api = Pick<typeof identityApi, 'listMembers' | 'listInvitations' | 'createInvitation' | 'revokeMember' | 'invitationLink'> & IdpMappingApi;

type Load<T> = { kind: 'loading' } | { kind: 'ready'; value: T } | { kind: 'failed' };

const roleKey = (r: Role) => `role.${r}` as MessageKey;

export function Members({ tenant, currentUserId, client = identityApi }: { tenant: Membership; currentUserId: string; client?: Api }) {
  const { t, formatDateTime } = useI18n();
  const isAdmin = hasAnyRole(tenant, 'administrator');
  const [members, setMembers] = useState<Load<Member[]>>({ kind: 'loading' });
  const [pending, setPending] = useState<Load<PendingInvitation[]>>({ kind: 'loading' });
  const [version, setVersion] = useState(0);
  const [confirming, setConfirming] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const reload = useCallback(() => setVersion((v) => v + 1), []);

  useEffect(() => {
    const controller = new AbortController();
    const fail = (set: (s: { kind: 'failed' }) => void) => () => {
      if (!controller.signal.aborted) set({ kind: 'failed' });
    };
    client.listMembers(tenant.tenantId, controller.signal).then((value) => setMembers({ kind: 'ready', value }), fail(setMembers));
    client.listInvitations(tenant.tenantId, controller.signal).then((value) => setPending({ kind: 'ready', value }), fail(setPending));
    return () => controller.abort();
  }, [client, tenant.tenantId, version]);

  const revoke = async (userId: string) => {
    setActionError(null);
    try {
      await client.revokeMember(tenant.tenantId, userId);
      setConfirming(null);
      reload();
    } catch (e) {
      setActionError(e instanceof ApiError && e.status === 409 ? t('members.lastAdmin') : t('members.actionFailed'));
    }
  };

  return (
    <>
      <header className="page-header">
        <h1>{t('members.title')}</h1>
        <p className="lead">{t('members.lead')}</p>
      </header>

      <section className="panel" aria-labelledby="members-title" aria-busy={members.kind === 'loading'}>
        <h2 id="members-title">
          {tenant.name} · {t('members.title')}
        </h2>
        {members.kind === 'loading' && <p className="hint">{t('members.loading')}</p>}
        {members.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('members.failed')}
          </p>
        )}
        {actionError && (
          <p className="notice" role="alert">
            {actionError}
          </p>
        )}
        {members.kind === 'ready' && (
          <div className="table-wrap">
            <table className="table">
              <thead>
                <tr>
                  <th scope="col">{t('members.name')}</th>
                  <th scope="col">{t('members.email')}</th>
                  <th scope="col">{t('members.roles')}</th>
                  <th scope="col">{t('members.status')}</th>
                  {isAdmin && (
                    <th scope="col">
                      <span className="visually-hidden">{t('members.revoke')}</span>
                    </th>
                  )}
                </tr>
              </thead>
              <tbody>
                {members.value.map((m) => (
                  <tr key={m.userId} className={m.status === 'revoked' ? 'is-muted' : undefined}>
                    <td>
                      {m.displayName ?? '—'}
                      {m.userId === currentUserId && <span className="tag">{t('members.you')}</span>}
                    </td>
                    <td className="mono">{m.email ?? '—'}</td>
                    <td>
                      {m.roles.map((r) => t(roleKey(r))).join(', ')}
                      {m.source === 'idp-mapping' && <span className="tag">{t('members.fromIdp')}</span>}
                    </td>
                    <td>
                      {m.status === 'active' ? (
                        <span className="status status-ok">{t('members.active')}</span>
                      ) : (
                        <span className="status status-unknown">
                          {t('members.revoked')}
                          {m.revokedAt && (
                            <time className="hint" dateTime={m.revokedAt}>
                              {' '}
                              {formatDateTime(new Date(m.revokedAt))}
                            </time>
                          )}
                        </span>
                      )}
                    </td>
                    {isAdmin && (
                      <td className="cell-actions">
                        {m.status === 'active' &&
                          (confirming === m.userId ? (
                            <>
                              <button type="button" className="button-danger" onClick={() => void revoke(m.userId)}>
                                {t('members.revokeConfirm')}
                              </button>
                              <button type="button" className="button-quiet" onClick={() => setConfirming(null)}>
                                {t('members.cancel')}
                              </button>
                            </>
                          ) : (
                            <button type="button" className="button-quiet" onClick={() => setConfirming(m.userId)}>
                              {t('members.revoke')}
                            </button>
                          ))}
                      </td>
                    )}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {isAdmin && <InviteForm tenant={tenant} client={client} onCreated={reload} />}

      <IdpMapping tenant={tenant} client={client} onSaved={reload} />

      <section className="panel" aria-labelledby="pending-title">
        <h2 id="pending-title">{t('invite.pending')}</h2>
        {pending.kind === 'ready' && pending.value.length === 0 && <p className="hint">{t('invite.noPending')}</p>}
        {pending.kind === 'ready' && pending.value.length > 0 && (
          <ul className="plain-list">
            {pending.value.map((i) => (
              <li key={i.id}>
                <span>{i.roles.map((r) => t(roleKey(r))).join(', ')}</span>
                {i.note && <span className="hint"> · {i.note}</span>}
                <span className="hint">
                  {' '}
                  · {t('invite.expires')} <time dateTime={i.expiresAt}>{formatDateTime(new Date(i.expiresAt))}</time>
                </span>
              </li>
            ))}
          </ul>
        )}
      </section>
    </>
  );
}

function InviteForm({ tenant, client, onCreated }: { tenant: Membership; client: Api; onCreated: () => void }) {
  const { t, formatDateTime } = useI18n();
  const [selected, setSelected] = useState<Role[]>(['viewer']);
  const [note, setNote] = useState('');
  const [days, setDays] = useState(7);
  const [error, setError] = useState<string | null>(null);
  const [issued, setIssued] = useState<IssuedInvitation | null>(null);
  const [copied, setCopied] = useState(false);
  const [busy, setBusy] = useState(false);

  const toggle = (r: Role) => setSelected((s) => (s.includes(r) ? s.filter((x) => x !== r) : [...s, r]));

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    setCopied(false);
    if (selected.length === 0) {
      setError(t('invite.pickRole'));
      return;
    }
    setBusy(true);
    try {
      setIssued(await client.createInvitation(tenant.tenantId, { roles: selected, note: note.trim() || undefined, expiresInDays: days }));
      setNote('');
      onCreated();
    } catch {
      setError(t('members.actionFailed'));
    } finally {
      setBusy(false);
    }
  };

  const link = issued ? client.invitationLink(issued.token) : '';

  return (
    <section className="panel" aria-labelledby="invite-title">
      <div>
        <h2 id="invite-title">{t('invite.title')}</h2>
        <p className="hint">{t('invite.lead')}</p>
      </div>
      <AddForm label={t('invite.create')}>
        <form className="form" onSubmit={(e) => void submit(e)}>
          <fieldset className="roles">
            <legend>{t('invite.roles')}</legend>
            {allRoles.map((r) => (
              <label key={r} className="check">
                <input type="checkbox" checked={selected.includes(r)} onChange={() => toggle(r)} />
                {t(roleKey(r))}
              </label>
            ))}
          </fieldset>
          <div className="form-row">
            <label className="field">
              <span>{t('invite.note')}</span>
              <input type="text" maxLength={200} value={note} onChange={(e) => setNote(e.target.value)} />
            </label>
            <label className="field field--narrow">
              <span>{t('invite.days')}</span>
              <input type="number" min={1} max={30} value={days} onChange={(e) => setDays(Math.min(30, Math.max(1, Number(e.target.value) || 1)))} />
            </label>
          </div>
          {error && (
            <p className="notice" role="alert">
              {error}
            </p>
          )}
          <div>
            <button type="submit" className="button-primary" disabled={busy}>
              {t('invite.create')}
            </button>
          </div>
        </form>
      </AddForm>
      {issued && (
        <div className="issued" role="status">
          <p>{t('invite.created')}</p>
          <div className="issued__row">
            <input className="mono" readOnly value={link} aria-label={t('invite.created')} onFocus={(e) => e.target.select()} />
            <button
              type="button"
              className="button-secondary"
              onClick={() => {
                navigator.clipboard?.writeText(link).then(() => setCopied(true), () => setCopied(false));
              }}
            >
              {copied ? t('invite.copied') : t('invite.copy')}
            </button>
          </div>
          <p className="hint">
            {issued.roles.map((r) => t(roleKey(r))).join(', ')} · {t('invite.expires')}{' '}
            <time dateTime={issued.expiresAt}>{formatDateTime(new Date(issued.expiresAt))}</time>
          </p>
        </div>
      )}
    </section>
  );
}
