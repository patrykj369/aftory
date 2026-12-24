// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Public security advisories in CSAF 2.0 (PSCP-100, docs/82): made from an approved customer notice, signed outside
// Aftory and published by a person. The server decides what may be published; the screen shows it.
import { api } from './client';
import { saveFile } from './download';

export type AdvisoryState = 'draft' | 'prepared' | 'published';
export type AdvisoryLanguage = 'en' | 'pl';
export type Remediation = 'vendor_fix' | 'mitigation' | 'workaround' | 'none_available' | 'no_fix_planned';
export const remediations: Remediation[] = ['vendor_fix', 'mitigation', 'workaround', 'none_available', 'no_fix_planned'];
export type AdvisoryOutcome = 'affected' | 'fixed' | 'not_affected' | 'unknown';
export type PublishedFile = 'json' | 'asc' | 'html' | 'sha256' | 'sha512';
export const publishedFiles: PublishedFile[] = ['json', 'asc', 'html', 'sha256', 'sha512'];

export interface PublicAdvisory {
  id: string;
  noticeId: string;
  productId: string;
  productName: string;
  vulnerabilityId: string;
  trackingId: string;
  language: AdvisoryLanguage;
  title: string;
  state: AdvisoryState;
  publishedVersion: number;
  revision: number;
  createdAt: string;
  editedAt: string;
}

export interface AdvisoryText {
  title: string;
  description: string;
  remediation: Remediation;
  remediationText: string;
  remediationUrl: string | null;
  leftOutReleases: string[];
  allowedWords: string[];
}

export interface AdvisoryRelease {
  releaseId: string;
  version: string;
  outcome: AdvisoryOutcome;
  basis: 'assessment' | 'review' | 'match';
  leftOut: boolean;
  releaseExternalId: string;
}

export type IssueCode = 'no_settings' | 'notice_not_approved' | 'no_versions' | 'version_conflict' | 'version_name' | 'fix_without_version' | 'customer_data';

export interface AdvisoryIssue {
  code: IssueCode;
  subject: string | null;
  kind: 'placeholder' | 'email' | 'customer' | 'customer_id' | 'contact' | 'installation' | null;
}

export interface PublishedVersion {
  number: number;
  summary: string;
  releasedAt: string;
  sha256: string;
  signingKeyFingerprint: string;
  noticeRevision: number;
  noticeSha256: string;
  publishedAt: string;
  publishedByName: string | null;
}

export interface PublicAdvisoryDetail {
  advisory: PublicAdvisory;
  text: AdvisoryText & { editedByName: string | null };
  source: { approvedRevision: number | null; approvedAt: string | null; approvedByName: string | null };
  releases: AdvisoryRelease[];
  issues: AdvisoryIssue[];
  fileName: string;
  address: string | null;
  differsFromPublished: boolean;
  prepared: {
    version: number;
    sha256: string;
    summary: string;
    preparedAt: string;
    validUntil: string;
    preparedByName: string | null;
    noticeRevision: number;
  } | null;
  versions: PublishedVersion[];
}

export interface AdvisorySettings {
  configured: boolean;
  publisherName: string | null;
  publisherNamespace: string | null;
  baseUrl: string | null;
  idPrefix: string | null;
  contactDetails: string | null;
  signingKey: string | null;
  signingKeyFingerprint: string | null;
  signingKeyUserIds: string[];
  signingKeyExpiresAt: string | null;
  signingKeyProblem: string | null;
  revision: number;
}

export interface AdvisorySettingsInput {
  revision: number;
  publisherName: string;
  publisherNamespace: string;
  baseUrl: string;
  idPrefix: string;
  contactDetails: string | null;
  signingKey: string;
}

const path = (id: string) => `/public-advisories/${encodeURIComponent(id)}`;

export const listAdvisories = (tenantId: string, signal?: AbortSignal) =>
  api<{ items: PublicAdvisory[] }>('/public-advisories', { tenantId, signal }).then((r) => r.items);

export const getAdvisory = (tenantId: string, id: string, signal?: AbortSignal) => api<PublicAdvisoryDetail>(path(id), { tenantId, signal });

export const createAdvisory = (tenantId: string, noticeId: string, language: AdvisoryLanguage) =>
  api<PublicAdvisoryDetail>('/public-advisories', { method: 'POST', tenantId, body: { noticeId, language } });

export const editAdvisory = (tenantId: string, id: string, revision: number, text: AdvisoryText) =>
  api<PublicAdvisoryDetail>(path(id), { method: 'PUT', tenantId, body: { revision, ...text } });

export const discardAdvisory = (tenantId: string, id: string) => api<unknown>(path(id), { method: 'DELETE', tenantId });

export const prepareAdvisory = (tenantId: string, id: string, revision: number, summary: string | null) =>
  api<PublicAdvisoryDetail>(`${path(id)}/prepare`, { method: 'POST', tenantId, body: { revision, summary } });

export const publishAdvisory = (tenantId: string, id: string, input: { revision: number; sha256: string; signature: string }) =>
  api<PublicAdvisoryDetail>(`${path(id)}/publish`, { method: 'POST', tenantId, body: input });

export const downloadPrepared = (tenantId: string, id: string, kind: 'json' | 'html') =>
  saveFile(`/api/v1${path(id)}/prepared/${kind}`, tenantId, `advisory.${kind}`);

export const downloadPublished = (tenantId: string, id: string, version: number, kind: PublishedFile) =>
  saveFile(`/api/v1${path(id)}/versions/${version}/${kind}`, tenantId, `advisory.${kind}`);

export const getAdvisorySettings = (tenantId: string, signal?: AbortSignal) => api<AdvisorySettings>('/public-advisory-settings', { tenantId, signal });

export const saveAdvisorySettings = (tenantId: string, input: AdvisorySettingsInput) =>
  api<AdvisorySettings>('/public-advisory-settings', { method: 'PUT', tenantId, body: input });
