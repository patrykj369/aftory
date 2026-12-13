// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// VEX for one release (PSCP-061, FR-035). An imported statement becomes at most a draft assessment that a Security
// Manager must approve; it never closes anything by itself. Export carries approved assessments only.
import { api } from './client';
import type { Outcome } from './assessments';

export type VexFormat = 'openvex' | 'cyclonedx';
export type VexResult = 'draft_created' | 'unchanged' | 'open_draft' | 'ambiguous' | 'invalid' | 'changed_meanwhile';

export interface VexItem {
  index: number;
  vulnerabilityId: string | null;
  status: string | null;
  outcome: Outcome | null;
  result: VexResult;
  revision: number | null;
  problem: string | null;
}

export interface VexPreview {
  format: VexFormat;
  documentId: string | null;
  author: string | null;
  issuedAt: string | null;
  statements: number;
  items: VexItem[];
}

export interface VexImport extends VexPreview {
  id: string;
  releaseId: string;
  fileName: string;
  documentSha256: string;
  size: number;
  draftsCreated: number;
  importedAt: string;
  importedBy: string | null;
}

const contentType = (file: File) => (file.type === 'application/vnd.cyclonedx+json' ? file.type : 'application/json');

const upload = <T>(tenantId: string, releaseId: string, file: File, dryRun: boolean) =>
  api<T>(
    `/releases/${encodeURIComponent(releaseId)}/vex?fileName=${encodeURIComponent(file.name || 'vex.json')}${dryRun ? '&dryRun=true' : ''}`,
    { method: 'POST', tenantId, raw: { body: file, contentType: contentType(file) } },
  );

/** What importing the document would do; writes nothing. */
export const previewVex = (tenantId: string, releaseId: string, file: File) => upload<VexPreview>(tenantId, releaseId, file, true);

export const importVex = (tenantId: string, releaseId: string, file: File) => upload<VexImport>(tenantId, releaseId, file, false);

export const listVexImports = (tenantId: string, releaseId: string, signal?: AbortSignal) =>
  api<{ items: VexImport[] }>(`/releases/${encodeURIComponent(releaseId)}/vex/imports`, { tenantId, signal }).then((r) => r.items);

async function save(url: string, tenantId: string, fallback: string) {
  const response = await fetch(url, { credentials: 'same-origin', headers: { 'X-Aftory-Tenant': tenantId } });
  if (!response.ok) throw new Error(`Download failed (${response.status})`);
  const name = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(response.headers.get('Content-Disposition') ?? '')?.[1];
  const href = URL.createObjectURL(await response.blob());
  const a = document.createElement('a');
  a.href = href;
  a.download = decodeURIComponent(name ?? fallback).replace(/[^A-Za-z0-9._-]/g, '_');
  a.click();
  URL.revokeObjectURL(href);
}

/** The release's approved assessments as a VEX document. */
export const downloadVex = (tenantId: string, releaseId: string, format: VexFormat) =>
  save(`/api/v1/releases/${encodeURIComponent(releaseId)}/vex?format=${format}`, tenantId, format === 'cyclonedx' ? 'vex.cdx.json' : 'openvex.json');

/** A document as it was imported. */
export const downloadVexImport = (tenantId: string, item: VexImport) =>
  save(`/api/v1/vex-imports/${encodeURIComponent(item.id)}/document`, tenantId, item.fileName);
