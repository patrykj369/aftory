// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as jiraApi from '../api/jira';
import type { JiraConnection, JiraDeployment, JiraLink, JiraStatus, JiraStatusCategory } from '../api/jira';
import { AddForm } from '../components/AddForm';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { hasAnyRole } from '../session/SessionProvider';

export type JiraClient = typeof jiraApi;

type Load<T> = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: T };

const knownCodes = [
  'timeout',
  'unreachable',
  'redirected',
  'unauthorized',
  'forbidden',
  'not_found',
  'rate_limited',
  'rejected',
  'server_error',
  'unexpected_response',
  'too_large',
  'token_unreadable',
];

const categoryClass: Record<JiraStatusCategory, string> = {
  to_do: 'status status-unknown',
  in_progress: 'status status-review',
  done: 'status status-ok',
  unknown: 'status status-unknown',
};

export const canWorkOnJira = (tenant: Membership) => hasAnyRole(tenant, 'administrator', 'security-manager', 'operator');

function useCause() {
  const { t } = useI18n();
  return (code: string | null | undefined) => (code && knownCodes.includes(code) ? t(`jira.error.${code}` as MessageKey) : (code ?? ''));
}

function failure(err: unknown, fallback: string, cause: (code: string | undefined) => string) {
  if (err instanceof ApiError) {
    if (err.code) return [cause(err.code), err.detail && err.status === 502 ? err.detail : null].filter(Boolean).join(' ');
    const field = Object.values(err.errors ?? {})[0]?.[0];
    if (field) return field;
    if (err.status === 409 && err.detail) return err.detail;
  }
  return fallback;
}

/**
 * Jira (FR-066): one allow-listed Jira per organisation. Issues are made or linked from campaign tasks; statuses are
 * read back for display only. A closed ticket never closes a task, a campaign or a finding.
 */
export function JiraPanel({ tenant, client = jiraApi }: { tenant: Membership; client?: JiraClient }) {
  const { t, formatDateTime } = useI18n();
  const cause = useCause();
  const isAdmin = hasAnyRole(tenant, 'administrator');
  const [status, setStatus] = useState<Load<JiraStatus>>({ kind: 'loading' });
  const [version, setVersion] = useState(0);
  const [editing, setEditing] = useState(false);
  const [message, setMessage] = useState<{ error: boolean; text: string } | null>(null);
  const reload = useCallback(() => setVersion((v) => v + 1), []);

  useEffect(() => {
    const controller = new AbortController();
    client.getJira(tenant.tenantId, controller.signal).then(
      (value) => setStatus({ kind: 'ready', value }),
      () => !controller.signal.aborted && setStatus({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, version]);

  const connection = status.kind === 'ready' ? status.value.connection : null;
  const act = async (work: () => Promise<unknown>, done: MessageKey) => {
    setMessage(null);
    try {
      await work();
      setMessage({ error: false, text: t(done) });
    } catch (err) {
      setMessage({ error: true, text: failure(err, t('products.actionFailed'), cause) });
    }
    reload();
  };

  const connectForm = (allowed: string[]) => (
    <ConnectForm
      tenant={tenant}
      client={client}
      allowed={allowed}
      current={connection}
      onDone={() => {
        setEditing(false);
        setMessage(null);
        reload();
      }}
      onCancel={connection ? () => setEditing(false) : undefined}
    />
  );

  return (
    <section className="panel" aria-labelledby="jira-title" aria-busy={status.kind === 'loading'}>
      <div>
        <h2 id="jira-title">{t('jira.title')}</h2>
        <p className="hint">{t('jira.lead')}</p>
      </div>
      {status.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {message && (
        <p className={message.error ? 'notice' : 'hint'} role={message.error ? 'alert' : 'status'}>
          {message.text}
        </p>
      )}
      {status.kind === 'ready' && !connection && !isAdmin && <p className="hint">{t('jira.notConnected')}</p>}
      {connection && <Facts connection={connection} />}
      {connection && !editing && (
        <div className="actions-row">
          {connection.enabled && (
            <button type="button" className="button-secondary" onClick={() => void act(() => client.syncJira(tenant.tenantId), 'jira.queued')}>
              {t('jira.syncNow')}
            </button>
          )}
          {isAdmin && (
            <button
              type="button"
              className="button-quiet"
              onClick={() =>
                void act(() => client.updateJira(tenant.tenantId, { enabled: !connection.enabled }), connection.enabled ? 'jira.paused' : 'jira.resumed')
              }
            >
              {t(connection.enabled ? 'jira.disable' : 'jira.enable')}
            </button>
          )}
          {isAdmin && (
            <button type="button" className="button-quiet" onClick={() => setEditing(true)}>
              {t('jira.replace')}
            </button>
          )}
        </div>
      )}
      {status.kind === 'ready' &&
        isAdmin &&
        !connection &&
        (status.value.allowedBaseUrls.length > 0 ? (
          <AddForm label={t('connect.open').replace('{name}', 'Jira')}>{connectForm(status.value.allowedBaseUrls)}</AddForm>
        ) : (
          connectForm([])
        ))}
      {status.kind === 'ready' && isAdmin && connection && editing && connectForm(status.value.allowedBaseUrls)}
      {connection && !connection.enabled && <p className="hint">{t('jira.pausedHint')}</p>}
      {connection?.lastError && (
        <p className="notice" role="alert">
          {t('jira.lastFailed').replace('{cause}', cause(connection.lastError))}
          {connection.retryAt && ` ${t('jira.retryAt').replace('{time}', formatDateTime(new Date(connection.retryAt)))}`}
        </p>
      )}
    </section>
  );
}

function Facts({ connection }: { connection: JiraConnection }) {
  const { t, formatDateTime } = useI18n();
  return (
    <dl className="facts">
      <div>
        <dt>{t('jira.site')}</dt>
        <dd className="mono">{connection.baseUrl}</dd>
        <dd className="hint">
          {t(`jira.deployment.${connection.deployment}` as MessageKey)}
          {connection.serverVersion && ` · ${connection.serverVersion}`}
        </dd>
      </div>
      <div>
        <dt>{t('jira.project')}</dt>
        <dd className="mono">{connection.projectKey}</dd>
        <dd className="hint">{connection.issueType}</dd>
      </div>
      <div>
        <dt>{t('jira.account')}</dt>
        <dd>{connection.accountName ?? connection.accountEmail ?? '—'}</dd>
        <dd className="hint mono">{t('jira.tokenHint').replace('{hint}', connection.tokenHint)}</dd>
      </div>
      <div>
        <dt>{t('jira.state')}</dt>
        <dd>
          <span className={connection.enabled ? 'status status-ok' : 'status status-unknown'}>{t(connection.enabled ? 'jira.enabled' : 'jira.disabled')}</span>
          <span className="hint block">{t('jira.every').replace('{n}', String(connection.syncIntervalMinutes))}</span>
          {connection.lastSyncAt && <span className="hint block">{t('jira.lastSync').replace('{time}', formatDateTime(new Date(connection.lastSyncAt)))}</span>}
        </dd>
      </div>
    </dl>
  );
}

function ConnectForm({
  tenant,
  client,
  allowed,
  current,
  onDone,
  onCancel,
}: {
  tenant: Membership;
  client: JiraClient;
  allowed: string[];
  current: JiraConnection | null;
  onDone: () => void;
  onCancel?: () => void;
}) {
  const { t } = useI18n();
  const cause = useCause();
  const [baseUrl, setBaseUrl] = useState(current && allowed.includes(current.baseUrl) ? current.baseUrl : (allowed[0] ?? ''));
  const [deployment, setDeployment] = useState<JiraDeployment>(current?.deployment ?? 'cloud');
  const [email, setEmail] = useState(current?.accountEmail ?? '');
  const [token, setToken] = useState('');
  const [projectKey, setProjectKey] = useState(current?.projectKey ?? '');
  const [issueType, setIssueType] = useState(current?.issueType ?? 'Task');
  const [interval, setInterval] = useState(String(current?.syncIntervalMinutes ?? 30));
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  if (allowed.length === 0) return <p className="notice">{t('jira.noAllowed')}</p>;

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await client.connectJira(tenant.tenantId, {
        baseUrl,
        deployment,
        accountEmail: deployment === 'cloud' ? email.trim() : undefined,
        token: token.trim(),
        projectKey: projectKey.trim().toUpperCase(),
        issueType: issueType.trim() || undefined,
        syncIntervalMinutes: Number(interval),
      });
      setToken('');
      onDone();
    } catch (err) {
      setError(failure(err, t('products.actionFailed'), cause));
    } finally {
      setBusy(false);
    }
  };

  return (
    <form className="form" onSubmit={(e) => void submit(e)} aria-label={t('jira.connect')}>
      <div className="form-row form-row--three">
        <label className="field">
          <span>{t('jira.site')}</span>
          <select value={baseUrl} onChange={(e) => setBaseUrl(e.target.value)}>
            {allowed.map((u) => (
              <option key={u} value={u}>
                {u}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('jira.deployment')}</span>
          <select value={deployment} onChange={(e) => setDeployment(e.target.value as JiraDeployment)}>
            <option value="cloud">{t('jira.deployment.cloud')}</option>
            <option value="data_center">{t('jira.deployment.data_center')}</option>
          </select>
        </label>
        {deployment === 'cloud' && (
          <label className="field">
            <span>{t('jira.email')}</span>
            <input type="email" autoComplete="off" value={email} onChange={(e) => setEmail(e.target.value)} required maxLength={320} />
          </label>
        )}
      </div>
      <div className="form-row form-row--three">
        <label className="field">
          <span>{t(deployment === 'cloud' ? 'jira.tokenCloud' : 'jira.tokenDc')}</span>
          <input type="password" autoComplete="off" value={token} onChange={(e) => setToken(e.target.value)} minLength={8} maxLength={500} required />
        </label>
        <label className="field">
          <span>{t('jira.projectKey')}</span>
          <input value={projectKey} onChange={(e) => setProjectKey(e.target.value)} maxLength={20} required className="mono" />
        </label>
        <label className="field">
          <span>{t('jira.issueType')}</span>
          <input value={issueType} onChange={(e) => setIssueType(e.target.value)} maxLength={100} />
        </label>
      </div>
      <label className="field field--narrow">
        <span>{t('jira.interval')}</span>
        <input type="number" min={15} max={1440} value={interval} onChange={(e) => setInterval(e.target.value)} />
      </label>
      <p className="hint">{t('jira.tokenLead')}</p>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <div className="actions-row">
        <button type="submit" className="button-primary" disabled={busy || token.trim().length < 8 || !projectKey.trim()}>
          {t('jira.connect')}
        </button>
        {onCancel && (
          <button type="button" className="button-quiet" onClick={onCancel}>
            {t('jira.cancel')}
          </button>
        )}
      </div>
    </form>
  );
}

export interface CampaignJira {
  links: Map<string, JiraLink>;
  /** Whether new issues can be made or linked: a connection exists and is not paused. Readers never see this. */
  canLink: boolean;
  reload: () => void;
}

/** Loads the live Jira links of one campaign. A failure leaves the tasks without Jira, nothing else. */
export function useCampaignJira(tenant: Membership, campaignId: string, client: JiraClient): CampaignJira {
  const [links, setLinks] = useState<Map<string, JiraLink>>(new Map());
  const [canLink, setCanLink] = useState(false);
  const [version, setVersion] = useState(0);
  const writer = canWorkOnJira(tenant);

  useEffect(() => {
    const controller = new AbortController();
    client.listJiraLinks(tenant.tenantId, campaignId, controller.signal).then(
      (items) => setLinks(new Map(items.filter((l) => !l.unlinkedAt).map((l) => [l.taskId, l]))),
      () => undefined,
    );
    if (writer) {
      client.getJira(tenant.tenantId, controller.signal).then(
        (s) => setCanLink(!!s.connection?.enabled),
        () => undefined,
      );
    }
    return () => controller.abort();
  }, [client, tenant.tenantId, campaignId, writer, version]);

  return { links, canLink, reload: useCallback(() => setVersion((v) => v + 1), []) };
}

/** The Jira line of one campaign task: the issue and its status as Jira reports it, and for writers the actions. */
export function TaskJira({
  tenant,
  client,
  taskId,
  link,
  canLink,
  canEdit,
  onChanged,
}: {
  tenant: Membership;
  client: JiraClient;
  taskId: string;
  link: JiraLink | undefined;
  canLink: boolean;
  canEdit: boolean;
  onChanged: () => void;
}) {
  const { t, formatDateTime } = useI18n();
  const cause = useCause();
  const [mode, setMode] = useState<'idle' | 'link' | 'unlink'>('idle');
  const [value, setValue] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const run = async (work: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    try {
      await work();
      setMode('idle');
      setValue('');
      onChanged();
    } catch (err) {
      setError(failure(err, t('products.actionFailed'), cause));
    } finally {
      setBusy(false);
    }
  };

  const submit = (e: FormEvent) => {
    e.preventDefault();
    const text = value.trim();
    if (mode === 'link') void run(() => client.linkJiraIssue(tenant.tenantId, taskId, text.toUpperCase()));
    if (mode === 'unlink' && link) void run(() => client.unlinkJiraIssue(tenant.tenantId, link.id, text));
  };

  if (!link && !(canEdit && canLink)) return null;

  return (
    <div className="campaign-task__jira">
      {link ? (
        <p>
          <span className="hint">{t('jira.issue')} </span>
          <a href={link.browseUrl} target="_blank" rel="noopener noreferrer" className="mono">
            {link.issueKey}
          </a>{' '}
          <span className={categoryClass[link.statusCategory]}>
            {link.statusName ?? t('jira.category.unknown')}
            {link.statusName && ` · ${t(`jira.category.${link.statusCategory}` as MessageKey)}`}
          </span>
          {link.resolution && <span className="hint"> · {link.resolution}</span>}
          {link.lastSyncAt && <span className="hint block">{t('jira.readAt').replace('{time}', formatDateTime(new Date(link.lastSyncAt)))}</span>}
          {link.lastError && <span className="block">{cause(link.lastError)}</span>}
        </p>
      ) : null}
      {link?.jiraDoneTaskOpen && <p className="hint">{t('jira.doneTaskOpen')}</p>}
      {canEdit && mode === 'idle' && (
        <div className="actions-row">
          {!link && canLink && (
            <>
              <button type="button" className="button-quiet" disabled={busy} onClick={() => void run(() => client.createJiraIssue(tenant.tenantId, taskId))}>
                {t('jira.create')}
              </button>
              <button type="button" className="button-quiet" disabled={busy} onClick={() => setMode('link')}>
                {t('jira.linkExisting')}
              </button>
            </>
          )}
          {link && (
            <button type="button" className="button-quiet" disabled={busy} onClick={() => setMode('unlink')}>
              {t('jira.unlink')}
            </button>
          )}
        </div>
      )}
      {mode !== 'idle' && (
        <form className="form-inline" onSubmit={submit}>
          <label className="field">
            <span>{t(mode === 'link' ? 'jira.issueKey' : 'jira.unlinkReason')}</span>
            <input
              value={value}
              onChange={(e) => setValue(e.target.value)}
              maxLength={mode === 'link' ? 31 : 500}
              required
              className={mode === 'link' ? 'mono' : undefined}
            />
          </label>
          <button type="submit" className="button-primary" disabled={busy || !value.trim()}>
            {t(mode === 'link' ? 'jira.linkSubmit' : 'jira.unlinkSubmit')}
          </button>
          <button
            type="button"
            className="button-quiet"
            onClick={() => {
              setMode('idle');
              setValue('');
            }}
          >
            {t('jira.cancel')}
          </button>
        </form>
      )}
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
    </div>
  );
}
