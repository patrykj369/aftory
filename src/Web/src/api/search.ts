// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// One search over the records of the organisation (PSCP-139). It finds them by name and says nothing about their state.
import { api } from './client';

export type RecordKind = 'vulnerability' | 'known_issue' | 'installation' | 'customer' | 'product' | 'release' | 'campaign';

export interface FoundRecord {
  /** Of a vulnerability: its identifier, such as a CVE number. */
  id: string;
  title: string;
  /** Where it belongs: the customer and product of an installation, the component of a vulnerability. */
  context: string[];
}

export interface SearchResult {
  query: string;
  groups: { kind: RecordKind; total: number; items: FoundRecord[] }[];
}

/** The server refuses anything shorter. */
export const minSearchLength = 2;

export const searchRecords = (tenantId: string, q: string, signal?: AbortSignal) =>
  api<SearchResult>(`/search?${new URLSearchParams({ q }).toString()}`, { tenantId, signal });
