// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { api } from './client';

// Thin typed client. The UI only displays what the API returns; it never derives security state.

export interface SystemInfo {
  product: string;
  version: string;
  apiVersion: string;
}

export async function fetchSystemInfo(signal?: AbortSignal): Promise<SystemInfo> {
  const response = await fetch('/api/v1/system/info', { signal, headers: { Accept: 'application/json' } });
  if (!response.ok) throw new Error(`API responded ${response.status}`);
  return (await response.json()) as SystemInfo;
}

/** Release notes of this build and the instance's upgrade history (PSCP-081). Text only: the UI never renders HTML from it. */
export interface ReleaseNotes {
  version: string;
  revision: string | null;
  installed: { version: string; revision: string | null; installedAt: string }[];
  releases: { version: string | null; date: string | null; language: 'en' | 'pl'; items: string[]; current: boolean }[];
  seenVersion: string | null;
  /** True for an administrator after an upgrade until they dismiss it; decided by the server. */
  notice: boolean;
}

export const fetchReleaseNotes = (lang: string, signal?: AbortSignal) =>
  api<ReleaseNotes>(`/system/release-notes?lang=${encodeURIComponent(lang)}`, { signal });

export const markReleaseNotesSeen = () => api<undefined>('/system/release-notes/seen', { method: 'POST' });
