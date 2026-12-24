// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Customer evidence packs (PSCP-084, docs/53): one frozen snapshot per customer, taken out as HTML, PDF, CSV or JSON.
import type { Locale } from '../i18n/core';
import { api } from './client';

export type PackFormat = 'html' | 'pdf' | 'csv' | 'json';
export const packFormats: PackFormat[] = ['pdf', 'html', 'csv', 'json'];

export interface EvidencePack {
  id: string;
  customerId: string;
  campaigns: number;
  installations: number;
  sha256: string;
  createdAt: string;
  createdBy: string | null;
}

const enc = encodeURIComponent;

export const listEvidencePacks = (tenantId: string, customerId: string, signal?: AbortSignal) =>
  api<{ items: EvidencePack[] }>(`/customers/${enc(customerId)}/evidence-packs`, { tenantId, signal }).then((r) => r.items);

export const createEvidencePack = (tenantId: string, customerId: string) =>
  api<EvidencePack>(`/customers/${enc(customerId)}/evidence-packs`, { method: 'POST', tenantId });

/** Saves one rendering of a stored pack; the server checks the hash and audits every export. */
export async function downloadEvidencePack(tenantId: string, pack: EvidencePack, format: PackFormat, language: Locale) {
  const response = await fetch(`/api/v1/evidence-packs/${enc(pack.id)}/export?format=${format}&lang=${language}`, {
    credentials: 'same-origin',
    headers: { 'X-Aftory-Tenant': tenantId },
  });
  if (!response.ok) throw new Error(`Download failed (${response.status})`);
  const name = /filename="?([^";]+)"?/.exec(response.headers.get('Content-Disposition') ?? '')?.[1] ?? `aftory-evidence-${pack.sha256.slice(0, 8)}.${format}`;
  const url = URL.createObjectURL(await response.blob());
  const a = document.createElement('a');
  a.href = url;
  a.download = name.replace(/[^A-Za-z0-9._-]/g, '_');
  a.click();
  URL.revokeObjectURL(url);
}
