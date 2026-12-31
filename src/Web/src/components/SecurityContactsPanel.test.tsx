// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Membership, Role } from '../api/identity';
import type { SecurityContact } from '../api/notices';
import { I18nProvider } from '../i18n/I18nProvider';
import { CustomerNoticeLink, type NoticeLinkClient } from './CustomerNoticeLink';
import { SecurityContactsPanel, type ContactsClient } from './SecurityContactsPanel';

afterEach(cleanup);

const tenant = (roles: Role[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

const contact = (over: Partial<SecurityContact> = {}): SecurityContact => ({
  id: 'k1',
  customerId: 'c1',
  externalId: null,
  name: 'Northwind security',
  role: 'security',
  language: 'pl',
  hint: 's…@northwind.example',
  email: 'security@northwind.example',
  status: 'active',
  statusNote: null,
  current: true,
  verifiedAt: '2026-12-01T10:00:00Z',
  verifiedBy: 'u1',
  verifiedByName: 'Olga',
  verificationNote: 'Phone call',
  revision: 2,
  updatedAt: '2026-12-01T10:00:00Z',
  ...over,
});

const client = (items: SecurityContact[], over: Partial<ContactsClient> = {}): ContactsClient => ({
  listContacts: vi.fn(() => Promise.resolve({ items, validityDays: 365 })),
  addContact: vi.fn(() => Promise.resolve(contact())),
  updateContact: vi.fn(() => Promise.resolve(contact())),
  verifyContact: vi.fn(() => Promise.resolve(contact())),
  setContactStatus: vi.fn(() => Promise.resolve(contact())),
  removeContact: vi.fn(() => Promise.resolve(undefined)),
  ...over,
});

const inEnglish = (ui: React.ReactElement) => render(<I18nProvider initialLocale="en">{ui}</I18nProvider>);

describe('SecurityContactsPanel', () => {
  it('shows a viewer only the hint and the state of each contact', async () => {
    const stale = contact({ id: 'k2', name: 'Old desk', email: null, hint: 'o…@northwind.example', current: false, verifiedAt: '2025-01-01T00:00:00Z' });
    inEnglish(<SecurityContactsPanel tenant={tenant(['viewer'])} customerId="c1" client={client([contact({ email: null }), stale])} />);
    const row = (await screen.findByText('Old desk')).closest('tr') as HTMLElement;
    expect(within(row).getByText('o…@northwind.example')).toBeTruthy();
    expect(within(row).getByText('Confirmation expired')).toBeTruthy();
    expect(screen.getByText('Confirmed')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Remove' })).toBeNull();
    expect(screen.queryByText('Add contact')).toBeNull();
  });

  it('adds a contact with the note on how it was confirmed', async () => {
    const c = client([]);
    inEnglish(<SecurityContactsPanel tenant={tenant(['operator'])} customerId="c1" client={c} />);
    expect(await screen.findByText('No security contacts. Notices cannot reach this customer.')).toBeTruthy();
    fireEvent.click(screen.getByText('Add contact', { selector: 'summary' }));
    fireEvent.change(screen.getByLabelText('Name'), { target: { value: 'Contoso SOC' } });
    fireEvent.change(screen.getByLabelText('Email address'), { target: { value: 'soc@contoso.example' } });
    fireEvent.change(screen.getByLabelText('Language'), { target: { value: 'pl' } });
    fireEvent.click(screen.getByRole('checkbox', { name: 'I confirmed this address with the customer' }));
    fireEvent.change(screen.getByLabelText('How it was confirmed'), { target: { value: 'Ticket 4411' } });
    fireEvent.click(screen.getByRole('button', { name: 'Add contact' }));
    await waitFor(() =>
      expect(c.addContact).toHaveBeenCalledWith('t1', 'c1', {
        name: 'Contoso SOC',
        email: 'soc@contoso.example',
        role: 'security',
        language: 'pl',
        verified: true,
        verificationNote: 'Ticket 4411',
      }),
    );
  });

  it('keeps a customer wish not to be contacted, with a note', async () => {
    const c = client([contact()]);
    inEnglish(<SecurityContactsPanel tenant={tenant(['security-manager'])} customerId="c1" client={c} />);
    const row = (await screen.findByText('security@northwind.example')).closest('tr') as HTMLElement;
    fireEvent.click(within(row).getByRole('button', { name: 'Do not contact' }));
    fireEvent.change(screen.getByLabelText('Why must Northwind security not be contacted'), { target: { value: 'Asked by phone' } });
    const buttons = screen.getAllByRole('button', { name: 'Do not contact' });
    fireEvent.click(buttons[buttons.length - 1] as HTMLElement);
    await waitFor(() => expect(c.setContactStatus).toHaveBeenCalledWith('t1', 'k1', 'do_not_contact', 'Asked by phone'));
  });
});

const cve = { kind: 'vulnerability' as const, id: 'v1', identifier: 'CVE-2026-0001', title: null };

describe('CustomerNoticeLink', () => {
  const linkClient = (found: boolean): NoticeLinkClient => ({
    listNotices: vi.fn(() =>
      Promise.resolve({
        items: found
          ? [
              {
                notice: {
                  id: 'n1',
                  productId: 'p1',
                  productName: 'Billing',
                  vulnerabilityId: 'CVE-2026-0001',
                  subject: { kind: 'vulnerability' as const, id: 'v1', identifier: 'CVE-2026-0001', title: null },
                  advisoryId: null,
                  campaignId: null,
                  state: 'draft' as const,
                  revision: 1,
                  origin: 'proposed' as const,
                  priority: null,
                  approvedRevision: null,
                  approvedSha256: null,
                  approvedBy: null,
                  approvedAt: null,
                  sentRevision: null,
                  sendRequestedAt: null,
                  createdAt: '2026-12-20T08:00:00Z',
                  updatedAt: '2026-12-20T08:00:00Z',
                },
                kind: 'notice' as const,
                customers: 1,
                contacts: 1,
                missingContacts: 0,
              },
            ]
          : [],
      }),
    ),
    createNotice: vi.fn(() => Promise.reject(new Error('offline'))),
  });

  it('links to the existing notice', async () => {
    inEnglish(<CustomerNoticeLink tenant={tenant(['viewer'])} productId="p1" subject={cve} client={linkClient(true)} />);
    expect((await screen.findByRole('link', { name: 'Open notice' })).getAttribute('href')).toBe('/customer-notices/n1');
  });

  it('lets a writer start a draft and tells a viewer there is none', async () => {
    const c = linkClient(false);
    inEnglish(<CustomerNoticeLink tenant={tenant(['operator'])} productId="p1" subject={cve} client={c} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Prepare a customer notice' }));
    await waitFor(() => expect(c.createNotice).toHaveBeenCalledWith('t1', 'p1', { vulnerabilityId: 'CVE-2026-0001' }));
    expect(await screen.findByText('That did not work. Try again.')).toBeTruthy();
    cleanup();
    inEnglish(<CustomerNoticeLink tenant={tenant(['viewer'])} productId="p1" subject={cve} client={linkClient(false)} />);
    expect(await screen.findByText('No notice yet.')).toBeTruthy();
  });
});
