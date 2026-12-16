// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { OfflineReports, type OfflineReportsClient } from './OfflineReports';

afterEach(cleanup);

const tenant: Membership = { tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['operator'] };
const file = new File(['{"format":"aftory-signed-report-v1"}'], 'report.json', { type: 'application/json' });

const renderPage = (client: OfflineReportsClient, locale: 'en' | 'pl' = 'en') =>
  render(
    <I18nProvider initialLocale={locale}>
      <OfflineReports tenant={tenant} client={client} />
    </I18nProvider>,
  );

const choose = () => fireEvent.change(screen.getByLabelText(/Signed report|Podpisany raport/), { target: { files: [file] } });

describe('OfflineReports', () => {
  it('sends the file as it is and links the stored observation', async () => {
    const client = {
      submitOfflineReport: vi.fn().mockResolvedValue({
        evidenceId: 'e1',
        eventId: 'offline-a1-1',
        sourceId: 's1',
        keyId: 'k1',
        receivedAt: '2026-12-16T10:00:00Z',
        validation: 'accepted',
        validationReasons: [],
      }),
    };
    renderPage(client);
    choose();
    expect(await screen.findByText(/signature verified, observation stored/)).toBeTruthy();
    expect(client.submitOfflineReport).toHaveBeenCalledWith('t1', file);
    expect(screen.getByRole('link', { name: 'Open the observation' }).getAttribute('href')).toBe('/evidence/e1');
    expect(screen.getByText(/not that the measurement is true/)).toBeTruthy();
  });

  it('says why a report was refused, in the reader’s language', async () => {
    renderPage({ submitOfflineReport: vi.fn().mockRejectedValue(new ApiError(403, 'The key was revoked.', undefined, 'key_revoked')) }, 'pl');
    choose();
    expect(await screen.findByText(/report.json odrzucono; nic nie zapisano. Klucz, którym podpisano raport, został unieważniony./)).toBeTruthy();
  });

  it('lists the fields of an invalid report and reports a reused event id as a conflict', async () => {
    const submit = vi
      .fn()
      .mockRejectedValueOnce(new ApiError(400, undefined, { 'payload.kind': ['A signed report carries an offline-runtime event.'] }))
      .mockRejectedValueOnce(new ApiError(409, 'Event id was already used with different content.'));
    renderPage({ submitOfflineReport: submit });
    choose();
    expect(await screen.findByText('payload.kind')).toBeTruthy();
    expect(screen.getByText(/carries an offline-runtime event/)).toBeTruthy();
    choose();
    expect(await screen.findByText(/already uploaded with different content/)).toBeTruthy();
  });
});
