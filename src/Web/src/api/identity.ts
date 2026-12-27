// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { api, resetCsrf } from './client';

export const roles = ['administrator', 'security-manager', 'operator', 'viewer'] as const;
export type Role = (typeof roles)[number];

export interface Membership {
  tenantId: string;
  slug: string;
  name: string;
  roles: Role[];
  /** The only products this person may see here (PSCP-149); null or left out: all of them. */
  products?: { id: string; name: string }[] | null;
}

export type SignInWay = 'provider' | 'password' | 'domain';

export interface Me {
  /**
   * signedInWith: password for an account kept in Aftory (PSCP-155), domain for a Windows domain account (PSCP-156).
   * domainAccount: the domain account an account in Aftory is linked to, which can go back to a password of its own.
   */
  user: {
    id: string;
    displayName: string | null;
    email: string | null;
    signedInWith?: SignInWay;
    domainAccount?: string | null;
  };
  memberships: Membership[];
}

export interface Member {
  userId: string;
  displayName: string | null;
  email: string | null;
  roles: Role[];
  status: 'active' | 'revoked';
  joinedAt: string;
  revokedAt: string | null;
  /** invitation: changed by administrators; idp-mapping: roles follow the IdP groups (PSCP-080). */
  source: 'invitation' | 'idp-mapping';
  signsInWith?: SignInWay;
  /** Set while the account waits after too many wrong passwords. */
  lockedUntil?: string | null;
  /** What a person with an account in Aftory types to sign in, besides the e-mail address. */
  login?: string | null;
  /** The products the member is limited to; null: all of them. */
  productIds?: string[] | null;
}

/** Who an invitation is for: the administrator says it once, the person only sets a password (PSCP-159). */
export interface InvitedPerson {
  firstName: string;
  lastName: string;
  email: string;
  login: string;
}

/** What became of the e-mail with a one-time link. "sent" means that the mail server took it. */
export interface LinkMail {
  status: 'sent' | 'failed' | 'off';
  address: string | null;
  reason: string | null;
}

/** What an invitation link shows to whoever holds it. */
export interface OpenInvitation {
  organisation: string;
  person: InvitedPerson | null;
  hasAccount: boolean;
}

/** What the sign-in page offers. */
export interface SignInMethods {
  provider: boolean;
  password: boolean;
  /** Windows domain accounts sign in through the same form. */
  domain?: boolean;
  passwordMinLength: number;
}

export interface PasswordLink {
  userId: string;
  token: string;
  expiresAt: string;
  mail?: LinkMail;
}

export interface IdpRoleRule {
  group: string;
  roles: Role[];
  /** Null: every product. */
  productIds?: string[] | null;
}

export interface IdpRoleMapping {
  revision: number;
  issuer: string | null;
  /** Whose groups the rules name; none when nothing knows groups for this administrator. */
  source?: 'provider' | 'domain' | 'none';
  groupsClaim: string;
  rules: IdpRoleRule[];
  updatedAt: string | null;
  updatedBy: string | null;
  updatedByName: string | null;
}

export interface SavedIdpRoleMapping {
  mapping: IdpRoleMapping;
  granted: number;
  changed: number;
  revoked: number;
}

export interface PendingInvitation {
  id: string;
  person?: InvitedPerson | null;
  expired?: boolean;
  roles: Role[];
  note: string | null;
  createdAt: string;
  expiresAt: string;
  productIds?: string[] | null;
}

export interface IssuedInvitation {
  id: string;
  token: string;
  person?: InvitedPerson | null;
  roles: Role[];
  expiresAt: string;
  /** Somebody already signs in with this login; the invited person joins with that account. */
  hasAccount?: boolean;
  mail?: LinkMail;
  productIds?: string[] | null;
}

export const fetchMe = (signal?: AbortSignal) => api<Me>('/me', { signal });

export function loginUrl(returnUrl: string) {
  return `/api/v1/auth/login?returnUrl=${encodeURIComponent(returnUrl)}`;
}

export const fetchSignInMethods = (signal?: AbortSignal) => api<SignInMethods>('/auth/methods', { signal });

/** One password is the same characters whatever keyboard or system it was typed on (NIST SP 800-63B-4 asks for NFKC). */
const typed = (password: string) => password.normalize('NFKC');

/** A new session has a CSRF token of its own. */
const newSession = async (path: string, body: object, anonymous = true) => {
  await api<undefined>(path, { method: 'POST', body, anonymous });
  resetCsrf();
};

/** The form serves both kinds of account. A domain compares the characters as they were typed, so it gets them like that. */
export const signInWithPassword = (login: string, password: string) =>
  newSession('/auth/password/sign-in', { login, password: typed(password), passwordAsTyped: password });

export const openInvitation = (token: string, signal?: AbortSignal) =>
  api<OpenInvitation>('/auth/invitation', {
    method: 'POST',
    body: { token },
    anonymous: true,
    signal,
  });

/** The name and address count only when the invitation names nobody. */
export const registerWithInvitation = (input: { token: string; displayName?: string; login?: string; password: string }) =>
  newSession('/auth/password/register', { ...input, password: typed(input.password) });

export const resetPassword = (token: string, newPassword: string) => newSession('/auth/password/reset', { token, newPassword: typed(newPassword) });

export const changePassword = (currentPassword: string, newPassword: string) =>
  newSession('/me/password', { currentPassword: typed(currentPassword), newPassword: typed(newPassword) }, false);

/** From now on the account signs in with the Windows domain; its password here is removed. */
export const linkDomain = (currentPassword: string, login: string, password: string) =>
  newSession('/me/domain', { currentPassword: typed(currentPassword), login, password }, false);

/** The way back: the domain's password confirms it, a password of its own replaces it. */
export const leaveDomain = (domainPassword: string, newPassword: string) =>
  newSession('/me/password', { currentPassword: domainPassword, newPassword: typed(newPassword) }, false);

export const issuePasswordLink = (tenantId: string, userId: string, language: string) =>
  api<PasswordLink>(`/tenant/members/${encodeURIComponent(userId)}/password-link`, { method: 'POST', tenantId, body: { language } });

export async function logout(): Promise<string | null> {
  const result = await api<{ endSessionUrl: string | null }>('/auth/logout', { method: 'POST' });
  resetCsrf();
  return result.endSessionUrl;
}

export const listMembers = (tenantId: string, signal?: AbortSignal) => api<{ items: Member[] }>('/tenant/members', { tenantId, signal }).then((r) => r.items);

export const listInvitations = (tenantId: string, signal?: AbortSignal) =>
  api<{ items: PendingInvitation[] }>('/tenant/invitations', { tenantId, signal }).then((r) => r.items);

export interface InvitationInput {
  firstName: string;
  lastName: string;
  email: string;
  /** Left out, the e-mail address is the login. */
  login?: string;
  roles: Role[];
  /** Left out: every product. */
  productIds?: string[];
  note?: string;
  expiresInDays?: number;
  /** Of the e-mail. */
  language: string;
}

export const createInvitation = (tenantId: string, input: InvitationInput) =>
  api<IssuedInvitation>('/tenant/invitations', { method: 'POST', tenantId, body: input });

/** A new link; the old one stops working. */
export const renewInvitation = (tenantId: string, id: string, language: string) =>
  api<IssuedInvitation>(`/tenant/invitations/${encodeURIComponent(id)}/renew`, {
    method: 'POST',
    tenantId,
    body: { language },
  });

export const withdrawInvitation = (tenantId: string, id: string) =>
  api<undefined>(`/tenant/invitations/${encodeURIComponent(id)}`, {
    method: 'DELETE',
    tenantId,
  });

export const revokeMember = (tenantId: string, userId: string) =>
  api<Member>(`/tenant/members/${encodeURIComponent(userId)}/revoke`, { method: 'POST', tenantId });

export const changeRoles = (tenantId: string, userId: string, next: Role[]) =>
  api<Member>(`/tenant/members/${encodeURIComponent(userId)}/roles`, { method: 'PUT', tenantId, body: { roles: next } });

/** Limits the member to these products from their next request; null lifts the limit (PSCP-149). */
export const changeProducts = (tenantId: string, userId: string, productIds: string[] | null) =>
  api<Member>(`/tenant/members/${encodeURIComponent(userId)}/products`, { method: 'PUT', tenantId, body: { productIds } });

export const getIdpMapping = (tenantId: string, signal?: AbortSignal) => api<IdpRoleMapping>('/tenant/idp-role-mapping', { tenantId, signal });

/** Replaces the whole rule list; the revision it builds on travels as If-Match (412 when someone saved meanwhile). */
export const saveIdpMapping = (tenantId: string, basedOn: number, rules: IdpRoleRule[]) =>
  api<SavedIdpRoleMapping>('/tenant/idp-role-mapping', { method: 'PUT', tenantId, body: { rules }, headers: { 'If-Match': `"${basedOn}"` } });

export const acceptInvitation = (token: string) => api<Membership>('/invitations/accept', { method: 'POST', body: { token } });

/** Invitation link: the token travels in the fragment, which browsers never send to a server or log. */
export function invitationLink(token: string) {
  return `${window.location.origin}/invite#token=${token}`;
}

export function passwordLink(token: string) {
  return `${window.location.origin}/new-password#token=${token}`;
}

export interface AuditEvent {
  id: string;
  occurredAt: string;
  actorType: string;
  actorId: string | null;
  action: string;
  objectType: string | null;
  objectId: string | null;
  outcome: 'succeeded' | 'denied' | 'failed';
  correlationId: string | null;
  details?: Record<string, unknown> | null;
  /** The source's name when an integration acted. */
  actorName?: string | null;
  /** What the object is called now; null when it is gone or has no name. */
  objectName?: string | null;
  objectPage?: { type: string; id: string } | null;
}

export const listAudit = (tenantId: string, cursor?: string | null, signal?: AbortSignal) =>
  api<{ items: AuditEvent[]; page: { nextCursor: string | null } }>(`/tenant/audit?limit=50${cursor ? `&cursor=${encodeURIComponent(cursor)}` : ''}`, {
    tenantId,
    signal,
  });
