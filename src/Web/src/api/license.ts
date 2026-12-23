// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The licence of this instance (PSCP-113, docs/91). The server checks the key and decides what is covered; the UI shows it.
import { api } from './client';

export type LicenseStatus = 'not_checked' | 'non_commercial' | 'within_limit' | 'over_limit' | 'blocked';

export interface License {
  status: LicenseStatus;
  /** Null when nothing limits the instance. */
  limit: number | null;
  /** Production installations in use, over every organisation in the instance. */
  activeInstallations: number;
  overSince: string | null;
  /** When adding production installations stops, while the instance is over the limit. */
  blocksAt: string | null;
  nonCommercialAt: string | null;
  /** The key in force; its text is never sent back. */
  key: {
    number: string;
    company: string;
    installations: number;
    validUntil: string;
    expired: boolean;
    addedAt: string;
    source: 'pasted' | 'renewed';
  } | null;
  renewal: { available: boolean; on: boolean; triedAt: string | null; outcome: 'renewed' | 'up_to_date' | 'unavailable' | 'refused' | null };
}

export const getLicense = (tenantId: string, signal?: AbortSignal) => api<License>('/license', { tenantId, signal });

export const setLicenseKey = (tenantId: string, key: string, replaceOther: boolean) =>
  api<License>('/license/key', { method: 'PUT', tenantId, body: { key, replaceOther } });

export const updateLicense = (tenantId: string, change: { renewalOn?: boolean; nonCommercial?: boolean }) =>
  api<License>('/license', { method: 'PATCH', tenantId, body: change });
