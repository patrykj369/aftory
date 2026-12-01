// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { AppShell } from './components/AppShell';
import { useI18n } from './i18n/I18nProvider';
import { AcceptInvitation } from './pages/AcceptInvitation';
import { Audit } from './pages/Audit';
import { Members } from './pages/Members';
import { Overview } from './pages/Overview';
import { NoOrganisation, SessionProblem, SignIn } from './pages/SignIn';
import { usePath } from './router';
import { hasAnyRole, useSession } from './session/SessionProvider';

export function App() {
  const path = usePath();
  const { t } = useI18n();
  const { session, selectTenant, refresh, signIn, signOut } = useSession();

  if (path === '/invite') return <AcceptInvitation />;
  if (session.kind === 'loading') {
    return (
      <p className="boot" role="status">
        {t('session.loading')}
      </p>
    );
  }
  if (session.kind === 'error') return <SessionProblem onRetry={refresh} />;
  if (session.kind === 'anonymous') {
    const failed = new URLSearchParams(window.location.search).get('login') === 'failed';
    return <SignIn failed={failed} onSignIn={() => signIn(failed ? '/' : undefined)} />;
  }

  const { me, tenant } = session;
  let page = <Overview />;
  if (!tenant) page = <NoOrganisation />;
  else if (path === '/administration/members' && hasAnyRole(tenant, 'administrator', 'security-manager'))
    page = <Members key={tenant.tenantId} tenant={tenant} currentUserId={me.user.id} />;
  else if (path === '/administration/audit' && hasAnyRole(tenant, 'administrator', 'security-manager'))
    page = <Audit key={tenant.tenantId} tenant={tenant} />;

  return (
    <AppShell path={path} me={me} tenant={tenant} onSelectTenant={selectTenant} onSignOut={signOut}>
      {page}
    </AppShell>
  );
}
