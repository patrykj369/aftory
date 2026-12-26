// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Signing in with an account kept in Aftory (PSCP-155, docs/105). What a password must be is decided on the server; the
// page says the length beforehand and shows the server's answer.
import { useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import * as identityApi from '../api/identity';
import type { InvitedPerson, SignInMethods } from '../api/identity';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';

export type PasswordClient = Pick<
  typeof identityApi,
  'fetchSignInMethods' | 'openInvitation' | 'signInWithPassword' | 'registerWithInvitation' | 'resetPassword' | 'changePassword' | 'linkDomain' | 'leaveDomain'
>;

/** Null until known. When the question fails, the page offers what it always did: the identity provider. */
export function useSignInMethods(client: Pick<PasswordClient, 'fetchSignInMethods'> = identityApi): SignInMethods | null {
  const [methods, setMethods] = useState<SignInMethods | null>(null);
  useEffect(() => {
    const controller = new AbortController();
    client.fetchSignInMethods(controller.signal).then(setMethods, () => {
      if (!controller.signal.aborted) setMethods({ provider: true, password: false, passwordMinLength: 15 });
    });
    return () => controller.abort();
  }, [client]);
  return methods;
}

/** The reader's own words for a refusal. */
export function passwordProblem(e: unknown): MessageKey {
  if (!(e instanceof ApiError)) return 'session.error';
  if (e.status === 429) return 'password.tooOften';
  if (e.status === 401) return 'password.refused';
  if (e.status === 503) return 'domain.away';
  if (e.code === 'domain_refused') return 'domain.refused';
  if (e.code === 'domain_taken') return 'domain.taken';
  if (e.code === 'login_taken') return 'password.loginTaken';
  if (e.code === 'wrong_password') return 'password.currentWrong';
  if (e.errors?.login) return 'password.loginInvalid';
  if (e.errors?.displayName) return 'password.nameInvalid';
  if (e.errors?.password) return e.errors.password.some((m) => m.startsWith('Too easy')) ? 'password.guessable' : 'password.length';
  if (e.status === 400) return 'password.linkInvalid';
  return 'session.error';
}

export function PasswordField({
  label,
  value,
  onChange,
  autoComplete,
  hint,
}: {
  label: string;
  value: string;
  onChange: (value: string) => void;
  autoComplete: 'current-password' | 'new-password';
  hint?: string;
}) {
  const { t } = useI18n();
  const [shown, setShown] = useState(false);
  return (
    <div className="field">
      <label className="field">
        <span>{label}</span>
        <input
          type={shown ? 'text' : 'password'}
          required
          maxLength={256}
          autoComplete={autoComplete}
          autoCapitalize="none"
          spellCheck={false}
          value={value}
          onChange={(e) => onChange(e.target.value)}
        />
      </label>
      {hint && <span className="hint">{hint}</span>}
      <label className="check">
        <input type="checkbox" checked={shown} onChange={(e) => setShown(e.target.checked)} />
        {t('password.show')}
      </label>
    </div>
  );
}

/** A form that sends once at a time and shows why it was refused. */
export function useSending(problem: (e: unknown) => MessageKey = passwordProblem) {
  const [busy, setBusy] = useState(false);
  const [refused, setRefused] = useState<MessageKey | null>(null);
  const send = (work: () => Promise<void>) => (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setRefused(null);
    work()
      .catch((error: unknown) => setRefused(problem(error)))
      .finally(() => setBusy(false));
  };
  return { busy, refused, send };
}

export function Refusal({ text, min }: { text: MessageKey | null; min?: number }) {
  const { t } = useI18n();
  return text ? (
    <p className="notice" role="alert">
      {t(text).replace('{min}', String(min ?? 15))}
    </p>
  ) : null;
}

/** One form for an account in Aftory and for a Windows domain account: the server knows which one a login is. */
export function PasswordSignIn({
  methods,
  onSignedIn,
  initialLogin = '',
  client = identityApi,
}: {
  methods: SignInMethods;
  initialLogin?: string;
  onSignedIn: () => void;
  client?: Pick<PasswordClient, 'signInWithPassword'>;
}) {
  const { t } = useI18n();
  const loginLabel = !methods.domain ? 'password.eitherLogin' : methods.password ? 'domain.eitherLogin' : 'domain.login';
  const [login, setLogin] = useState(initialLogin);
  const [password, setPassword] = useState('');
  const { busy, refused, send } = useSending();
  return (
    <form className="form gate__form" onSubmit={send(() => client.signInWithPassword(login, password).then(onSignedIn))}>
      <label className="field">
        <span>{t(loginLabel)}</span>
        <input
          type="text"
          required
          maxLength={254}
          autoComplete="username"
          autoCapitalize="none"
          spellCheck={false}
          value={login}
          onChange={(e) => setLogin(e.target.value)}
        />
      </label>
      <PasswordField label={t('password.password')} value={password} onChange={setPassword} autoComplete="current-password" />
      <Refusal text={refused === 'password.refused' && methods.domain ? 'domain.signInRefused' : refused} />
      <button type="submit" className="button-primary" disabled={busy}>
        {t('signin.button')}
      </button>
      <p className="hint">{t(!methods.domain ? 'password.lost' : methods.password ? 'domain.lostEither' : 'domain.lost')}</p>
    </form>
  );
}

/** The invitation says who the person is, so all that is left is a password (PSCP-159). */
export function SetPasswordForm({
  token,
  person,
  min,
  onSignedIn,
  client = identityApi,
}: {
  token: string;
  person: InvitedPerson;
  min: number;
  onSignedIn: () => void;
  client?: Pick<PasswordClient, 'registerWithInvitation'>;
}) {
  const { t } = useI18n();
  const [password, setPassword] = useState('');
  const { busy, refused, send } = useSending((e) => (passwordProblem(e) === 'password.linkInvalid' ? 'accept.invalid' : passwordProblem(e)));
  return (
    <form className="form gate__form" onSubmit={send(() => client.registerWithInvitation({ token, password }).then(onSignedIn))}>
      <label className="field">
        <span>{t('invite.login')}</span>
        {/* Read only, and there for the password manager: it saves the password under this login. */}
        <input type="text" readOnly autoComplete="username" value={person.login} />
      </label>
      <PasswordField
        label={t('password.new')}
        value={password}
        onChange={setPassword}
        autoComplete="new-password"
        hint={t('password.rule').replace('{min}', String(min))}
      />
      <Refusal text={refused === 'password.loginTaken' ? 'invite.loginTakenMeanwhile' : refused} min={min} />
      <button type="submit" className="button-primary" disabled={busy}>
        {t('password.setAndJoin')}
      </button>
    </form>
  );
}

/** Creates an account from an invitation that names nobody (the first administrator): the person is a member and signed in at once. */
export function RegisterForm({
  token,
  min,
  onSignedIn,
  client = identityApi,
}: {
  token: string;
  min: number;
  onSignedIn: () => void;
  client?: Pick<PasswordClient, 'registerWithInvitation'>;
}) {
  const { t } = useI18n();
  const [displayName, setDisplayName] = useState('');
  const [login, setLogin] = useState('');
  const [password, setPassword] = useState('');
  const { busy, refused, send } = useSending((e) => (passwordProblem(e) === 'password.linkInvalid' ? 'accept.invalid' : passwordProblem(e)));
  return (
    <form className="form gate__form" onSubmit={send(() => client.registerWithInvitation({ token, displayName, login, password }).then(onSignedIn))}>
      <label className="field">
        <span>{t('members.name')}</span>
        <input type="text" required maxLength={200} autoComplete="name" value={displayName} onChange={(e) => setDisplayName(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('password.login')}</span>
        <input type="email" required maxLength={254} autoComplete="username" value={login} onChange={(e) => setLogin(e.target.value)} />
      </label>
      <PasswordField
        label={t('password.password')}
        value={password}
        onChange={setPassword}
        autoComplete="new-password"
        hint={t('password.rule').replace('{min}', String(min))}
      />
      <Refusal text={refused} min={min} />
      <button type="submit" className="button-primary" disabled={busy}>
        {t('password.create')}
      </button>
    </form>
  );
}
