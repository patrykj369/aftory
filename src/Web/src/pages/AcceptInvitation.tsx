// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useRef, useState } from 'react';
import { ApiError } from '../api/client';
import * as identityApi from '../api/identity';
import { acceptInvitation as acceptApi, type Membership, type OpenInvitation } from '../api/identity';
import { useI18n } from '../i18n/I18nProvider';
import { navigate } from '../router';
import { useSession } from '../session/SessionProvider';
import { Gate } from '../components/Gate';
import { PasswordSignIn, RegisterForm, SetPasswordForm, useSignInMethods, type PasswordClient } from '../components/PasswordForms';
import { ProviderSignIn } from './SignIn';

const PENDING_KEY = 'aftory.pendingInvitation';

/**
 * The token arrives in the URL fragment (never sent to servers or logged). It is parked in
 * sessionStorage across the login round trip and removed from the address bar immediately.
 */
function takeToken(): { token: string | null; fresh: boolean } {
  const fromHash = new URLSearchParams(window.location.hash.slice(1)).get('token');
  if (fromHash) {
    try {
      window.sessionStorage.setItem(PENDING_KEY, fromHash);
    } catch {
      // Without storage the token still works when the user is already signed in.
    }
    window.history.replaceState(null, '', '/invite');
    return { token: fromHash, fresh: true };
  }
  try {
    return { token: window.sessionStorage.getItem(PENDING_KEY), fresh: false };
  } catch {
    return { token: null, fresh: false };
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

/** Nothing known about the invitation, because the question failed: the page works as for one that names nobody. */
const unnamed: OpenInvitation = {
  organisation: '',
  person: null,
  hasAccount: false,
};

/** Someone who is not signed in yet: a password for the account prepared for them, the account they have, or the company's identity provider. */
function Join({
  token,
  invitation,
  onJoined,
  onSignedIn,
  client,
}: {
  token: string;
  invitation: OpenInvitation;
  onJoined: () => void;
  onSignedIn: () => void;
  client?: PasswordClient;
}) {
  const { t } = useI18n();
  const { signIn } = useSession();
  const methods = useSignInMethods(client);
  const form = methods !== null && (methods.password || methods.domain === true);
  const { person, organisation, hasAccount } = invitation;
  const [known, setKnown] = useState(hasAccount);
  const greeting = person && `${person.firstName} ${person.lastName}`;
  const lead = !methods?.password
    ? 'accept.signIn'
    : hasAccount
      ? 'accept.useAccount'
      : person
        ? methods.domain
          ? 'accept.setPasswordOrWindows'
          : 'accept.setPassword'
        : methods.domain
          ? 'domain.join'
          : 'accept.create';
  return (
    <Gate title={organisation ? t('accept.titleFor').replace('{organisation}', organisation) : t('accept.title')}>
      {greeting && <p className="lead">{t('accept.hello').replace('{name}', greeting)}</p>}
      {methods && <p className={greeting ? undefined : 'lead'}>{t(lead)}</p>}
      {methods && form && (
        <>
          {known || !methods.password ? (
            // Signed in, the page accepts the invitation by itself.
            <PasswordSignIn methods={methods} client={client} initialLogin={hasAccount ? person?.login : undefined} onSignedIn={onSignedIn} />
          ) : person ? (
            <SetPasswordForm client={client} token={token} person={person} min={methods.passwordMinLength} onSignedIn={onJoined} />
          ) : (
            <RegisterForm client={client} token={token} min={methods.passwordMinLength} onSignedIn={onJoined} />
          )}
          {methods.password && !hasAccount && (
            <button type="button" className="button-quiet" onClick={() => setKnown(!known)}>
              {t(known ? (person ? 'accept.backToPassword' : 'password.newAccount') : methods.domain ? 'domain.haveAccount' : 'password.haveAccount')}
            </button>
          )}
        </>
      )}
      {methods?.provider && <ProviderSignIn alone={!form} onSignIn={() => signIn('/invite')} />}
      {methods && !form && !methods.provider && <p className="notice">{t('signin.none')}</p>}
    </Gate>
  );
}

/** Somebody opens a link meant for another person while they are signed in themselves, as an administrator trying it out does. */
function ForSomeoneElse({ invitation, me, onLeave, onStay }: { invitation: OpenInvitation; me: string; onLeave: () => void; onStay: () => void }) {
  const { t } = useI18n();
  const name = `${invitation.person?.firstName} ${invitation.person?.lastName}`;
  return (
    <Gate title={t('accept.titleFor').replace('{organisation}', invitation.organisation)}>
      <p className="lead">{t('accept.forOther').replace('{name}', name).replace('{me}', me)}</p>
      <p>{t('accept.forOtherHint').replace('{name}', name)}</p>
      <button type="button" className="button-primary" onClick={onLeave}>
        {t('accept.signOut')}
      </button>
      <button type="button" className="button-quiet" onClick={onStay}>
        {t('accept.joinAs').replace('{me}', me)}
      </button>
    </Gate>
  );
}

export function AcceptInvitation({ accept = acceptApi, client = identityApi }: { accept?: typeof acceptApi; client?: PasswordClient }) {
  const { t } = useI18n();
  const { session, refresh, signOut } = useSession();
  const [{ token, fresh }] = useState(takeToken);
  const [state, setState] = useState<State>(token ? { kind: 'working' } : { kind: 'failed', reason: 'missing' });
  const [invitation, setInvitation] = useState<OpenInvitation | null>(null);
  // Back from signing in, the person has already said who they are.
  const [confirmed, setConfirmed] = useState(!fresh);
  const started = useRef(false);

  useEffect(() => {
    if (!token) return;
    const controller = new AbortController();
    client.openInvitation(token, controller.signal).then(setInvitation, (e: unknown) => {
      if (controller.signal.aborted) return;
      if (e instanceof ApiError && e.status === 400) {
        clearToken();
        setState((s) => (s.kind === 'working' ? { kind: 'failed', reason: 'invalid' } : s));
      } else setInvitation(unnamed);
    });
    return () => controller.abort();
  }, [client, token]);

  const user = session.kind === 'ready' ? session.me.user : null;
  const forOther = !!user && !confirmed && !!invitation?.person && user.email?.toLowerCase() !== invitation.person.email;

  useEffect(() => {
    if (!token || !invitation || forOther || session.kind !== 'ready' || started.current) return;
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
  }, [token, invitation, forOther, session.kind, accept]);

  if (forOther && state.kind === 'working') {
    return (
      <ForSomeoneElse invitation={invitation} me={user.displayName ?? user.email ?? '—'} onLeave={() => void signOut()} onStay={() => setConfirmed(true)} />
    );
  }

  if (token && invitation && state.kind === 'working' && session.kind === 'anonymous') {
    return (
      <Join
        token={token}
        invitation={invitation}
        client={client}
        onSignedIn={() => {
          setConfirmed(true);
          refresh();
        }}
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
