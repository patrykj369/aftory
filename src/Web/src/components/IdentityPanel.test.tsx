// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import type { IdentityConfirmation, VulnerabilityIdentity } from '../api/vulnerabilities';
import { I18nProvider } from '../i18n/I18nProvider';
import { IdentityPanel, type IdentityClient } from './IdentityPanel';

const cve = 'CVE-2024-21907';
const ghsa = 'GHSA-5crp-9r3c-p9vr';
const reason = 'The advisory names this CVE as its alias.';

const confirmation = (over: Partial<IdentityConfirmation> = {}): IdentityConfirmation => ({
  id: 'i1',
  vulnerabilityId: ghsa,
  primaryId: cve,
  reason,
  confirmedAt: '2026-12-25T01:00:00Z',
  confirmedBy: 'Dana',
  revokedAt: null,
  revokedBy: null,
  revocationReason: null,
  ...over,
});

const apart = (differingReleases = 0): VulnerabilityIdentity => ({
  vulnerabilityId: ghsa,
  primaryId: ghsa,
  identifiers: [ghsa],
  candidates: [{ vulnerabilityId: cve, differingReleases }],
  confirmations: [],
});

const joined: VulnerabilityIdentity = { vulnerabilityId: ghsa, primaryId: cve, identifiers: [cve, ghsa], candidates: [], confirmations: [confirmation()] };

function show(
  roles: Membership['roles'],
  identity: VulnerabilityIdentity,
  over: Partial<IdentityClient> = {},
  linked = [{ vulnerabilityId: cve, assessedReleases: 1 }],
) {
  const client: IdentityClient = {
    getVulnerabilityIdentity: vi.fn(() => Promise.resolve(identity)),
    confirmVulnerabilityIdentity: vi.fn(() => Promise.resolve(joined)),
    revokeVulnerabilityIdentity: vi.fn(() => Promise.resolve(apart())),
    ...over,
  };
  const onChanged = vi.fn();
  render(
    <I18nProvider>
      <IdentityPanel
        tenant={{ tenantId: 't1', name: 'Acme', slug: 'acme', roles }}
        vulnerabilityId={ghsa}
        linked={linked}
        onChanged={onChanged}
        client={client}
      />
    </I18nProvider>,
  );
  return { client, onChanged };
}

describe('IdentityPanel', () => {
  afterEach(cleanup);

  it('asks for nothing when no source links another identifier', () => {
    const { client } = show(['administrator'], apart(), {}, []);
    expect(client.getVulnerabilityIdentity).not.toHaveBeenCalled();
  });

  it('confirms only with a reason and warns when the decisions differ', async () => {
    const { client, onChanged } = show(['security-manager'], apart(2));
    fireEvent.click(await screen.findByRole('button', { name: `${cve} is the same vulnerability` }));
    expect(screen.getByText(/Assessments differ for 2 releases/)).toBeTruthy();
    const save = screen.getByRole('button', { name: 'Count together' }) as HTMLButtonElement;
    fireEvent.change(screen.getByLabelText('Reason'), { target: { value: '   same    ' } });
    expect(save.disabled).toBe(true);
    fireEvent.change(screen.getByLabelText('Reason'), { target: { value: reason } });
    fireEvent.click(save);
    await waitFor(() => expect(onChanged).toHaveBeenCalledTimes(1));
    expect(client.confirmVulnerabilityIdentity).toHaveBeenCalledWith('t1', ghsa, cve, reason);
    expect(await screen.findByText(`New assessments go under ${cve}.`)).toBeTruthy();
  });

  it('takes a confirmation back with a reason', async () => {
    const { client, onChanged } = show(['administrator'], joined);
    fireEvent.click(await screen.findByRole('button', { name: `Separate ${ghsa}` }));
    fireEvent.change(screen.getByLabelText('Reason'), { target: { value: 'The source corrected its alias.' } });
    fireEvent.click(screen.getByRole('button', { name: 'Separate' }));
    await waitFor(() => expect(onChanged).toHaveBeenCalledTimes(1));
    expect(client.revokeVulnerabilityIdentity).toHaveBeenCalledWith('t1', 'i1', 'The source corrected its alias.');
  });

  it('shows who decided, and no buttons, to other roles', async () => {
    show(['operator', 'viewer'], {
      ...joined,
      confirmations: [confirmation({ revokedAt: '2026-12-26T01:00:00Z', revokedBy: null, revocationReason: 'The source corrected its alias.' })],
    });
    expect(await screen.findByText(/Joined by Dana/)).toBeTruthy();
    expect(screen.getByText(/Separated by a former member/)).toBeTruthy();
    expect(screen.queryByRole('button')).toBeNull();
  });

  it('keeps the form and shows the refusal of the server', async () => {
    const refused = vi.fn().mockRejectedValue(new ApiError(409, 'Both belong to different groups.'));
    const { onChanged } = show(['administrator'], apart(), { confirmVulnerabilityIdentity: refused });
    fireEvent.click(await screen.findByRole('button', { name: `${cve} is the same vulnerability` }));
    fireEvent.change(screen.getByLabelText('Reason'), { target: { value: reason } });
    fireEvent.click(screen.getByRole('button', { name: 'Count together' }));
    expect((await screen.findByRole('alert')).textContent).toBe('Both belong to different groups.');
    expect(onChanged).not.toHaveBeenCalled();
  });
});
