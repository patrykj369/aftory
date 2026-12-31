// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Outgoing webhooks (PSCP-086, docs/55): optional, switched on by the organisation's administrator, sent from this
// server to hosts the installation's operator allows. The URL and secret are stored encrypted; the secret is shown once.
import { api } from './client';

export type WebhookFormat = 'generic' | 'slack' | 'teams';
export const webhookFormats: WebhookFormat[] = ['generic', 'slack', 'teams'];

export type WebhookTopic = 'alerts' | 'evidence_expiring' | 'reports' | 'vulnerabilities' | 'known_issues';
export const webhookTopics: WebhookTopic[] = ['alerts', 'vulnerabilities', 'known_issues', 'evidence_expiring', 'reports'];

export type WebhookLanguage = 'en' | 'pl';

export type DeliveryStatus = 'queued' | 'delivered' | 'retrying' | 'failed' | 'skipped';

export interface WebhookDelivery {
  id: string;
  eventType: string;
  status: DeliveryStatus;
  attempts: number;
  createdAt: string;
  lastAttemptAt: string | null;
  lastStatusCode: number | null;
  lastError: string | null;
  deliveredAt: string | null;
}

export interface Webhook {
  id: string;
  name: string;
  urlHint: string;
  host: string;
  format: WebhookFormat;
  language: WebhookLanguage;
  topics: WebhookTopic[];
  enabled: boolean;
  hostAllowed: boolean;
  createdAt: string;
  updatedAt: string;
  secretRotatedAt: string;
  lastDelivery: WebhookDelivery | null;
}

export interface WebhookList {
  items: Webhook[];
  allowedHosts: string[];
  allowHttp: boolean;
  linksConfigured: boolean;
  maxEndpoints: number;
}

export interface WebhookInput {
  name?: string;
  url?: string;
  format?: WebhookFormat;
  language?: WebhookLanguage;
  topics?: WebhookTopic[];
  enabled?: boolean;
}

export interface WebhookWithSecret {
  webhook: Webhook;
  secret: string;
}

const enc = encodeURIComponent;

export const listWebhooks = (tenantId: string, signal?: AbortSignal) => api<WebhookList>('/webhooks', { tenantId, signal });

export const createWebhook = (tenantId: string, input: WebhookInput) =>
  api<WebhookWithSecret>('/webhooks', {
    method: 'POST',
    tenantId,
    body: input,
  });

export const updateWebhook = (tenantId: string, id: string, input: WebhookInput) =>
  api<Webhook>(`/webhooks/${enc(id)}`, {
    method: 'PATCH',
    tenantId,
    body: input,
  });

export const removeWebhook = (tenantId: string, id: string) => api<unknown>(`/webhooks/${enc(id)}`, { method: 'DELETE', tenantId });

export const rotateWebhookSecret = (tenantId: string, id: string) =>
  api<WebhookWithSecret>(`/webhooks/${enc(id)}/secret`, {
    method: 'POST',
    tenantId,
  });

export const testWebhook = (tenantId: string, id: string) =>
  api<WebhookDelivery>(`/webhooks/${enc(id)}/test`, {
    method: 'POST',
    tenantId,
  });

export const listWebhookDeliveries = (tenantId: string, id: string, signal?: AbortSignal) =>
  api<{ items: WebhookDelivery[] }>(`/webhooks/${enc(id)}/deliveries`, {
    tenantId,
    signal,
  }).then((r) => r.items);

export const retryWebhookDelivery = (tenantId: string, id: string, deliveryId: string) =>
  api<WebhookDelivery>(`/webhooks/${enc(id)}/deliveries/${enc(deliveryId)}/retry`, { method: 'POST', tenantId });
