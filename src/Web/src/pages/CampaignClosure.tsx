// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { AddForm } from '../components/AddForm';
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
import { subjectWords } from '../components/subjectWords';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { hasAnyRole } from '../session/SessionProvider';
import { campaignStatusTag } from './Campaigns';

export type ClosureClient = Pick<
  typeof campaignsApi,
  'closeCampaign' | 'reopenCampaign' | 'statusHistory' | 'grantException' | 'revokeException' | 'listCommunications' | 'recordCommunication'
>;

/** Closing a campaign and accepting a risk are security decisions (FR-063). */
export const canDecide = (tenant: Membership) => hasAnyRole(tenant, 'administrator', 'security-manager');

const closedStatuses = ['verified_closed', 'closed_with_exceptions', 'closed_without_scope'];

export const isClosed = (detail: Detail) => closedStatuses.includes(detail.campaign.status);

/**
 * Closing or reopening a campaign (FR-063/064), beside its title: the button, and what is missing before it works. The
 * server decides whether and as what the campaign can close; it reopens it by itself when that changes.
 */
export function ClosureAction({ tenant, detail, open, onOpen }: { tenant: Membership; detail: Detail; open: boolean; onOpen: () => void }) {
  const { t, tn } = useI18n();
  const closure = detail.closure;
  const closed = isClosed(detail);
  const all = closure.verified + closure.excepted + closure.blocking.length;
  const mayAct = closed ? hasAnyRole(tenant, 'administrator', 'security-manager', 'operator') : canDecide(tenant);
  const waiting = closure.newInstallationIds.length;
  return (
    <div className="campaign-side">
      {mayAct && (
        <button
          type="button"
          className={closed || !closure.result ? 'button-secondary' : 'button-primary'}
          disabled={!closed && !closure.result}
          aria-expanded={open}
          onClick={onOpen}
        >
          {t(closed ? 'closure.reopen' : 'closure.close')}
        </button>
      )}
      {!closed && (
        <p className="hint">
          {closure.result
            ? t(`closure.ready.${closure.result}` as MessageKey)
            : closure.blocking.length > 0
              ? tn('closure.missing', closure.blocking.length).replace('{all}', String(all))
              : waiting === 0 && t('closure.notReady')}
          {closure.excepted > 0 && ` ${tn('closure.excepted', closure.excepted)}`}
          {waiting > 0 && ` ${t('closure.newWaiting').replace('{count}', String(waiting))}`}
        </p>
      )}
    </div>
  );
}

/** The reason for closing or reopening; nothing happens without one. */
export function ClosureForm({
  tenant,
  client,
  detail,
  busy,
  run,
  onDone,
}: {
  tenant: Membership;
  client: ClosureClient;
  detail: Detail;
  busy: boolean;
  run: (work: Promise<Detail>) => Promise<boolean>;
  onDone: () => void;
}) {
  const { t } = useI18n();
  const closed = isClosed(detail);
  const id = detail.campaign.id;
  const [reason, setReason] = useState('');

  const submit = (e: FormEvent) => {
    e.preventDefault();
    const work = closed ? client.reopenCampaign(tenant.tenantId, id, reason.trim()) : client.closeCampaign(tenant.tenantId, id, reason.trim());
    void run(work).then((ok) => ok && onDone());
  };

  return (
    <section className="panel" aria-labelledby="campaign-closure">
      <h2 id="campaign-closure">{t(closed ? 'closure.reopen' : 'closure.title')}</h2>
      <form className="form-inline closure-form" onSubmit={submit}>
        <label className="field">
          <span>{t(closed ? 'closure.reopenReason' : 'closure.closeReason')}</span>
          <input value={reason} maxLength={2000} required autoFocus onChange={(e) => setReason(e.target.value)} />
        </label>
        <button type="submit" className="button-primary" disabled={busy || reason.trim() === ''}>
          {t(closed ? 'closure.reopen' : (`closure.close.${detail.closure.result}` as MessageKey))}
        </button>
        <button type="button" className="button-quiet" onClick={onDone}>
          {t('campaign.cancel')}
        </button>
      </form>
      {!closed && <p className="hint">{subjectWords(detail.campaign.subject.kind, t)('closure.lead')}</p>}
    </section>
  );
}

/** Every close and reopen, with the installations as they were then. Nothing is shown while there was none. */
export function ClosureHistory({ tenant, client, detail }: { tenant: Membership; client: ClosureClient; detail: Detail }) {
  const { t, formatDateTime } = useI18n();
  const c = detail.campaign;
  const [history, setHistory] = useState<StatusEvent[] | 'failed' | null>(null);
  const names = new Map(detail.installations.map((r) => [r.exposure.installationId, r.exposure.installationExternalId]));

  useEffect(() => {
    const controller = new AbortController();
    client.statusHistory(tenant.tenantId, c.id, controller.signal).then(
      (h) => setHistory(h.items),
      () => !controller.signal.aborted && setHistory('failed'),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, c.id, c.status]);

  if (history === null || history.length === 0) return null;
  return (
    <section className="panel" aria-labelledby="campaign-history">
      <h2 id="campaign-history">{t('closure.history')}</h2>
      {history === 'failed' ? (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      ) : (
        <ul className="catalog">
          {history.map((e) => (
            <li key={e.id} className="catalog__item">
              <span className="catalog__head">
                <span className={`${campaignStatusTag(e.status)} tag--flush`}>{t(`campaign.status.${e.status}` as MessageKey)}</span>
                <time dateTime={e.occurredAt}>{formatDateTime(new Date(e.occurredAt))}</time>
                <span className="hint">{e.actorId ? t('closure.byPerson') : t('closure.bySystem')}</span>
              </span>
              {/* The system words its own reason in English; the causes say the same in the reader's language. */}
              {(e.actorId || e.causes.length === 0) && <span>{e.reason}</span>}
              {e.causes.length > 0 && (
                <span>{e.causes.map((cause) => subjectWords(detail.campaign.subject.kind, t)(`closure.cause.${cause}` as MessageKey)).join(' ')}</span>
              )}
              <details>
                <summary>{t('closure.unitsThen').replace('{count}', String(e.units.length))}</summary>
                <span className="observation__sub">
                  {e.units
                    .map(
                      (u) =>
                        `${names.get(u.installationId) ?? u.installationExternalId}: ${subjectWords(c.subject.kind, t)(`exposure.state.${u.state}` as MessageKey).toLowerCase()}`,
                    )
                    .join(' · ')}
                </span>
              </details>
            </li>
          ))}
        </ul>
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

/** What the server writes into the log when a customer notice goes out (NoticeJobs.cs), always in English. */
const noticeWords: [RegExp, MessageKey][] = [
  [/^(?:Security|Customer) notice revision (\d+) accepted by the mail server/, 'communications.notice.sent'],
  [/^(?:Security|Customer) notice revision (\d+): not known whether the email left/, 'communications.notice.unknown'],
  [/^(?:Security|Customer) notice revision (\d+) not delivered \((.*)\)\.$/, 'communications.notice.failed'],
];

function noticeOutcome(outcome: string, t: (key: MessageKey) => string): string | null {
  for (const [pattern, key] of noticeWords) {
    const found = pattern.exec(outcome);
    if (found)
      return t(key)
        .replace('{n}', found[1] ?? '')
        .replace('{error}', found[2] ?? '');
  }
  return null;
}

/** One notice writes an entry per installation: the same thing said the same way in the same minute is one line with their names. */
function grouped(items: Communication[]): [Communication, ...Communication[]][] {
  const groups = new Map<string, [Communication, ...Communication[]]>();
  for (const m of items) {
    const said = m.outcome.replace(/ for a \w+ contact/, '');
    const recipient = m.recipientRef?.startsWith('contact:') ? '' : m.recipientRef;
    const key = [m.occurredAt.slice(0, 16), m.channel, recipient, said].join('|');
    const found = groups.get(key);
    if (found) found.push(m);
    else groups.set(key, [m]);
  }
  return [...groups.values()];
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
          {grouped(items).map((g) => (
            <li key={g[0].id} className="catalog__item">
              <span className="catalog__head">
                <time dateTime={g[0].occurredAt}>{formatDateTime(new Date(g[0].occurredAt))}</time>
                <span className="tag tag--flush">{t(`communications.channel.${g[0].channel}` as MessageKey)}</span>
                {g[0].recipientRef && !g[0].recipientRef.startsWith('contact:') && <span className="hint mono">{g[0].recipientRef}</span>}
              </span>
              <span>{noticeOutcome(g[0].outcome, t) ?? g[0].outcome}</span>
              <span className="observation__sub mono">{[...new Set(g.map((m) => names.get(m.installationId) ?? m.installationId))].join(', ')}</span>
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
