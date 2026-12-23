// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The customer view (PSCP-103, docs/84). Members manage links with their session; the customer reads with the link's
// code as a bearer value and no session at all.
import { api } from './client';
import { saveFileWith as saveFile } from './download';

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
}

export interface CustomerViewPreview {
  view: CustomerView;
  assessmentsHeldBack: number;
}

export interface AccessLink {
  id: string;
  label: string;
  prefix: string;
  includeSbom: boolean;
  includeVex: boolean;
  createdAt: string;
  createdByName: string | null;
  expiresAt: string;
  lastUsedAt: string | null;
  revokedAt: string | null;
  revokedReason: 'person' | 'customer_archived' | null;
  active: boolean;
}

export interface AccessLinkList {
  enabled: boolean;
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

export const listAccessLinks = (tenantId: string, customerId: string, signal?: AbortSignal) =>
  api<AccessLinkList>(`/customers/${customerId}/access-links`, { tenantId, signal });

export const createAccessLink = (tenantId: string, customerId: string, body: AccessLinkInput) =>
  api<{ link: AccessLink; code: string }>(`/customers/${customerId}/access-links`, { method: 'POST', body, tenantId });

export const revokeAccessLink = (tenantId: string, linkId: string) => api<AccessLink>(`/customer-access-links/${linkId}/revoke`, { method: 'POST', tenantId });

export const previewCustomerView = (tenantId: string, customerId: string, signal?: AbortSignal) =>
  api<CustomerViewPreview>(`/customers/${customerId}/customer-view`, { tenantId, signal });

const bearer = (code: string) => ({ Authorization: `Bearer ${code}` });

export const getCustomerView = (code: string, signal?: AbortSignal) => api<CustomerView>('/public/customer-view', { headers: bearer(code), signal });

/** The code sits behind the #, the part of an address that browsers never send to a server. */
export const customerViewAddress = (code: string) => `${window.location.origin}/customer-view#${code}`;

export async function downloadViewFile(code: string, release: ViewRelease, file: ViewFile) {
  const path = file === 'sbom' ? 'sbom' : `vex?format=${file}`;
  await saveFile(`/api/v1/public/customer-view/releases/${release.id}/${path}`, bearer(code), `${file}.json`);
}
