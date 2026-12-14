// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Personal API tokens (PSCP-087, docs/56): read only, one organisation, the owner's current roles, always expiring.
// The token itself is shown once, in the answer that issues it.
import { api } from './client';

export type ApiTokenRevokedReason = 'owner' | 'administrator' | 'membership_revoked';

export interface ApiToken {
  id: string;
  ownerId: string;
  ownerName: string | null;
  mine: boolean;
  name: string;
  prefix: string;
  scope: 'read';
  createdAt: string;
  expiresAt: string;
  lastUsedAt: string | null;
  revokedAt: string | null;
  revokedReason: ApiTokenRevokedReason | null;
  active: boolean;
}

export interface ApiTokenList {
  items: ApiToken[];
  lifetimeDays: number[];
  defaultLifetimeDays: number;
  scopes: string[];
  maxActive: number;
}

export interface IssuedApiToken {
  apiToken: ApiToken;
  token: string;
}

export const listApiTokens = (tenantId: string, all: boolean, signal?: AbortSignal) =>
  api<ApiTokenList>(all ? '/api-tokens?all=true' : '/api-tokens', { tenantId, signal });

export const createApiToken = (tenantId: string, name: string, lifetimeDays: number) =>
  api<IssuedApiToken>('/api-tokens', { method: 'POST', tenantId, body: { name, lifetimeDays } });

export const revokeApiToken = (tenantId: string, id: string) => api<ApiToken>(`/api-tokens/${encodeURIComponent(id)}/revoke`, { method: 'POST', tenantId });
