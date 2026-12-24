// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { AddForm } from '../components/AddForm';
import { MetricStrip } from '../components/Metric';
import { useEffect, useState, type FormEvent } from 'react';
import type * as campaignsApi from '../api/campaigns';
import {
  channels,
  type CampaignDetail as Detail,
  type CampaignExceptionRecord,
  type Communication,
  type CommunicationChannel,
  type StatusEvent,
} from '../api/campaigns';
import type { Membership } from '../api/identity';
import { stateTag } from '../components/Exposure';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { hasAnyRole } from '../session/SessionProvider';
import { campaignStatusTag } from './Campaigns';

export type ClosureClient = Pick<
  typeof campaignsApi,
  'closeCampaign' | 'reopenCampaign' | 'statusHistory' | 'grantException' | 'revokeException' | 'listCommunications' | 'recordCommunication'
>;

/** Closing a campaign and accepting a risk are security decisions (FR-063). */
export const canDecide = (tenant: Membership) => hasAnyRole(tenant, 'administrator', 'security-manager');

const closedStatuses = ['verified_closed', 'closed_with_exceptions'];

/**
 * Closure of a campaign (FR-063/064): what it could close as right now and what blocks it, the close and reopen
 * actions with a reason, and the history of every close and reopen with the units as they were then.
 */
export function ClosurePanel({
  tenant,
  client,
  detail,
  busy,
  run,
}: {
  tenant: Membership;
  client: ClosureClient;
  detail: Detail;
  busy: boolean;
  run: (work: Promise<Detail>) => Promise<boolean>;
}) {
  const { t, formatDateTime } = useI18n();
  const c = detail.campaign;
  const closure = detail.closure;
  const closed = closedStatuses.includes(c.status);
  const inScope = closure.verified + closure.excepted + closure.blocking.length;
  const [reason, setReason] = useState('');
  const [history, setHistory] = useState<StatusEvent[] | null>(null);
  const names = new Map(detail.installations.map((r) => [r.exposure.installationId, r.exposure.installationExternalId]));

  useEffect(() => {
    const controller = new AbortController();
    client.statusHistory(tenant.tenantId, c.id, controller.signal).then(
      (h) => setHistory(h.items),
      () => !controller.signal.aborted && setHistory([]),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, c.id, c.status]);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    const work = closed ? client.reopenCampaign(tenant.tenantId, c.id, reason.trim()) : client.closeCampaign(tenant.tenantId, c.id, reason.trim());
    void run(work).then((ok) => ok && setReason(''));
  };

  const mayAct = closed ? hasAnyRole(tenant, 'administrator', 'security-manager', 'operator') : canDecide(tenant);

  return (
    <section className="panel" aria-labelledby="campaign-closure">
      <h2 id="campaign-closure">{t('closure.title')}</h2>
      {closure.reviewRequired && (
        <p className="notice" role="alert">
          {t('closure.reviewRequired')}
        </p>
      )}

      {!closed && (
        <>
          <p className="closure-verdict">
            {closure.result ? (
              <span className={closure.result === 'verified_closed' ? 'status status-ok' : 'status status-review'}>
                {t(`closure.ready.${closure.result}` as MessageKey)}
              </span>
            ) : (
              <span className="status status-unknown">{t('closure.notReady')}</span>
            )}
          </p>
          <MetricStrip
            label={t('closure.title')}
            items={[
              { key: 'verified', label: t('closure.metric.verified'), value: closure.verified, of: inScope },
              { key: 'excepted', label: t('closure.metric.excepted'), value: closure.excepted, of: inScope, attention: 'review' },
              { key: 'blocking', label: t('closure.metric.blocking'), value: closure.blocking.length, of: inScope, attention: 'affected' },
            ]}
          />
          {closure.newInstallationIds.length > 0 && (
            <p className="hint">{t('closure.newWaiting').replace('{count}', String(closure.newInstallationIds.length))}</p>
          )}
          {closure.blocking.length > 0 && (
            <ul className="catalog">
              {closure.blocking.map((u) => (
                <li key={u.installationId} className="catalog__item">
                  <span>
                    <Link href={`/installations/${u.installationId}`} className="mono">
                      {u.installationExternalId}
                    </Link>{' '}
                    <span className={stateTag(u.state)}>{t(`exposure.state.${u.state}` as MessageKey)}</span>
                  </span>
                  <span className="observation__sub">{t(`exposure.reason.${u.reason}` as MessageKey)}</span>
                </li>
              ))}
            </ul>
          )}
        </>
      )}

      {mayAct && (closed || closure.result) && (
        <form className="form-inline closure-form" onSubmit={submit}>
          <label className="field">
            <span>{t(closed ? 'closure.reopenReason' : 'closure.closeReason')}</span>
            <input value={reason} maxLength={2000} required onChange={(e) => setReason(e.target.value)} />
          </label>
          <button type="submit" className={closed ? 'button-secondary' : 'button-primary'} disabled={busy || reason.trim() === ''}>
            {t(closed ? 'closure.reopen' : (`closure.close.${closure.result}` as MessageKey))}
          </button>
        </form>
      )}
      <p className="hint">{t('closure.lead')}</p>

      {history && history.length > 0 && (
        <div className="subsection">
          <h3>{t('closure.history')}</h3>
          <ul className="catalog">
            {history.map((e) => (
              <li key={e.id} className="catalog__item">
                <span className="catalog__head">
                  <span className={`${campaignStatusTag(e.status)} tag--flush`}>{t(`campaign.status.${e.status}` as MessageKey)}</span>
                  <time dateTime={e.occurredAt}>{formatDateTime(new Date(e.occurredAt))}</time>
                  <span className="hint">{e.actorId ? t('closure.byPerson') : t('closure.bySystem')}</span>
                </span>
                <span>{e.reason}</span>
                {e.causes.length > 0 && (
                  <span className="observation__sub">{e.causes.map((cause) => t(`closure.cause.${cause}` as MessageKey)).join(' ')}</span>
                )}
                <span className="observation__sub">
                  {e.units
                    .map((u) => `${names.get(u.installationId) ?? u.installationExternalId}: ${t(`exposure.state.${u.state}` as MessageKey).toLowerCase()}`)
                    .join(' · ')}
                </span>
              </li>
            ))}
          </ul>
        </div>
      )}
    </section>
  );
}

/** Exceptions (FR-063): accepted risk per installation with a reason and an end, never a change of its state. */
export function ExceptionsPanel({
  tenant,
  client,
  detail,
  busy,
  run,
}: {
  tenant: Membership;
  client: ClosureClient;
  detail: Detail;
  busy: boolean;
  run: (work: Promise<CampaignExceptionRecord>) => Promise<boolean>;
}) {
  const { t, formatDate, formatDateTime } = useI18n();
  const names = new Map(detail.installations.map((r) => [r.exposure.installationId, r.exposure.installationExternalId]));
  const [installationId, setInstallationId] = useState('');
  const [reason, setReason] = useState('');
  const [until, setUntil] = useState('');
  const [revoking, setRevoking] = useState<string | null>(null);
  const [revokeReason, setRevokeReason] = useState('');
  const decide = canDecide(tenant);

  const grant = (e: FormEvent) => {
    e.preventDefault();
    void run(
      client.grantException(tenant.tenantId, detail.campaign.id, {
        installationId,
        reason: reason.trim(),
        expiresAt: new Date(`${until}T23:59:59`).toISOString(),
      }),
    ).then((ok) => {
      if (ok) {
        setInstallationId('');
        setReason('');
        setUntil('');
      }
    });
  };

  return (
    <section className="panel" aria-labelledby="campaign-exceptions">
      <h2 id="campaign-exceptions">{t('exceptions.title')}</h2>
      <p className="hint">{t('exceptions.lead')}</p>
      {detail.exceptions.length === 0 ? (
        <p className="hint">{t('exceptions.none')}</p>
      ) : (
        <ul className="catalog">
          {detail.exceptions.map((x) => (
            <li key={x.id} className={x.inForce ? 'catalog__item' : 'catalog__item catalog__item--off'}>
              <span className="catalog__head">
                <span className="mono">{names.get(x.installationId) ?? x.installationId}</span>
                <span className={x.inForce ? 'tag tag--review' : 'tag'}>
                  {x.inForce ? t('exceptions.inForce') : x.revokedAt ? t('exceptions.revoked') : t('exceptions.expired')}
                </span>
                <span className="hint">{t('exceptions.until').replace('{date}', formatDate(new Date(x.expiresAt)))}</span>
              </span>
              <span>{x.reason}</span>
              {x.revokedAt && (
                <span className="observation__sub">
                  {t('exceptions.revokedAt').replace('{time}', formatDateTime(new Date(x.revokedAt)))} {x.revocationReason}
                </span>
              )}
              {decide && x.inForce && revoking !== x.id && (
                <button type="button" className="button-quiet" disabled={busy} onClick={() => setRevoking(x.id)}>
                  {t('exceptions.revoke')}
                </button>
              )}
              {revoking === x.id && (
                <form
                  className="form-inline"
                  onSubmit={(e) => {
                    e.preventDefault();
                    void run(client.revokeException(tenant.tenantId, x.id, revokeReason.trim())).then((ok) => {
                      if (ok) {
                        setRevoking(null);
                        setRevokeReason('');
                      }
                    });
                  }}
                >
                  <label className="field">
                    <span>{t('exceptions.revokeReason')}</span>
                    <input value={revokeReason} required maxLength={2000} onChange={(e) => setRevokeReason(e.target.value)} />
                  </label>
                  <button type="submit" className="button-secondary" disabled={busy || revokeReason.trim() === ''}>
                    {t('exceptions.revoke')}
                  </button>
                  <button type="button" className="button-quiet" onClick={() => setRevoking(null)}>
                    {t('campaign.cancel')}
                  </button>
                </form>
              )}
            </li>
          ))}
        </ul>
      )}
      {decide && detail.installations.length > 0 && (
        <AddForm label={t('exceptions.grant')}>
          <form className="form-inline exceptions-form" onSubmit={grant}>
            <label className="field field--select">
              <span>{t('exceptions.installation')}</span>
              <select value={installationId} required onChange={(e) => setInstallationId(e.target.value)}>
                <option value="">{t('exceptions.choose')}</option>
                {detail.installations.map((r) => (
                  <option key={r.exposure.installationId} value={r.exposure.installationId}>
                    {r.exposure.installationExternalId}
                  </option>
                ))}
              </select>
            </label>
            <label className="field">
              <span>{t('exceptions.reason')}</span>
              <input value={reason} required minLength={10} maxLength={2000} onChange={(e) => setReason(e.target.value)} />
            </label>
            <label className="field field--narrow">
              <span>{t('exceptions.expires')}</span>
              <input type="date" value={until} required onChange={(e) => setUntil(e.target.value)} />
            </label>
            <button type="submit" className="button-secondary" disabled={busy || !installationId || reason.trim().length < 10 || !until}>
              {t('exceptions.grant')}
            </button>
          </form>
        </AddForm>
      )}
    </section>
  );
}

/** Communication log (FR-062): who was told what and when; nothing is sent from here and nothing is confirmed by it. */
export function CommunicationsPanel({ tenant, client, detail, canEdit }: { tenant: Membership; client: ClosureClient; detail: Detail; canEdit: boolean }) {
  const { t, formatDateTime } = useI18n();
  const names = new Map(detail.installations.map((r) => [r.exposure.installationId, r.exposure.installationExternalId]));
  const [items, setItems] = useState<Communication[] | null>(null);
  const [version, setVersion] = useState(0);
  const [installationId, setInstallationId] = useState('');
  const [channel, setChannel] = useState<CommunicationChannel>('email');
  const [recipient, setRecipient] = useState('');
  const [when, setWhen] = useState('');
  const [outcome, setOutcome] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    client.listCommunications(tenant.tenantId, detail.campaign.id, controller.signal).then(
      (page) => setItems(page.items),
      () => !controller.signal.aborted && setItems([]),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, detail.campaign.id, version]);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    client
      .recordCommunication(tenant.tenantId, detail.campaign.id, {
        installationId,
        channel,
        recipientRef: recipient.trim() || undefined,
        occurredAt: new Date(when).toISOString(),
        outcome: outcome.trim(),
      })
      .then(
        () => {
          setBusy(false);
          setError(false);
          setOutcome('');
          setRecipient('');
          setVersion((v) => v + 1);
        },
        () => {
          setBusy(false);
          setError(true);
        },
      );
  };

  return (
    <section className="panel" aria-labelledby="campaign-communications">
      <h2 id="campaign-communications">{t('communications.title')}</h2>
      <p className="hint">{t('communications.lead')}</p>
      {items !== null && items.length === 0 && <p className="hint">{t('communications.none')}</p>}
      {items && items.length > 0 && (
        <ul className="catalog">
          {items.map((m) => (
            <li key={m.id} className="catalog__item">
              <span className="catalog__head">
                <span className="mono">{names.get(m.installationId) ?? m.installationId}</span>
                <span className="tag tag--flush">{t(`communications.channel.${m.channel}` as MessageKey)}</span>
                <time dateTime={m.occurredAt}>{formatDateTime(new Date(m.occurredAt))}</time>
                {m.recipientRef && <span className="hint mono">{m.recipientRef}</span>}
              </span>
              <span>{m.outcome}</span>
            </li>
          ))}
        </ul>
      )}
      {error && (
        <p className="notice" role="alert">
          {t('communications.failed')}
        </p>
      )}
      {canEdit && detail.installations.length > 0 && (
        <AddForm label={t('communications.add')}>
          <form className="form-inline communications-form" onSubmit={submit}>
            <label className="field field--select">
              <span>{t('exceptions.installation')}</span>
              <select value={installationId} required onChange={(e) => setInstallationId(e.target.value)}>
                <option value="">{t('exceptions.choose')}</option>
                {detail.installations.map((r) => (
                  <option key={r.exposure.installationId} value={r.exposure.installationId}>
                    {r.exposure.installationExternalId}
                  </option>
                ))}
              </select>
            </label>
            <label className="field field--select">
              <span>{t('communications.channel')}</span>
              <select value={channel} onChange={(e) => setChannel(e.target.value as CommunicationChannel)}>
                {channels.map((ch) => (
                  <option key={ch} value={ch}>
                    {t(`communications.channel.${ch}` as MessageKey)}
                  </option>
                ))}
              </select>
            </label>
            <label className="field field--narrow">
              <span>{t('communications.when')}</span>
              <input type="datetime-local" value={when} required onChange={(e) => setWhen(e.target.value)} />
            </label>
            <label className="field field--narrow">
              <span>{t('communications.recipient')}</span>
              <input value={recipient} maxLength={200} placeholder={t('communications.recipientHint')} onChange={(e) => setRecipient(e.target.value)} />
            </label>
            <label className="field form-inline__full">
              <span>{t('communications.outcome')}</span>
              <input value={outcome} required maxLength={2000} onChange={(e) => setOutcome(e.target.value)} />
            </label>
            <button type="submit" className="button-secondary" disabled={busy || !installationId || !when || outcome.trim() === ''}>
              {t('communications.record')}
            </button>
          </form>
        </AddForm>
      )}
    </section>
  );
}
