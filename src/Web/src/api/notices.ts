// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Customer security notices (PSCP-092, docs/70): one notice per product and vulnerability, its revisions, recipients
// worked out from the evidence, an approval of one exact revision and a separate order to send. Also the customers'
// security contacts the notices go to. Recipients, reasons and states come from the server; the screen only shows them.
import type { AlertPriority } from './alerts';
import { api } from './client';
import type { SubjectRef } from './knownIssues';
import type { LinkedVulnerability } from './vulnerabilities';

export type NoticeState = 'draft' | 'in_review' | 'approved' | 'queued' | 'sending' | 'sent' | 'partial_failed' | 'failed' | 'rejected' | 'cancelled' | 'stale';

export const openNoticeStates: NoticeState[] = ['draft', 'in_review', 'approved', 'stale', 'rejected', 'queued', 'sending'];
export const closedNoticeStates: NoticeState[] = ['sent', 'partial_failed', 'failed', 'cancelled'];

export type NoticeLanguage = 'en' | 'pl';
export const noticeLanguages: NoticeLanguage[] = ['en', 'pl'];
export type ContactRole = 'security' | 'technical' | 'management' | 'other';
export const contactRoles: ContactRole[] = ['security', 'technical', 'management', 'other'];

export interface CustomerNotice {
  id: string;
  productId: string;
  productName: string;
  /** A vulnerability or a known issue of the product (docs/114 §6). */
  subject: SubjectRef;
  vulnerabilityId: string | null;
  advisoryId: string | null;
  campaignId: string | null;
  state: NoticeState;
  revision: number;
  origin: 'proposed' | 'manual';
  priority: AlertPriority | null;
  approvedRevision: number | null;
  approvedSha256: string | null;
  approvedBy: string | null;
  approvedAt: string | null;
  sentRevision: number | null;
  sendRequestedAt: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface CustomerNoticeSummary {
  notice: CustomerNotice;
  kind: 'notice' | 'follow_up';
  customers: number;
  contacts: number;
  missingContacts: number;
}

export interface NoticeText {
  subject: string;
  body: string;
}

export interface NoticeContent {
  en: NoticeText;
  pl: NoticeText;
}

export interface NoticeOverride {
  customerId: string;
  reason: string;
}

export interface NoticeOverrides {
  exclude: NoticeOverride[];
  include: NoticeOverride[];
}

export type Inclusion = 'affected' | 'potentially_affected' | 'to_verify' | 'evidence_fixed' | 'evidence_not_affected' | 'out_of_scope';
export type CustomerReason = 'affected' | 'potentially_affected' | 'to_verify' | 'added_by_person' | 'resolved_by_evidence' | 'excluded_by_person';
export type ContactProblem = 'no_contact' | 'no_technical_contact' | 'unverified' | 'stale' | 'do_not_contact';

export interface NoticeRecipientInstallation {
  installationId: string;
  externalId: string;
  environment: string;
  state: string;
  reason: string;
  versions: string[];
  inclusion: Inclusion;
}

export interface NoticeRecipientCustomer {
  customerId: string;
  externalId: string;
  name: string;
  included: boolean;
  reason: CustomerReason;
  note: string | null;
  installations: NoticeRecipientInstallation[];
  contacts: { contactId: string; name: string; role: string; language: NoticeLanguage; hint: string }[];
  contactProblem: ContactProblem | null;
}

export interface NoticeRevision {
  number: number;
  kind: 'notice' | 'follow_up';
  sha256: string;
  templateText: boolean;
  author: string | null;
  authorName: string | null;
  createdAt: string;
  note: string | null;
}

export type NoticeDeliveryStatus = 'queued' | 'retrying' | 'sent' | 'failed' | 'unknown' | 'cancelled';

export interface NoticeDelivery {
  id: string;
  revision: number;
  customerId: string;
  customerName: string;
  contactId: string;
  contactName: string;
  contactHint: string;
  language: NoticeLanguage;
  status: NoticeDeliveryStatus;
  attempts: number;
  round: number;
  createdAt: string;
  sentAt: string | null;
  lastError: string | null;
}

export interface NoticeEvent {
  at: string;
  kind: string;
  revision: number;
  actor: string | null;
  actorName: string | null;
  note: string | null;
  sha256: string | null;
}

export interface CustomerNoticeDetail {
  notice: CustomerNotice;
  current: NoticeRevision;
  content: NoticeContent;
  overrides: NoticeOverrides;
  recipients: { customers: NoticeRecipientCustomer[]; truncated: boolean };
  scopeChanged: boolean;
  /** The description of the known issue changed after this text was written. */
  outdated: boolean;
  approvedByName: string | null;
  emailAvailable: boolean;
  maySend: boolean;
  /** Other identifiers a source links by an alias, with the assessed releases of the product (PSCP-120). */
  linked?: LinkedVulnerability[];
  revisions: NoticeRevision[];
  events: NoticeEvent[];
  deliveries: NoticeDelivery[];
}

export interface NoticeSettings {
  senderIds: string[];
  twoPersonApproval: boolean;
  autoPropose: boolean;
  proposeFrom: AlertPriority;
  revision: number;
  emailAvailable: boolean;
  sender: string | null;
}

export interface SecurityContact {
  id: string;
  customerId: string;
  externalId: string | null;
  name: string;
  role: ContactRole;
  language: NoticeLanguage;
  hint: string;
  /** Only for Administrator, Security Manager and Operator. */
  email: string | null;
  status: 'active' | 'do_not_contact';
  statusNote: string | null;
  current: boolean;
  verifiedAt: string | null;
  verifiedBy: string | null;
  verifiedByName: string | null;
  verificationNote: string | null;
  revision: number;
  updatedAt: string;
}

export interface ContactInput {
  name: string;
  email: string;
  role: ContactRole;
  language: NoticeLanguage;
  verified?: boolean;
  verificationNote?: string;
  revision?: number;
}

const notice = (id: string) => `/customer-notices/${encodeURIComponent(id)}`;

/** The customers' rows with at least one contact the current revision would go to. */
export const deliverable = (d: Pick<CustomerNoticeDetail, 'recipients'>) => d.recipients.customers.filter((c) => c.included && c.contacts.length > 0);

export const listNotices = (tenantId: string, states: NoticeState[], signal?: AbortSignal) =>
  api<{ items: CustomerNoticeSummary[] }>(`/customer-notices${states.length > 0 ? `?state=${states.join(',')}` : ''}`, { tenantId, signal });

export const createNotice = (tenantId: string, productId: string, about: { vulnerabilityId: string } | { knownIssueId: string }) =>
  api<CustomerNoticeDetail>('/customer-notices', { method: 'POST', tenantId, body: { productId, ...about } });

export const getNotice = (tenantId: string, id: string, signal?: AbortSignal) => api<CustomerNoticeDetail>(notice(id), { tenantId, signal });

export const reviseNotice = (
  tenantId: string,
  id: string,
  input: { revision: number; content?: NoticeContent; overrides?: NoticeOverrides; useTemplate?: boolean; note?: string; aiTaskId?: string },
) => api<CustomerNoticeDetail>(notice(id), { method: 'PUT', tenantId, body: input });

export const previewNotice = (tenantId: string, id: string, customerId: string, language: NoticeLanguage, signal?: AbortSignal) =>
  api<NoticeText>(`${notice(id)}/preview?customerId=${encodeURIComponent(customerId)}&language=${language}`, { tenantId, signal });

export const submitNotice = (tenantId: string, id: string, revision: number) =>
  api<CustomerNoticeDetail>(`${notice(id)}/submit`, { method: 'POST', tenantId, body: { revision } });

export const approveNotice = (tenantId: string, id: string, revision: number, sha256: string) =>
  api<CustomerNoticeDetail>(`${notice(id)}/approve`, { method: 'POST', tenantId, body: { revision, sha256 } });

export const rejectNotice = (tenantId: string, id: string, revision: number, note: string) =>
  api<CustomerNoticeDetail>(`${notice(id)}/reject`, { method: 'POST', tenantId, body: { revision, note } });

export const sendNotice = (tenantId: string, id: string, revision: number) =>
  api<CustomerNoticeDetail | undefined>(`${notice(id)}/send`, { method: 'POST', tenantId, body: { revision } });

export const cancelNotice = (tenantId: string, id: string, note: string) =>
  api<CustomerNoticeDetail>(`${notice(id)}/cancel`, { method: 'POST', tenantId, body: { note } });

export const retryDelivery = (tenantId: string, id: string, deliveryId: string, confirmNotDelivered: boolean) =>
  api<CustomerNoticeDetail | undefined>(`${notice(id)}/deliveries/${encodeURIComponent(deliveryId)}/retry`, {
    method: 'POST',
    tenantId,
    body: { confirmNotDelivered },
  });

export const getNoticeSettings = (tenantId: string, signal?: AbortSignal) => api<NoticeSettings>('/customer-notice-settings', { tenantId, signal });

export const setNoticeSettings = (tenantId: string, input: Omit<NoticeSettings, 'emailAvailable' | 'sender'>) =>
  api<NoticeSettings>('/customer-notice-settings', { method: 'PUT', tenantId, body: input });

const contacts = (customerId: string) => `/customers/${encodeURIComponent(customerId)}/security-contacts`;
const contact = (id: string) => `/customer-contacts/${encodeURIComponent(id)}`;

export const listContacts = (tenantId: string, customerId: string, signal?: AbortSignal) =>
  api<{ items: SecurityContact[]; validityDays: number }>(contacts(customerId), { tenantId, signal });

export const addContact = (tenantId: string, customerId: string, input: ContactInput) =>
  api<SecurityContact>(contacts(customerId), { method: 'POST', tenantId, body: input });

export const updateContact = (tenantId: string, id: string, input: Partial<ContactInput>) =>
  api<SecurityContact>(contact(id), { method: 'PUT', tenantId, body: input });

export const verifyContact = (tenantId: string, id: string, note: string) =>
  api<SecurityContact>(`${contact(id)}/verify`, { method: 'POST', tenantId, body: { note } });

export const setContactStatus = (tenantId: string, id: string, status: 'active' | 'do_not_contact', note: string) =>
  api<SecurityContact>(`${contact(id)}/status`, { method: 'POST', tenantId, body: { status, note } });

export const removeContact = (tenantId: string, id: string) => api<undefined>(contact(id), { method: 'DELETE', tenantId });
