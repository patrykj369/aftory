// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { api, resetCsrf } from './client';

export const roles = ['administrator', 'security-manager', 'operator', 'viewer'] as const;
export type Role = (typeof roles)[number];

export interface Membership {
  tenantId: string;
  slug: string;
  name: string;
  roles: Role[];
}

export interface Me {
  user: { id: string; displayName: string | null; email: string | null };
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
}

export interface IdpRoleRule {
  group: string;
  roles: Role[];
}

export interface IdpRoleMapping {
  revision: number;
  issuer: string | null;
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
  roles: Role[];
  note: string | null;
  createdAt: string;
  expiresAt: string;
}

export interface IssuedInvitation {
  id: string;
  token: string;
  roles: Role[];
  expiresAt: string;
}

export const fetchMe = (signal?: AbortSignal) => api<Me>('/me', { signal });

export function loginUrl(returnUrl: string) {
  return `/api/v1/auth/login?returnUrl=${encodeURIComponent(returnUrl)}`;
}

export async function logout(): Promise<string | null> {
  const result = await api<{ endSessionUrl: string | null }>('/auth/logout', { method: 'POST' });
  resetCsrf();
  return result.endSessionUrl;
}

export const listMembers = (tenantId: string, signal?: AbortSignal) => api<{ items: Member[] }>('/tenant/members', { tenantId, signal }).then((r) => r.items);

export const listInvitations = (tenantId: string, signal?: AbortSignal) =>
  api<{ items: PendingInvitation[] }>('/tenant/invitations', { tenantId, signal }).then((r) => r.items);

export const createInvitation = (tenantId: string, input: { roles: Role[]; note?: string; expiresInDays?: number }) =>
  api<IssuedInvitation>('/tenant/invitations', { method: 'POST', tenantId, body: input });

export const revokeMember = (tenantId: string, userId: string) =>
  api<Member>(`/tenant/members/${encodeURIComponent(userId)}/revoke`, { method: 'POST', tenantId });

export const changeRoles = (tenantId: string, userId: string, next: Role[]) =>
  api<Member>(`/tenant/members/${encodeURIComponent(userId)}/roles`, { method: 'PUT', tenantId, body: { roles: next } });

export const getIdpMapping = (tenantId: string, signal?: AbortSignal) => api<IdpRoleMapping>('/tenant/idp-role-mapping', { tenantId, signal });

/** Replaces the whole rule list; the revision it builds on travels as If-Match (412 when someone saved meanwhile). */
export const saveIdpMapping = (tenantId: string, basedOn: number, rules: IdpRoleRule[]) =>
  api<SavedIdpRoleMapping>('/tenant/idp-role-mapping', { method: 'PUT', tenantId, body: { rules }, headers: { 'If-Match': `"${basedOn}"` } });

export const acceptInvitation = (token: string) => api<Membership>('/invitations/accept', { method: 'POST', body: { token } });

/** Invitation link: the token travels in the fragment, which browsers never send to a server or log. */
export function invitationLink(token: string) {
  return `${window.location.origin}/invite#token=${token}`;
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
