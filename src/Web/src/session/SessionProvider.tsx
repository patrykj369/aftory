// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { ApiError } from '../api/client';
import { fetchMe, loginUrl, logout, type Me, type Membership } from '../api/identity';

const TENANT_KEY = 'aftory.tenant';

export type Session =
  | { kind: 'loading' }
  | { kind: 'anonymous' }
  | { kind: 'error' }
  | { kind: 'ready'; me: Me; tenant: Membership | null };

interface SessionValue {
  session: Session;
  selectTenant: (tenantId: string) => void;
  refresh: () => void;
  signIn: (returnUrl?: string) => void;
  signOut: () => Promise<void>;
}

const SessionContext = createContext<SessionValue | null>(null);

function storedTenant(): string | null {
  try {
    return window.localStorage.getItem(TENANT_KEY);
  } catch {
    return null;
  }
}

function storeTenant(id: string) {
  try {
    window.localStorage.setItem(TENANT_KEY, id);
  } catch {
    // Storage can be blocked; the selection still holds for this page.
  }
}

/** The remembered tenant is only a preference: it must be one of the memberships the API returned. */
function pickTenant(me: Me, preferred: string | null): Membership | null {
  return me.memberships.find((m) => m.tenantId === preferred) ?? me.memberships[0] ?? null;
}

export function SessionProvider({
  children,
  loadMe = fetchMe,
  redirect = (url: string) => window.location.assign(url),
}: {
  children: ReactNode;
  loadMe?: typeof fetchMe;
  redirect?: (url: string) => void;
}) {
  const [session, setSession] = useState<Session>({ kind: 'loading' });
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    loadMe(controller.signal)
      .then((me) => setSession({ kind: 'ready', me, tenant: pickTenant(me, storedTenant()) }))
      .catch((e: unknown) => {
        if (controller.signal.aborted) return;
        setSession(e instanceof ApiError && e.status === 401 ? { kind: 'anonymous' } : { kind: 'error' });
      });
    return () => controller.abort();
  }, [loadMe, attempt]);

  const selectTenant = useCallback((tenantId: string) => {
    setSession((s) => {
      if (s.kind !== 'ready') return s;
      const tenant = s.me.memberships.find((m) => m.tenantId === tenantId);
      if (!tenant) return s;
      storeTenant(tenant.tenantId);
      return { ...s, tenant };
    });
  }, []);

  const refresh = useCallback(() => setAttempt((n) => n + 1), []);

  const signIn = useCallback(
    (returnUrl = window.location.pathname + window.location.search) => redirect(loginUrl(returnUrl)),
    [redirect],
  );

  const signOut = useCallback(async () => {
    // The local view signs out even if the request fails; the cookie then expires on its own.
    const endSession = await logout().catch(() => null);
    setSession({ kind: 'anonymous' });
    if (endSession) redirect(endSession);
  }, [redirect]);

  const value = useMemo(() => ({ session, selectTenant, refresh, signIn, signOut }), [session, selectTenant, refresh, signIn, signOut]);
  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>;
}

export function useSession(): SessionValue {
  const ctx = useContext(SessionContext);
  if (!ctx) throw new Error('useSession must be used inside SessionProvider');
  return ctx;
}

/** The person sees chosen products only (PSCP-149). Like the roles, this only shapes the screens: the server decides. */
export const isLimited = (tenant: Membership | null) => !!tenant?.products;

export function hasAnyRole(tenant: Membership | null, ...wanted: Membership['roles']) {
  return !!tenant && tenant.roles.some((r) => wanted.includes(r));
}
