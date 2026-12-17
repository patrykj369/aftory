// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Outgoing webhooks (PSCP-086, docs/55): the administrator chooses where alerts, expiring results and new reports are
// announced. Everything about what to announce and when is decided on the server; this page only edits endpoints and
// shows what was delivered.
import { useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as webhooksApi from '../api/webhooks';
import {
  webhookFormats,
  webhookTopics,
  type Webhook,
  type WebhookDelivery,
  type WebhookFormat,
  type WebhookLanguage,
  type WebhookList,
  type WebhookTopic,
} from '../api/webhooks';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';

export type WebhooksClient = Pick<
  typeof webhooksApi,
  | 'listWebhooks'
  | 'createWebhook'
  | 'updateWebhook'
  | 'removeWebhook'
  | 'rotateWebhookSecret'
  | 'testWebhook'
  | 'listWebhookDeliveries'
  | 'retryWebhookDelivery'
>;

type Load = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: WebhookList };

const deliveryTag = (d: WebhookDelivery) =>
  d.status === 'failed' ? 'tag tag--affected' : d.status === 'retrying' ? 'tag tag--review' : d.status === 'delivered' ? 'tag tag--verified' : 'tag tag--info';

const problemText = (err: unknown, fallback: string) =>
  err instanceof ApiError && err.errors ? Object.values(err.errors).flat().join(' ') : err instanceof ApiError && err.detail ? err.detail : fallback;

/** Administrator page: webhooks of the organisation (PSCP-086). */
export function Notifications({ tenant, client = webhooksApi }: { tenant: Membership; client?: WebhooksClient }) {
  const { t } = useI18n();
  const [load, setLoad] = useState<Load>({ kind: 'loading' });
  const [version, setVersion] = useState(0);
  const [secret, setSecret] = useState<{ name: string; value: string } | null>(null);
  const [copied, setCopied] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    client.listWebhooks(tenant.tenantId, controller.signal).then(
      (value) => setLoad({ kind: 'ready', value }),
      () => !controller.signal.aborted && setLoad({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, version]);

  const refresh = () => setVersion((v) => v + 1);
  const showSecret = (name: string, value: string) => {
    setCopied(false);
    setSecret({ name, value });
    refresh();
  };

  return (
    <>
      <header className="page-header">
        <h1>{t('hooks.title')}</h1>
        <p className="lead">{t('hooks.lead')}</p>
      </header>

      {load.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
      {load.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('hooks.failed')}
        </p>
      )}

      {load.kind === 'ready' && (
        <>
          <section className="panel" aria-labelledby="hooks-installation">
            <h2 id="hooks-installation">{t('hooks.installation')}</h2>
            {load.value.allowedHosts.length === 0 ? (
              <p className="notice" role="status">
                {t('hooks.noHosts')}
              </p>
            ) : (
              <p className="hint">
                {t('hooks.allowedHosts')}{' '}
                {load.value.allowedHosts.map((h, i) => (
                  <span key={h}>
                    {i > 0 && ', '}
                    <span className="mono">{h}</span>
                  </span>
                ))}
              </p>
            )}
            {!load.value.linksConfigured && <p className="hint">{t('hooks.noLinks')}</p>}
            <p className="hint">{t('hooks.signature')}</p>
          </section>

          {secret && (
            <div className="issued" role="status">
              <p>{t('hooks.secretOnce').replace('{name}', secret.name)}</p>
              <div className="issued__row">
                <input className="mono" readOnly value={secret.value} aria-label={t('hooks.secret')} onFocus={(e) => e.target.select()} />
                <button
                  type="button"
                  className="button-secondary"
                  onClick={() =>
                    navigator.clipboard?.writeText(secret.value).then(
                      () => setCopied(true),
                      () => setCopied(false),
                    )
                  }
                >
                  {copied ? t('invite.copied') : t('invite.copy')}
                </button>
              </div>
            </div>
          )}

          <section className="panel" aria-labelledby="hooks-list">
            <h2 id="hooks-list">{t('hooks.list')}</h2>
            {load.value.items.length === 0 && <p className="hint">{t('hooks.none')}</p>}
            {load.value.items.map((w) => (
              <WebhookRow key={w.id} tenant={tenant} client={client} webhook={w} onChanged={refresh} onSecret={showSecret} />
            ))}
          </section>

          {load.value.items.length < load.value.maxEndpoints && load.value.allowedHosts.length > 0 && (
            <AddWebhook tenant={tenant} client={client} allowHttp={load.value.allowHttp} onCreated={(name, value) => showSecret(name, value)} />
          )}
        </>
      )}
    </>
  );
}

function WebhookRow({
  tenant,
  client,
  webhook,
  onChanged,
  onSecret,
}: {
  tenant: Membership;
  client: WebhooksClient;
  webhook: Webhook;
  onChanged: () => void;
  onSecret: (name: string, value: string) => void;
}) {
  const { t, formatDateTime } = useI18n();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);
  const [deliveries, setDeliveries] = useState<WebhookDelivery[] | null>(null);
  const [confirmRemove, setConfirmRemove] = useState(false);

  const run = (work: () => Promise<unknown>, done?: string) => {
    setBusy(true);
    setError(null);
    setMessage(null);
    work().then(
      () => {
        setBusy(false);
        if (done) setMessage(done);
        onChanged();
      },
      (err: unknown) => {
        setBusy(false);
        setError(problemText(err, t('hooks.actionFailed')));
      },
    );
  };

  const showDeliveries = () => client.listWebhookDeliveries(tenant.tenantId, webhook.id).then(setDeliveries, () => setError(t('hooks.actionFailed')));

  const last = webhook.lastDelivery;
  return (
    <article className="hook" aria-labelledby={`hook-${webhook.id}`}>
      <div className="hook__head">
        <h3 id={`hook-${webhook.id}`}>{webhook.name}</h3>
        <span className={webhook.enabled ? 'tag' : 'tag tag--review'}>{t(webhook.enabled ? 'hooks.on' : 'hooks.off')}</span>
        {!webhook.hostAllowed && <span className="tag tag--affected">{t('hooks.hostRemoved')}</span>}
      </div>
      <p className="observation__sub">
        <span className="mono">{webhook.urlHint}</span> · {t(`hooks.format.${webhook.format}` as MessageKey)} ·{' '}
        {webhook.topics.length === 0 ? t('hooks.noTopics') : webhook.topics.map((x) => t(`hooks.topic.${x}` as MessageKey)).join(', ')}
      </p>
      <p className="observation__sub">
        {last ? (
          <>
            <span className={deliveryTag(last)}>{t(`hooks.status.${last.status}` as MessageKey)}</span>{' '}
            {t('hooks.lastDelivery')
              .replace('{event}', last.eventType)
              .replace('{time}', formatDateTime(new Date(last.lastAttemptAt ?? last.createdAt)))}
          </>
        ) : (
          t('hooks.nothingSent')
        )}
      </p>
      <div className="actions-row">
        <button
          type="button"
          className="button-secondary"
          disabled={busy || !webhook.hostAllowed}
          onClick={() => run(() => client.testWebhook(tenant.tenantId, webhook.id), t('hooks.testQueued'))}
        >
          {t('hooks.test')}
        </button>
        <button
          type="button"
          className="button-quiet"
          disabled={busy}
          onClick={() =>
            run(() =>
              client.updateWebhook(tenant.tenantId, webhook.id, {
                enabled: !webhook.enabled,
              }),
            )
          }
        >
          {t(webhook.enabled ? 'hooks.switchOff' : 'hooks.switchOn')}
        </button>
        <button
          type="button"
          className="button-quiet"
          disabled={busy}
          onClick={() => {
            setBusy(true);
            client.rotateWebhookSecret(tenant.tenantId, webhook.id).then(
              (r) => {
                setBusy(false);
                onSecret(r.webhook.name, r.secret);
              },
              (err: unknown) => {
                setBusy(false);
                setError(problemText(err, t('hooks.actionFailed')));
              },
            );
          }}
        >
          {t('hooks.rotate')}
        </button>
        <button type="button" className="button-quiet" onClick={() => void showDeliveries()}>
          {t('hooks.deliveries')}
        </button>
        {confirmRemove ? (
          <button type="button" className="button-danger" disabled={busy} onClick={() => run(() => client.removeWebhook(tenant.tenantId, webhook.id))}>
            {t('hooks.removeConfirm')}
          </button>
        ) : (
          <button type="button" className="button-quiet" onClick={() => setConfirmRemove(true)}>
            {t('hooks.remove')}
          </button>
        )}
      </div>
      {message && (
        <p className="hint" role="status">
          {message}
        </p>
      )}
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      {deliveries && (
        <div className="table-wrap">
          {deliveries.length === 0 ? (
            <p className="hint">{t('hooks.nothingSent')}</p>
          ) : (
            <table className="table table--stack">
              <caption className="visually-hidden">{t('hooks.deliveries')}</caption>
              <thead>
                <tr>
                  <th scope="col">{t('hooks.event')}</th>
                  <th scope="col">{t('hooks.state')}</th>
                  <th scope="col">{t('hooks.when')}</th>
                  <th scope="col">{t('hooks.result')}</th>
                </tr>
              </thead>
              <tbody>
                {deliveries.map((d) => (
                  <tr key={d.id}>
                    <td data-label={t('hooks.event')} className="mono">
                      {d.eventType}
                    </td>
                    <td data-label={t('hooks.state')}>
                      <span className={deliveryTag(d)}>{t(`hooks.status.${d.status}` as MessageKey)}</span>
                      <span className="observation__sub">{t('hooks.attempts').replace('{n}', String(d.attempts))}</span>
                    </td>
                    <td data-label={t('hooks.when')}>
                      <time dateTime={d.createdAt}>{formatDateTime(new Date(d.createdAt))}</time>
                    </td>
                    <td data-label={t('hooks.result')}>
                      {d.lastError ?? (d.lastStatusCode ? `HTTP ${d.lastStatusCode}` : '')}
                      {(d.status === 'failed' || d.status === 'skipped') && (
                        <span>
                          {' '}
                          <button
                            type="button"
                            className="button-quiet"
                            disabled={busy}
                            onClick={() =>
                              run(() => client.retryWebhookDelivery(tenant.tenantId, webhook.id, d.id).then(showDeliveries), t('hooks.retryQueued'))
                            }
                          >
                            {t('hooks.retry')}
                          </button>
                        </span>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </div>
      )}
    </article>
  );
}

function AddWebhook({
  tenant,
  client,
  allowHttp,
  onCreated,
}: {
  tenant: Membership;
  client: WebhooksClient;
  allowHttp: boolean;
  onCreated: (name: string, secret: string) => void;
}) {
  const { t, locale } = useI18n();
  const [name, setName] = useState('');
  const [url, setUrl] = useState('');
  const [format, setFormat] = useState<WebhookFormat>('generic');
  const [language, setLanguage] = useState<WebhookLanguage>(locale);
  const [topics, setTopics] = useState<WebhookTopic[]>(['alerts']);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const toggle = (topic: WebhookTopic) => setTopics((ts) => (ts.includes(topic) ? ts.filter((x) => x !== topic) : [...ts, topic]));

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    client
      .createWebhook(tenant.tenantId, {
        name: name.trim(),
        url: url.trim(),
        format,
        language,
        topics,
      })
      .then(
        (r) => {
          setBusy(false);
          setName('');
          setUrl('');
          onCreated(r.webhook.name, r.secret);
        },
        (err: unknown) => {
          setBusy(false);
          setError(problemText(err, t('hooks.actionFailed')));
        },
      );
  };

  return (
    <section className="panel" aria-labelledby="hooks-new">
      <h2 id="hooks-new">{t('hooks.new')}</h2>
      <p className="hint">{t(allowHttp ? 'hooks.newHintHttp' : 'hooks.newHint')}</p>
      <form className="form" onSubmit={submit}>
        <label className="field">
          <span>{t('hooks.name')}</span>
          <input value={name} required maxLength={100} onChange={(e) => setName(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('hooks.url')}</span>
          <input
            value={url}
            required
            type="url"
            maxLength={2000}
            autoComplete="off"
            placeholder="https://hooks.slack.com/services/…"
            onChange={(e) => setUrl(e.target.value)}
          />
        </label>
        <div className="form-row">
          <label className="field">
            <span>{t('hooks.formatLabel')}</span>
            <select value={format} onChange={(e) => setFormat(e.target.value as WebhookFormat)}>
              {webhookFormats.map((f) => (
                <option key={f} value={f}>
                  {t(`hooks.format.${f}` as MessageKey)}
                </option>
              ))}
            </select>
          </label>
          <label className="field">
            <span>{t('hooks.language')}</span>
            <select value={language} onChange={(e) => setLanguage(e.target.value as WebhookLanguage)}>
              <option value="en">English</option>
              <option value="pl">Polski</option>
            </select>
          </label>
        </div>
        <fieldset className="roles">
          <legend>{t('hooks.topics')}</legend>
          {webhookTopics.map((topic) => (
            <label key={topic} className="check">
              <input type="checkbox" checked={topics.includes(topic)} onChange={() => toggle(topic)} />
              {t(`hooks.topic.${topic}` as MessageKey)}
              <span className="observation__sub">{t(`hooks.topicHint.${topic}` as MessageKey)}</span>
            </label>
          ))}
        </fieldset>
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
        <button type="submit" className="button-primary" disabled={busy || name.trim() === '' || url.trim() === ''}>
          {t('hooks.add')}
        </button>
      </form>
    </section>
  );
}
