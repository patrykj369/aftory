// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The mailbox an organisation sends its messages from (PSCP-158, docs/106).
import { api } from './client';

export interface Mailbox {
  host: string;
  port: number;
  startTls: boolean;
  userName: string | null;
  /** The password itself never comes back from the server. */
  passwordSet: boolean;
  fromAddress: string;
  fromName: string | null;
  replyTo: string | null;
  updatedAt: string;
}

export interface MailSettings {
  mailbox: Mailbox | null;
  /** The address of the mail server the operator set up for the whole installation; used without a mailbox. */
  installationSender: string | null;
  /** Whether the installation knows its own address, which links in e-mails need. */
  linksReady: boolean;
}

export interface MailboxInput {
  host: string;
  port: number;
  startTls: boolean;
  userName?: string;
  /** Left out: the stored one, while the server and the user stay the same. */
  password?: string;
  fromAddress: string;
  fromName?: string;
  replyTo?: string;
  testTo: string;
  language: string;
}

export const getMailbox = (tenantId: string, signal?: AbortSignal) => api<MailSettings>('/tenant/mailbox', { tenantId, signal });

/** Stored only when the mail server took a test message sent with these settings. */
export const saveMailbox = (tenantId: string, input: MailboxInput) =>
  api<MailSettings>('/tenant/mailbox', {
    method: 'PUT',
    tenantId,
    body: input,
  });

export const removeMailbox = (tenantId: string) => api<undefined>('/tenant/mailbox', { method: 'DELETE', tenantId });
