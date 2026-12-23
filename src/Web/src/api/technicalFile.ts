// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Technical documentation of a release (PSCP-102, docs/83): the readiness list, the documents behind it and packages.
import { api } from './client';
import { saveFile } from './download';

export const documentKinds = [
  'product_description',
  'user_instructions',
  'architecture',
  'vulnerability_handling',
  'production_process',
  'risk_assessment',
  'support_period_basis',
  'standards',
  'test_reports',
  'declaration_of_conformity',
  'other',
] as const;
export type DocumentKind = (typeof documentKinds)[number];

/** Points the regulation always asks for: the server refuses "does not apply" for them. */
export const alwaysNeeded: readonly DocumentKind[] = ['risk_assessment', 'declaration_of_conformity', 'other'];

/** What Aftory works out itself, in the order of the list. */
export const recordedCodes = [
  'release_identity',
  'sbom',
  'vulnerability_check',
  'vulnerability_decisions',
  'known_vulnerabilities',
  'support_period',
  'vulnerability_contact',
] as const;
export type ReadinessCode = (typeof recordedCodes)[number] | Exclude<DocumentKind, 'other'>;

export type ReadinessState = 'ready' | 'attention' | 'missing' | 'not_applicable';
export type ReadinessReason =
  | 'files_registered'
  | 'no_files'
  | 'no_sbom'
  | 'no_components'
  | 'sbom_accepted'
  | 'checked'
  | 'older_sbom'
  | 'never_checked'
  | 'undecided'
  | 'unclear_matches'
  | 'not_checked'
  | 'all_decided'
  | 'affected'
  | 'none_affected'
  | 'not_in_policy'
  | 'no_end_date'
  | 'no_end_date_in_a_channel'
  | 'support_ended'
  | 'channels_differ'
  | 'under_five_years'
  | 'end_date_set'
  | 'no_contact'
  | 'security_txt_expired'
  | 'no_disclosure_policy'
  | 'contact_set'
  | 'document_added'
  | 'link_only'
  | 'not_applicable'
  | 'no_document';

export interface ReadinessItem {
  code: ReadinessCode;
  reference: string;
  state: ReadinessState;
  reason: ReadinessReason;
  count: number | null;
  exploited: number | null;
  date: string | null;
  documents: string[];
}

export type DocumentForm = 'file' | 'link' | 'not_applicable' | 'withdrawn';
export type DocumentScope = 'product' | 'release';

export interface DocumentVersion {
  id: string;
  version: number;
  form: DocumentForm;
  title: string;
  fileName: string | null;
  fileSize: number | null;
  sha256: string | null;
  url: string | null;
  note: string | null;
  documentDate: string | null;
  createdAt: string;
  createdByName: string | null;
}

export interface TechnicalDocument {
  id: string;
  kind: DocumentKind;
  scope: DocumentScope;
  current: DocumentVersion;
  versions: DocumentVersion[];
}

export type PackageLanguage = 'en' | 'pl';

export interface TechnicalPackage {
  id: string;
  number: number;
  language: PackageLanguage;
  files: number;
  size: number;
  missing: number;
  attention: number;
  manifestSha256: string;
  createdAt: string;
  createdByName: string | null;
}

export interface TechnicalFileOverview {
  releaseId: string;
  evaluatedAt: string;
  items: ReadinessItem[];
  documents: TechnicalDocument[];
  packages: TechnicalPackage[];
  maxFileBytes: number;
  fileTypes: string[];
}

export interface DocumentInput {
  /** The document this is the next version of; it keeps its kind and scope. */
  documentId?: string;
  form: DocumentForm;
  kind?: DocumentKind;
  scope?: DocumentScope;
  title?: string;
  note?: string;
  date?: string;
  url?: string;
  file?: File;
}

const release = (releaseId: string) => `/releases/${encodeURIComponent(releaseId)}`;

export const getTechnicalFile = (tenantId: string, releaseId: string, signal?: AbortSignal) =>
  api<TechnicalFileOverview>(`${release(releaseId)}/technical-file`, { tenantId, signal });

export const addDocument = (tenantId: string, releaseId: string, { file, ...fields }: DocumentInput) => {
  const form = new FormData();
  for (const [name, value] of Object.entries(fields)) if (value) form.append(name, value);
  if (file) form.append('file', file, file.name);
  return api<TechnicalFileOverview>(`${release(releaseId)}/technical-documents`, { method: 'POST', tenantId, form });
};

export const downloadDocument = (tenantId: string, version: DocumentVersion) =>
  saveFile(`/api/v1/technical-documents/${encodeURIComponent(version.id)}/file`, tenantId, version.fileName ?? 'document');

export const createPackage = (tenantId: string, releaseId: string, language: PackageLanguage) =>
  api<TechnicalPackage>(`${release(releaseId)}/technical-files`, { method: 'POST', tenantId, body: { language } });

export const downloadPackage = (tenantId: string, item: TechnicalPackage) =>
  saveFile(`/api/v1/technical-files/${encodeURIComponent(item.id)}/download`, tenantId, `technical-file-${item.number}.zip`);
