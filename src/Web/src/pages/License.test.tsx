// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import type { License } from '../api/license';
import { LicenseNotice, licenseNotice } from '../components/LicenseNotice';
import { I18nProvider } from '../i18n/I18nProvider';
import { LicensePage, type LicenseClient } from './License';

afterEach(cleanup);

const tenant: Membership = { tenantId: 't1', name: 'Org', slug: 'org', roles: ['administrator'] } as unknown as Membership;

const license = (over: Partial<License> = {}): License => ({
  status: 'within_limit',
  limit: 10,
  activeInstallations: 7,
  overSince: null,
  blocksAt: null,
  nonCommercialAt: null,
  key: null,
  renewal: { available: true, on: true, triedAt: null, outcome: null },
  ...over,
});

const key: NonNullable<License['key']> = {
  number: 'AFT-0000-1111-2222-3333',
  company: 'Example Ltd',
  installations: 50,
  validUntil: '2027-12-31',
  expired: false,
  addedAt: '2026-12-24T08:00:00Z',
  source: 'pasted',
};

const show = (value: License, over: Partial<LicenseClient> = {}) => {
  const client: LicenseClient = {
    getLicense: vi.fn(() => Promise.resolve(value)),
    setLicenseKey: vi.fn(() => Promise.resolve(license({ limit: 50, key }))),
    updateLicense: vi.fn(() => Promise.resolve(value)),
    ...over,
  };
  render(
    <I18nProvider initialLocale="en">
      <LicensePage tenant={tenant} client={client} />
    </I18nProvider>,
  );
  return client;
};

const paste = async (text: string) => {
  fireEvent.change(await screen.findByRole('textbox'), { target: { value: text } });
  fireEvent.click(screen.getByRole('button', { name: 'Save key' }));
};

describe('LicensePage', () => {
  it('shows the free limit, takes a key and shows what it covers', async () => {
    const client = show(license());
    expect(await screen.findByText('7 (limit 10)')).toBeTruthy();

    await paste('test key');
    expect(await screen.findByText('Example Ltd')).toBeTruthy();
    expect(screen.getByText('7 (limit 50)')).toBeTruthy();
    expect(client.setLicenseKey).toHaveBeenCalledWith('t1', 'test key', false);
    expect((screen.getByRole<HTMLTextAreaElement>('textbox')).value).toBe('');
    expect(screen.queryByRole('heading', { name: 'Non-commercial use' })).toBeNull();
  });

  it('replaces another licence only after a yes', async () => {
    const setLicenseKey = vi.fn((_: string, __: string, replaceOther: boolean) =>
      replaceOther ? Promise.resolve(license({ limit: 50, key })) : Promise.reject(new ApiError(409, 'other', undefined, 'license_other')),
    );
    show(license({ limit: 50, key: { ...key, company: 'Old Ltd' } }), { setLicenseKey });
    await paste('another key');
    expect((await screen.findByRole('alert')).textContent).toContain('Old Ltd');
    fireEvent.click(screen.getByRole('button', { name: 'Replace the licence' }));
    expect(await screen.findByText('The key is saved and in force.')).toBeTruthy();
    expect(setLicenseKey).toHaveBeenLastCalledWith('t1', 'another key', true);
  });

  it.each([
    ['license_invalid', 'part of it is missing'],
    ['license_expired', 'has already ended'],
    ['license_older', 'A newer key'],
  ])('explains %s and keeps the text', async (code, words) => {
    show(license(), { setLicenseKey: () => Promise.reject(new ApiError(409, undefined, undefined, code)) });
    await paste('some key');
    expect((await screen.findByRole('alert')).textContent).toContain(words);
    expect((screen.getByRole<HTMLTextAreaElement>('textbox')).value).toBe('some key');
  });

  it('switches the renewal off and says when there was no answer', async () => {
    const client = show(license({ limit: 50, key, renewal: { available: true, on: true, triedAt: '2026-12-24T03:00:00Z', outcome: 'unavailable' } }));
    expect(await screen.findByText(/No answer on/)).toBeTruthy();
    fireEvent.click(screen.getByRole('checkbox', { name: 'Fetch a new key automatically' }));
    await waitFor(() => expect(client.updateLicense).toHaveBeenCalledWith('t1', { renewalOn: false }));
  });

  it('declares non-commercial use only after the statement is ticked', async () => {
    const client = show(license());
    const button = await screen.findByRole<HTMLButtonElement>('button', { name: 'Declare non-commercial use' });
    expect(button.disabled).toBe(true);
    fireEvent.click(screen.getByRole('checkbox', { name: /I declare/ }));
    fireEvent.click(button);
    await waitFor(() => expect(client.updateLicense).toHaveBeenCalledWith('t1', { nonCommercial: true }));
  });

  it('offers no key field when this version cannot check keys', async () => {
    show(license({ status: 'not_checked', limit: null }));
    expect(await screen.findByText(/does not check licences/)).toBeTruthy();
    expect(screen.queryByRole('textbox')).toBeNull();
  });
});

describe('LicenseNotice', () => {
  const now = new Date('2027-12-20T10:00:00Z');

  it('speaks up only when an administrator has something to do', () => {
    expect(licenseNotice(license(), now)).toBeNull();
    expect(licenseNotice(license({ status: 'not_checked' }), now)).toBeNull();
    expect(licenseNotice(license({ key }), now)?.key).toBe('license.notice.ending');
    expect(licenseNotice(license({ key }), new Date('2027-12-01T10:00:00Z'))).toBeNull();
    expect(licenseNotice(license({ key: { ...key, expired: true } }), now)).toBeNull();
    expect(licenseNotice(license({ status: 'over_limit', blocksAt: '2028-03-01T00:00:00Z' }), now)?.key).toBe('license.notice.over');
    expect(licenseNotice(license({ status: 'blocked' }), now)?.key).toBe('license.notice.blocked');
  });

  it('names the numbers and leads to the licence; a failed request shows nothing', async () => {
    const over = license({ status: 'over_limit', activeInstallations: 12, blocksAt: '2027-03-01T12:00:00Z' });
    render(
      <I18nProvider initialLocale="en">
        <LicenseNotice tenant={tenant} client={{ getLicense: () => Promise.resolve(over) }} />
        <LicenseNotice tenant={tenant} client={{ getLicense: () => Promise.reject(new Error('down')) }} />
      </I18nProvider>,
    );
    expect(await screen.findByText(/12 active installations, and the licence covers 10/)).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Open licence' }).getAttribute('href')).toBe('/administration/license');
    expect(screen.getAllByRole('complementary')).toHaveLength(1);
  });
});
