// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership, Role } from '../api/identity';
import type { JiraConnection, JiraLink } from '../api/jira';
import { I18nProvider } from '../i18n/I18nProvider';
import { JiraPanel, TaskJira, type JiraClient } from './Jira';

afterEach(cleanup);

const tenant = (roles: Role[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

const connection: JiraConnection = {
  id: 'j1',
  baseUrl: 'https://jira.lab.test:443',
  deployment: 'cloud',
  accountEmail: 'bot@vendor.test',
  accountName: 'Aftory integration',
  tokenHint: 'f00d',
  projectKey: 'SEC',
  issueType: 'Task',
  enabled: true,
  syncIntervalMinutes: 30,
  serverVersion: '1001.0.0',
  lastCheckedAt: '2026-12-16T10:00:00Z',
  lastSyncAt: '2026-12-16T10:30:00Z',
  lastError: null,
  retryAt: null,
  updatedAt: '2026-12-16T10:00:00Z',
};

const link = (over: Partial<JiraLink> = {}): JiraLink => ({
  id: 'l1',
  taskId: 'task1',
  campaignId: 'c1',
  issueKey: 'SEC-42',
  browseUrl: 'https://jira.lab.test/browse/SEC-42',
  createdInJira: true,
  linkedAt: '2026-12-16T10:00:00Z',
  linkedBy: 'u1',
  unlinkedAt: null,
  unlinkReason: null,
  statusName: 'Done',
  statusCategory: 'done',
  resolution: 'Fixed',
  issueUpdatedAt: '2026-12-16T10:20:00Z',
  lastSyncAt: '2026-12-16T10:30:00Z',
  lastError: null,
  taskStatus: 'open',
  jiraDoneTaskOpen: true,
  ...over,
});

const client = (over: Partial<JiraClient> = {}): JiraClient => ({
  getJira: vi.fn(() => Promise.resolve({ connection, allowedBaseUrls: [connection.baseUrl] })),
  connectJira: vi.fn(() => Promise.resolve(connection)),
  updateJira: vi.fn(() => Promise.resolve({ ...connection, enabled: false })),
  syncJira: vi.fn(() => Promise.resolve({ jobId: 'job1' })),
  listJiraLinks: vi.fn(() => Promise.resolve([link()])),
  linkJiraIssue: vi.fn(() => Promise.resolve(link({ createdInJira: false }))),
  createJiraIssue: vi.fn(() => Promise.resolve(link())),
  unlinkJiraIssue: vi.fn(() => Promise.resolve(link({ unlinkedAt: '2026-12-16T11:00:00Z' }))),
  getJiraHistory: vi.fn(() => Promise.resolve({ link: link(), items: [] })),
  ...over,
});

const wrap = (node: React.ReactNode, locale: 'en' | 'pl' = 'en') => render(<I18nProvider initialLocale={locale}>{node}</I18nProvider>);

describe('JiraPanel', () => {
  it('connects Cloud with an e-mail and a token that is never shown again', async () => {
    const api = client({ getJira: vi.fn(() => Promise.resolve({ connection: null, allowedBaseUrls: ['https://jira.lab.test:443'] })) });
    wrap(<JiraPanel tenant={tenant(['administrator'])} client={api} />);
    const token = await screen.findByLabelText('API token');
    expect(token.getAttribute('type')).toBe('password');
    fireEvent.change(screen.getByLabelText('Account e-mail'), { target: { value: 'bot@vendor.test' } });
    fireEvent.change(token, { target: { value: 'jira-token-0000' } });
    fireEvent.change(screen.getByLabelText('Project key'), { target: { value: 'sec' } });
    fireEvent.click(screen.getByRole('button', { name: 'Check and connect' }));
    await waitFor(() =>
      expect(api.connectJira).toHaveBeenCalledWith('t1', {
        baseUrl: 'https://jira.lab.test:443',
        deployment: 'cloud',
        accountEmail: 'bot@vendor.test',
        token: 'jira-token-0000',
        projectKey: 'SEC',
        issueType: 'Task',
        syncIntervalMinutes: 30,
      }),
    );
  });

  it('asks Data Center for a personal access token and no e-mail', async () => {
    const api = client({ getJira: vi.fn(() => Promise.resolve({ connection: null, allowedBaseUrls: ['https://jira.lab.test:443'] })) });
    wrap(<JiraPanel tenant={tenant(['administrator'])} client={api} />);
    fireEvent.change(await screen.findByRole('combobox', { name: 'Deployment' }), { target: { value: 'data_center' } });
    expect(screen.queryByLabelText('Account e-mail')).toBeNull();
    expect(screen.getByLabelText('Personal access token')).toBeTruthy();
  });

  it('says why a check failed in words', async () => {
    const api = client({
      getJira: vi.fn(() => Promise.resolve({ connection: null, allowedBaseUrls: ['https://jira.lab.test:443'] })),
      connectJira: vi.fn(() => Promise.reject(new ApiError(502, 'Jira refused.', undefined, 'unauthorized'))),
    });
    wrap(<JiraPanel tenant={tenant(['administrator'])} client={api} />);
    fireEvent.change(await screen.findByLabelText('Account e-mail'), { target: { value: 'bot@vendor.test' } });
    fireEvent.change(screen.getByLabelText('API token'), { target: { value: 'jira-token-0000' } });
    fireEvent.change(screen.getByLabelText('Project key'), { target: { value: 'SEC' } });
    fireEvent.click(screen.getByRole('button', { name: 'Check and connect' }));
    expect((await screen.findByRole('alert')).textContent).toContain('Jira did not accept the token.');
  });

  it('explains the operator allow-list when nothing is allowed', async () => {
    wrap(
      <JiraPanel tenant={tenant(['administrator'])} client={client({ getJira: vi.fn(() => Promise.resolve({ connection: null, allowedBaseUrls: [] })) })} />,
    );
    expect(await screen.findByText(/Jira:AllowedBaseUrls/)).toBeTruthy();
  });

  it('shows the connection without the token and lets a Security Manager read statuses but not change the connection', async () => {
    const api = client({ getJira: vi.fn(() => Promise.resolve({ connection: { ...connection, lastError: 'unauthorized' }, allowedBaseUrls: [] })) });
    wrap(<JiraPanel tenant={tenant(['security-manager'])} client={api} />, 'pl');
    expect(await screen.findByText('token …f00d')).toBeTruthy();
    expect(screen.getByRole('alert').textContent).toContain('Jira nie przyjęła tokenu.');
    expect(screen.queryByRole('button', { name: 'Wstrzymaj' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Odczytaj statusy teraz' }));
    await waitFor(() => expect(api.syncJira).toHaveBeenCalledWith('t1'));
  });
});

describe('TaskJira', () => {
  it('shows a done ticket next to an open task and says that only evidence decides', () => {
    wrap(<TaskJira tenant={tenant(['viewer'])} client={client()} taskId="task1" link={link()} canLink={false} canEdit={false} onChanged={vi.fn()} />);
    expect(screen.getByRole('link', { name: 'SEC-42' }).getAttribute('href')).toBe('https://jira.lab.test/browse/SEC-42');
    expect(screen.getByText(/Done · done/)).toBeTruthy();
    expect(screen.getByText(/The task stays open until someone records its result here/)).toBeTruthy();
    expect(screen.queryByRole('button')).toBeNull();
  });

  it('creates or links an issue for a task that has none', async () => {
    const api = client();
    const changed = vi.fn();
    wrap(<TaskJira tenant={tenant(['operator'])} client={api} taskId="task1" link={undefined} canLink canEdit onChanged={changed} />);
    fireEvent.click(screen.getByRole('button', { name: 'Create Jira issue' }));
    await waitFor(() => expect(api.createJiraIssue).toHaveBeenCalledWith('t1', 'task1'));
    expect(changed).toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Link existing issue' }));
    fireEvent.change(screen.getByLabelText('Issue key'), { target: { value: 'ops-7' } });
    fireEvent.click(screen.getByRole('button', { name: 'Link' }));
    await waitFor(() => expect(api.linkJiraIssue).toHaveBeenCalledWith('t1', 'task1', 'OPS-7'));
  });

  it('unlinks only with a reason and shows a refusal', async () => {
    const api = client({ unlinkJiraIssue: vi.fn(() => Promise.reject(new ApiError(409, 'The link already ended.'))) });
    wrap(<TaskJira tenant={tenant(['operator'])} client={api} taskId="task1" link={link({ jiraDoneTaskOpen: false })} canLink canEdit onChanged={vi.fn()} />);
    fireEvent.click(screen.getByRole('button', { name: 'Unlink Jira issue' }));
    const submit = screen.getByRole('button', { name: 'Unlink' }) as HTMLButtonElement;
    expect(submit.disabled).toBe(true);
    fireEvent.change(screen.getByLabelText('Why the link ends'), { target: { value: 'Wrong issue.' } });
    fireEvent.click(submit);
    await waitFor(() => expect(api.unlinkJiraIssue).toHaveBeenCalledWith('t1', 'l1', 'Wrong issue.'));
    expect((await screen.findByRole('alert')).textContent).toBe('The link already ended.');
  });

  it('offers nothing when Jira is not connected or paused', () => {
    const { container } = wrap(
      <TaskJira tenant={tenant(['operator'])} client={client()} taskId="task1" link={undefined} canLink={false} canEdit onChanged={vi.fn()} />,
    );
    expect(container.textContent).toBe('');
  });
});
