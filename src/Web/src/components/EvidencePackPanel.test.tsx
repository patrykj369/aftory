// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { EvidencePack } from '../api/evidencePacks';
import type { Membership, Role } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { EvidencePackPanel, type EvidencePacksClient } from './EvidencePackPanel';

afterEach(cleanup);

const tenant = (roles: Role[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

const pack = (over: Partial<EvidencePack> = {}): EvidencePack => ({
  id: 'p1',
  customerId: 'c1',
  campaigns: 3,
  installations: 7,
  sha256: 'ab'.repeat(32),
  createdAt: '2026-12-13T10:00:00Z',
  createdBy: 'u1',
  ...over,
});

const client = (over: Partial<EvidencePacksClient> = {}): EvidencePacksClient => ({
  listEvidencePacks: vi.fn(() => Promise.resolve([pack()])),
  createEvidencePack: vi.fn(() => Promise.resolve(pack({ id: 'p2', sha256: 'cd'.repeat(32) }))),
  downloadEvidencePack: vi.fn(() => Promise.resolve()),
  ...over,
});

const renderPanel = (roles: Role[], api: EvidencePacksClient, locale: 'en' | 'pl' = 'en') =>
  render(
    <I18nProvider initialLocale={locale}>
      <EvidencePackPanel tenant={tenant(roles)} customerId="c1" client={api} />
    </I18nProvider>,
  );

describe('EvidencePackPanel', () => {
  it('lists packs with their denominator and hash, and downloads the PDF', async () => {
    const api = client();
    renderPanel(['operator'], api);
    expect(await screen.findByText(/Installations of the customer: 7/)).toBeTruthy();
    expect(screen.getByText(`${'ab'.repeat(8)}…`)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'PDF' }));
    expect(api.downloadEvidencePack).toHaveBeenCalledWith('t1', pack(), 'pdf', 'en');
    // The customer may read another language than the person who sends the pack.
    fireEvent.click(screen.getByRole('button', { name: 'Polish' }));
    fireEvent.click(screen.getByRole('button', { name: 'PDF' }));
    expect(api.downloadEvidencePack).toHaveBeenLastCalledWith('t1', pack(), 'pdf', 'pl');
  });

  it('creates a pack and puts it first', async () => {
    const api = client();
    renderPanel(['security-manager'], api);
    await screen.findByText(/Installations of the customer: 7/);
    fireEvent.click(screen.getByRole('button', { name: 'Create evidence pack' }));
    expect(await screen.findByText(`${'cd'.repeat(8)}…`)).toBeTruthy();
    expect(api.createEvidencePack).toHaveBeenCalledWith('t1', 'c1');
  });

  it('lets a viewer download packs but not create them (docs/47 §6)', async () => {
    const api = client();
    renderPanel(['viewer'], api);
    await screen.findByText(/Installations of the customer: 7/);
    expect(screen.queryByRole('button', { name: 'Create evidence pack' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'CSV' }));
    expect(api.downloadEvidencePack).toHaveBeenCalledWith('t1', pack(), 'csv', 'en');
  });

  it('speaks Polish and says when creating fails', async () => {
    renderPanel(['administrator'], client({ createEvidencePack: vi.fn(() => Promise.reject(new Error('500'))) }), 'pl');
    expect(await screen.findByText(/Instalacje klienta: 7/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Utwórz pakiet dowodów' }));
    expect(await screen.findByText('Pakiet nie został utworzony.')).toBeTruthy();
  });
});
