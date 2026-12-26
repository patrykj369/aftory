// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useState } from 'react';
import * as identityApi from '../api/identity';
import { Gate } from '../components/Gate';
import { PasswordField, Refusal, useSending, useSignInMethods, type PasswordClient } from '../components/PasswordForms';
import { useI18n } from '../i18n/I18nProvider';
import { Link, navigate } from '../router';
import { useSession } from '../session/SessionProvider';

/** The token leaves the address bar at once; a reload then needs the link again, which still works until it is used. */
function takeToken(): string | null {
  const token = new URLSearchParams(window.location.hash.slice(1)).get('token');
  if (token) window.history.replaceState(null, '', '/new-password');
  return token;
}

/** Where a one-time link from an administrator leads (PSCP-155): a new password, and straight into the application. */
export function NewPassword({ client = identityApi }: { client?: Pick<PasswordClient, 'fetchSignInMethods' | 'resetPassword'> }) {
  const { t } = useI18n();
  const { refresh } = useSession();
  const [token] = useState(takeToken);
  const [password, setPassword] = useState('');
  const min = useSignInMethods(client)?.passwordMinLength ?? 15;
  const { busy, refused, send } = useSending();
  return (
    <Gate title={t('password.newTitle')}>
      {token ? (
        <form
          className="form gate__form"
          onSubmit={send(async () => {
            await client.resetPassword(token, password);
            refresh();
            navigate('/', { replace: true });
          })}
        >
          <PasswordField
            label={t('password.new')}
            value={password}
            onChange={setPassword}
            autoComplete="new-password"
            hint={t('password.rule').replace('{min}', String(min))}
          />
          <Refusal text={refused} min={min} />
          <button type="submit" className="button-primary" disabled={busy}>
            {t('password.saveAndEnter')}
          </button>
        </form>
      ) : (
        <>
          <p className="notice" role="alert">
            {t('password.linkMissing')}
          </p>
          <Link href="/">{t('missing.home')}</Link>
        </>
      )}
    </Gate>
  );
}

/** The signed-in person's own password. */
export function MyPassword({ client = identityApi }: { client?: Pick<PasswordClient, 'fetchSignInMethods' | 'changePassword'> }) {
  const { t } = useI18n();
  const [current, setCurrent] = useState('');
  const [password, setPassword] = useState('');
  const [saved, setSaved] = useState(false);
  const min = useSignInMethods(client)?.passwordMinLength ?? 15;
  const { busy, refused, send } = useSending();
  return (
    <>
      <header className="page-header">
        <h1>{t('password.mine')}</h1>
        <p className="lead">{t('password.mineLead')}</p>
      </header>
      <section className="panel" aria-label={t('password.mine')}>
        <form
          className="form form--narrow"
          onSubmit={send(async () => {
            setSaved(false);
            await client.changePassword(current, password);
            setCurrent('');
            setPassword('');
            setSaved(true);
          })}
        >
          <PasswordField label={t('password.current')} value={current} onChange={setCurrent} autoComplete="current-password" />
          <PasswordField
            label={t('password.new')}
            value={password}
            onChange={setPassword}
            autoComplete="new-password"
            hint={t('password.rule').replace('{min}', String(min))}
          />
          <Refusal text={refused} min={min} />
          {saved && (
            <p className="hint" role="status">
              {t('password.saved')}
            </p>
          )}
          <button type="submit" className="button-primary" disabled={busy}>
            {t('password.change')}
          </button>
        </form>
      </section>
    </>
  );
}
