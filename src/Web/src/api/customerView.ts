// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The customer view (PSCP-103, docs/84) for members. The customer's side is src/viewer, a page of its own that never
// calls this API.
import { api } from './client';
import { saveBlob } from './download';

export type Impact = 'affected' | 'fixed' | 'not_affected' | 'not_confirmed';

export interface ImpactRow {
  installationExternalId: string;
  impact: Impact;
  validUntil: string | null;
}

export interface ViewInstallation {
  externalId: string;
  product: string;
  environment: string;
  versions: string[];
  nodes: number;
  nodesNotConfirmed: number;
  support: 'supported' | 'eol' | 'unknown';
  supportUntil: string | null;
}

export interface ViewRelease {
  id: string;
  product: string;
  version: string;
  sbomFormat: string | null;
  vexStatements: number | null;
}

export interface ViewNotice {
  vulnerability: string;
  product: string;
  sentAt: string;
  followUp: boolean;
  en: { subject: string; body: string };
  pl: { subject: string; body: string };
  installations: ImpactRow[];
}

export interface ViewAdvisory {
  trackingId: string;
  vulnerability: string;
  product: string;
  title: string;
  language: string;
  version: number;
  releasedAt: string;
  url: string;
  installations: ImpactRow[];
}

export type IssueStanding = 'release_with_fault' | 'may_occur' | 'release_with_fix' | 'release_without_fault' | 'conditions_not_met' | 'not_confirmed';

/** A known issue the customer was told about; apart from notices, which are about vulnerabilities. */
export interface ViewKnownIssue {
  number: string;
  product: string;
  sentAt: string;
  followUp: boolean;
  en: { subject: string; body: string };
  pl: { subject: string; body: string };
  installations: { installationExternalId: string; standing: IssueStanding; validUntil: string | null }[];
}

export interface CustomerView {
  organisation: string;
  customer: string;
  asOf: string;
  linkExpiresAt: string | null;
  installationsTotal: number;
  installations: ViewInstallation[];
  releases: ViewRelease[];
  notices: ViewNotice[];
  advisories: ViewAdvisory[];
  /** Left out by snapshots made before known issues existed. */
  knownIssues?: ViewKnownIssue[];
}

export interface CustomerViewPreview {
  view: CustomerView;
  assessmentsHeldBack: number;
}

export type PortalState = 'waiting' | 'sent' | 'failed' | 'removing' | 'removed';

export interface AccessLink {
  id: string;
  label: string;
  portalId: string;
  includeSbom: boolean;
  includeVex: boolean;
  createdAt: string;
  createdByName: string | null;
  expiresAt: string;
  revokedAt: string | null;
  revokedReason: 'person' | 'customer_archived' | null;
  active: boolean;
  portal: PortalState;
  publishedAt: string | null;
  lastError: string | null;
  opens: number;
  lastOpenedAt: string | null;
}

export interface AccessLinkList {
  portalUrl: string | null;
  refreshMinutes: number;
  items: AccessLink[];
  lifetimeDays: number[];
  defaultLifetimeDays: number;
  maxActive: number;
}

export interface AccessLinkInput {
  label: string;
  lifetimeDays: number;
  includeSbom: boolean;
  includeVex: boolean;
}

export type ViewFile = 'sbom' | 'openvex' | 'cyclonedx';

/** What a snapshot holds once decrypted (docs/84 §4). */
export interface SnapshotDocument {
  version: number;
  view: CustomerView;
  files: { releaseId: string; type: ViewFile; fileName: string; mediaType: string; content: string }[];
  leftOut: { releaseId: string; type: ViewFile }[];
}

export interface SealedView {
  code: string;
  snapshot: string;
  asOf: string;
  files: number;
  sha256: string;
}

export const listAccessLinks = (tenantId: string, customerId: string, signal?: AbortSignal) =>
  api<AccessLinkList>(`/customers/${customerId}/access-links`, { tenantId, signal });

export const createAccessLink = (tenantId: string, customerId: string, body: AccessLinkInput) =>
  api<{ link: AccessLink; address: string }>(`/customers/${customerId}/access-links`, { method: 'POST', body, tenantId });

export const revokeAccessLink = (tenantId: string, linkId: string) => api<AccessLink>(`/customer-access-links/${linkId}/revoke`, { method: 'POST', tenantId });

export const previewCustomerView = (tenantId: string, customerId: string, signal?: AbortSignal) =>
  api<CustomerViewPreview>(`/customers/${customerId}/customer-view`, { tenantId, signal });

/** Where a file carries its snapshot; the empty element is in the page of the viewer build (viewer.html). */
const slot = '<script type="application/jose" id="snapshot"></script>';

/**
 * Downloads the customer's page with an encrypted snapshot inside and returns its code. The page is fetched first: without
 * it there would be an export on record that nobody got.
 */
export async function downloadSealedView(tenantId: string, customerId: string, fileName: string, body: Pick<AccessLinkInput, 'includeSbom' | 'includeVex'>) {
  const response = await fetch('/customer-view/viewer.html', { credentials: 'same-origin' });
  const page = response.ok ? await response.text() : '';
  if (page.split(slot).length !== 2) throw new Error('The page for the file is missing from this build.');
  const sealed = await api<SealedView>(`/customers/${customerId}/customer-view/export`, { method: 'POST', body, tenantId });
  saveBlob(new Blob([page.replace(slot, slot.replace('><', `>${sealed.snapshot}<`))], { type: 'text/html' }), fileName);
  return sealed.code;
}
