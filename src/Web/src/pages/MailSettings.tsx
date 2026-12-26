// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The mailbox the organisation sends its messages from (PSCP-158, docs/106). Settings are stored only after the mail
// server took a test message sent with them, so what is saved here worked at that moment. The password never comes back.
import { useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as mailboxApi from '../api/mailbox';
import type { MailSettings as Settings } from '../api/mailbox';
import { mailFailure } from '../components/OneTimeLink';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';

export type MailboxClient = Pick<typeof mailboxApi, 'getMailbox' | 'saveMailbox' | 'removeMailbox'>;

type Load = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: Settings };

const fields = ['host', 'port', 'startTls', 'userName', 'password', 'fromAddress', 'fromName', 'replyTo', 'testTo'];
const ports = [587, 25, 2525];

/** What to correct: a field of the form, or what the mail server said to the test message. */
export function mailboxProblem(e: unknown): MessageKey {
  if (!(e instanceof ApiError)) return 'session.error';
  if (e.status === 502) return mailFailure(e.code);
  const field = Object.keys(e.errors ?? {}).find((f) => fields.includes(f));
  return field ? (`mail.wrong.${field}` as MessageKey) : 'members.actionFailed';
}

export function MailSettings({ tenant, email, client = mailboxApi }: { tenant: Membership; email: string | null; client?: MailboxClient }) {
  const { t, formatDateTime, locale } = useI18n();
  const [load, setLoad] = useState<Load>({ kind: 'loading' });
  const [form, setForm] = useState({
    host: '',
    port: 587,
    startTls: true,
    userName: '',
    password: '',
    fromAddress: '',
    fromName: '',
    replyTo: '',
  });
  const [testTo, setTestTo] = useState(email ?? '');
  const [busy, setBusy] = useState(false);
  const [problem, setProblem] = useState<MessageKey | null>(null);
  const [savedTo, setSavedTo] = useState<string | null>(null);
  const [removing, setRemoving] = useState(false);

  const show = (value: Settings) => {
    const m = value.mailbox;
    setLoad({ kind: 'ready', value });
    setForm({
      host: m?.host ?? '',
      port: m?.port ?? 587,
      startTls: m?.startTls ?? true,
      userName: m?.userName ?? '',
      password: '',
      fromAddress: m?.fromAddress ?? '',
      fromName: m?.fromName ?? '',
      replyTo: m?.replyTo ?? '',
    });
  };

  useEffect(() => {
    const controller = new AbortController();
    client.getMailbox(tenant.tenantId, controller.signal).then(show, () => {
      if (!controller.signal.aborted) setLoad({ kind: 'failed' });
    });
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  const set = (change: Partial<typeof form>) => setForm((f) => ({ ...f, ...change }));

  const save = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setProblem(null);
    setSavedTo(null);
    try {
      show(
        await client.saveMailbox(tenant.tenantId, {
          host: form.host.trim(),
          port: form.port,
          startTls: form.startTls,
          userName: form.userName.trim() || undefined,
          password: form.password || undefined,
          fromAddress: form.fromAddress.trim(),
          fromName: form.fromName.trim() || undefined,
          replyTo: form.replyTo.trim() || undefined,
          testTo: testTo.trim(),
          language: locale,
        }),
      );
      setSavedTo(testTo.trim());
    } catch (error) {
      setProblem(mailboxProblem(error));
    } finally {
      setBusy(false);
    }
  };

  const remove = async () => {
    setProblem(null);
    setSavedTo(null);
    try {
      await client.removeMailbox(tenant.tenantId);
      if (load.kind === 'ready') show({ ...load.value, mailbox: null });
      setRemoving(false);
    } catch {
      setProblem('members.actionFailed');
    }
  };

  const value = load.kind === 'ready' ? load.value : null;
  const mailbox = value?.mailbox;
  const sameServer = !!mailbox?.passwordSet && mailbox.host === form.host.trim() && mailbox.port === form.port && mailbox.userName === form.userName.trim();

  return (
    <>
      <header className="page-header">
        <h1>{t('mail.title')}</h1>
        <p className="lead">{t('mail.lead')}</p>
      </header>

      <section className="panel" aria-labelledby="mail-title" aria-busy={load.kind === 'loading'}>
        <h2 id="mail-title">{t('mail.mailbox')}</h2>
        {load.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('mail.loadFailed')}
          </p>
        )}
        {value && (
          <>
            {mailbox ? (
              <p>
                <span className="status status-ok">{t('mail.stateOwn').replace('{address}', mailbox.fromAddress)}</span>{' '}
                <span className="hint">
                  {t('mail.checked')} <time dateTime={mailbox.updatedAt}>{formatDateTime(new Date(mailbox.updatedAt))}</time>
                </span>
              </p>
            ) : (
              <p>
                <span className={value.installationSender ? 'status status-ok' : 'status status-unknown'}>
                  {value.installationSender ? t('mail.stateInstallation').replace('{address}', value.installationSender) : t('mail.stateNone')}
                </span>
              </p>
            )}
            {!value.linksReady && <p className="notice">{t('mail.noPublicUrl')}</p>}

            <form className="form" onSubmit={(e) => void save(e)}>
              <div className="form-row">
                <label className="field">
                  <span>{t('mail.host')}</span>
                  <input
                    type="text"
                    required
                    maxLength={253}
                    placeholder="smtp.example.com"
                    autoCapitalize="none"
                    spellCheck={false}
                    value={form.host}
                    onChange={(e) => set({ host: e.target.value })}
                  />
                </label>
                <label className="field field--narrow">
                  <span>{t('mail.port')}</span>
                  <select value={form.port} onChange={(e) => set({ port: Number(e.target.value) })}>
                    {ports.map((p) => (
                      <option key={p} value={p}>
                        {p}
                      </option>
                    ))}
                  </select>
                </label>
              </div>
              <label className="check">
                <input type="checkbox" checked={form.startTls} onChange={(e) => set({ startTls: e.target.checked })} />
                {t('mail.startTls')}
              </label>
              <div className="form-row form-row--even">
                <label className="field">
                  <span>{t('mail.userName')}</span>
                  <input
                    type="text"
                    maxLength={254}
                    autoComplete="off"
                    autoCapitalize="none"
                    spellCheck={false}
                    value={form.userName}
                    onChange={(e) => set({ userName: e.target.value })}
                  />
                </label>
                <label className="field">
                  <span>{t('mail.password')}</span>
                  <input
                    type="password"
                    maxLength={500}
                    autoComplete="new-password"
                    placeholder={sameServer ? t('mail.passwordKept') : undefined}
                    value={form.password}
                    onChange={(e) => set({ password: e.target.value })}
                  />
                </label>
              </div>
              <p className="hint">{t('mail.passwordHint')}</p>
              <div className="form-row form-row--three">
                <label className="field">
                  <span>{t('mail.fromAddress')}</span>
                  <input
                    type="email"
                    required
                    maxLength={254}
                    placeholder="aftory@example.com"
                    value={form.fromAddress}
                    onChange={(e) => set({ fromAddress: e.target.value })}
                  />
                </label>
                <label className="field">
                  <span>{t('mail.fromName')}</span>
                  <input type="text" maxLength={100} placeholder={tenant.name} value={form.fromName} onChange={(e) => set({ fromName: e.target.value })} />
                </label>
                <label className="field">
                  <span>{t('mail.replyTo')}</span>
                  <input type="email" maxLength={254} value={form.replyTo} onChange={(e) => set({ replyTo: e.target.value })} />
                </label>
              </div>
              <label className="field">
                <span>{t('mail.testTo')}</span>
                <input type="email" required maxLength={254} value={testTo} onChange={(e) => setTestTo(e.target.value)} />
                <span className="hint">{t('mail.testHint')}</span>
              </label>
              {problem && (
                <p className="notice" role="alert">
                  {t(problem)}
                </p>
              )}
              {savedTo && (
                <p className="status status-ok" role="status">
                  {t('mail.saved').replace('{address}', savedTo)}
                </p>
              )}
              <div className="actions-row">
                <button type="submit" className="button-primary" disabled={busy}>
                  {t(busy ? 'mail.checking' : 'mail.save')}
                </button>
                {mailbox &&
                  (removing ? (
                    <>
                      <button type="button" className="button-danger" onClick={() => void remove()}>
                        {t('mail.removeConfirm')}
                      </button>
                      <button type="button" className="button-quiet" onClick={() => setRemoving(false)}>
                        {t('members.cancel')}
                      </button>
                    </>
                  ) : (
                    <button type="button" className="button-quiet" onClick={() => setRemoving(true)}>
                      {t('mail.remove')}
                    </button>
                  ))}
              </div>
            </form>
          </>
        )}
      </section>
    </>
  );
}
