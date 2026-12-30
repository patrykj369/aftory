// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type FormEvent } from 'react';
import * as alertApi from '../api/alerts';
import type { AlertContact } from '../api/alerts';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';

export type MyAlertsClient = Pick<
  typeof alertApi,
  'listContacts' | 'setContact' | 'confirmContact' | 'testContact' | 'removeContact' | 'getPreferences' | 'setPreferences'
>;

type Load<T> = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: T };

const contactChannels = ['email', 'sms'] as const;
type ContactChannel = (typeof contactChannels)[number];
const preferenceChannels = ['email', 'sms', 'webhook'] as const;

/**
 * A person's own alert channels (PSCP-091, docs/69 §4): the e-mail address and phone number they confirmed with a code,
 * and which channels they accept in this organisation. In-app alerts are always on. Addresses are stored encrypted and
 * shown only as a hint.
 */
export function MyAlerts({ tenant, client = alertApi }: { tenant: Membership; client?: MyAlertsClient }) {
  const { t } = useI18n();
  const [contacts, setContacts] = useState<Load<AlertContact[]>>({ kind: 'loading' });
  const [prefs, setPrefs] = useState<Load<string[]>>({ kind: 'loading' });
  const [version, setVersion] = useState(0);
  const [message, setMessage] = useState<{ text: string; error: boolean } | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    const s = controller.signal;
    client.listContacts(s).then(
      (r) => setContacts({ kind: 'ready', value: r.items }),
      () => !s.aborted && setContacts({ kind: 'failed' }),
    );
    client.getPreferences(tenant.tenantId, s).then(
      (r) => setPrefs({ kind: 'ready', value: r.channels }),
      () => !s.aborted && setPrefs({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, version]);

  /** Says whether it worked, so that a refused entry stays in its field to be corrected. */
  const run = (call: Promise<unknown>, ok: string): Promise<boolean> => {
    setBusy(true);
    setMessage(null);
    return call.then(
      () => {
        setBusy(false);
        setMessage({ text: ok, error: false });
        setVersion((v) => v + 1);
        return true;
      },
      (err: unknown) => {
        setBusy(false);
        const text =
          err instanceof ApiError && err.errors
            ? Object.values(err.errors).flat().join(' ')
            : err instanceof ApiError && err.status === 409
              ? t('myAlerts.unavailable')
              : t('myAlerts.failed');
        setMessage({ text, error: true });
        return false;
      },
    );
  };

  const togglePreference = (channel: string) => {
    if (prefs.kind !== 'ready') return;
    const next = prefs.value.includes(channel) ? prefs.value.filter((c) => c !== channel) : [...prefs.value, channel];
    void run(client.setPreferences(tenant.tenantId, next), t('myAlerts.prefsSaved'));
  };

  return (
    <>
      <header className="page-header">
        <h1>{t('myAlerts.title')}</h1>
        <p className="lead">{t('myAlerts.lead')}</p>
      </header>
      {message && (
        <p className="notice" role={message.error ? 'alert' : 'status'}>
          {message.text}
        </p>
      )}

      <section className="panel" aria-labelledby="my-contacts">
        <h2 id="my-contacts">{t('myAlerts.contacts')}</h2>
        <p className="hint">{t('myAlerts.contactsHint')}</p>
        {contacts.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
        {contacts.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {contacts.kind === 'ready' &&
          contactChannels.map((channel) => (
            <ContactRow
              key={channel}
              channel={channel}
              contact={contacts.value.find((c) => c.channel === channel)}
              busy={busy}
              onSet={(address) => run(client.setContact(channel, address), t('myAlerts.codeSent'))}
              onConfirm={(code) => run(client.confirmContact(channel, code), t('myAlerts.confirmed'))}
              onTest={() => void run(client.testContact(channel), t('myAlerts.testSent'))}
              onRemove={() => void run(client.removeContact(channel), t('myAlerts.removed'))}
            />
          ))}
      </section>

      <section className="panel" aria-labelledby="my-prefs">
        <h2 id="my-prefs">{t('myAlerts.prefs')}</h2>
        <p className="hint">{t('myAlerts.prefsHint').replace('{tenant}', tenant.name)}</p>
        {prefs.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {prefs.kind === 'ready' && (
          <fieldset className="roles">
            <legend className="visually-hidden">{t('myAlerts.prefs')}</legend>
            <label className="check">
              <input type="checkbox" checked disabled />
              {t('alerts.channel.in_app')}
              <span className="observation__sub">{t('myAlerts.inAppAlways')}</span>
            </label>
            {preferenceChannels.map((c) => (
              <label key={c} className="check">
                <input type="checkbox" checked={prefs.value.includes(c)} disabled={busy} onChange={() => togglePreference(c)} />
                {t(`alerts.channel.${c}` as MessageKey)}
              </label>
            ))}
          </fieldset>
        )}
      </section>
    </>
  );
}

function ContactRow(props: {
  channel: ContactChannel;
  contact: AlertContact | undefined;
  busy: boolean;
  onSet: (address: string) => Promise<boolean>;
  onConfirm: (code: string) => Promise<boolean>;
  onTest: () => void;
  onRemove: () => void;
}) {
  const { t } = useI18n();
  const { channel, contact: entry } = props;
  // The server lists every channel, also one without an address: only a hint or a waiting code means there is one.
  const contact = entry && (entry.hint || entry.codePending) ? entry : undefined;
  const [address, setAddress] = useState('');
  const [code, setCode] = useState('');
  const label = t(`alerts.channel.${channel}` as MessageKey);

  const submitAddress = (e: FormEvent) => {
    e.preventDefault();
    void props.onSet(address.trim()).then((ok) => ok && setAddress(''));
  };
  const submitCode = (e: FormEvent) => {
    e.preventDefault();
    void props.onConfirm(code.trim()).then((ok) => ok && setCode(''));
  };

  return (
    <div className="observation">
      <h3>{label}</h3>
      {contact ? (
        <p>
          <span className="mono">{contact.hint}</span>{' '}
          <span className={`tag tag--flush ${contact.verifiedAt ? 'tag--verified' : 'tag--review'}`}>
            {t(contact.verifiedAt ? 'myAlerts.verified' : 'myAlerts.notVerified')}
          </span>
        </p>
      ) : (
        <p className="hint">{t('myAlerts.noContact')}</p>
      )}
      {entry && !entry.available && <p className="hint">{t('myAlerts.channelOff')}</p>}
      {contact?.codePending && (
        <form className="form-inline" onSubmit={submitCode}>
          <label className="field field--narrow">
            <span>{t('myAlerts.code')}</span>
            <input
              value={code}
              inputMode="numeric"
              autoComplete="one-time-code"
              pattern="[0-9]{6}"
              maxLength={6}
              onChange={(e) => setCode(e.target.value)}
              required
            />
          </label>
          <button type="submit" className="button-primary" disabled={props.busy || code.trim().length !== 6}>
            {t('myAlerts.confirm')}
          </button>
        </form>
      )}
      <form className="form-inline" onSubmit={submitAddress}>
        <label className="field field--address">
          <span>{t(channel === 'email' ? 'myAlerts.email' : 'myAlerts.phone')}</span>
          <input
            type={channel === 'email' ? 'email' : 'tel'}
            value={address}
            autoComplete={channel === 'email' ? 'email' : 'tel'}
            placeholder={channel === 'sms' ? '+48…' : undefined}
            onChange={(e) => setAddress(e.target.value)}
            required
          />
        </label>
        <button type="submit" className="button-secondary" disabled={props.busy || address.trim() === ''}>
          {t(contact ? 'myAlerts.change' : 'myAlerts.add')}
        </button>
      </form>
      {contact && (
        <div className="actions-row">
          {contact.verifiedAt && contact.available && (
            <button type="button" className="button-quiet" disabled={props.busy} onClick={props.onTest}>
              {t('myAlerts.test')}
            </button>
          )}
          <button type="button" className="button-quiet" disabled={props.busy} onClick={props.onRemove}>
            {t('myAlerts.remove')}
          </button>
        </div>
      )}
    </div>
  );
}
