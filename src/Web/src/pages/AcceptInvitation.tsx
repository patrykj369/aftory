// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useRef, useState } from 'react';
import { ApiError } from '../api/client';
import { acceptInvitation as acceptApi, type Membership } from '../api/identity';
import { useI18n } from '../i18n/I18nProvider';
import { navigate } from '../router';
import { useSession } from '../session/SessionProvider';
import { Gate } from '../components/Gate';
import { PasswordSignIn, RegisterForm, useSignInMethods, type PasswordClient } from '../components/PasswordForms';
import { ProviderSignIn } from './SignIn';

const PENDING_KEY = 'aftory.pendingInvitation';

/**
 * The token arrives in the URL fragment (never sent to servers or logged). It is parked in
 * sessionStorage across the login round trip and removed from the address bar immediately.
 */
function takeToken(): string | null {
  const fromHash = new URLSearchParams(window.location.hash.slice(1)).get('token');
  if (fromHash) {
    try {
      window.sessionStorage.setItem(PENDING_KEY, fromHash);
    } catch {
      // Without storage the token still works when the user is already signed in.
    }
    window.history.replaceState(null, '', '/invite');
    return fromHash;
  }
  try {
    return window.sessionStorage.getItem(PENDING_KEY);
  } catch {
    return null;
  }
}

function clearToken() {
  try {
    window.sessionStorage.removeItem(PENDING_KEY);
  } catch {
    // Nothing to clear.
  }
}

type State = { kind: 'working' } | { kind: 'done'; membership: Membership } | { kind: 'failed'; reason: 'invalid' | 'already' | 'missing' | 'other' };

/** Someone who is not signed in yet: a new account, the one they have, or the company's identity provider. */
function Join({ token, onJoined, client }: { token: string; onJoined: () => void; client?: PasswordClient }) {
  const { t } = useI18n();
  const { signIn, refresh } = useSession();
  const methods = useSignInMethods(client);
  const form = methods !== null && (methods.password || methods.domain === true);
  const [known, setKnown] = useState(false);
  return (
    <Gate title={t('accept.title')}>
      <p className="lead">{t(!methods?.password ? 'accept.signIn' : methods.domain ? 'domain.join' : 'accept.create')}</p>
      {methods && form && (
        <>
          {known || !methods.password ? (
            // Signed in, the page accepts the invitation by itself.
            <PasswordSignIn methods={methods} client={client} onSignedIn={refresh} />
          ) : (
            <RegisterForm client={client} token={token} min={methods.passwordMinLength} onSignedIn={onJoined} />
          )}
          {methods.password && (
            <button type="button" className="button-quiet" onClick={() => setKnown(!known)}>
              {t(known ? 'password.newAccount' : methods.domain ? 'domain.haveAccount' : 'password.haveAccount')}
            </button>
          )}
        </>
      )}
      {methods?.provider && <ProviderSignIn alone={!form} onSignIn={() => signIn('/invite')} />}
      {methods && !form && !methods.provider && <p className="notice">{t('signin.none')}</p>}
    </Gate>
  );
}

export function AcceptInvitation({ accept = acceptApi, client }: { accept?: typeof acceptApi; client?: PasswordClient }) {
  const { t } = useI18n();
  const { session, refresh } = useSession();
  const [token] = useState(takeToken);
  const [state, setState] = useState<State>(token ? { kind: 'working' } : { kind: 'failed', reason: 'missing' });
  const started = useRef(false);

  useEffect(() => {
    if (!token || session.kind !== 'ready' || started.current) return;
    started.current = true;
    accept(token)
      .then((membership) => {
        clearToken();
        setState({ kind: 'done', membership });
      })
      .catch((e: unknown) => {
        const status = e instanceof ApiError ? e.status : 0;
        if (status === 400) clearToken();
        setState({ kind: 'failed', reason: status === 400 ? 'invalid' : status === 409 ? 'already' : 'other' });
      });
  }, [token, session.kind, accept]);

  if (token && session.kind === 'anonymous') {
    return (
      <Join
        token={token}
        client={client}
        onJoined={() => {
          // The invitation is used and the person is a member already: nothing left to accept.
          started.current = true;
          clearToken();
          refresh();
          navigate('/', { replace: true });
        }}
      />
    );
  }

  const open = () => {
    if (state.kind === 'done') {
      try {
        window.localStorage.setItem('aftory.tenant', state.membership.tenantId);
      } catch {
        // Preference only.
      }
    }
    refresh();
    navigate('/', { replace: true });
  };

  return (
    <Gate title={t('accept.title')}>
      <div aria-live="polite">
        {state.kind === 'working' && <p className="lead">{t('accept.working')}</p>}
        {state.kind === 'done' && (
          <p className="lead">
            {t('accept.done')} <strong>{state.membership.name}</strong>.
          </p>
        )}
        {state.kind === 'failed' && (
          <p className="notice" role="alert">
            {state.reason === 'invalid' && t('accept.invalid')}
            {state.reason === 'already' && t('accept.already')}
            {state.reason === 'missing' && t('accept.missing')}
            {state.reason === 'other' && t('session.error')}
          </p>
        )}
      </div>
      {state.kind !== 'working' && (
        <button type="button" className="button-primary" onClick={open}>
          {t('accept.open')}
        </button>
      )}
    </Gate>
  );
}
