// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership, Role } from '../api/identity';
import type { CustomerNoticeDetail, CustomerNoticeSummary, NoticeSettings } from '../api/notices';
import { I18nProvider } from '../i18n/I18nProvider';
import { aiAnswer, aiClient, noAi } from '../testing/ai';
import { CustomerNoticeDetailPage, CustomerNotices, type NoticesClient } from './CustomerNotices';

afterEach(() => {
  cleanup();
  window.history.replaceState(null, '', '/');
});

const tenant = (roles: Role[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });
const sha = 'a'.repeat(64);
const noticeId = 'n0000000-0000-0000-0000-000000000001';

const notice = (over: Partial<CustomerNoticeDetail['notice']> = {}): CustomerNoticeDetail['notice'] => ({
  id: noticeId,
  productId: 'p1',
  productName: 'Billing',
  vulnerabilityId: 'CVE-2026-0001',
  subject: { kind: 'vulnerability' as const, id: 'v1', identifier: 'CVE-2026-0001', title: null },
  advisoryId: null,
  campaignId: null,
  state: 'in_review',
  revision: 3,
  origin: 'proposed',
  priority: 'immediate',
  approvedRevision: null,
  approvedSha256: null,
  approvedBy: null,
  approvedAt: null,
  sentRevision: null,
  sendRequestedAt: null,
  createdAt: '2026-12-20T08:00:00Z',
  updatedAt: '2026-12-20T09:00:00Z',
  ...over,
});

const summary = (over: Partial<CustomerNoticeSummary> = {}): CustomerNoticeSummary => ({
  notice: notice(),
  kind: 'notice',
  customers: 2,
  contacts: 1,
  missingContacts: 1,
  ...over,
});

const detail = (over: Partial<CustomerNoticeDetail> = {}, n: Partial<CustomerNoticeDetail['notice']> = {}): CustomerNoticeDetail => ({
  notice: notice(n),
  current: { number: 3, kind: 'notice', sha256: sha, templateText: false, author: 'u1', authorName: 'Olga', createdAt: '2026-12-20T09:00:00Z', note: null },
  content: {
    en: { subject: 'Security notice: CVE-2026-0001 in Billing', body: 'Dear {{customer}},\n{{installations}}' },
    pl: { subject: 'Komunikat bezpieczeństwa: CVE-2026-0001 w Billing', body: 'Szanowni Państwo ({{customer}}),\n{{installations}}' },
  },
  overrides: { exclude: [], include: [] },
  recipients: {
    truncated: false,
    customers: [
      {
        customerId: 'c1',
        externalId: 'CUST-1',
        name: 'Northwind',
        included: true,
        reason: 'affected',
        note: null,
        installations: [
          {
            installationId: 'i1',
            externalId: 'nw-prod',
            environment: 'production',
            state: 'affected',
            reason: 'Runs 2.4.1',
            versions: ['2.4.1'],
            inclusion: 'affected',
          },
        ],
        contacts: [{ contactId: 'k1', name: 'Northwind security', role: 'security', language: 'pl', hint: 's…@northwind.example' }],
        contactProblem: null,
      },
      {
        customerId: 'c2',
        externalId: 'CUST-2',
        name: 'Contoso',
        included: true,
        reason: 'to_verify',
        note: null,
        installations: [
          {
            installationId: 'i2',
            externalId: 'co-prod',
            environment: 'production',
            state: 'unknown',
            reason: 'Not measured',
            versions: [],
            inclusion: 'to_verify',
          },
        ],
        contacts: [],
        contactProblem: 'unverified',
      },
      {
        customerId: 'c3',
        externalId: 'CUST-3',
        name: 'Fabrikam',
        included: false,
        reason: 'resolved_by_evidence',
        note: null,
        installations: [
          {
            installationId: 'i3',
            externalId: 'fb-prod',
            environment: 'production',
            state: 'fixed',
            reason: 'Runs 2.5.0',
            versions: ['2.5.0'],
            inclusion: 'evidence_fixed',
          },
        ],
        contacts: [],
        contactProblem: null,
      },
    ],
  },
  scopeChanged: false,
  outdated: false,
  approvedByName: null,
  emailAvailable: true,
  maySend: true,
  revisions: [
    { number: 1, kind: 'notice', sha256: 'b'.repeat(64), templateText: true, author: null, authorName: null, createdAt: '2026-12-20T08:00:00Z', note: null },
    { number: 3, kind: 'notice', sha256: sha, templateText: false, author: 'u1', authorName: 'Olga', createdAt: '2026-12-20T09:00:00Z', note: 'Shorter text' },
  ],
  events: [
    { at: '2026-12-20T08:00:00Z', kind: 'proposed', revision: 1, actor: null, actorName: null, note: null, sha256: null },
    { at: '2026-12-20T08:30:00Z', kind: 'approval_invalidated', revision: 2, actor: null, actorName: null, note: 'scope_changed', sha256: null },
  ],
  deliveries: [],
  ...over,
});

const settings: NoticeSettings = {
  senderIds: [],
  twoPersonApproval: false,
  autoPropose: true,
  proposeFrom: 'high',
  revision: 2,
  emailAvailable: false,
  sender: null,
};

const client = (over: Partial<NoticesClient> = {}): NoticesClient => ({
  listNotices: vi.fn(() => Promise.resolve({ items: [summary()] })),
  getNotice: vi.fn(() => Promise.resolve(detail())),
  createNotice: vi.fn(() => Promise.resolve(detail())),
  reviseNotice: vi.fn(() => Promise.resolve(detail())),
  previewNotice: vi.fn(() => Promise.resolve({ subject: 'Komunikat bezpieczeństwa', body: 'Szanowni Państwo (Northwind),\n- nw-prod (production)' })),
  submitNotice: vi.fn(() => Promise.resolve(detail())),
  approveNotice: vi.fn(() => Promise.resolve(detail())),
  rejectNotice: vi.fn(() => Promise.resolve(detail())),
  sendNotice: vi.fn(() => Promise.resolve(undefined)),
  cancelNotice: vi.fn(() => Promise.resolve(detail())),
  retryDelivery: vi.fn(() => Promise.resolve(undefined)),
  getNoticeSettings: vi.fn(() => Promise.resolve(settings)),
  setNoticeSettings: vi.fn(() => Promise.resolve({ ...settings, revision: 3 })),
  listMembers: vi.fn(() =>
    Promise.resolve([
      {
        userId: 'u1',
        displayName: 'Olga',
        email: null,
        roles: ['security-manager' as const],
        status: 'active' as const,
        joinedAt: '2026-01-01T00:00:00Z',
        revokedAt: null,
        source: 'invitation' as const,
      },
      {
        userId: 'u2',
        displayName: 'Viv',
        email: null,
        roles: ['viewer' as const],
        status: 'active' as const,
        joinedAt: '2026-01-01T00:00:00Z',
        revokedAt: null,
        source: 'invitation' as const,
      },
    ]),
  ),
  listProducts: vi.fn(() => Promise.resolve({ items: [], nextCursor: null })) as unknown as NoticesClient['listProducts'],
  ...over,
});

/** Opens the notice on its recipients. */
const onRecipients = () => window.history.replaceState(null, '', `/customer-notices/${noticeId}?tab=recipients`);

const inEnglish = (ui: React.ReactElement) => render(<I18nProvider initialLocale="en">{ui}</I18nProvider>);

describe('CustomerNotices', () => {
  it('lists open notices with recipients and missing contacts, and switches to finished ones', async () => {
    const c = client();
    inEnglish(<CustomerNotices tenant={tenant(['viewer'])} client={c} />);
    const row = (await screen.findByRole('link', { name: 'CVE-2026-0001' })).closest('tr') as HTMLElement;
    expect(within(row).getByText('Customers: 2 · contacts: 1')).toBeTruthy();
    expect(within(row).getByText('1 without a current contact')).toBeTruthy();
    expect(within(row).getByText('In review')).toBeTruthy();
    expect(within(row).getByText('Proposed by monitoring')).toBeTruthy();
    // A viewer neither starts notices nor reads the sending rules.
    expect(screen.queryByText('Start a notice')).toBeNull();
    expect(c.getNoticeSettings).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Finished' }));
    await waitFor(() => expect(c.listNotices).toHaveBeenCalledWith('t1', ['sent', 'partial_failed', 'failed', 'cancelled'], expect.anything()));
  });

  it('lets an administrator choose senders and says when email is missing', async () => {
    const c = client();
    inEnglish(<CustomerNotices tenant={tenant(['administrator'])} client={c} />);
    expect(await screen.findByText('Email is not set up on this installation. Notices can be prepared and approved, but not sent.')).toBeTruthy();
    const olga = await screen.findByRole('checkbox', { name: 'Olga' });
    // Viewers cannot be senders.
    expect(screen.queryByRole('checkbox', { name: 'Viv' })).toBeNull();
    fireEvent.click(olga);
    fireEvent.click(screen.getByRole('checkbox', { name: /second person/ }));
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() =>
      expect(c.setNoticeSettings).toHaveBeenCalledWith('t1', {
        senderIds: ['u1'],
        twoPersonApproval: true,
        autoPropose: true,
        proposeFrom: 'high',
        revision: 2,
      }),
    );
  });
});

describe('CustomerNoticeDetailPage', () => {
  it('shows why each customer is included and approves exactly the revision on screen', async () => {
    onRecipients();
    const c = client();
    inEnglish(<CustomerNoticeDetailPage tenant={tenant(['security-manager'])} noticeId={noticeId} client={c} aiClient={noAi} />);
    const northwind = (await screen.findByRole('link', { name: 'Northwind' })).closest('tr') as HTMLElement;
    expect(within(northwind).getByText('Affected')).toBeTruthy();
    expect(within(northwind).getByText('s…@northwind.example')).toBeTruthy();
    const contoso = screen.getByRole('link', { name: 'Contoso' }).closest('tr') as HTMLElement;
    expect(within(contoso).getByText('To verify (no evidence)')).toBeTruthy();
    expect(within(contoso).getByText('Contact not confirmed')).toBeTruthy();
    const fabrikam = screen.getByRole('link', { name: 'Fabrikam' }).closest('tr') as HTMLElement;
    expect(within(fabrikam).getByText('Not affected by evidence')).toBeTruthy();
    expect(within(fabrikam).getByText('Left out')).toBeTruthy();
    expect(
      screen.getByText(/You approve revision 3 \(aaaaaaaaaaaa\): this text, these decisions and the recipients \(contacts: 1, customers: 1\)/),
    ).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Approve revision 3' }));
    await waitFor(() => expect(c.approveNotice).toHaveBeenCalledWith('t1', noticeId, 3, sha));
    expect(await screen.findByText('Revision approved. Nothing was sent.')).toBeTruthy();
    fireEvent.click(screen.getByRole('link', { name: 'History' }));
    expect(await screen.findByText('Recipients changed')).toBeTruthy();
    expect(c.sendNotice).not.toHaveBeenCalled();
  });

  it('says why a revision that would reach nobody cannot be approved', async () => {
    const d = detail();
    const nobody = detail({
      recipients: { ...d.recipients, customers: d.recipients.customers.map((c) => ({ ...c, contacts: [], contactProblem: 'no_contact' as const })) },
    });
    inEnglish(
      <CustomerNoticeDetailPage
        tenant={tenant(['security-manager'])}
        noticeId={noticeId}
        client={client({ getNotice: vi.fn(() => Promise.resolve(nobody)) })}
        aiClient={noAi}
      />,
    );
    expect(await screen.findByText(/no included customer has a current contact/)).toBeTruthy();
    expect((screen.getByRole('button', { name: /Approve revision/ }) as HTMLButtonElement).disabled).toBe(true);
  });

  it('leaves a customer out only with a reason, as a new revision', async () => {
    onRecipients();
    const c = client();
    inEnglish(<CustomerNoticeDetailPage tenant={tenant(['operator'])} noticeId={noticeId} client={c} aiClient={noAi} />);
    const northwind = (await screen.findByRole('link', { name: 'Northwind' })).closest('tr') as HTMLElement;
    // An operator prepares but does not approve.
    expect(screen.queryByRole('button', { name: 'Approve revision 3' })).toBeNull();
    expect(screen.getByText('Waiting for an administrator or security manager to approve.')).toBeTruthy();
    fireEvent.click(within(northwind).getByRole('button', { name: 'Leave out' }));
    const submit = screen.getAllByRole('button', { name: 'Save as new revision' })[0] as HTMLButtonElement;
    expect(submit.disabled).toBe(true);
    fireEvent.change(screen.getByLabelText('Why leave out Northwind'), { target: { value: 'Contract ended' } });
    fireEvent.click(submit);
    await waitFor(() =>
      expect(c.reviseNotice).toHaveBeenCalledWith('t1', noticeId, {
        revision: 3,
        overrides: { exclude: [{ customerId: 'c1', reason: 'Contract ended' }], include: [] },
        note: 'Contract ended',
      }),
    );
  });

  it('previews one customer in their language', async () => {
    const c = client();
    inEnglish(<CustomerNoticeDetailPage tenant={tenant(['viewer'])} noticeId={noticeId} client={c} aiClient={noAi} />);
    expect(await screen.findByText(/- nw-prod \(production\)/)).toBeTruthy();
    expect(c.previewNotice).toHaveBeenCalledWith('t1', noticeId, 'c1', 'pl', expect.anything());
    fireEvent.click(within(screen.getByRole('region', { name: 'Preview' })).getByRole('button', { name: 'English' }));
    await waitFor(() => expect(c.previewNotice).toHaveBeenCalledWith('t1', noticeId, 'c1', 'en', expect.anything()));
    // A viewer reads the text but cannot edit it.
    expect(screen.queryByRole('button', { name: 'Use the template again' })).toBeNull();
  });

  it('sends only after a separate confirmation, and only for people on the senders list', async () => {
    const approved = detail({}, { state: 'approved', approvedRevision: 3, approvedSha256: sha, approvedBy: 'u1', approvedAt: '2026-12-20T09:30:00Z' });
    const c = client({ getNotice: vi.fn(() => Promise.resolve(approved)) });
    inEnglish(<CustomerNoticeDetailPage tenant={tenant(['security-manager'])} noticeId={noticeId} client={c} aiClient={noAi} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Send…' }));
    expect(c.sendNotice).not.toHaveBeenCalled();
    expect(screen.getByText('Send revision 3? Contacts: 1, customers: 1.')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Send now' }));
    await waitFor(() => expect(c.sendNotice).toHaveBeenCalledWith('t1', noticeId, 3));
    cleanup();

    const notSender = client({ getNotice: vi.fn(() => Promise.resolve({ ...approved, maySend: false })) });
    inEnglish(<CustomerNoticeDetailPage tenant={tenant(['security-manager'])} noticeId={noticeId} client={notSender} aiClient={noAi} />);
    expect(await screen.findByText('You are not on the list of people who may send. Ask an Administrator.')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Send…' })).toBeNull();
  });

  it('speaks about a known issue as a known issue, and says what a changed description asks for', async () => {
    const d = detail();
    const about = { subject: { kind: 'known_issue' as const, id: 'k1', identifier: 'KI-7', title: 'Export stops halfway' } };
    const customers = d.recipients.customers.map((c) => ({ ...c, contacts: [], contactProblem: 'no_technical_contact' as const }));
    const c = client({
      getNotice: vi.fn(() => Promise.resolve(detail({ outdated: true, recipients: { ...d.recipients, customers } }, about))),
      reviseNotice: vi.fn(() => Promise.reject(new ApiError(409, 'The known issue is withdrawn or has not been approved, so nobody is written to about it.'))),
    });
    inEnglish(<CustomerNoticeDetailPage tenant={tenant(['administrator'])} noticeId={noticeId} client={c} aiClient={noAi} />);
    expect(await screen.findByText(/no included customer has a current technical contact/)).toBeTruthy();
    expect(screen.getByText(/The description of the known issue changed after this text was written/)).toBeTruthy();
    // The text may be right as it is, so it can be saved without a change.
    fireEvent.click(screen.getByRole('button', { name: 'The text is still right: save it' }));
    await waitFor(() => expect(c.reviseNotice).toHaveBeenCalled());
    expect(await screen.findByText('The known issue is withdrawn or not approved, so nobody is written to about it.')).toBeTruthy();
    fireEvent.click(screen.getByRole('link', { name: /Recipients/ }));
    expect((await screen.findAllByText('No technical contact')).length).toBeGreaterThan(0);
    expect(document.body.textContent).not.toMatch(/vulnerab|affected|security/i);
  });

  it('explains a conflict in plain words when recipients changed', async () => {
    const c = client({
      approveNotice: vi.fn(() =>
        Promise.reject(new ApiError(409, 'The customers, installations or contacts changed since this revision. Refresh the recipients first.')),
      ),
    });
    inEnglish(<CustomerNoticeDetailPage tenant={tenant(['administrator'])} noticeId={noticeId} client={c} aiClient={noAi} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Approve revision 3' }));
    expect(await screen.findByText('Customers, installations or contacts changed since this revision. Refresh the recipients first.')).toBeTruthy();
  });

  it('sends an email of unknown fate again only after a person confirms it did not arrive', async () => {
    onRecipients();
    const sent = detail(
      {
        deliveries: [
          {
            id: 'd1',
            revision: 3,
            customerId: 'c1',
            customerName: 'Northwind',
            contactId: 'k1',
            contactName: 'Northwind security',
            contactHint: 's…@northwind.example',
            language: 'pl',
            status: 'unknown',
            attempts: 1,
            round: 1,
            createdAt: '2026-12-20T10:00:00Z',
            sentAt: null,
            lastError: 'SMTP connection broke',
          },
        ],
      },
      { state: 'partial_failed', sentRevision: 3 },
    );
    const c = client({ getNotice: vi.fn(() => Promise.resolve(sent)) });
    inEnglish(<CustomerNoticeDetailPage tenant={tenant(['security-manager'])} noticeId={noticeId} client={c} aiClient={noAi} />);
    const retry = await screen.findByRole('button', { name: 'Send again' });
    expect((retry as HTMLButtonElement).disabled).toBe(true);
    fireEvent.click(screen.getByRole('checkbox', { name: 'Confirmed it did not arrive' }));
    fireEvent.click(retry);
    await waitFor(() => expect(c.retryDelivery).toHaveBeenCalledWith('t1', noticeId, 'd1', true));
  });

  it('reads in Polish', async () => {
    onRecipients();
    render(
      <I18nProvider initialLocale="pl">
        <CustomerNoticeDetailPage tenant={tenant(['viewer'])} noticeId={noticeId} client={client()} aiClient={noAi} />
      </I18nProvider>,
    );
    expect(await screen.findByText('Komunikat bezpieczeństwa do klientów używających Billing.')).toBeTruthy();
    expect(screen.getByText('Do weryfikacji (brak dowodów)')).toBeTruthy();
    expect(screen.getAllByText('Do akceptacji').length).toBeGreaterThan(0);
  });

  it('puts an AI draft into the editor only when a person asks, and saves it as a revision naming the draft', async () => {
    const c = client();
    const draft = 'Dzień dobry, {{customer}},\n\nInformujemy o CVE-2026-0001.\n\n{{installations}}';
    const ai = aiClient(
      'notice_draft',
      aiAnswer({ subject: 'Komunikat: CVE-2026-0001', body: draft, notes: ['Sprawdź wersje.'] }, { id: 'draft-1', feature: 'notice_draft', language: 'pl' }),
    );
    inEnglish(<CustomerNoticeDetailPage tenant={tenant(['operator'])} noticeId={noticeId} client={c} aiClient={ai} aiPollMs={0} />);
    await screen.findByRole('heading', { name: 'Draft with AI' });
    fireEvent.click(screen.getAllByRole('button', { name: 'Polish' })[0] as HTMLElement);
    fireEvent.click(await screen.findByRole('button', { name: 'Draft the text' }));
    expect(await screen.findByText('Komunikat: CVE-2026-0001')).toBeTruthy();
    expect(ai.requestAiTask).toHaveBeenCalledWith('t1', 'notice_draft', { noticeId }, 'pl');
    expect(screen.getByText('Sprawdź wersje.')).toBeTruthy();
    // Nothing changes until the person uses the draft; then it is an edit like any other.
    expect(c.reviseNotice).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Use in the editor' }));
    expect((screen.getByLabelText('Subject') as HTMLInputElement).value).toBe('Komunikat: CVE-2026-0001');
    expect(screen.getByText(/needs approval and a send order as usual/)).toBeTruthy();
    fireEvent.click(screen.getAllByRole('button', { name: 'Save as new revision' }).slice(-1)[0] as HTMLElement);
    await waitFor(() =>
      expect(c.reviseNotice).toHaveBeenCalledWith('t1', noticeId, {
        revision: 3,
        content: {
          en: { subject: 'Security notice: CVE-2026-0001 in Billing', body: 'Dear {{customer}},\n{{installations}}' },
          pl: { subject: 'Komunikat: CVE-2026-0001', body: draft },
        },
        note: undefined,
        aiTaskId: 'draft-1',
      }),
    );
  });

  it('adds the template lines for placeholders a draft left out, in the language being edited', async () => {
    const c = client();
    const ai = aiClient(
      'notice_draft',
      aiAnswer({ subject: 'Security notice: CVE-2026-0001', body: 'CVE-2026-0001 affects Billing.', notes: [] }, { id: 'draft-2', feature: 'notice_draft' }),
    );
    inEnglish(<CustomerNoticeDetailPage tenant={tenant(['operator'])} noticeId={noticeId} client={c} aiClient={ai} aiPollMs={0} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Draft the text' }));
    expect(await screen.findByText(/Aftory added the template’s line for it/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Use in the editor' }));
    expect((screen.getByLabelText('Body') as HTMLTextAreaElement).value).toBe(
      'Hello {{customer}},\n\nCVE-2026-0001 affects Billing.\n\nYour installations:\n{{installations}}',
    );
  });

  it('offers no AI draft to a viewer', async () => {
    const ai = aiClient('notice_draft', aiAnswer({}));
    inEnglish(<CustomerNoticeDetailPage tenant={tenant(['viewer'])} noticeId={noticeId} client={client()} aiClient={ai} />);
    await screen.findByRole('heading', { name: 'Text' });
    expect(screen.queryByRole('heading', { name: 'Draft with AI' })).toBeNull();
    expect(ai.getAiStatus).not.toHaveBeenCalled();
  });
});
