// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// What customers run around the product: the dictionary of components, the facts about each installation, and ranges of
// versions used by known issues and by requirements of releases (docs/115 §4).
import { api } from './client';

export interface ComponentRange {
  componentId: string;
  key: string;
  name: string;
  from: string | null;
  below: string | null;
  versions: string[] | null;
}

export interface ComponentRangeInput {
  componentKey?: string | null;
  from?: string | null;
  below?: string | null;
  versions?: string[] | null;
}

export interface EnvironmentComponentInput {
  key?: string | null;
  name?: string | null;
  kind?: 'os' | 'database' | 'runtime' | 'service' | 'other' | null;
  comparison?: 'semver' | 'dotted' | 'listed' | null;
}

export interface EnvironmentComponent {
  id: string;
  key: string;
  name: string;
  kind: 'os' | 'database' | 'runtime' | 'service' | 'other';
  comparison: 'semver' | 'dotted' | 'listed';
}

export interface EnvironmentDictionaryInput {
  components?: EnvironmentComponentInput[] | null;
  sourceDays?: number | null;
  declaredDays?: number | null;
}

export interface EnvironmentDictionary {
  revision: number;
  sourceDays: number;
  declaredDays: number;
  updatedAt: string | null;
  components: EnvironmentComponent[];
}

export interface EnvironmentFact {
  id: string;
  componentId: string;
  componentKey: string;
  componentName: string;
  nodeId: string | null;
  nodeExternalId: string | null;
  value: string | null;
  absent: boolean;
  origin: 'source' | 'import' | 'manual';
  sourceName: string | null;
  observedAt: string | null;
  recordedAt: string;
  recordedByName: string | null;
}

export interface EnvironmentReading {
  component: EnvironmentComponent;
  nodeId: string | null;
  nodeExternalId: string | null;
  class: 'unknown' | 'confirmed' | 'declared' | 'stale' | 'conflicting';
  reason: 'none' | 'missing' | 'expired' | 'source_not_trusted' | 'sources_disagree' | 'declared_differs';
  fact: EnvironmentFact;
  validUntil: string;
  others: EnvironmentFact[];
}

export interface InstallationEnvironment {
  sourceDays: number;
  declaredDays: number;
  items: EnvironmentReading[];
  unknown: EnvironmentComponent[];
  /** Known only for some of the servers: the servers nothing is known about. */
  incomplete: { component: EnvironmentComponent; servers: string[] }[];
  history: EnvironmentFact[];
}

export interface EnvironmentFactInput {
  componentKey?: string | null;
  nodeId?: string | null;
  value?: string | null;
  absent?: boolean | null;
  observedAt?: string | null;
}

export interface EnvironmentSourceFact {
  installationExternalId: string | null;
  nodeExternalId?: string | null;
  componentKey: string | null;
  value?: string | null;
  absent?: boolean | null;
  observedAt: string;
}

export type FactClass = EnvironmentReading['class'];
export type EnvironmentGap =
  | 'none'
  | 'missing'
  | 'expired'
  | 'source_not_trusted'
  | 'sources_disagree'
  | 'declared_only'
  | 'not_comparable'
  | 'component_removed'
  | 'role_unknown'
  | 'requirements_incomplete'
  | 'not_linked'
  | 'dependency_unconfirmed'
  | 'outside_access';
export const componentKinds: EnvironmentComponent['kind'][] = ['os', 'database', 'runtime', 'service', 'other'];
export const versionComparisons: EnvironmentComponent['comparison'][] = ['semver', 'dotted', 'listed'];

const enc = encodeURIComponent;

export const getEnvironmentComponents = (tenantId: string, signal?: AbortSignal) => api<EnvironmentDictionary>('/environment-components', { tenantId, signal });
export const replaceEnvironmentComponents = (tenantId: string, revision: number, body: EnvironmentDictionaryInput) =>
  api<EnvironmentDictionary>('/environment-components', { method: 'PUT', body, tenantId, headers: { 'If-Match': `"${revision}"` } });
export const getInstallationEnvironment = (tenantId: string, installationId: string, signal?: AbortSignal) =>
  api<InstallationEnvironment>(`/installations/${enc(installationId)}/environment`, { tenantId, signal });
export const addInstallationEnvironment = (tenantId: string, installationId: string, items: EnvironmentFactInput[]) =>
  api<InstallationEnvironment>(`/installations/${enc(installationId)}/environment`, { method: 'POST', body: { items }, tenantId });
