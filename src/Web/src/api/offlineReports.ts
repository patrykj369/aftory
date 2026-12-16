// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Signed offline reports (FR-047, PSCP-062, docs/60): public keys an administrator registers for a source, and the upload
// of a report signed with the matching private key. The server checks the signature; the page only shows its answer.
import { api } from './client';
import type { ObservationValidation, QuarantineReason } from './sources';

export type OfflineKeyStatus = 'active' | 'retired' | 'revoked';

export interface OfflineKey {
  id: string;
  sourceId: string;
  name: string;
  algorithm: 'ecdsa-p256-sha256';
  fingerprint: string;
  publicKey: string;
  status: OfflineKeyStatus;
  createdAt: string;
  retiredAt: string | null;
  acceptUntil: string | null;
  revokedAt: string | null;
  revokeReason: string | null;
  lastUsedAt: string | null;
  verifiesNow: boolean;
}

export interface OfflineReportReceipt {
  evidenceId: string;
  eventId: string;
  sourceId: string;
  keyId: string | null;
  receivedAt: string;
  validation: ObservationValidation;
  validationReasons: QuarantineReason[];
}

export type OfflineRefusal = 'unknown_key' | 'key_revoked' | 'key_retired' | 'signature_invalid' | 'source_not_active' | 'kind_not_allowed' | 'out_of_scope';
export const offlineRefusals: OfflineRefusal[] = [
  'unknown_key',
  'key_revoked',
  'key_retired',
  'signature_invalid',
  'source_not_active',
  'kind_not_allowed',
  'out_of_scope',
];

export const signedReportMediaType = 'application/vnd.aftory.signed-report+json';

const keysOf = (sourceId: string) => `/sources/${encodeURIComponent(sourceId)}/offline-keys`;
const key = (keyId: string) => `/offline-keys/${encodeURIComponent(keyId)}`;

export const listOfflineKeys = (tenantId: string, sourceId: string, signal?: AbortSignal) =>
  api<{ items: OfflineKey[] }>(keysOf(sourceId), { tenantId, signal }).then((r) => r.items);
export const registerOfflineKey = (tenantId: string, sourceId: string, name: string, publicKey: string) =>
  api<OfflineKey>(keysOf(sourceId), { method: 'POST', tenantId, body: { name, publicKey } });
export const retireOfflineKey = (tenantId: string, keyId: string, graceDays: number) =>
  api<OfflineKey>(`${key(keyId)}/retire`, { method: 'POST', tenantId, body: { graceDays } });
export const revokeOfflineKey = (tenantId: string, keyId: string, reason: string) =>
  api<OfflineKey>(`${key(keyId)}/revoke`, { method: 'POST', tenantId, body: { reason } });

/** Sends the signed report as it is: re-encoding it would not change the signed payload, but there is no reason to touch it. */
export const submitOfflineReport = (tenantId: string, report: Blob | string) =>
  api<OfflineReportReceipt>('/offline-reports', { method: 'POST', tenantId, raw: { body: report, contentType: signedReportMediaType } });
