// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Campaign reports and the overview (PSCP-035, FR-065).
import type { Locale } from '../i18n/core';
import { api } from './client';
import type { KnownIssueReview, SubjectRef } from './knownIssues';
import type { InstallationState } from './installedBase';

export type ReportFormat = 'json' | 'csv' | 'html';
export const reportFormats: ReportFormat[] = ['html', 'csv', 'json'];

export interface CampaignReport {
  id: string;
  campaignId: string;
  campaignStatus: string;
  scopeRevision: number;
  policyRevision: number;
  evaluatedAt: string;
  installations: number;
  sha256: string;
  createdAt: string;
  createdBy: string | null;
}

export interface OverviewCampaign {
  id: string;
  title: string;
  status: string;
  productName: string;
  subject: SubjectRef;
  vulnerabilityId: string | null;
  installations: number;
  totals: Record<string, number>;
  blocking: number;
  newInstallations: number;
  reviewRequired: boolean;
  openTasks: number;
  dueAt: string | null;
  nextExpiry: string | null;
}

export interface Overview {
  campaigns: OverviewCampaign[];
  truncated: boolean;
  closedCampaigns: number;
  totals: Record<string, number>;
  /** Customers said that a known issue still occurs on a release assessed as fixed (docs/114 §9). */
  issueReviews: KnownIssueReview[];
  /** Known issues where something waits for approval: the issue, a change of its description or decisions about releases. */
  issuesWaiting: { issueId: string; issueNumber: string; title: string; productName: string; what: 'issue' | 'changes' | 'releases' }[];
  expiring: {
    campaignId: string;
    subject: SubjectRef;
    vulnerabilityId: string | null;
    installationId: string;
    installationExternalId: string;
    customerName: string;
    state: InstallationState;
    validUntil: string;
  }[];
  sources:
    | {
        id: string;
        name: string;
        status: string;
        issue: 'not_activated' | 'suspended' | 'never_seen' | 'silent' | 'quarantining' | 'degraded';
        lastSeenAt: string | null;
      }[]
    | null;
  /** Null, like the sources, for a person limited to chosen products: these belong to the whole organisation (PSCP-149). */
  jobs: { failing: number; deadLettered: number } | null;
  evaluatedAt: string;
}

const enc = encodeURIComponent;

export const listReports = (tenantId: string, campaignId: string, signal?: AbortSignal) =>
  api<{ items: CampaignReport[] }>(`/campaigns/${enc(campaignId)}/reports`, { tenantId, signal });

export const createReport = (tenantId: string, campaignId: string) =>
  api<CampaignReport>(`/campaigns/${enc(campaignId)}/reports`, { method: 'POST', tenantId });

export const getOverview = (tenantId: string, signal?: AbortSignal) => api<Overview>('/overview', { tenantId, signal });

/** Saves one rendering of a stored report; the server audits every export. */
export async function downloadReport(tenantId: string, report: CampaignReport, format: ReportFormat, language: Locale) {
  const response = await fetch(`/api/v1/campaign-reports/${enc(report.id)}/export?format=${format}&lang=${language}`, {
    credentials: 'same-origin',
    headers: { 'X-Aftory-Tenant': tenantId },
  });
  if (!response.ok) throw new Error(`Download failed (${response.status})`);
  const disposition = response.headers.get('Content-Disposition') ?? '';
  const name = /filename="?([^";]+)"?/.exec(disposition)?.[1] ?? `aftory-report-${report.sha256.slice(0, 8)}.${format}`;
  const url = URL.createObjectURL(await response.blob());
  const a = document.createElement('a');
  a.href = url;
  a.download = name.replace(/[^A-Za-z0-9._-]/g, '_');
  a.click();
  URL.revokeObjectURL(url);
}

/** What waits in one part of the menu, and how much of it is urgent or late. */
export interface Waiting {
  count: number;
  urgent: number;
}

export interface WaitingCounts {
  alerts: Waiting;
  campaigns: Waiting;
  /** Null for a role that may not see vulnerability reports. */
  reports: Waiting | null;
  cra: Waiting;
}

export const getWaiting = (tenantId: string, signal?: AbortSignal) => api<WaitingCounts>('/waiting', { tenantId, signal });
