// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The one-off measurement of a server (PSCP-164, docs/39): the files to download and the result sent back. The result goes
// to the ordinary ingest with the token of a source, exactly as aftory-emit sends it: the server decides what it is worth.
import { api, refusal } from './client';
import type { ObservationValidation, QuarantineReason } from './sources';

export type MeasurementPlatform = 'win-x64' | 'win-x86' | 'linux-x64';

export interface MeasurementTool {
  platform: MeasurementPlatform;
  fileName: string;
  size: number;
  sha256: string;
}

export interface MeasurementReceipt {
  evidenceId: string;
  eventId: string;
  receivedAt: string;
  validation: ObservationValidation;
  validationReasons: QuarantineReason[];
}

export const listMeasurementTools = (signal?: AbortSignal) => api<{ items: MeasurementTool[] }>('/measurement-tools', { signal }).then((r) => r.items);

export const measurementToolHref = (platform: MeasurementPlatform) => `/api/v1/measurement-tools/${platform}`;

/**
 * Sends the measurement as the source the token belongs to. Without the session cookie: the token alone says who sends.
 * It is kept nowhere, neither here nor in the browser's storage.
 */
export async function sendMeasurement(token: string, measurement: string): Promise<MeasurementReceipt> {
  const response = await fetch('/api/v1/ingest/events', {
    method: 'POST',
    credentials: 'omit',
    headers: { Accept: 'application/json', 'Content-Type': 'application/json', Authorization: `Bearer ${token}` },
    body: measurement,
  });
  if (!response.ok) {
    const problem = (await response.json().catch(() => ({}))) as { detail?: string; errors?: Record<string, string[]> };
    throw await refusal(response.status, problem.detail, problem.errors);
  }
  return (await response.json()) as MeasurementReceipt;
}
