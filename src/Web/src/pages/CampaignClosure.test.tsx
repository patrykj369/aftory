// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { CampaignDetail as Detail, ClosureUnit } from '../api/campaigns';
import type { Membership, Role } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { ClosureAction, ClosureForm, ClosureHistory, CommunicationsPanel, ExceptionsPanel, type ClosureClient } from './CampaignClosure';

afterEach(cleanup);

const tenant = (roles: Role[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

const unit = (over: Partial<ClosureUnit> = {}): ClosureUnit => ({
  installationId: 'i1',
  installationExternalId: 'north-prod',
  state: 'partial',
  reason: 'topology_unconfirmed',
  validUntil: null,
  exceptionId: null,
  verdict: 'blocking',
  ...over,
});

const detail = (over: Partial<Detail> = {}): Detail =>
  ({
    campaign: { id: 'c1', status: 'open', scopeRevision: 1, subject: { kind: 'vulnerability' } },
    installations: [
      { exposure: { installationId: 'i1', installationExternalId: 'north-prod' } },
      { exposure: { installationId: 'i2', installationExternalId: 'south-prod' } },
    ],
    closure: { result: null, reviewRequired: false, verified: 1, excepted: 0, blocking: [unit()], newInstallationIds: [] },
    exceptions: [],
    ...over,
  }) as unknown as Detail;

function client(over: Partial<ClosureClient> = {}): ClosureClient {
  return {
    closeCampaign: vi.fn(() => Promise.resolve(detail())),
    reopenCampaign: vi.fn(() => Promise.resolve(detail())),
    statusHistory: vi.fn(() => Promise.resolve({ items: [] })),
    grantException: vi.fn(() => Promise.resolve({ id: 'x2' } as never)),
    revokeException: vi.fn(() => Promise.resolve({ id: 'x1' } as never)),
    listCommunications: vi.fn(() => Promise.resolve({ items: [] })),
    recordCommunication: vi.fn(() => Promise.resolve({ id: 'm1' } as never)),
    ...over,
  };
}

const wrap = (node: React.ReactNode) => render(<I18nProvider initialLocale="en">{node}</I18nProvider>);

describe('closing a campaign', () => {
  it('says how many installations are missing and keeps the button off while anything blocks', () => {
    wrap(<ClosureAction tenant={tenant(['security-manager'])} detail={detail()} open={false} onOpen={vi.fn()} />);

    expect(screen.getByText('Not yet: 1 of 2 installations is missing.')).toBeTruthy();
    expect((screen.getByRole('button', { name: 'Close campaign' }) as HTMLButtonElement).disabled).toBe(true);
  });

  it('says that new installations wait for a decision even when nothing else blocks', () => {
    const waiting = detail({ closure: { result: null, reviewRequired: false, verified: 2, excepted: 0, blocking: [], newInstallationIds: ['i3'] } });
    wrap(<ClosureAction tenant={tenant(['security-manager'])} detail={waiting} open={false} onOpen={vi.fn()} />);
    expect(screen.getByText('1 new installations wait for a decision on the scope.')).toBeTruthy();
  });

  it('a Security Manager closes as verified with a reason; an operator cannot close', async () => {
    const api = client();
    const run = vi.fn((work: Promise<Detail>) => work.then(() => true));
    const done = vi.fn();
    const ready = detail({ closure: { result: 'verified_closed', reviewRequired: false, verified: 2, excepted: 0, blocking: [], newInstallationIds: [] } });
    const open = vi.fn();
    wrap(<ClosureAction tenant={tenant(['security-manager'])} detail={ready} open={false} onOpen={open} />);
    expect(screen.getByText('Can close as verified')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Close campaign' }));
    expect(open).toHaveBeenCalled();
    cleanup();

    wrap(<ClosureForm tenant={tenant(['security-manager'])} client={api} detail={ready} busy={false} run={run} onDone={done} />);
    expect((screen.getByRole('button', { name: 'Close as verified' }) as HTMLButtonElement).disabled).toBe(true);
    fireEvent.change(screen.getByLabelText('Why it can be closed'), { target: { value: 'b102 measured everywhere' } });
    fireEvent.click(screen.getByRole('button', { name: 'Close as verified' }));
    expect(api.closeCampaign).toHaveBeenCalledWith('t1', 'c1', 'b102 measured everywhere');
    await vi.waitFor(() => expect(done).toHaveBeenCalled());
    cleanup();

    wrap(<ClosureAction tenant={tenant(['operator'])} detail={ready} open={false} onOpen={vi.fn()} />);
    expect(screen.queryByRole('button', { name: 'Close campaign' })).toBeNull();
  });

  it('an operator may reopen a closed campaign, and the history shows system reopenings with causes', async () => {
    const api = client({
      statusHistory: vi.fn(() =>
        Promise.resolve({
          items: [
            {
              id: 'e2',
              status: 'reopened' as const,
              previousStatus: 'verified_closed' as const,
              reason: 'Reopened by the system: the closure no longer holds.',
              causes: ['installation_not_resolved'],
              actorId: null,
              occurredAt: '2026-12-02T12:00:00Z',
              units: [unit({ state: 'pending', reason: 'node_pending' })],
            },
          ],
        }),
      ),
    });
    const closed = detail({
      campaign: { id: 'c1', status: 'verified_closed', scopeRevision: 1, subject: { kind: 'vulnerability' } } as Detail['campaign'],
      closure: { result: null, reviewRequired: true, verified: 0, excepted: 0, blocking: [unit()], newInstallationIds: [] },
    });
    wrap(<ClosureAction tenant={tenant(['operator'])} detail={closed} open={false} onOpen={vi.fn()} />);
    expect(screen.getByRole('button', { name: 'Reopen' })).toBeTruthy();
    cleanup();

    wrap(<ClosureHistory tenant={tenant(['operator'])} client={api} detail={closed} />);
    expect(await screen.findByText('by the system')).toBeTruthy();
    expect(screen.getByText('An installation is no longer fixed or not affected.')).toBeTruthy();
    expect(screen.getByText('north-prod: awaiting measurement')).toBeTruthy();
  });
});

describe('ExceptionsPanel and CommunicationsPanel', () => {
  it('grants an exception with an end date and shows its state; viewers only read', async () => {
    const api = client();
    const run = vi.fn((work: Promise<unknown>) => work.then(() => true));
    const withOne = detail({
      exceptions: [
        {
          id: 'x1',
          installationId: 'i2',
          reason: 'Isolated test system',
          expiresAt: '2027-01-15T00:00:00Z',
          inForce: true,
          grantedAt: '',
          grantedBy: null,
          revokedAt: null,
          revocationReason: null,
        },
      ],
    });
    wrap(<ExceptionsPanel tenant={tenant(['security-manager'])} client={api} detail={withOne} busy={false} run={run} />);

    expect(screen.getByText('in force')).toBeTruthy();
    fireEvent.change(screen.getByLabelText('Installation'), { target: { value: 'i1' } });
    fireEvent.change(screen.getByLabelText('Accepted risk and why'), { target: { value: 'Customer accepted until the window' } });
    fireEvent.change(screen.getByLabelText('Ends on'), { target: { value: '2027-01-31' } });
    fireEvent.click(screen.getByRole('button', { name: 'Grant exception' }));
    expect(api.grantException).toHaveBeenCalledWith(
      't1',
      'c1',
      expect.objectContaining({ installationId: 'i1', reason: 'Customer accepted until the window' }),
    );
    cleanup();

    wrap(<ExceptionsPanel tenant={tenant(['viewer'])} client={client()} detail={withOne} busy={false} run={run} />);
    expect(screen.queryByRole('button', { name: 'Grant exception' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Revoke' })).toBeNull();
  });

  it.each(['Security', 'Customer'])('joins the entries one customer notice made and words them in the reader’s language (%s)', async (about) => {
    const sent = (id: string, installationId: string, language: string) => ({
      id,
      installationId,
      channel: 'email' as const,
      recipientRef: `contact:${id}`,
      occurredAt: '2026-12-02T09:00:12Z',
      outcome: `${about} notice revision 1 accepted by the mail server for a ${language} contact. Not a confirmation of reading or of an update.`,
      recordedAt: '',
    });
    const api = client({
      listCommunications: vi.fn(() => Promise.resolve({ items: [sent('m1', 'i1', 'en'), sent('m2', 'i2', 'pl')] })),
    });
    render(
      <I18nProvider initialLocale="pl">
        <CommunicationsPanel tenant={tenant(['viewer'])} client={api} detail={detail()} canEdit={false} />
      </I18nProvider>,
    );
    expect(await screen.findByText(/^Komunikat do klienta, wersja 1: przyjęty przez serwer pocztowy\./)).toBeTruthy();
    expect(screen.getAllByRole('listitem')).toHaveLength(1);
    expect(screen.getByText('north-prod, south-prod')).toBeTruthy();
    expect(screen.queryByText(/contact:/)).toBeNull();
  });

  it('records a communication and lists it', async () => {
    let calls = 0;
    const api = client({
      listCommunications: vi.fn(() =>
        Promise.resolve({
          items:
            calls++ === 0
              ? []
              : [
                  {
                    id: 'm1',
                    installationId: 'i1',
                    channel: 'phone' as const,
                    recipientRef: 'crm:42',
                    occurredAt: '2026-12-02T09:00:00Z',
                    outcome: 'Update on Friday',
                    recordedAt: '',
                  },
                ],
        }),
      ),
    });
    wrap(<CommunicationsPanel tenant={tenant(['operator'])} client={api} detail={detail()} canEdit />);
    expect(await screen.findByText('Nothing recorded yet.')).toBeTruthy();

    const form = screen.getByRole('button', { name: 'Record' }).closest('form') as HTMLFormElement;
    fireEvent.change(within(form).getByLabelText('Installation'), { target: { value: 'i1' } });
    fireEvent.change(within(form).getByLabelText('Channel'), { target: { value: 'phone' } });
    fireEvent.change(within(form).getByLabelText('When'), { target: { value: '2026-12-02T10:00' } });
    fireEvent.change(within(form).getByLabelText('Outcome'), { target: { value: 'Update on Friday' } });
    fireEvent.click(screen.getByRole('button', { name: 'Record' }));
    expect(api.recordCommunication).toHaveBeenCalledWith(
      't1',
      'c1',
      expect.objectContaining({ installationId: 'i1', channel: 'phone', outcome: 'Update on Friday' }),
    );
    expect(await screen.findByText('Update on Friday')).toBeTruthy();
  });
});
