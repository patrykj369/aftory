// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { AddForm } from '../components/AddForm';
import { Fragment, useCallback, useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import * as identityApi from '../api/identity';
import { roles as allRoles, type IssuedInvitation, type Member, type Membership, type PasswordLink, type PendingInvitation, type Role } from '../api/identity';
import * as productsApi from '../api/products';
import { ProductLimitField, useAllProducts, useLimitText, type ProductAccessApi, type ProductChoice } from '../components/ProductAccess';
import { OneTimeLink } from '../components/OneTimeLink';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { hasAnyRole } from '../session/SessionProvider';
import { IdpMapping, type IdpMappingApi } from './IdpMapping';

type Api = Pick<
  typeof identityApi,
  | 'listMembers'
  | 'listInvitations'
  | 'createInvitation'
  | 'revokeMember'
  | 'changeRoles'
  | 'changeProducts'
  | 'renewInvitation'
  | 'withdrawInvitation'
  | 'invitationLink'
  | 'issuePasswordLink'
  | 'passwordLink'
> &
  IdpMappingApi &
  ProductAccessApi;

const defaultClient: Api = { ...identityApi, listProducts: productsApi.listProducts };

type Load<T> = { kind: 'loading' } | { kind: 'ready'; value: T } | { kind: 'failed' };

const roleKey = (r: Role) => `role.${r}` as MessageKey;

const sameSet = (a: string[] | null | undefined, b: string[] | null | undefined) =>
  a && b ? a.length === b.length && a.every((x) => b.includes(x)) : !a && !b;

export function Members({
  tenant,
  currentUserId,
  onOwnRolesChanged,
  client = defaultClient,
}: {
  tenant: Membership;
  currentUserId: string;
  /** The rest of the page shows what the signed-in person may do, so it has to learn about new roles. */
  onOwnRolesChanged?: () => void;
  client?: Api;
}) {
  const { t, formatDateTime, locale } = useI18n();
  const isAdmin = hasAnyRole(tenant, 'administrator');
  const [members, setMembers] = useState<Load<Member[]>>({ kind: 'loading' });
  const [pending, setPending] = useState<Load<PendingInvitation[]>>({ kind: 'loading' });
  const [version, setVersion] = useState(0);
  const [confirming, setConfirming] = useState<string | null>(null);
  const [editing, setEditing] = useState<string | null>(null);
  const [saved, setSaved] = useState(false);
  const [link, setLink] = useState<PasswordLink | null>(null);
  const [renewed, setRenewed] = useState<IssuedInvitation | null>(null);
  const [pendingError, setPendingError] = useState(false);
  const [actionError, setActionError] = useState<string | null>(null);
  const products = useAllProducts(tenant.tenantId, client, true);
  const limitText = useLimitText(products);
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

  const newPassword = async (userId: string) => {
    setActionError(null);
    setLink(null);
    try {
      setLink(await client.issuePasswordLink(tenant.tenantId, userId, locale));
    } catch (e) {
      setActionError(t(e instanceof ApiError && e.code === 'other_organisation' ? 'members.otherOrganisation' : 'members.actionFailed'));
    }
  };

  const changeAccess = async (member: Member, next: Role[], limit: string[] | null) => {
    const { userId } = member;
    setActionError(null);
    try {
      const roles = async () => {
        if (!sameSet(member.roles, next)) await client.changeRoles(tenant.tenantId, userId, next);
      };
      const wanted = next.includes('administrator') ? null : limit;
      // An administrator has no limit, so the role goes first; otherwise the limit does, and new roles never meet the old, wider access.
      if (member.roles.includes('administrator')) await roles();
      if (!next.includes('administrator') && !sameSet(member.productIds, wanted)) await client.changeProducts(tenant.tenantId, userId, wanted);
      if (!member.roles.includes('administrator')) await roles();
      setEditing(null);
      setSaved(true);
      reload();
      if (userId === currentUserId) onOwnRolesChanged?.();
    } catch (e) {
      setActionError(e instanceof ApiError && e.status === 409 ? t('members.lastAdmin') : t('members.actionFailed'));
    }
  };

  const onPending = async (work: () => Promise<IssuedInvitation | undefined>) => {
    setPendingError(false);
    setRenewed(null);
    setConfirming(null);
    try {
      setRenewed((await work()) ?? null);
    } catch {
      setPendingError(true);
    }
    reload();
  };

  const linkOwner = members.kind === 'ready' ? members.value.find((m) => m.userId === link?.userId) : undefined;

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
        {saved && !actionError && (
          <p className="hint" role="status">
            {t('members.rolesSaved')}
          </p>
        )}
        {members.kind === 'ready' && (
          <div className="table-wrap">
            <table className="table table--stack">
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
                  <Fragment key={m.userId}>
                    <tr className={m.status === 'revoked' ? 'is-muted' : undefined}>
                      <td data-label={t('members.name')}>
                        {m.displayName ?? '—'}
                        {m.userId === currentUserId && <span className="tag">{t('members.you')}</span>}
                      </td>
                      <td data-label={t('members.email')} className="mono">
                        {m.email ?? '—'}
                        {m.login && m.login !== m.email && (
                          <div className="hint">
                            {t('invite.login')}: {m.login}
                          </div>
                        )}
                        {m.signsInWith === 'password' && <span className="tag">{t('members.ownPassword')}</span>}
                        {m.signsInWith === 'domain' && <span className="tag">{t('members.domainAccount')}</span>}
                      </td>
                      <td data-label={t('members.roles')}>
                        {m.roles.map((r) => t(roleKey(r))).join(', ')}
                        {m.source === 'idp-mapping' && <span className="tag">{t('members.fromIdp')}</span>}
                        {m.productIds && (
                          <div className="hint">
                            {t('access.only')} {limitText(m.productIds)}
                          </div>
                        )}
                      </td>
                      <td data-label={t('members.status')}>
                        {m.status === 'active' ? (
                          <>
                            <span className="status status-ok">{t('members.active')}</span>
                            {m.lockedUntil && (
                              <span className="hint">
                                {' '}
                                {t('members.locked')} <time dateTime={m.lockedUntil}>{formatDateTime(new Date(m.lockedUntil))}</time>
                              </span>
                            )}
                          </>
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
                              <>
                                <button
                                  type="button"
                                  className="button-quiet"
                                  aria-expanded={editing === m.userId}
                                  onClick={() => {
                                    setSaved(false);
                                    setActionError(null);
                                    setEditing(editing === m.userId ? null : m.userId);
                                  }}
                                >
                                  {t('members.changeRoles')}
                                </button>
                                {m.signsInWith === 'password' && (
                                  <button type="button" className="button-quiet" onClick={() => void newPassword(m.userId)}>
                                    {t('members.passwordLink')}
                                  </button>
                                )}
                                <button type="button" className="button-quiet" onClick={() => setConfirming(m.userId)}>
                                  {t('members.revoke')}
                                </button>
                              </>
                            ))}
                        </td>
                      )}
                    </tr>
                    {editing === m.userId && (
                      <tr>
                        <td colSpan={5}>
                          <AccessForm member={m} products={products} onSave={(next, limit) => changeAccess(m, next, limit)} onCancel={() => setEditing(null)} />
                        </td>
                      </tr>
                    )}
                  </Fragment>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {linkOwner && link && (
          <OneTimeLink
            label={t('members.passwordLinkFor').replace('{name}', linkOwner.displayName ?? linkOwner.email ?? '—')}
            link={client.passwordLink(link.token)}
            mail={link.mail}
          />
        )}
      </section>

      {isAdmin && <InviteForm tenant={tenant} client={client} products={products} onCreated={reload} />}

      <IdpMapping tenant={tenant} client={client} products={products} onSaved={reload} />

      <section className="panel" aria-labelledby="pending-title">
        <h2 id="pending-title">{t('invite.pending')}</h2>
        {pending.kind === 'ready' && pending.value.length === 0 && <p className="hint">{t('invite.noPending')}</p>}
        {pending.kind === 'ready' && pending.value.length > 0 && (
          <ul className="plain-list">
            {pending.value.map((i) => (
              <li key={i.id}>
                {i.person && (
                  <span>
                    <strong>{`${i.person.firstName} ${i.person.lastName}`}</strong>{' '}
                    <span className="mono">{i.person.login === i.person.email ? i.person.email : `${i.person.login} · ${i.person.email}`}</span>
                    {' · '}
                  </span>
                )}
                <span>{i.roles.map((r) => t(roleKey(r))).join(', ')}</span>
                {i.productIds && (
                  <span>
                    {' · '}
                    {t('access.only')} {limitText(i.productIds)}
                  </span>
                )}
                {i.note && <span className="hint"> · {i.note}</span>}
                <span className="hint">
                  {' '}
                  · {t(i.expired ? 'invite.expired' : 'invite.expires')} <time dateTime={i.expiresAt}>{formatDateTime(new Date(i.expiresAt))}</time>
                </span>
                {isAdmin && (
                  <div className="actions-row">
                    {confirming === i.id ? (
                      <>
                        <button type="button" className="button-danger" onClick={() => void onPending(() => client.withdrawInvitation(tenant.tenantId, i.id))}>
                          {t('invite.withdrawConfirm')}
                        </button>
                        <button type="button" className="button-quiet" onClick={() => setConfirming(null)}>
                          {t('members.cancel')}
                        </button>
                      </>
                    ) : (
                      <>
                        <button
                          type="button"
                          className="button-quiet"
                          onClick={() => void onPending(() => client.renewInvitation(tenant.tenantId, i.id, locale))}
                        >
                          {t('invite.renew')}
                        </button>
                        <button type="button" className="button-quiet" onClick={() => setConfirming(i.id)}>
                          {t('invite.withdraw')}
                        </button>
                      </>
                    )}
                  </div>
                )}
              </li>
            ))}
          </ul>
        )}
        {pendingError && (
          <p className="notice" role="alert">
            {t('members.actionFailed')}
          </p>
        )}
        {renewed && <IssuedLink issued={renewed} link={client.invitationLink(renewed.token)} />}
      </section>
    </>
  );
}

function AccessForm({
  member,
  products,
  onSave,
  onCancel,
}: {
  member: Member;
  products: ProductChoice[] | 'failed' | null;
  onSave: (next: Role[], limit: string[] | null) => Promise<void>;
  onCancel: () => void;
}) {
  const { t } = useI18n();
  const [selected, setSelected] = useState<Role[]>(member.roles);
  const [limit, setLimit] = useState<string[] | null>(member.productIds ?? null);
  const [busy, setBusy] = useState(false);
  if (member.source === 'idp-mapping') return <p className="hint">{t('members.managedByIdp')}</p>;
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    await onSave(
      allRoles.filter((r) => selected.includes(r)),
      limit,
    );
    setBusy(false);
  };
  return (
    <form className="form" onSubmit={(e) => void submit(e)}>
      <fieldset className="roles">
        <legend>{t('members.rolesFor').replace('{name}', member.displayName ?? member.email ?? '—')}</legend>
        {allRoles.map((r) => (
          <label key={r} className="check">
            <input
              type="checkbox"
              checked={selected.includes(r)}
              onChange={(e) => setSelected((s) => (e.target.checked ? [...s, r] : s.filter((x) => x !== r)))}
            />
            {t(roleKey(r))}
          </label>
        ))}
      </fieldset>
      <p className="hint">{t('members.rolesHint')}</p>
      {selected.length === 0 && <p className="hint">{t('invite.pickRole')}</p>}
      <ProductLimitField value={limit} products={products} administrator={selected.includes('administrator')} onChange={setLimit} />
      <div className="actions-row">
        <button type="submit" className="button-primary" disabled={busy || selected.length === 0 || (limit?.length === 0 && !selected.includes('administrator'))}>
          {t('members.saveRoles')}
        </button>
        <button type="button" className="button-quiet" onClick={onCancel}>
          {t('members.cancel')}
        </button>
      </div>
    </form>
  );
}

/** The link of an invitation, whom it is for and whether it also went out by e-mail. */
function IssuedLink({ issued, link }: { issued: IssuedInvitation; link: string }) {
  const { t, formatDateTime } = useI18n();
  const { person } = issued;
  return (
    <OneTimeLink
      label={person ? t('invite.createdFor').replace('{name}', `${person.firstName} ${person.lastName}`) : t('invite.created')}
      link={link}
      mail={issued.mail}
    >
      {issued.roles.map((r) => t(roleKey(r))).join(', ')} · {t('invite.expires')}{' '}
      <time dateTime={issued.expiresAt}>{formatDateTime(new Date(issued.expiresAt))}</time>
      {issued.hasAccount && ` · ${t('invite.hasAccount')}`}
    </OneTimeLink>
  );
}

const nobody = { firstName: '', lastName: '', email: '' };

function inviteProblem(e: unknown): MessageKey {
  if (e instanceof ApiError) {
    if (e.code === 'login_taken') return 'invite.loginTaken';
    if (e.code === 'already_invited') return 'invite.alreadyInvited';
    if (e.errors?.email) return 'password.loginInvalid';
    if (e.errors?.login) return 'invite.loginInvalid';
    if (e.errors?.firstName || e.errors?.lastName) return 'password.nameInvalid';
  }
  return 'members.actionFailed';
}

function InviteForm({
  tenant,
  client,
  products,
  onCreated,
}: {
  tenant: Membership;
  client: Api;
  products: ProductChoice[] | 'failed' | null;
  onCreated: () => void;
}) {
  const { t, locale } = useI18n();
  const [person, setPerson] = useState(nobody);
  // Until somebody types a login, it is the e-mail address.
  const [ownLogin, setOwnLogin] = useState<string | null>(null);
  const [selected, setSelected] = useState<Role[]>(['viewer']);
  const [limit, setLimit] = useState<string[] | null>(null);
  const [note, setNote] = useState('');
  const [days, setDays] = useState(7);
  const [error, setError] = useState<string | null>(null);
  const [issued, setIssued] = useState<IssuedInvitation | null>(null);
  const [busy, setBusy] = useState(false);

  const toggle = (r: Role) => setSelected((s) => (s.includes(r) ? s.filter((x) => x !== r) : [...s, r]));

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    if (selected.length === 0) {
      setError(t('invite.pickRole'));
      return;
    }
    const chosen = selected.includes('administrator') ? null : limit;
    if (chosen?.length === 0) {
      setError(t('access.pick'));
      return;
    }
    setBusy(true);
    try {
      setIssued(
        await client.createInvitation(tenant.tenantId, {
          firstName: person.firstName.trim(),
          lastName: person.lastName.trim(),
          email: person.email.trim(),
          login: ownLogin?.trim() || undefined,
          roles: selected,
          productIds: chosen ?? undefined,
          note: note.trim() || undefined,
          expiresInDays: days,
          language: locale,
        }),
      );
      setPerson(nobody);
      setOwnLogin(null);
      setNote('');
      setLimit(null);
      onCreated();
    } catch (e) {
      setIssued(null);
      setError(t(inviteProblem(e)));
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="panel" aria-labelledby="invite-title">
      <div>
        <h2 id="invite-title">{t('invite.title')}</h2>
        <p className="hint">{t('invite.lead')}</p>
      </div>
      <AddForm label={t('invite.create')}>
        <form className="form" onSubmit={(e) => void submit(e)}>
          <div className="form-row form-row--even">
            <label className="field">
              <span>{t('invite.firstName')}</span>
              <input
                type="text"
                required
                maxLength={99}
                autoComplete="off"
                value={person.firstName}
                onChange={(e) => setPerson({ ...person, firstName: e.target.value })}
              />
            </label>
            <label className="field">
              <span>{t('invite.lastName')}</span>
              <input
                type="text"
                required
                maxLength={99}
                autoComplete="off"
                value={person.lastName}
                onChange={(e) => setPerson({ ...person, lastName: e.target.value })}
              />
            </label>
          </div>
          <div className="form-row form-row--even">
            <label className="field">
              <span>{t('password.login')}</span>
              <input
                type="email"
                required
                maxLength={254}
                autoComplete="off"
                value={person.email}
                onChange={(e) => setPerson({ ...person, email: e.target.value })}
              />
            </label>
            <label className="field">
              <span>{t('invite.login')}</span>
              <input
                type="text"
                required
                maxLength={254}
                autoComplete="off"
                autoCapitalize="none"
                spellCheck={false}
                value={ownLogin ?? person.email}
                onChange={(e) => setOwnLogin(e.target.value)}
              />
              <span className="hint">{t('invite.loginHint')}</span>
            </label>
          </div>
          <fieldset className="roles">
            <legend>{t('invite.roles')}</legend>
            {allRoles.map((r) => (
              <label key={r} className="check">
                <input type="checkbox" checked={selected.includes(r)} onChange={() => toggle(r)} />
                {t(roleKey(r))}
              </label>
            ))}
          </fieldset>
          <ProductLimitField value={limit} products={products} administrator={selected.includes('administrator')} onChange={setLimit} />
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
      {issued && <IssuedLink issued={issued} link={client.invitationLink(issued.token)} />}
    </section>
  );
}
