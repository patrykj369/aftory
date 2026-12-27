// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as noticeApi from '../api/notices';
import { contactRoles, noticeLanguages, type ContactInput, type ContactRole, type NoticeLanguage, type SecurityContact } from '../api/notices';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { hasAnyRole, isLimited } from '../session/SessionProvider';
import { AddForm } from './AddForm';

export type ContactsClient = Pick<typeof noticeApi, 'listContacts' | 'addContact' | 'updateContact' | 'verifyContact' | 'setContactStatus' | 'removeContact'>;

type Action = { contact: SecurityContact; kind: 'verify' | 'block' | 'allow' | 'edit' | 'remove' };

/** What a contact's state means for notices: only active contacts confirmed within the validity period are written to. */
function contactState(c: SecurityContact): { tag: string; key: MessageKey } {
  if (c.status === 'do_not_contact') return { tag: 'tag--unknown', key: 'contacts.state.doNotContact' };
  if (c.current) return { tag: 'tag--verified', key: 'contacts.state.current' };
  if (c.verifiedAt) return { tag: 'tag--review', key: 'contacts.state.stale' };
  return { tag: 'tag--review', key: 'contacts.state.unverified' };
}

/**
 * A customer's security contacts (PSCP-092, docs/70 §2): who gets the organisation's security notices. Addresses are
 * shown in full only to people who keep them; others see a hint. A person confirms each address with a note.
 */
export function SecurityContactsPanel({
  tenant,
  customerId,
  archived = false,
  client = noticeApi,
}: {
  tenant: Membership;
  customerId: string;
  archived?: boolean;
  client?: ContactsClient;
}) {
  const { t, formatDateTime } = useI18n();
  const canWrite = hasAnyRole(tenant, 'administrator', 'security-manager', 'operator') && !isLimited(tenant);
  const [items, setItems] = useState<SecurityContact[] | null>(null);
  const [days, setDays] = useState(365);
  const [version, setVersion] = useState(0);
  const [action, setAction] = useState<Action | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    client.listContacts(tenant.tenantId, customerId, controller.signal).then(
      (r) => {
        setItems(r.items);
        setDays(r.validityDays);
      },
      () => !controller.signal.aborted && setItems([]),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, customerId, version]);

  const run = (call: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    return call().then(
      () => {
        setBusy(false);
        setAction(null);
        setVersion((v) => v + 1);
        return true;
      },
      (err: unknown) => {
        setBusy(false);
        setError(contactError(err, t));
        return false;
      },
    );
  };

  return (
    <section className="panel" aria-labelledby="security-contacts" aria-busy={items === null}>
      <div>
        <h2 id="security-contacts">
          {t('contacts.title')}
          {items && <span className="count">{items.length}</span>}
        </h2>
        <p className="hint">{t('contacts.lead').replace('{days}', String(days))}</p>
      </div>
      {items !== null && items.length === 0 && <p className="hint">{t('contacts.none')}</p>}
      {items !== null && items.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('contacts.name')}</th>
                <th scope="col">{t('contacts.address')}</th>
                <th scope="col">{t('contacts.state')}</th>
                {canWrite && <th scope="col">{t('notices.decide')}</th>}
              </tr>
            </thead>
            <tbody>
              {items.map((c) => {
                const state = contactState(c);
                return (
                  <tr key={c.id}>
                    <td data-label={t('contacts.name')}>
                      {c.name}
                      <span className="hint block">
                        {t(`contacts.role.${c.role}` as MessageKey)} · {t(`notices.lang.${c.language}` as MessageKey)}
                        {c.externalId && ` · ${t('contacts.fromCrm')}`}
                      </span>
                    </td>
                    <td data-label={t('contacts.address')} className="mono">
                      {c.email ?? c.hint}
                    </td>
                    <td data-label={t('contacts.state')}>
                      <span className={`tag tag--flush ${state.tag}`}>{t(state.key)}</span>
                      {c.verifiedAt && (
                        <span className="hint block">
                          {t('contacts.confirmedBy')
                            .replace('{name}', c.verifiedByName ?? '—')
                            .replace('{time}', formatDateTime(new Date(c.verifiedAt)))}
                        </span>
                      )}
                      {c.status === 'do_not_contact' && c.statusNote && <span className="hint block">{c.statusNote}</span>}
                    </td>
                    {canWrite && (
                      <td data-label={t('notices.decide')}>
                        <div className="actions-row">
                          {c.status === 'active' && !c.current && (
                            <button type="button" className="button-quiet" onClick={() => setAction({ contact: c, kind: 'verify' })}>
                              {t('contacts.confirm')}
                            </button>
                          )}
                          {c.status === 'active' && c.current && (
                            <button type="button" className="button-quiet" onClick={() => setAction({ contact: c, kind: 'verify' })}>
                              {t('contacts.reconfirm')}
                            </button>
                          )}
                          <button type="button" className="button-quiet" onClick={() => setAction({ contact: c, kind: 'edit' })}>
                            {t('contacts.edit')}
                          </button>
                          <button
                            type="button"
                            className="button-quiet"
                            onClick={() => setAction({ contact: c, kind: c.status === 'active' ? 'block' : 'allow' })}
                          >
                            {t(c.status === 'active' ? 'contacts.doNotContact' : 'contacts.allow')}
                          </button>
                          <button type="button" className="button-quiet" onClick={() => setAction({ contact: c, kind: 'remove' })}>
                            {t('contacts.remove')}
                          </button>
                        </div>
                      </td>
                    )}
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}

      {action && (action.kind === 'verify' || action.kind === 'block' || action.kind === 'allow') && (
        <NoteForm
          label={t(action.kind === 'verify' ? 'contacts.confirmNote' : action.kind === 'block' ? 'contacts.blockNote' : 'contacts.allowNote').replace(
            '{name}',
            action.contact.name,
          )}
          submit={t(action.kind === 'verify' ? 'contacts.confirm' : action.kind === 'block' ? 'contacts.doNotContact' : 'contacts.allow')}
          busy={busy}
          onCancel={() => setAction(null)}
          onSubmit={(note) =>
            run(() =>
              action.kind === 'verify'
                ? client.verifyContact(tenant.tenantId, action.contact.id, note)
                : client.setContactStatus(tenant.tenantId, action.contact.id, action.kind === 'block' ? 'do_not_contact' : 'active', note),
            )
          }
        />
      )}
      {action?.kind === 'remove' && (
        <div className="confirm" role="group" aria-labelledby="contact-remove">
          <p id="contact-remove">{t('contacts.removeConfirm').replace('{name}', action.contact.name)}</p>
          <div className="actions-row">
            <button
              type="button"
              className="button-danger"
              disabled={busy}
              onClick={() => void run(() => client.removeContact(tenant.tenantId, action.contact.id))}
            >
              {t('contacts.remove')}
            </button>
            <button type="button" className="button-quiet" onClick={() => setAction(null)}>
              {t('monitoring.cancel')}
            </button>
          </div>
        </div>
      )}
      {action?.kind === 'edit' && (
        <ContactForm
          key={action.contact.id}
          initial={action.contact}
          submit={t('base.save')}
          busy={busy}
          onCancel={() => setAction(null)}
          onSubmit={(input) =>
            run(() =>
              client.updateContact(tenant.tenantId, action.contact.id, {
                name: input.name,
                role: input.role,
                language: input.language,
                revision: action.contact.revision,
                ...(input.email !== '' && input.email !== (action.contact.email ?? '') ? { email: input.email } : {}),
              }),
            )
          }
        />
      )}
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      {canWrite && !archived && (
        <AddForm label={t('contacts.add')}>
          <ContactForm
            submit={t('contacts.addSubmit')}
            busy={busy}
            withVerification
            onSubmit={(input) => run(() => client.addContact(tenant.tenantId, customerId, input))}
          />
        </AddForm>
      )}
    </section>
  );
}

function contactError(err: unknown, t: (key: MessageKey) => string) {
  if (err instanceof ApiError) {
    if (err.status === 409 && (err.detail ?? '').includes('already')) return t('contacts.duplicate');
    if (err.status === 409) return t('notices.problem.changed');
    if (err.status === 400) return t('contacts.invalid');
  }
  return t('notices.actionFailed');
}

function NoteForm({
  label,
  submit,
  busy,
  onSubmit,
  onCancel,
}: {
  label: string;
  submit: string;
  busy: boolean;
  onSubmit: (note: string) => Promise<boolean>;
  onCancel: () => void;
}) {
  const { t } = useI18n();
  const [note, setNote] = useState('');
  const send = (e: FormEvent) => {
    e.preventDefault();
    if (note.trim() !== '') void onSubmit(note.trim());
  };
  return (
    <form className="form" onSubmit={send}>
      <label className="field">
        <span>{label}</span>
        <textarea rows={2} maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} required />
      </label>
      <div className="actions-row">
        <button type="submit" className="button-primary" disabled={busy || note.trim() === ''}>
          {submit}
        </button>
        <button type="button" className="button-quiet" onClick={onCancel}>
          {t('monitoring.cancel')}
        </button>
      </div>
    </form>
  );
}

function ContactForm({
  initial,
  submit,
  busy,
  withVerification = false,
  onSubmit,
  onCancel,
}: {
  initial?: SecurityContact;
  submit: string;
  busy: boolean;
  withVerification?: boolean;
  onSubmit: (input: ContactInput) => Promise<boolean>;
  onCancel?: () => void;
}) {
  const { t } = useI18n();
  const [name, setName] = useState(initial?.name ?? '');
  const [email, setEmail] = useState(initial?.email ?? '');
  const [role, setRole] = useState<ContactRole>(initial?.role ?? 'security');
  const [language, setLanguage] = useState<NoticeLanguage>(initial?.language ?? 'en');
  const [verified, setVerified] = useState(false);
  const [note, setNote] = useState('');

  const send = (e: FormEvent) => {
    e.preventDefault();
    const input: ContactInput = { name: name.trim(), email: email.trim(), role, language };
    if (withVerification && verified) {
      input.verified = true;
      input.verificationNote = note.trim();
    }
    void onSubmit(input).then((ok) => {
      if (ok && !initial) {
        setName('');
        setEmail('');
        setVerified(false);
        setNote('');
      }
    });
  };

  return (
    <form className="form" onSubmit={send}>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('contacts.name')}</span>
          <input value={name} onChange={(e) => setName(e.target.value)} maxLength={200} required />
        </label>
        <label className="field">
          <span>{t('contacts.address')}</span>
          <input
            type="email"
            className="mono"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            maxLength={254}
            required={!initial}
            placeholder={initial ? initial.hint : 'security@customer.example'}
          />
        </label>
      </div>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('contacts.role')}</span>
          <select value={role} onChange={(e) => setRole(e.target.value as ContactRole)}>
            {contactRoles.map((r) => (
              <option key={r} value={r}>
                {t(`contacts.role.${r}` as MessageKey)}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('notices.language')}</span>
          <select value={language} onChange={(e) => setLanguage(e.target.value as NoticeLanguage)}>
            {noticeLanguages.map((l) => (
              <option key={l} value={l}>
                {t(`notices.lang.${l}` as MessageKey)}
              </option>
            ))}
          </select>
        </label>
      </div>
      {withVerification && (
        <>
          <label className="check">
            <input type="checkbox" checked={verified} onChange={(e) => setVerified(e.target.checked)} />
            {t('contacts.verifiedNow')}
          </label>
          {verified && (
            <label className="field">
              <span>{t('contacts.verifiedHow')}</span>
              <input value={note} onChange={(e) => setNote(e.target.value)} maxLength={500} required />
            </label>
          )}
        </>
      )}
      {initial && <p className="hint">{t('contacts.editHint')}</p>}
      <div className="actions-row">
        <button type="submit" className="button-primary" disabled={busy || name.trim() === '' || (!initial && email.trim() === '')}>
          {submit}
        </button>
        {onCancel && (
          <button type="button" className="button-quiet" onClick={onCancel}>
            {t('monitoring.cancel')}
          </button>
        )}
      </div>
    </form>
  );
}
