// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The browser demo (PSCP-127, docs/96) over the committed recording.
import { readFileSync } from 'node:fs';
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { AlertDetail, SecurityAlert } from '../api/alerts';
import type { CampaignDetail, CampaignList } from '../api/campaigns';
import type { Fleet } from '../api/fleet';
import type { CompanyPlanner, Plan } from '../api/planner';
import type { Locale } from '../i18n/core';
import { Demo, refuse } from './Demo';
import { createServer, movedTo } from './server';
import { demoTexts } from './texts';

const text = readFileSync('src/demo/recording.json', 'utf8');
const now = Date.parse('2027-06-01T12:00:00Z');
let locale: Locale = 'en';
const make = () =>
  createServer(
    movedTo(now, text),
    () => locale,
    () => new Date(now),
  );
type Server = ReturnType<typeof make>;
const get = <T,>(server: Server, address: string) => server.answer('GET', address).body as T;
const there = <T,>(value: T | null | undefined): T => {
  if (value === null || value === undefined) throw new Error('The recording lacks it');
  return value;
};
const openCampaign = (server: Server) => there(get<CampaignList>(server, 'campaigns').items.find((c) => c.campaign.status === 'open')).campaign.id;
const newAlert = (server: Server) => there(get<{ items: SecurityAlert[] }>(server, 'security-alerts?state=new&limit=200').items[0]);

beforeEach(() => {
  locale = 'en';
});
afterEach(cleanup);

describe('the recording', () => {
  it('holds only invented people and addresses', () => {
    const mail = new Set([...text.matchAll(/[\w.+-]+@([\w-]+(?:\.[\w-]+)*\.[a-z]{2,})\b/gi)].map((m) => m[1]));
    for (const domain of mail) expect(domain).toMatch(/\.(example|test)$/);
    expect(text).not.toMatch(/aft_(?:pat|src|sk)_[A-Za-z0-9]{8}/);
  });

  it('ends now, while facts about the world keep their dates', () => {
    const moved = movedTo(now, text);
    expect(Date.parse(moved.recordedAt)).toBe(now);
    const raised = get<{ items: SecurityAlert[] }>(make(), 'security-alerts?state=new&limit=200').items.map((a) => Date.parse(a.raisedAt));
    expect(Math.max(...raised)).toBeGreaterThan(now - 86_400_000);
    expect(JSON.stringify(moved.get['cra-candidates'])).toContain('2021-12-10');
    expect(moved.get['system/release-notes?lang=en']).toEqual((JSON.parse(text) as { get: Record<string, unknown> }).get['system/release-notes?lang=en']);
  });
});

describe('the recorded server', () => {
  it('finds an answer whatever the order of the parameters and narrows a list without touching its totals', () => {
    const server = make();
    const all = get<Fleet>(server, 'fleet?limit=50');
    const overdue = get<Fleet>(server, 'fleet?update=overdue&limit=50');
    expect(overdue.items.length).toBe(all.updateState.overdue);
    expect(overdue.matching).toBe(overdue.items.length);
    expect(overdue.updateState).toEqual(all.updateState);
    const product = there(all.items[0]).product.id;
    const customer = there(all.items[0]).customer.id;
    expect(get(server, `fleet?customerId=${customer}&productId=${product}`)).toEqual(get(server, `fleet?productId=${product}&customerId=${customer}`));
  });

  it('gives a long list in pages', () => {
    const server = make();
    const first = get<Fleet>(server, 'fleet?limit=10');
    const second = get<Fleet>(server, `fleet?limit=10&cursor=${first.nextCursor}`);
    expect(first.items).toHaveLength(10);
    expect(there(second.items[0]).installationId).not.toBe(there(first.items[0]).installationId);
    expect(first.matching).toBe(first.installations);
  });

  it('says what the invented people typed in the language of the page', () => {
    const server = make();
    const address = `campaigns/${openCampaign(server)}`;
    const english = get<CampaignDetail>(server, address).tasks.map((t) => t.title);
    locale = 'pl';
    const polish = get<CampaignDetail>(server, address).tasks.map((t) => t.title);
    expect(polish.length).toBe(english.length);
    expect(polish.filter((t) => english.includes(t))).toEqual([]);
  });

  it('keeps an acknowledged alert and nothing after a new start', () => {
    const server = make();
    const { id } = newAlert(server);
    const detail = server.answer('POST', `security-alerts/${id}/acknowledge`, { takeOwnership: true }).body as AlertDetail;
    expect(detail.alert.state).toBe('acknowledged');
    expect(detail.events.at(-1)?.kind).toBe('owner');
    expect(get<{ items: SecurityAlert[] }>(server, 'security-alerts?state=acknowledged').items.map((a) => a.id)).toContain(id);
    expect(newAlert(make()).id).toBe(id);
  });

  it('gives a plan the real planner computed and turns it into tasks once', () => {
    const server = make();
    const campaign = openCampaign(server);
    const compute = (minutesBudget?: number) =>
      (server.answer('POST', `campaigns/${campaign}/plans`, { minutesBudget, allowCustomerContact: true, allowOfflineReports: false }).body as { plan: Plan })
        .plan;
    const whole = compute();
    expect(whole.coveredGaps).toBe(whole.totalGaps);
    for (const budget of [0, 7, 15, 29, 44]) expect(compute(budget).expectedMinutes).toBeLessThanOrEqual(budget);
    const states = get<CampaignDetail>(server, `campaigns/${campaign}`).totals;
    const approve = (id: string) => server.answer('POST', `plans/${id}/approve`).body as { created: number; reused: number };
    expect(approve(whole.id)).toMatchObject({ created: there(whole.result).steps.length, reused: 0 });
    expect(approve(whole.id)).toMatchObject({ created: 0, reused: there(whole.result).steps.length });
    // a plan is work, never evidence: no state moves
    expect(get<CampaignDetail>(server, `campaigns/${campaign}`).totals).toEqual(states);
  });

  it('plans one campaign with the planner of all of them and turns its selection into tasks once', () => {
    const server = make();
    const campaignId = openCampaign(server);
    const settings = { allowCustomerContact: true, allowOfflineReports: false };
    const view = get<CompanyPlanner>(server, `planner?allowCustomerContact=true&allowOfflineReports=false&campaignId=${campaignId}`);
    expect(view.campaigns.map((c) => c.id)).toEqual([campaignId]);
    const minutesBudget = there(view.points.at(-1)).budgetMinutes;
    const approve = () => server.answer('POST', 'planner/approve', { ...settings, minutesBudget, campaignId }).body as { created: number; reused: number };
    const { created } = approve();
    expect(created).toBeGreaterThan(0);
    expect(approve()).toMatchObject({ created: 0, reused: created });
  });

  it('refuses everything else, also any change of evidence', () => {
    const server = make();
    for (const [method, path] of [
      ['POST', `campaigns/${openCampaign(server)}/close`],
      ['POST', 'offline-reports'],
      ['PUT', 'evidence-policy'],
      ['POST', 'products'],
      ['DELETE', 'webhooks/1'],
    ] as const)
      expect(server.answer(method, path)).toMatchObject({ status: 403, refused: 'action' });
    expect(server.answer('GET', 'exposures/export?vulnerabilityId=CVE-2024-21907')).toEqual({ status: 404, refused: 'file' });
    expect(server.answer('GET', 'unknown')).toEqual({ status: 404 });
  });
});

describe('the page', () => {
  const start = (leave = vi.fn()) => {
    const server = make();
    vi.stubGlobal('fetch', async (input: string, init?: RequestInit) => {
      const answer = server.answer(init?.method ?? 'GET', input.replace('/api/v1/', ''));
      return Response.json(answer.body ?? {}, { status: answer.status });
    });
    const onLocale = vi.fn((next: Locale) => {
      locale = next;
    });
    render(<Demo initialLocale="en" onLocale={onLocale} website={{ en: '../product.html', pl: '../pl/produkt.html' }} leave={leave} />);
    return { onLocale, leave };
  };
  afterEach(() => vi.unstubAllGlobals());

  it('says on every screen that the company is invented, and stores nothing', async () => {
    const stored = vi.spyOn(Storage.prototype, 'setItem');
    const { onLocale } = start();
    expect(screen.getByText(demoTexts.en.about)).toBeTruthy();
    await screen.findByRole('heading', { name: 'Overview', level: 1 });
    fireEvent.click(screen.getByRole('button', { name: 'PL' }));
    await screen.findByRole('heading', { name: 'Przegląd', level: 1 });
    expect(screen.getByText(demoTexts.pl.about)).toBeTruthy();
    expect(onLocale).toHaveBeenCalledWith('pl');
    expect(stored).not.toHaveBeenCalled();
    stored.mockRestore();
  });

  it('offers to show a visitor around, once, and stores nothing', async () => {
    const stored = vi.spyOn(Storage.prototype, 'setItem');
    start();
    fireEvent.click(await screen.findByRole('button', { name: 'Show me around' }));
    expect(await screen.findByText(/^Step 1 of/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'PL' }));
    expect(await screen.findByText(/^Krok 1 z/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Oprowadź mnie' })).toBeNull();
    expect(stored).not.toHaveBeenCalled();
    stored.mockRestore();
  });

  it('explains a refusal', async () => {
    start();
    act(() => refuse('action'));
    expect(screen.getByText(demoTexts.en.action)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: demoTexts.en.close }));
    expect(screen.queryByText(demoTexts.en.action)).toBeNull();
    await screen.findByRole('heading', { name: 'Overview', level: 1 });
  });

  it('goes back to the website when a visitor signs out', async () => {
    const { leave } = start();
    fireEvent.click(await screen.findByRole('button', { name: /Nina Falk/ }));
    fireEvent.click(screen.getByRole('button', { name: 'Sign out' }));
    await waitFor(() => expect(leave).toHaveBeenCalledWith('../product.html'));
  });
});
