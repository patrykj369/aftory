// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { FleetReport, FleetReportSchedule } from '../api/fleetReports';
import type { Membership, Role } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { FleetReports, type FleetReportsClient } from './FleetReports';

afterEach(cleanup);

const tenant = (role: Role): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles: [role] });

const schedule: FleetReportSchedule = {
  id: 's1',
  name: 'Monday fleet',
  product: { id: 'p1', name: 'Lab App' },
  customer: null,
  cadence: 'weekly',
  timeOfDay: '07:00',
  dayOfWeek: 1,
  dayOfMonth: null,
  timeZone: 'Europe/Warsaw',
  active: true,
  nextRunAt: '2026-12-14T06:00:00Z',
  revision: 3,
  createdAt: '2026-12-01T10:00:00Z',
  updatedAt: '2026-12-01T10:00:00Z',
  lastReportAt: '2026-12-07T06:01:00Z',
};

const report = (over: Partial<FleetReport>): FleetReport => ({
  id: 'r1',
  trigger: 'schedule',
  scheduleId: 's1',
  scheduleName: 'Monday fleet',
  scheduledFor: '2026-12-07T06:00:00Z',
  product: { id: 'p1', name: 'Lab App' },
  customer: null,
  installations: 6,
  truncated: false,
  nodesInScope: 13,
  nodesFresh: 10,
  notFresh: 2,
  updateOverdue: 1,
  updateDue: 1,
  updateUnknown: 1,
  supportEol: 2,
  divergent: 1,
  evidencePolicyRevision: 2,
  evaluatedAt: '2026-12-07T06:01:00Z',
  sha256: 'a'.repeat(64),
  createdAt: '2026-12-07T06:01:00Z',
  ...over,
});

const client = (over: Partial<FleetReportsClient> = {}): FleetReportsClient => ({
  listSchedules: vi.fn().mockResolvedValue({ items: [schedule] }),
  createSchedule: vi.fn(),
  updateSchedule: vi.fn(),
  listFleetReports: vi.fn().mockResolvedValue({
    items: [report({}), report({ id: 'r0', createdAt: '2026-12-03T09:00:00Z', scheduledFor: '2026-11-30T06:00:00Z' })],
  }),
  createFleetReport: vi.fn(),
  downloadFleetReport: vi.fn().mockResolvedValue(undefined),
  listProducts: vi.fn().mockResolvedValue({ items: [{ id: 'p1', name: 'Lab App' }], page: { total: 1, nextCursor: null } }),
  listCustomers: vi.fn().mockResolvedValue({ items: [], page: { total: 0, nextCursor: null } }),
  ...over,
});

const show = (c: FleetReportsClient, role: Role = 'operator', locale: 'en' | 'pl' = 'en') =>
  render(
    <I18nProvider initialLocale={locale}>
      <FleetReports tenant={tenant(role)} client={c} />
    </I18nProvider>,
  );

describe('FleetReports', () => {
  it('lists schedules and the history with counts and a late run, and lets a viewer read and download only', async () => {
    show(client(), 'viewer');
    expect(await screen.findByText('Every Monday at 07:00 (Europe/Warsaw) · Lab App · All customers')).toBeTruthy();
    const history = (await screen.findByRole('heading', { name: 'History' })).closest('section') as HTMLElement;
    expect(within(history).getAllByRole('row')).toHaveLength(3);
    // Made three days after it was due: the worker was down, and the snapshot says so.
    expect(within(history).getAllByText(/made late/)).toHaveLength(1);
    expect(screen.queryByRole('button', { name: 'Create report' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'New schedule' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Edit' })).toBeNull();
    expect(within(history).getAllByRole('button', { name: 'CSV' })).toHaveLength(2);
  });

  it('creates a schedule and shows field errors from the server', async () => {
    const created = { ...schedule, id: 's2', name: 'Monthly', cadence: 'monthly' as const, dayOfWeek: null, dayOfMonth: 1, revision: 1 };
    const createSchedule = vi
      .fn()
      .mockRejectedValueOnce(new ApiError(400, undefined, { timeZone: ['An IANA time zone such as Europe/Warsaw.'] }))
      .mockResolvedValueOnce(created);
    show(client({ createSchedule }));
    fireEvent.click(await screen.findByRole('button', { name: 'New schedule' }));
    const form = screen.getByRole('form', { name: 'New schedule' });
    fireEvent.change(within(form).getByLabelText('Name'), { target: { value: 'Monthly' } });
    fireEvent.change(within(form).getByLabelText('Repeat'), { target: { value: 'monthly' } });
    fireEvent.change(within(form).getByLabelText('Time zone'), { target: { value: 'Mars/Olympus' } });
    fireEvent.click(within(form).getByRole('button', { name: 'Save' }));
    expect(await within(form).findByText(/An IANA time zone/)).toBeTruthy();
    expect(createSchedule).toHaveBeenLastCalledWith(
      't1',
      expect.objectContaining({ name: 'Monthly', cadence: 'monthly', dayOfMonth: 1, dayOfWeek: null, timeOfDay: '07:00', active: true }),
    );

    fireEvent.change(within(form).getByLabelText('Time zone'), { target: { value: 'Europe/Warsaw' } });
    fireEvent.click(within(form).getByRole('button', { name: 'Save' }));
    expect(await screen.findByText('Monthly')).toBeTruthy();
    await waitFor(() => expect(screen.queryByRole('form', { name: 'New schedule' })).toBeNull());
  });

  it('switches a schedule off with its revision, makes a report now and downloads from history', async () => {
    const updateSchedule = vi.fn().mockResolvedValue({ ...schedule, active: false, nextRunAt: null, revision: 4 });
    const createFleetReport = vi.fn().mockResolvedValue(report({ id: 'r2', trigger: 'manual', scheduleId: null, scheduleName: null, scheduledFor: null }));
    const c = client({ updateSchedule, createFleetReport });
    show(c, 'operator', 'pl');
    fireEvent.click(await screen.findByRole('button', { name: 'Wyłącz' }));
    expect(await screen.findByText('Wyłączony')).toBeTruthy();
    expect(updateSchedule).toHaveBeenCalledWith('t1', schedule, expect.objectContaining({ active: false, dayOfWeek: 1, productId: 'p1' }));

    fireEvent.click(screen.getByRole('button', { name: 'Utwórz raport' }));
    expect(await screen.findByText(/Ręcznie/)).toBeTruthy();
    expect(createFleetReport).toHaveBeenCalledWith('t1', { productId: undefined, customerId: undefined });

    const history = (await screen.findByRole('heading', { name: 'Historia' })).closest('section') as HTMLElement;
    fireEvent.click(within(within(history).getAllByRole('row')[1] as HTMLElement).getByRole('button', { name: 'CSV' }));
    expect(c.downloadFleetReport).toHaveBeenCalledWith('t1', expect.objectContaining({ id: 'r2' }), 'csv', 'pl');
  });
});
