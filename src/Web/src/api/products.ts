// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Product Registry (PSCP-010): products, releases and manifests. The server decides identity;
// the UI only shows what it answered.
import { api } from './client';

export interface Product {
  id: string;
  externalId: string;
  name: string;
  archived: boolean;
  createdAt: string;
  archivedAt: string | null;
  releaseCount: number;
  latestReleaseAt: string | null;
}

export interface ReleaseArtifact {
  name: string;
  mvid: string | null;
  algorithm: 'sha256';
  digest: string;
}

export interface Release {
  id: string;
  productId: string;
  releaseExternalId: string;
  versionLabel: string;
  manifestDigest: string;
  registeredAt: string;
  publishedAt: string | null;
  identity: string | null;
  artifactCount: number;
  artifacts: ReleaseArtifact[] | null;
}

export interface Page<T> {
  items: T[];
  page: { total: number; nextCursor: string | null };
}

const query = (params: Record<string, string | number | boolean | null | undefined>) => {
  const q = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) if (v !== null && v !== undefined && v !== false) q.set(k, String(v));
  const s = q.toString();
  return s ? `?${s}` : '';
};

export const listProducts = (tenantId: string, includeArchived: boolean, cursor: string | null, signal?: AbortSignal, q?: string, limit?: number) =>
  api<Page<Product>>(`/products${query({ includeArchived, cursor, q: q || null, limit })}`, {
    tenantId,
    signal,
  });

export const getProduct = (tenantId: string, productId: string, signal?: AbortSignal) =>
  api<Product>(`/products/${encodeURIComponent(productId)}`, {
    tenantId,
    signal,
  });

export const createProduct = (tenantId: string, input: { externalId: string; name: string }) =>
  api<Product>('/products', { method: 'POST', tenantId, body: input });

export const renameProduct = (tenantId: string, productId: string, name: string) =>
  api<Product>(`/products/${encodeURIComponent(productId)}`, {
    method: 'PATCH',
    tenantId,
    body: { name },
  });

export const setArchived = (tenantId: string, productId: string, archived: boolean) =>
  api<Product>(`/products/${encodeURIComponent(productId)}/${archived ? 'archive' : 'reactivate'}`, { method: 'POST', tenantId });

export const listReleases = (tenantId: string, productId: string, cursor: string | null, signal?: AbortSignal) =>
  api<Page<Release>>(`/products/${encodeURIComponent(productId)}/releases${query({ cursor })}`, { tenantId, signal });

/** The manifest is sent exactly as given; the server validates it against the contract. */
export const registerRelease = (tenantId: string, productId: string, manifest: unknown) =>
  api<Release>(`/products/${encodeURIComponent(productId)}/releases`, {
    method: 'POST',
    tenantId,
    body: manifest,
  });

export const getRelease = (tenantId: string, releaseId: string, signal?: AbortSignal) =>
  api<Release>(`/releases/${encodeURIComponent(releaseId)}`, {
    tenantId,
    signal,
  });

export interface DiscoveredBuild {
  fingerprint: string;
  artifacts: { name: string; mvid: string | null; digest: string | null }[];
  claimedReleaseExternalIds: string[];
  observations: number;
  nodes: number;
  currentOnNodes: number;
  installations: string[];
  firstSeenAt: string;
  lastSeenAt: string;
  latestObservationId: string;
  registeredAs: string | null;
  closest: { releaseId: string; releaseExternalId: string; matching: number; total: number; differing: string[] } | null;
}

export interface ReleaseDiscovery {
  days: number;
  scanned: number;
  truncated: boolean;
  items: DiscoveredBuild[];
}

/** Builds running at customers that no registered release matches (PSCP-064). Read-only: a person registers the release. */
export const discoverReleases = (tenantId: string, productId: string, days: number, signal?: AbortSignal) =>
  api<ReleaseDiscovery>(`/products/${encodeURIComponent(productId)}/release-discovery?days=${days}`, { tenantId, signal });
