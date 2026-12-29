// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// An AI assistant the company already uses reads Aftory's answers (PSCP-168, docs/111). Off until an administrator
// turns it on; the server decides what leaves and in what form.
import { api } from './client';

export type AssistantMode = 'off' | 'names_hidden' | 'names_shown';

export interface AssistantAccess {
  mode: AssistantMode;
  revision: number;
  updatedAt: string | null;
  /** Where an assistant connects. */
  address: string;
  /** Set by the operator; otherwise it is the address this page was opened with. */
  addressConfirmed: boolean;
  questions: { name: string; title: string }[];
}

export const getAssistantAccess = (tenantId: string, signal?: AbortSignal) => api<AssistantAccess>('/assistant-access', { tenantId, signal });

export const setAssistantAccess = (tenantId: string, mode: AssistantMode, revision: number) =>
  api<AssistantAccess>('/assistant-access', {
    method: 'PUT',
    tenantId,
    body: { mode, revision },
  });
