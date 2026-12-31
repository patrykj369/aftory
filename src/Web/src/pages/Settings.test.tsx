// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import type { Role } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { Settings } from './Settings';

afterEach(cleanup);

const show = (roles: Role[]) =>
  render(
    <I18nProvider initialLocale="en">
      <Settings tenant={{ tenantId: 't1', slug: 'acme', name: 'Acme', roles }} />
    </I18nProvider>,
  );
const links = () => screen.getAllByRole('link').map((a) => a.textContent);

describe('Settings', () => {
  it('groups everything an administrator sets up', () => {
    show(['administrator']);
    expect(screen.getAllByRole('heading', { level: 2 }).map((h) => h.textContent)).toEqual([
      'Data sources',
      'Verification',
      'Alerts and notifications',
      'Organisation',
      'This installation',
    ]);
    expect(links()).toHaveLength(16);
    const sources = screen.getByRole('region', { name: 'Data sources' });
    expect(within(sources).getByRole('link', { name: 'Vulnerability sources' }).getAttribute('href')).toBe('/settings/vulnerability-sources');
  });

  it('shows a viewer only what the role may open', () => {
    show(['viewer']);
    expect(links()).toEqual([
      'Vulnerability sources',
      'KEV and EPSS',
      'Action catalogue',
      'Customer environment',
      'My alert channels',
      'API tokens',
      'AI assistant',
      'Version and changes',
    ]);
  });
});
