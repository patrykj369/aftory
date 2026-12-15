// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SBOM import and revisions of a release (PSCP-011, PSCP-060). Validation happens on the server; the UI
// shows its verdict and reasons. The format travels as the media type, chosen by the person.
import { api } from './client';
import type { Page } from './products';

export interface SbomIssue {
  path: string;
  message: string;
}

export type SbomFormat = 'cyclonedx-json' | 'cyclonedx-xml' | 'spdx-json' | 'spdx-tag-value';

export const sbomFormats: readonly SbomFormat[] = ['cyclonedx-json', 'cyclonedx-xml', 'spdx-json', 'spdx-tag-value'];

const mediaTypes: Record<SbomFormat, string> = {
  'cyclonedx-json': 'application/vnd.cyclonedx+json',
  'cyclonedx-xml': 'application/vnd.cyclonedx+xml',
  'spdx-json': 'application/spdx+json',
  'spdx-tag-value': 'text/spdx',
};

const extensions: Record<SbomFormat, string> = {
  'cyclonedx-json': '.cdx.json',
  'cyclonedx-xml': '.cdx.xml',
  'spdx-json': '.spdx.json',
  'spdx-tag-value': '.spdx',
};

/** A first guess from the file name; the person can change it before sending. */
export const sbomFormatOf = (fileName: string): SbomFormat => {
  const name = fileName.toLowerCase();
  if (name.endsWith('.spdx.json')) return 'spdx-json';
  if (name.endsWith('.spdx')) return 'spdx-tag-value';
  if (name.endsWith('.xml')) return 'cyclonedx-xml';
  return 'cyclonedx-json';
};

/** "CycloneDX 1.7 JSON", "SPDX 2.3 tag-value": standard names, the same in every language. */
export const sbomFormatLabel = (format: SbomFormat, specVersion?: string) => {
  const [family, encoding] = format.startsWith('spdx') ? ['SPDX', format.slice(5)] : ['CycloneDX', format.slice(10)];
  const name = encoding === 'json' ? 'JSON' : encoding === 'xml' ? 'XML' : encoding;
  return specVersion ? `${family} ${specVersion} ${name}` : `${family} ${name}`;
};

export interface SbomImport {
  id: string;
  releaseId: string;
  format: SbomFormat;
  status: 'queued' | 'accepted' | 'unchanged' | 'rejected';
  documentSha256: string;
  size: number;
  createdAt: string;
  completedAt: string | null;
  jobId: string;
  jobState: 'queued' | 'running' | 'succeeded' | 'failed' | 'dead_lettered';
  jobError: string | null;
  revisionId: string | null;
  revision: number | null;
  errors: SbomIssue[];
}

export interface SbomRevision {
  id: string;
  releaseId: string;
  revision: number;
  format: SbomFormat;
  specVersion: string;
  documentSha256: string;
  serialNumber: string | null;
  bomVersion: number | null;
  subjectName: string | null;
  subjectVersion: string | null;
  generatedAt: string | null;
  componentCount: number;
  importedAt: string;
  current: boolean;
}

export interface SbomComponent {
  ordinal: number;
  bomRef: string | null;
  type: string;
  group: string | null;
  name: string;
  version: string | null;
  purl: string | null;
}

const rel = (releaseId: string) => `/releases/${encodeURIComponent(releaseId)}`;

export const listSbomImports = (tenantId: string, releaseId: string, signal?: AbortSignal) =>
  api<{ items: SbomImport[] }>(`${rel(releaseId)}/sbom-imports`, { tenantId, signal }).then((r) => r.items);

export const listSbomRevisions = (tenantId: string, releaseId: string, signal?: AbortSignal) =>
  api<{ items: SbomRevision[] }>(`${rel(releaseId)}/sbom-revisions`, { tenantId, signal }).then((r) => r.items);

export const listSbomComponents = (tenantId: string, revisionId: string, q: string, cursor: string | null, signal?: AbortSignal) => {
  const params = new URLSearchParams();
  if (q) params.set('q', q);
  if (cursor) params.set('cursor', cursor);
  const s = params.toString();
  return api<Page<SbomComponent>>(`/sbom-revisions/${encodeURIComponent(revisionId)}/components${s ? `?${s}` : ''}`, { tenantId, signal });
};

/** Sends the file as it is: the server keeps the exact bytes as evidence. */
export const importSbom = (tenantId: string, releaseId: string, file: Blob, format: SbomFormat) =>
  api<unknown>(`${rel(releaseId)}/sbom-imports`, {
    method: 'POST',
    tenantId,
    raw: { body: file, contentType: mediaTypes[format] },
  });

/** Fetches the stored original (with the tenant header a plain link cannot send) and saves it. */
export async function downloadSbom(tenantId: string, revision: SbomRevision) {
  const response = await fetch(`/api/v1/sbom-revisions/${encodeURIComponent(revision.id)}/document`, {
    credentials: 'same-origin',
    headers: { 'X-Aftory-Tenant': tenantId },
  });
  if (!response.ok) throw new Error(`Download failed (${response.status})`);
  const url = URL.createObjectURL(await response.blob());
  const a = document.createElement('a');
  a.href = url;
  a.download = `sbom-r${revision.revision}-${revision.documentSha256.slice(0, 12)}${extensions[revision.format] ?? '.cdx.json'}`;
  a.click();
  URL.revokeObjectURL(url);
}
