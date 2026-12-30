// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Vulnerability lists that customers found with their own scanners, and the replies to them (PSCP-169, docs/112). The
// server answers every row, in the words the customer reads; the screen only shows them.
import { api } from './client';
import { saveFile } from './download';
import type { Locale } from '../i18n/core';

/** From the most urgent, as the server orders them. */
export const answerKinds = ['update_available', 'affected', 'checking', 'fixed', 'not_affected', 'not_included'] as const;
export type AnswerKind = (typeof answerKinds)[number];

export type CheckReason =
  | 'no_installation'
  | 'version_unknown'
  | 'measurement_unclear'
  | 'not_assessed'
  | 'review_required'
  | 'assessment_unknown'
  | 'other_library_version'
  | 'identifier_not_confirmed'
  | 'too_many_installations';

export interface Named {
  id: string;
  name: string;
}

export interface ScanListItem {
  id: string;
  title: string;
  customer: Named;
  productName: string | null;
  rows: number;
  createdAt: string;
  replies: number;
  repliedAt: string | null;
}

export interface ScanRow {
  number: number;
  ids: string[];
  component: string | null;
  version: string | null;
  severity: string;
  count: number;
  kind: AnswerKind;
  reason: CheckReason | null;
  confirmed: boolean;
  text: Record<Locale, string>;
  vulnerabilityId: string | null;
  knownAs: string | null;
  releases: Named[];
  targets: Named[];
  installations: Named[];
  /** Internal; the customer gets it only when a person copies it into the comment. */
  assessmentReason: string | null;
  note: string | null;
  /** What the last reply said, when that is no longer the answer. */
  before: AnswerKind | null;
}

export interface ScanReply {
  id: string;
  number: number;
  createdAt: string;
  createdByName: string | null;
}

export interface CustomerScan {
  id: string;
  title: string;
  customer: Named;
  product: Named | null;
  format: string;
  scanner: string | null;
  scannedAt: string | null;
  skippedRows: number;
  createdAt: string;
  installations: number;
  asOf: string;
  rows: ScanRow[];
  updates: { release: Named; closes: number; affected: number }[];
  replies: ScanReply[];
}

export type ReplyFormat = 'xlsx' | 'html';

const enc = encodeURIComponent;

export const listScans = (tenantId: string, customerId: string | null, signal?: AbortSignal) =>
  api<{ items: ScanListItem[] }>(`/customer-scans${customerId ? `?customerId=${enc(customerId)}` : ''}`, { tenantId, signal });

export const listScanChanges = (tenantId: string, signal?: AbortSignal) =>
  api<{ items: { scanId: string; changed: number }[] }>('/customer-scans/changes', { tenantId, signal });

export const addScan = (tenantId: string, input: { customerId: string; productId?: string; title: string }, body: Blob | string) => {
  const query = new URLSearchParams({ customerId: input.customerId, title: input.title });
  if (input.productId) query.set('productId', input.productId);
  return api<{ id: string }>(`/customer-scans?${query.toString()}`, { method: 'POST', tenantId, raw: { body, contentType: 'application/octet-stream' } });
};

export const getScan = (tenantId: string, scanId: string, signal?: AbortSignal) => api<CustomerScan>(`/customer-scans/${enc(scanId)}`, { tenantId, signal });

export const deleteScan = (tenantId: string, scanId: string) => api(`/customer-scans/${enc(scanId)}`, { method: 'DELETE', tenantId });

export const setScanNote = (tenantId: string, scanId: string, row: number, text: string) =>
  api(`/customer-scans/${enc(scanId)}/notes`, { method: 'PUT', tenantId, body: { row, text } });

export const replyToScan = (tenantId: string, scanId: string) => api<ScanReply>(`/customer-scans/${enc(scanId)}/replies`, { method: 'POST', tenantId });

export const downloadReply = (tenantId: string, replyId: string, format: ReplyFormat, language: Locale) =>
  saveFile(`/api/v1/customer-scan-replies/${enc(replyId)}/document?format=${format}&lang=${language}`, tenantId, `reply.${format}`);
