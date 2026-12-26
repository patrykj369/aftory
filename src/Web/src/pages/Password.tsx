// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useState } from 'react';
import * as identityApi from '../api/identity';
import type { Me } from '../api/identity';
import { Gate } from '../components/Gate';
import { PasswordField, Refusal, passwordProblem, useSending, useSignInMethods, type PasswordClient } from '../components/PasswordForms';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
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

type MineClient = Pick<PasswordClient, 'fetchSignInMethods' | 'changePassword' | 'linkDomain' | 'leaveDomain'>;

/** How the signed-in person gets in: their own password, or the domain account theirs is linked to (PSCP-156). */
export function MyPassword({ user, client = identityApi }: { user: Me['user']; client?: MineClient }) {
  const { t } = useI18n();
  const { refresh } = useSession();
  const methods = useSignInMethods(client);
  const min = methods?.passwordMinLength ?? 15;
  const [done, setDone] = useState<MessageKey | null>(null);
  const finished = (text: MessageKey) => {
    setDone(text);
    refresh();
  };
  return (
    <>
      <header className="page-header">
        <h1>{t('password.mine')}</h1>
        <p className="lead">{t(user.domainAccount ? 'domain.mineLead' : 'password.mineLead').replace('{account}', user.domainAccount ?? '')}</p>
      </header>
      {done && (
        <p className="hint" role="status">
          {t(done)}
        </p>
      )}
      {user.domainAccount ? (
        methods?.password && <LeaveDomain min={min} client={client} onDone={() => finished('domain.left')} />
      ) : (
        <>
          <ChangePassword min={min} client={client} onDone={() => finished('password.saved')} />
          {methods?.domain && <LinkDomain client={client} onDone={() => finished('domain.linked')} />}
        </>
      )}
    </>
  );
}

function ChangePassword({ min, client, onDone }: { min: number; client: MineClient; onDone: () => void }) {
  const { t } = useI18n();
  const [current, setCurrent] = useState('');
  const [password, setPassword] = useState('');
  const { busy, refused, send } = useSending();
  return (
    <section className="panel" aria-labelledby="change-title">
      <h2 id="change-title">{t('password.change')}</h2>
      <form
        className="form form--narrow"
        onSubmit={send(async () => {
          await client.changePassword(current, password);
          setCurrent('');
          setPassword('');
          onDone();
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
        <button type="submit" className="button-primary" disabled={busy}>
          {t('password.change')}
        </button>
      </form>
    </section>
  );
}

function LinkDomain({ client, onDone }: { client: MineClient; onDone: () => void }) {
  const { t } = useI18n();
  const [login, setLogin] = useState('');
  const [windows, setWindows] = useState('');
  const [current, setCurrent] = useState('');
  const { busy, refused, send } = useSending();
  return (
    <section className="panel" aria-labelledby="link-title">
      <div>
        <h2 id="link-title">{t('domain.link')}</h2>
        <p className="hint">{t('domain.linkLead')}</p>
      </div>
      <form className="form form--narrow" onSubmit={send(() => client.linkDomain(current, login, windows).then(onDone))}>
        <label className="field">
          <span>{t('domain.login')}</span>
          <input
            type="text"
            required
            maxLength={254}
            autoComplete="off"
            autoCapitalize="none"
            spellCheck={false}
            value={login}
            onChange={(e) => setLogin(e.target.value)}
          />
        </label>
        <PasswordField label={t('domain.password')} value={windows} onChange={setWindows} autoComplete="current-password" />
        <PasswordField label={t('domain.aftoryPassword')} value={current} onChange={setCurrent} autoComplete="current-password" />
        <Refusal text={refused} />
        <button type="submit" className="button-secondary" disabled={busy}>
          {t('domain.linkButton')}
        </button>
      </form>
    </section>
  );
}

function LeaveDomain({ min, client, onDone }: { min: number; client: MineClient; onDone: () => void }) {
  const { t } = useI18n();
  const [windows, setWindows] = useState('');
  const [password, setPassword] = useState('');
  const { busy, refused, send } = useSending((e) => (passwordProblem(e) === 'password.currentWrong' ? 'domain.refused' : passwordProblem(e)));
  return (
    <section className="panel" aria-labelledby="leave-title">
      <div>
        <h2 id="leave-title">{t('domain.leave')}</h2>
        <p className="hint">{t('domain.leaveLead')}</p>
      </div>
      <form className="form form--narrow" onSubmit={send(() => client.leaveDomain(windows, password).then(onDone))}>
        <PasswordField label={t('domain.password')} value={windows} onChange={setWindows} autoComplete="current-password" />
        <PasswordField
          label={t('password.new')}
          value={password}
          onChange={setPassword}
          autoComplete="new-password"
          hint={t('password.rule').replace('{min}', String(min))}
        />
        <Refusal text={refused} min={min} />
        <button type="submit" className="button-secondary" disabled={busy}>
          {t('domain.leaveButton')}
        </button>
      </form>
    </section>
  );
}
