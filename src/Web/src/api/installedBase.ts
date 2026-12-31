// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Installed base (PSCP-012): customers, installations, nodes and confirmed topology. Scope and
// topology state are decided by the server; the UI shows what it answered.
import { api } from './client';
import type { Page } from './products';

export type UnitStatus = 'active' | 'withdrawal_pending' | 'decommissioned';
export type Environment = 'production' | 'staging' | 'test' | 'other';
export type NodeType = 'server' | 'vm' | 'container' | 'workstation' | 'other';
export type TopologySource = 'customer-confirmation' | 'operator-inventory' | 'integration';
export type TopologyState = 'confirmed' | 'unconfirmed' | 'expired' | 'incomplete';

export const environments: Environment[] = ['production', 'staging', 'test', 'other'];
export const nodeTypes: NodeType[] = ['server', 'vm', 'container', 'workstation', 'other'];
export const topologySources: TopologySource[] = ['customer-confirmation', 'operator-inventory', 'integration'];

export interface Customer {
  id: string;
  externalId: string;
  name: string;
  crmRef: string | null;
  status: 'active' | 'archived';
  createdAt: string;
  archivedAt: string | null;
  installationsInScope: number;
  installationsTotal: number;
}

export interface Topology {
  state: TopologyState;
  blocksFixConfirmation: boolean;
  revision: number | null;
  confirmedAt: string | null;
  validUntil: string | null;
  source: TopologySource | null;
  missingNodeExternalIds: string[];
}

export interface Installation {
  id: string;
  externalId: string;
  customerId: string;
  customerExternalId: string;
  customerName: string;
  productId: string;
  productExternalId: string;
  productName: string;
  environment: Environment;
  processOwnerRef: string | null;
  /** Update channel (docs/42); null follows the lifecycle policy's default channel. */
  channel: string | null;
  status: UnitStatus;
  inScope: boolean;
  createdAt: string;
  statusChangedAt: string;
  nodesInScope: number;
  topology: Topology;
}

export interface InstalledNode {
  id: string;
  externalId: string;
  installationId: string;
  nodeType: NodeType;
  role: string | null;
  status: UnitStatus;
  inScope: boolean;
  createdAt: string;
  statusChangedAt: string;
}

export interface TopologyObservation {
  id: string;
  revision: number;
  source: TopologySource;
  confirmedAt: string;
  validUntil: string | null;
  note: string | null;
  recordedAt: string;
  nodeExternalIds: string[];
}

export interface HistoryEvent {
  id: string;
  subjectType: 'customer' | 'installation' | 'node';
  subjectId: string;
  subjectExternalId: string | null;
  kind: string;
  reason: string | null;
  evidence: string | null;
  changes: Record<string, { from: unknown; to: unknown }> | Record<string, unknown> | null;
  occurredAt: string;
  actorId: string | null;
}

const enc = encodeURIComponent;

const query = (params: Record<string, string | number | boolean | null | undefined>) => {
  const q = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) if (v !== null && v !== undefined && v !== false) q.set(k, String(v));
  const s = q.toString();
  return s ? `?${s}` : '';
};

export const listCustomers = (tenantId: string, includeArchived: boolean, cursor: string | null, signal?: AbortSignal, q?: string, limit?: number) =>
  api<Page<Customer>>(`/customers${query({ includeArchived, cursor, q: q || null, limit })}`, { tenantId, signal });

export const getCustomer = (tenantId: string, customerId: string, signal?: AbortSignal) => api<Customer>(`/customers/${enc(customerId)}`, { tenantId, signal });

export const createCustomer = (tenantId: string, input: { externalId: string; name: string; crmRef?: string }) =>
  api<Customer>('/customers', { method: 'POST', tenantId, body: input });

export const updateCustomer = (tenantId: string, customerId: string, input: { name?: string; crmRef?: string }) =>
  api<Customer>(`/customers/${enc(customerId)}`, { method: 'PATCH', tenantId, body: input });

export const setCustomerArchived = (tenantId: string, customerId: string, archived: boolean, reason: string) =>
  api<Customer>(`/customers/${enc(customerId)}/${archived ? 'archive' : 'reactivate'}`, { method: 'POST', tenantId, body: { reason } });

export const customerHistory = (tenantId: string, customerId: string, signal?: AbortSignal) =>
  api<Page<HistoryEvent>>(`/customers/${enc(customerId)}/history`, { tenantId, signal });

export interface InstallationFilter {
  customerId?: string;
  productId?: string;
  includeDecommissioned?: boolean;
  status?: UnitStatus;
  limit?: number;
}

export const listInstallations = (tenantId: string, filter: InstallationFilter, cursor: string | null, signal?: AbortSignal) =>
  api<Page<Installation>>(`/installations${query({ ...filter, cursor })}`, { tenantId, signal });

export const getInstallation = (tenantId: string, installationId: string, signal?: AbortSignal) =>
  api<Installation>(`/installations/${enc(installationId)}`, { tenantId, signal });

export const createInstallation = (
  tenantId: string,
  input: { externalId: string; customerId: string; productId: string; environment: Environment; processOwnerRef?: string },
) => api<Installation>('/installations', { method: 'POST', tenantId, body: input });

export const updateInstallation = (tenantId: string, installationId: string, input: { environment?: Environment; processOwnerRef?: string }) =>
  api<Installation>(`/installations/${enc(installationId)}`, { method: 'PATCH', tenantId, body: input });

/** Without evidence the installation only becomes withdrawal_pending and stays in campaign scope. */
export const decommissionInstallation = (tenantId: string, installationId: string, reason: string, evidence?: string) =>
  api<Installation>(`/installations/${enc(installationId)}/decommission`, { method: 'POST', tenantId, body: { reason, evidence } });

export const reinstateInstallation = (tenantId: string, installationId: string, reason: string) =>
  api<Installation>(`/installations/${enc(installationId)}/reinstate`, { method: 'POST', tenantId, body: { reason } });

export const installationHistory = (tenantId: string, installationId: string, signal?: AbortSignal) =>
  api<Page<HistoryEvent>>(`/installations/${enc(installationId)}/history`, { tenantId, signal });

export const listNodes = (tenantId: string, installationId: string, cursor: string | null, signal?: AbortSignal) =>
  api<Page<InstalledNode>>(`/installations/${enc(installationId)}/nodes${query({ cursor, limit: '200' })}`, { tenantId, signal });

export const createNode = (tenantId: string, installationId: string, input: { externalId: string; nodeType: NodeType; role?: string }) =>
  api<InstalledNode>(`/installations/${enc(installationId)}/nodes`, { method: 'POST', tenantId, body: input });

export const updateNode = (tenantId: string, nodeId: string, input: { nodeType?: NodeType; role?: string }) =>
  api<InstalledNode>(`/nodes/${enc(nodeId)}`, { method: 'PATCH', tenantId, body: input });

export const decommissionNode = (tenantId: string, nodeId: string, reason: string, evidence?: string) =>
  api<InstalledNode>(`/nodes/${enc(nodeId)}/decommission`, { method: 'POST', tenantId, body: { reason, evidence } });

export const reinstateNode = (tenantId: string, nodeId: string, reason: string) =>
  api<InstalledNode>(`/nodes/${enc(nodeId)}/reinstate`, { method: 'POST', tenantId, body: { reason } });

export const listTopology = (tenantId: string, installationId: string, signal?: AbortSignal) =>
  api<TopologyObservation[]>(`/installations/${enc(installationId)}/topology-observations`, { tenantId, signal });

export const recordTopology = (
  tenantId: string,
  installationId: string,
  input: { nodeExternalIds: string[]; confirmedAt: string; validUntil?: string; source: TopologySource; note?: string },
) => api<TopologyObservation>(`/installations/${enc(installationId)}/topology-observations`, { method: 'POST', tenantId, body: input });

export type ImportFile = 'customers' | 'installations' | 'nodes' | 'environment';
export const importFiles: ImportFile[] = ['customers', 'installations', 'nodes', 'environment'];

export interface ImportError {
  file: ImportFile;
  row: number;
  column: string;
  code: string;
  message: string;
}

export interface ImportChange {
  file: ImportFile;
  row: number;
  externalId: string;
  kind: 'new' | 'changed';
  fields: Record<string, { from: unknown; to: unknown }> | null;
  note: string | null;
}

export interface InstallationImport {
  id: string;
  status: 'previewed' | 'expired' | 'committing' | 'committed' | 'failed';
  files: Record<ImportFile, boolean>;
  rows: { new: number; unchanged: number; changed: number; rejected: number };
  errorCount: number;
  errors: ImportError[];
  changes: ImportChange[];
  createdAt: string;
  expiresAt: string;
  completedAt: string | null;
  jobId: string | null;
  /** The CRM/ITSM source that sent the files; null for an upload by a person (PSCP-064). */
  sourceId: string | null;
}

/** Uploads the Excel or CSV files for a preview; nothing is written to the installed base yet. */
export const previewImport = (tenantId: string, files: Partial<Record<ImportFile, File>>) => {
  const form = new FormData();
  for (const name of importFiles) {
    const file = files[name];
    if (file) form.append(name, file, file.name);
  }
  return api<InstallationImport>('/installation-imports', { method: 'POST', tenantId, form });
};

export const getImport = (tenantId: string, importId: string, signal?: AbortSignal) =>
  api<InstallationImport>(`/installation-imports/${enc(importId)}`, { tenantId, signal });

export const listImports = (tenantId: string, signal?: AbortSignal) => api<{ items: InstallationImport[] }>('/installation-imports', { tenantId, signal });

export const commitImport = (tenantId: string, importId: string) =>
  api<{ import: InstallationImport }>(`/installation-imports/${enc(importId)}/commit`, { method: 'POST', tenantId });

/** Saves the empty template, Excel for people or CSV for systems; fetched with the tenant header like every other call. */
export async function downloadTemplate(tenantId: string, file: ImportFile, format: 'xlsx' | 'csv', lang: string) {
  const response = await fetch(`/api/v1/installation-imports/templates/${file}.${format}?lang=${lang}`, {
    credentials: 'same-origin',
    headers: { 'X-Aftory-Tenant': tenantId },
  });
  if (!response.ok) throw new Error(`Download failed (${response.status})`);
  const url = URL.createObjectURL(await response.blob());
  const a = document.createElement('a');
  a.href = url;
  a.download = `${file}.${format}`;
  a.click();
  URL.revokeObjectURL(url);
}

// Node evidence state (PSCP-023): what the evidence says runs on each node right now, recomputed on every read.
export type NodeEvidenceState = 'verified_observation' | 'review_required' | 'unverified' | 'stale' | 'conflict' | 'invalidated' | 'missing' | 'decommissioned';
export type NodeEvidenceReason =
  | 'current_verified_observation'
  | 'file_changed_under_process'
  | 'release_not_recognised'
  | 'observation_expired'
  | 'contradicting_observations'
  | 'change_after_observation'
  | 'order_ambiguous'
  | 'no_runtime_observation'
  | 'untrusted_observations_ignored'
  | 'node_decommissioned';

export interface NodeEvidence {
  nodeId: string;
  installationId: string;
  state: NodeEvidenceState;
  release: { id: string; externalId: string; versionLabel: string } | null;
  validUntil: string | null;
  reasons: NodeEvidenceReason[];
  inputObservationIds: string[];
  algorithm: string;
  policyRevision: number;
  evaluatedAt: string;
}

export const listNodeEvidence = (tenantId: string, installationId: string, signal?: AbortSignal) =>
  api<{ items: NodeEvidence[] }>(`/installations/${enc(installationId)}/node-evidence`, { tenantId, signal }).then((r) => r.items);

/** The version a person says runs on a server (PSCP-163): shown next to the evidence, never counted as it. */
export interface DeclaredVersion {
  nodeId: string;
  release: { id: string; externalId: string; versionLabel: string } | null;
  version: string | null;
  installedOn: string | null;
  declaredAt: string;
  declaredBy: string | null;
  comparison: 'not_measured' | 'same' | 'different' | 'not_comparable';
  affectedBy: string[];
}

/** A release or a version in words; neither clears what was declared. */
export interface VersionInput {
  releaseId?: string;
  version?: string;
  installedOn?: string;
}

export const listDeclaredVersions = (tenantId: string, installationId: string, signal?: AbortSignal) =>
  api<{ items: DeclaredVersion[] }>(`/installations/${enc(installationId)}/declared-versions`, { tenantId, signal }).then((r) => r.items);

export const declareVersion = (tenantId: string, nodeId: string, input: VersionInput) =>
  api<{ declaration: DeclaredVersion | null }>(`/nodes/${enc(nodeId)}/declared-version`, { method: 'PUT', tenantId, body: input });

// Exposure of an installation to one vulnerability, with atomic gaps (PSCP-024). Computed by the backend at read time.
export type InstallationState = 'affected' | 'fixed' | 'not_affected' | 'partial' | 'conflict' | 'unknown' | 'stale' | 'pending' | 'out_of_scope';
export type NodeVulnerabilityState = 'affected' | 'fixed' | 'not_affected' | 'pending' | 'stale' | 'conflict' | 'unknown' | 'out_of_scope';
export type GapReason =
  | 'runtime_observation_missing'
  | 'release_not_recognised'
  | 'observation_stale'
  | 'observation_invalidated'
  | 'evidence_conflict'
  | 'evidence_needs_review'
  | 'assessment_missing'
  | 'assessment_unknown'
  | 'assessments_disagree'
  | 'topology_unconfirmed'
  | 'topology_expired'
  | 'topology_incomplete';
export type GapResolution =
  'measure_runtime' | 'restart_and_measure' | 'register_or_identify_release' | 'approve_assessment' | 'revise_assessment' | 'confirm_topology';

type ReleaseRef = { id: string; externalId: string; versionLabel: string };

export interface Gap {
  id: string;
  installationId: string;
  installationExternalId: string;
  nodeId: string | null;
  nodeExternalId: string | null;
  reason: GapReason;
  resolution: GapResolution;
  release: ReleaseRef | null;
}

export type LibraryUseState = 'loaded' | 'unknown' | 'too_early' | 'not_seen';

/** Whether the vulnerable library was seen loaded by a running process (docs/108). It orders work and never changes a state. */
export interface LibraryUse {
  state: LibraryUseState;
  reason: string;
  /** Whole days that measurements of the running release cover. */
  watchedDays: number;
  seenAt: string | null;
  /** The first measurement that shows it loaded. */
  observationId: string | null;
}

export interface LibraryUseSummary {
  /** Names and versions as the scanners report them. */
  libraries: string[];
  totals: Partial<Record<LibraryUseState, number>>;
  loadedCustomers: number;
  enoughDays: number;
  algorithm: string;
}

export interface NodeExposure {
  nodeId: string;
  externalId: string;
  evidenceState: NodeEvidenceState;
  release: ReleaseRef | null;
  state: NodeVulnerabilityState;
  reason: string;
  assessment: { id: string; revision: number; outcome: string } | null;
  validUntil: string | null;
  inputObservationIds: string[];
  libraryUse?: LibraryUse | null;
}

export interface InstallationExposure {
  installationId: string;
  installationExternalId: string;
  vulnerabilityId: string;
  state: InstallationState;
  reason: string;
  validUntil: string | null;
  topology: { state: TopologyState; missingNodeExternalIds: string[] };
  nodes: NodeExposure[];
  gaps: Gap[];
  inputObservationIds: string[];
  algorithm: string;
  policyRevision: number;
  evaluatedAt: string;
  /** Null when the installation is already decided. */
  libraryUse?: LibraryUse | null;
  libraries?: string[];
}

export const getInstallationExposure = (tenantId: string, installationId: string, vulnerabilityId: string, signal?: AbortSignal) =>
  api<InstallationExposure>(`/installations/${enc(installationId)}/exposure${query({ vulnerabilityId })}`, { tenantId, signal });
