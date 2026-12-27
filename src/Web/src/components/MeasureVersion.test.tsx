// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import { sendMeasurement, type MeasurementReceipt, type MeasurementTool } from '../api/measurement';
import { I18nProvider } from '../i18n/I18nProvider';
import { MeasureVersion, type MeasurementClient } from './MeasureVersion';

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

const tenant = (role: Membership['roles'][number]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles: [role] });
const limited: Membership = { ...tenant('security-manager'), products: [{ id: 'p1', name: 'Desk' }] };
const tool: MeasurementTool = { platform: 'win-x64', fileName: 'aftory-measure.exe', size: 38_085_407, sha256: 'ab'.repeat(32) };
const receipt = (over: Partial<MeasurementReceipt> = {}): MeasurementReceipt => ({
  evidenceId: 'o1',
  eventId: 'measure-srv-01-1-2',
  receivedAt: '2026-12-26T15:00:00Z',
  validation: 'accepted',
  validationReasons: [],
  ...over,
});

function show({
  tools = [tool],
  send = vi.fn().mockResolvedValue(receipt()),
  role = 'administrator' as Membership['roles'][number],
  member = tenant(role),
} = {}) {
  const client = { listMeasurementTools: vi.fn().mockResolvedValue(tools), sendMeasurement: send } satisfies MeasurementClient;
  const onSent = vi.fn();
  render(
    <I18nProvider initialLocale="en">
      <MeasureVersion
        tenant={member}
        installationExternalId="inst-north-prod"
        nodeExternalId="srv-01"
        client={client}
        onSent={onSent}
        onClose={() => undefined}
      />
    </I18nProvider>,
  );
  return { send, onSent };
}

const command = () => screen.getByLabelText('Measuring command').textContent;

function sendFile(event: object | string, token = ' aft_token ') {
  const text = typeof event === 'string' ? event : JSON.stringify(event);
  const file = new File([text], 'measurement.json', { type: 'application/json' });
  Object.defineProperty(file, 'text', { value: () => Promise.resolve(text) });
  fireEvent.change(screen.getByLabelText('File measurement.json'), { target: { files: [file] } });
  fireEvent.change(screen.getByLabelText('Token of the source'), { target: { value: token } });
  // jsdom does not count a file set by a test for "required", so the form is submitted without its button.
  const form = screen.getByRole('button', { name: 'Send the measurement' }).closest('form');
  if (form) fireEvent.submit(form);
  return text;
}

const measured = { kind: 'runtime', installationExternalId: 'inst-north-prod', nodeExternalId: 'srv-01', artifacts: [] };

describe('MeasureVersion', () => {
  it('offers the file of this build and a command that lacks only the process number', async () => {
    show();
    const link = await screen.findByRole('link', { name: 'Download aftory-measure.exe (38 MB)' });
    expect(link.getAttribute('href')).toBe('/api/v1/measurement-tools/win-x64');
    expect(command()).toBe('cd C:\\Aftory\n.\\aftory-measure.exe --installation inst-north-prod --node srv-01 --pid <process number> --out measurement.json');
    fireEvent.change(screen.getByLabelText('Process number of the application'), { target: { value: '48 12; rm' } });
    expect(command()).toContain('--pid 4812 --out');
  });

  it('names the file of the chosen platform and says when the build has none', async () => {
    show();
    await screen.findByRole('link', { name: /Download/ });
    fireEvent.change(screen.getByLabelText('Where the application runs'), { target: { value: 'win-x86' } });
    expect(command()).toContain('.\\aftory-measure-x86.exe ');
    expect(screen.queryByRole('link', { name: /Download/ })).toBeNull();
    expect(screen.getByText(/no ready file/)).toBeTruthy();
    fireEvent.change(screen.getByLabelText('Where the application runs'), { target: { value: 'linux-x64' } });
    expect(command()).toContain('sudo ./aftory-measure --installation');
  });

  it('sends the file unchanged with the token and forgets the token', async () => {
    const { send, onSent } = show();
    const text = sendFile(measured);
    await screen.findByText(/was accepted/);
    expect(send).toHaveBeenCalledWith('aft_token', text);
    expect(onSent).toHaveBeenCalled();
    expect((screen.getByLabelText('Token of the source') as HTMLInputElement).value).toBe('');
  });

  it('stops the file of another server, or one that is no measurement, before sending', async () => {
    const { send } = show();
    sendFile({ ...measured, nodeExternalId: 'srv-02' });
    expect((await screen.findByRole('alert')).textContent).toContain('inst-north-prod / srv-02');
    for (const wrong of ['not json', 'null', { format: 'aftory-signed-report-v1' }]) {
      sendFile(wrong);
      await screen.findByText(/not a file with a measurement/);
    }
    expect(send).not.toHaveBeenCalled();
  });

  it.each([
    [401, /does not know this token/],
    [403, /may not send this measurement/],
    [409, /already sent with different content/],
  ])('explains a refusal with status %i', async (status, words) => {
    const { onSent } = show({ send: vi.fn().mockRejectedValue(new ApiError(status)) });
    sendFile(measured);
    expect((await screen.findByRole('alert')).textContent).toMatch(words);
    expect(onSent).not.toHaveBeenCalled();
  });

  it('says why a stored measurement does not count', async () => {
    show({ send: vi.fn().mockResolvedValue(receipt({ validation: 'quarantined', validationReasons: ['method_not_in_policy'] })) });
    sendFile(measured);
    expect((await screen.findByText(/does not count yet/)).textContent).toBeTruthy();
    expect(screen.getByText('The evidence policy does not allow this measurement method.')).toBeTruthy();
  });

  it('gives an operator no link to screens only administrators open', async () => {
    show({ role: 'operator' });
    sendFile(measured);
    await screen.findByText(/was accepted/);
    expect(screen.queryByRole('link', { name: 'Open integrations' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Open the measurement' })).toBeNull();
  });
});

describe('sendMeasurement', () => {
  it('gives a person limited to chosen products the tool, but no link to the integrations they cannot open', async () => {
    show({ member: limited });
    expect(await screen.findByRole('link', { name: /aftory-measure\.exe/ })).toBeTruthy();
    expect(screen.queryByRole('link', { name: 'Open integrations' })).toBeNull();
  });

  it('names the sender by the token alone, without the session cookie', async () => {
    const fetch = vi.fn().mockResolvedValue(Response.json(receipt(), { status: 202 }));
    vi.stubGlobal('fetch', fetch);
    await sendMeasurement('aft_token', '{"kind":"runtime"}');
    const [url, init] = fetch.mock.calls[0] as [string, RequestInit];
    expect(url).toBe('/api/v1/ingest/events');
    expect(init.credentials).toBe('omit');
    expect(init.headers).toMatchObject({ Authorization: 'Bearer aft_token' });
    expect(init.body).toBe('{"kind":"runtime"}');
  });
});
