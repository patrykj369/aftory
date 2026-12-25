// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Periodic fleet reports (PSCP-049, FR-029, docs/45): schedules run in the local worker; every report is a stored snapshot.
import type { Locale } from '../i18n/core';
import { api } from './client';
import type { ReportFormat } from './reports';

export type Cadence = 'daily' | 'weekly' | 'monthly';
export const cadences: Cadence[] = ['daily', 'weekly', 'monthly'];

export interface Named {
  id: string;
  name: string;
}

export interface FleetReportSchedule {
  id: string;
  name: string;
  product: Named | null;
  customer: Named | null;
  cadence: Cadence;
  timeOfDay: string;
  dayOfWeek: number | null;
  dayOfMonth: number | null;
  timeZone: string;
  active: boolean;
  nextRunAt: string | null;
  revision: number;
  createdAt: string;
  updatedAt: string;
  lastReportAt: string | null;
}

export interface ScheduleInput {
  name: string;
  productId?: string | null;
  customerId?: string | null;
  cadence: Cadence;
  timeOfDay: string;
  dayOfWeek?: number | null;
  dayOfMonth?: number | null;
  timeZone: string;
  active: boolean;
}

export interface FleetReport {
  id: string;
  trigger: 'schedule' | 'manual';
  scheduleId: string | null;
  scheduleName: string | null;
  scheduledFor: string | null;
  product: Named | null;
  customer: Named | null;
  installations: number;
  truncated: boolean;
  nodesInScope: number;
  nodesFresh: number;
  notFresh: number;
  updateOverdue: number;
  updateDue: number;
  updateUnknown: number;
  supportEol: number;
  divergent: number;
  evidencePolicyRevision: number;
  evaluatedAt: string;
  sha256: string;
  createdAt: string;
}

const enc = encodeURIComponent;

export const listSchedules = (tenantId: string, signal?: AbortSignal) =>
  api<{ items: FleetReportSchedule[] }>('/fleet-report-schedules', { tenantId, signal });

export const createSchedule = (tenantId: string, input: ScheduleInput) =>
  api<FleetReportSchedule>('/fleet-report-schedules', { method: 'POST', tenantId, body: input });

export const updateSchedule = (tenantId: string, schedule: FleetReportSchedule, input: ScheduleInput) =>
  api<FleetReportSchedule>(`/fleet-report-schedules/${enc(schedule.id)}`, {
    method: 'PUT',
    tenantId,
    body: input,
    headers: { 'If-Match': `"${schedule.revision}"` },
  });

export const listFleetReports = (tenantId: string, signal?: AbortSignal) => api<{ items: FleetReport[] }>('/fleet-reports', { tenantId, signal });

export const createFleetReport = (tenantId: string, scope: { productId?: string; customerId?: string }) =>
  api<FleetReport>('/fleet-reports', { method: 'POST', tenantId, body: scope });

/** Saves one rendering of a stored snapshot; the server audits every export. */
export async function downloadFleetReport(tenantId: string, report: FleetReport, format: ReportFormat, language: Locale) {
  const response = await fetch(`/api/v1/fleet-reports/${enc(report.id)}/export?format=${format}&lang=${language}`, {
    credentials: 'same-origin',
    headers: { 'X-Aftory-Tenant': tenantId },
  });
  if (!response.ok) throw new Error(`Download failed (${response.status})`);
  const disposition = response.headers.get('Content-Disposition') ?? '';
  const name = /filename="?([^";]+)"?/.exec(disposition)?.[1] ?? `aftory-fleet-${report.sha256.slice(0, 8)}.${format}`;
  const url = URL.createObjectURL(await response.blob());
  const a = document.createElement('a');
  a.href = url;
  a.download = name.replace(/[^A-Za-z0-9._-]/g, '_');
  a.click();
  URL.revokeObjectURL(url);
}
