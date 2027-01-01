// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { Pick as PickOne } from '../components/PickField';
import { everyPage, largestPage } from '../api/everyPage';
import { useEffect, useState, type FormEvent } from 'react';
import type { AiTaskDetail } from '../api/ai';
import type { AlertPriority } from '../api/alerts';
import { ApiError } from '../api/client';
import * as identityApi from '../api/identity';
import type { Member, Membership } from '../api/identity';
import * as noticeApi from '../api/notices';
import {
  closedNoticeStates,
  deliverable,
  noticeLanguages,
  openNoticeStates,
  type CustomerNoticeDetail,
  type CustomerNoticeSummary,
  type NoticeContent,
  type NoticeDeliveryStatus,
  type NoticeLanguage,
  type NoticeOverrides,
  type NoticeRecipientCustomer,
  type NoticeSettings,
  type NoticeState,
  type NoticeText,
} from '../api/notices';
import * as productsApi from '../api/products';
import type { Product } from '../api/products';
import { AddForm } from '../components/AddForm';
import { AiAssist, AnswerList, type AiAssistClient } from '../components/AiAssist';
import { LinkedIdentifiers } from '../components/LinkedIdentifiers';
import { MetricStrip } from '../components/Metric';
import { SubjectField, subjectBody, type SubjectChoice } from '../components/SubjectField';
import { PublicAdvisoryLink, type AdvisoryLinkClient } from '../components/PublicAdvisoryLink';
import { Tabs } from '../components/Tabs';
import { TechnicalDetails } from '../components/TechnicalDetails';
import { ShortListSearch } from '../components/ListTools';
import { holds } from '../components/listOrder';
import { subjectWords } from '../components/subjectWords';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, navigate, useFilters, useSearchParam } from '../router';
import { hasAnyRole } from '../session/SessionProvider';

export type NoticesClient = Pick<
  typeof noticeApi,
  | 'listNotices'
  | 'getNotice'
  | 'createNotice'
  | 'reviseNotice'
  | 'previewNotice'
  | 'submitNotice'
  | 'approveNotice'
  | 'rejectNotice'
  | 'sendNotice'
  | 'cancelNotice'
  | 'retryDelivery'
  | 'getNoticeSettings'
  | 'setNoticeSettings'
> &
  Pick<typeof identityApi, 'listMembers'> &
  Pick<typeof productsApi, 'listProducts'>;

const defaultClient: NoticesClient = { ...noticeApi, listMembers: identityApi.listMembers, listProducts: productsApi.listProducts };

type Load<T> = { kind: 'loading' } | { kind: 'failed' } | { kind: 'missing' } | { kind: 'ready'; value: T };

export const noticeStateTag: Record<NoticeState, string> = {
  draft: 'tag--info',
  in_review: 'tag--review',
  approved: 'tag--verified',
  queued: 'tag--info',
  sending: 'tag--info',
  sent: 'tag--verified',
  partial_failed: 'tag--affected',
  failed: 'tag--affected',
  rejected: 'tag--review',
  cancelled: 'tag--unknown',
  stale: 'tag--review',
};

const deliveryTag: Record<NoticeDeliveryStatus, string> = {
  queued: 'tag--info',
  retrying: 'tag--review',
  sent: 'tag--verified',
  failed: 'tag--affected',
  unknown: 'tag--review',
  cancelled: 'tag--unknown',
};

const writers = (tenant: Membership) => hasAnyRole(tenant, 'administrator', 'security-manager', 'operator');
const approvers = (tenant: Membership) => hasAnyRole(tenant, 'administrator', 'security-manager');
const editable = (state: NoticeState) => state !== 'queued' && state !== 'sending';
const short = (sha: string) => sha.slice(0, 12);

/** Messages the server words in English that a person can act on; shown in the reader's language when known. */
const knownProblems: [string, MessageKey][] = [
  ['description of the known issue changed', 'issues.notice.outdated'],
  ['known issue is withdrawn', 'issues.notice.withdrawn'],
  ['changed meanwhile', 'notices.problem.changed'],
  ['not the revision you saw', 'notices.problem.changed'],
  ['changed since this revision', 'notices.problem.scope'],
  ['No included customer has a confirmed', 'notices.problem.noContact'],
  ['No SMTP relay', 'notices.problem.noEmail'],
  ['already being sent', 'notices.problem.sending'],
  ['being sent', 'notices.problem.sending'],
  ['already sent', 'notices.problem.alreadySent'],
  ['not known whether this email left', 'notices.problem.unknownDelivery'],
  ['contact is no longer active', 'notices.problem.contactGone'],
  ['more installations', 'notices.problem.truncated'],
];

function problemText(err: unknown, t: (key: MessageKey) => string): string {
  if (err instanceof ApiError) {
    const known = knownProblems.find(([part]) => err.said.includes(part));
    if (known) return t(known[1]);
    if (err.status === 403) return t('notices.problem.forbidden');
    const text = [err.detail ?? '', ...Object.values(err.errors ?? {}).flat()].join(' ').trim();
    if (err.status === 400 && text !== '') return text;
    if (err.status === 409) return t('notices.problem.changed');
  }
  return t('notices.actionFailed');
}

function StateTag({ state }: { state: NoticeState }) {
  const { t } = useI18n();
  return <span className={`tag tag--flush ${noticeStateTag[state]}`}>{t(`notices.state.${state}` as MessageKey)}</span>;
}

/**
 * Security notices to customers (PSCP-092, docs/70): proposed by monitoring or started by a person, one per product and
 * vulnerability. Nothing on this screen reaches a customer until a person approves one exact revision and someone on
 * the senders list gives a separate order to send it.
 */
export function CustomerNotices({ tenant, client = defaultClient }: { tenant: Membership; client?: NoticesClient }) {
  const { t, formatDateTime } = useI18n();
  const [view, setView] = useState<'open' | 'closed'>('open');
  const [load, setLoad] = useState<Load<CustomerNoticeSummary[]>>({ kind: 'loading' });
  const [settings, setSettings] = useState<NoticeSettings | null>(null);
  const [version, setVersion] = useState(0);
  const canWrite = writers(tenant);
  const show = (next: 'open' | 'closed') => {
    if (next === view) return;
    setLoad({ kind: 'loading' });
    setView(next);
  };

  useEffect(() => {
    const controller = new AbortController();
    client.listNotices(tenant.tenantId, view === 'open' ? openNoticeStates : closedNoticeStates, controller.signal).then(
      (value) => setLoad({ kind: 'ready', value: value.items }),
      () => !controller.signal.aborted && setLoad({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, view]);

  useEffect(() => {
    if (!canWrite) return;
    const controller = new AbortController();
    client.getNoticeSettings(tenant.tenantId, controller.signal).then(setSettings, () => undefined);
    return () => controller.abort();
  }, [client, tenant.tenantId, canWrite, version]);

  const [{ q = '' }, setFilters] = useFilters(['q'] as const);
  const items = load.kind === 'ready' ? load.value : [];
  const found = items.filter((i) => holds(q, i.notice.subject.identifier, i.notice.subject.title ?? '', i.notice.productName));
  const waiting = items.filter((i) => i.notice.state === 'in_review').length;
  const approved = items.filter((i) => i.notice.state === 'approved').length;
  const missing = items.reduce((n, i) => n + (i.missingContacts > 0 ? 1 : 0), 0);

  return (
    <>
      <header className="page-header">
        <h1>{t('notices.title')}</h1>
        <p className="lead">{t('notices.lead')}</p>
        {canWrite && (
          <div className="page-add">
            <StartNotice tenant={tenant} client={client} />
          </div>
        )}
      </header>

      {settings && !settings.emailAvailable && (
        <p className="notice" role="status">
          {t('notices.noEmail')}
        </p>
      )}

      {view === 'open' && load.kind === 'ready' && (
        <div className="panel">
          <MetricStrip
            label={t('notices.open')}
            items={[
              { key: 'open', label: t('notices.metric.open'), value: items.length },
              { key: 'review', label: t('notices.metric.review'), value: waiting, attention: 'review' },
              { key: 'approved', label: t('notices.metric.approved'), value: approved, attention: 'review' },
              { key: 'missing', label: t('notices.metric.missing'), value: missing, attention: 'review' },
            ]}
          />
        </div>
      )}

      <section className="panel" aria-labelledby="notices-list" aria-busy={load.kind === 'loading'}>
        <h2 id="notices-list">{t(view === 'open' ? 'notices.open' : 'notices.closed')}</h2>
        <div className="segmented" role="group" aria-label={t('notices.show')}>
          <button type="button" className="segmented__option" aria-pressed={view === 'open'} onClick={() => show('open')}>
            {t('notices.open')}
          </button>
          <button type="button" className="segmented__option" aria-pressed={view === 'closed'} onClick={() => show('closed')}>
            {t('notices.closed')}
          </button>
        </div>
        {load.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
        {load.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        <ShortListSearch label={t('notices.search')} value={q} rows={items.length} onChange={(value) => setFilters({ q: value })} />
        {load.kind === 'ready' && items.length === 0 && <p className="hint">{t(view === 'open' ? 'notices.noneOpen' : 'notices.noneClosed')}</p>}
        {items.length > 0 && found.length === 0 && <p className="hint">{t('list.none')}</p>}
        {found.length > 0 && (
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('subject.about')}</th>
                  <th scope="col">{t('notices.product')}</th>
                  <th scope="col">{t('notices.recipients')}</th>
                  <th scope="col">{t('notices.state')}</th>
                  <th scope="col">{t('notices.changed')}</th>
                </tr>
              </thead>
              <tbody>
                {found.map(({ notice: n, kind, customers, contacts, missingContacts }) => (
                  <tr key={n.id}>
                    <td data-label={t('subject.about')}>
                      <Link href={`/customer-notices/${n.id}`} className="mono">
                        {n.subject.identifier}
                      </Link>
                      <span className="hint block">
                        {t(n.origin === 'proposed' ? 'notices.origin.proposed' : 'notices.origin.manual')}
                        {kind === 'follow_up' && ` · ${t('notices.kind.follow_up')}`}
                      </span>
                    </td>
                    <td data-label={t('notices.product')}>
                      <Link href={`/products/${n.productId}`}>{n.productName}</Link>
                    </td>
                    <td data-label={t('notices.recipients')}>
                      {t('notices.recipientsSummary').replace('{customers}', String(customers)).replace('{contacts}', String(contacts))}
                      {missingContacts > 0 && <span className="hint block">{t('notices.missingContacts').replace('{n}', String(missingContacts))}</span>}
                    </td>
                    <td data-label={t('notices.state')}>
                      <StateTag state={n.state} />
                      <span className="hint block">{t('notices.revisionN').replace('{n}', String(n.revision))}</span>
                    </td>
                    <td data-label={t('notices.changed')}>
                      <time dateTime={n.updatedAt}>{formatDateTime(new Date(n.updatedAt))}</time>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {settings && <SettingsPanel key={settings.revision} tenant={tenant} client={client} settings={settings} onSaved={() => setVersion((v) => v + 1)} />}
    </>
  );
}

function StartNotice({ tenant, client }: { tenant: Membership; client: NoticesClient }) {
  const { t } = useI18n();
  const [products, setProducts] = useState<Product[]>([]);
  const [productId, setProductId] = useState('');
  const [about, setAbout] = useState<SubjectChoice>({ kind: 'vulnerability', value: '' });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    everyPage((c) => client.listProducts(tenant.tenantId, false, c, controller.signal, undefined, largestPage)).then(setProducts, () => undefined);
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    client.createNotice(tenant.tenantId, productId, subjectBody(about)).then(
      (d) => navigate(`/customer-notices/${d.notice.id}`),
      (err: unknown) => {
        setBusy(false);
        setError(
          about.kind === 'vulnerability' && err instanceof ApiError && err.status === 400 ? t('notices.unknownVulnerability') : t('notices.actionFailed'),
        );
      },
    );
  };

  return (
    <AddForm label={t('notices.start')}>
      <form className="form" onSubmit={submit}>
        <p className="hint">{t('notices.startHint')}</p>
        <div className="form-row form-row--even">
          <label className="field">
            <span>{t('notices.product')}</span>
            <PickOne
              value={productId}
              required
              all={t('base.chooseProduct')}
              options={products.map((p) => ({ value: p.id, label: p.name }))}
              onChange={(v) => {
                setProductId(v);
                if (about.kind === 'known_issue') setAbout({ kind: 'known_issue', value: '' });
              }}
            />
          </label>
          <SubjectField tenant={tenant} productId={productId} choice={about} onChange={setAbout} vulnerabilityLabel={t('notices.vulnerability')} />
        </div>
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
        <div>
          <button type="submit" className="button-primary" disabled={busy || productId === '' || about.value.trim() === ''}>
            {t('notices.startSubmit')}
          </button>
        </div>
      </form>
    </AddForm>
  );
}

const priorities: AlertPriority[] = ['immediate', 'high', 'normal'];

/** Who may send, the two-person rule and proposals from monitoring. Administrators change it; others see it. */
function SettingsPanel({ tenant, client, settings, onSaved }: { tenant: Membership; client: NoticesClient; settings: NoticeSettings; onSaved: () => void }) {
  const { t } = useI18n();
  const isAdmin = hasAnyRole(tenant, 'administrator');
  const [members, setMembers] = useState<Member[]>([]);
  const [input, setInput] = useState(settings);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState(false);

  useEffect(() => {
    if (!isAdmin) return;
    const controller = new AbortController();
    client.listMembers(tenant.tenantId, controller.signal).then(setMembers, () => undefined);
    return () => controller.abort();
  }, [client, tenant.tenantId, isAdmin]);

  const eligible = members.filter((m) => m.status === 'active' && m.roles.some((r) => r === 'administrator' || r === 'security-manager'));
  const name = (m: Member) => m.displayName ?? m.email ?? m.userId;
  const flip = (id: string) => setInput((s) => ({ ...s, senderIds: s.senderIds.includes(id) ? s.senderIds.filter((x) => x !== id) : [...s.senderIds, id] }));

  const save = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    setSaved(false);
    client
      .setNoticeSettings(tenant.tenantId, {
        senderIds: input.senderIds,
        twoPersonApproval: input.twoPersonApproval,
        autoPropose: input.autoPropose,
        proposeFrom: input.proposeFrom,
        revision: settings.revision,
      })
      .then(
        () => {
          setBusy(false);
          setSaved(true);
          onSaved();
        },
        (err: unknown) => {
          setBusy(false);
          setError(problemText(err, t));
        },
      );
  };

  return (
    <section className="panel" aria-labelledby="notice-settings">
      <div>
        <h2 id="notice-settings">{t('notices.settings')}</h2>
        <p className="hint">{t('notices.settingsLead')}</p>
      </div>
      <dl className="facts">
        <div>
          <dt>{t('notices.email')}</dt>
          <dd>
            {settings.emailAvailable ? (
              <>
                <span className="tag tag--flush tag--verified">{t('notices.emailReady')}</span>
                {settings.sender && <span className="hint block mono">{settings.sender}</span>}
              </>
            ) : (
              <span className="tag tag--flush tag--unknown">{t('notices.emailMissing')}</span>
            )}
          </dd>
        </div>
        <div>
          <dt>{t('notices.senders')}</dt>
          <dd>{settings.senderIds.length === 0 ? t('notices.noSenders') : t('notices.sendersN').replace('{n}', String(settings.senderIds.length))}</dd>
        </div>
      </dl>
      {isAdmin ? (
        <form className="form" onSubmit={save}>
          <fieldset className="roles">
            <legend>{t('notices.senders')}</legend>
            {eligible.length === 0 && <p className="hint">{t('notices.noEligible')}</p>}
            {eligible.map((m) => (
              <label key={m.userId} className="check">
                <input type="checkbox" checked={input.senderIds.includes(m.userId)} onChange={() => flip(m.userId)} />
                {name(m)}
              </label>
            ))}
          </fieldset>
          <p className="hint">{t('notices.sendersHint')}</p>
          <label className="check">
            <input type="checkbox" checked={input.twoPersonApproval} onChange={(e) => setInput({ ...input, twoPersonApproval: e.target.checked })} />
            {t('notices.twoPerson')}
          </label>
          <label className="check">
            <input type="checkbox" checked={input.autoPropose} onChange={(e) => setInput({ ...input, autoPropose: e.target.checked })} />
            {t('notices.autoPropose')}
          </label>
          <label className="field">
            <span>{t('notices.proposeFrom')}</span>
            <select
              value={input.proposeFrom}
              onChange={(e) => setInput({ ...input, proposeFrom: e.target.value as AlertPriority })}
              disabled={!input.autoPropose}
            >
              {priorities.map((p) => (
                <option key={p} value={p}>
                  {t(`notices.from.${p}` as MessageKey)}
                </option>
              ))}
            </select>
          </label>
          {error && (
            <p className="notice" role="alert">
              {error}
            </p>
          )}
          {saved && (
            <p className="hint" role="status">
              {t('notices.settingsSaved')}
            </p>
          )}
          <div>
            <button type="submit" className="button-secondary" disabled={busy}>
              {t('base.save')}
            </button>
          </div>
        </form>
      ) : (
        <p className="hint">
          {t(settings.twoPersonApproval ? 'notices.twoPersonOn' : 'notices.twoPersonOff')} ·{' '}
          {settings.autoPropose ? t(`notices.from.${settings.proposeFrom}` as MessageKey) : t('notices.autoProposeOff')}
        </p>
      )}
    </section>
  );
}

/** Overrides with one customer's decision changed: left out, added, or back to what the evidence says. */
function withDecision(o: NoticeOverrides, customerId: string, decision: 'exclude' | 'include' | 'clear', reason = ''): NoticeOverrides {
  const exclude = o.exclude.filter((x) => x.customerId !== customerId);
  const include = o.include.filter((x) => x.customerId !== customerId);
  if (decision === 'exclude') exclude.push({ customerId, reason });
  if (decision === 'include') include.push({ customerId, reason });
  return { exclude, include };
}

/**
 * One notice: its text, the customers it would reach and why, the approval of one exact revision, the order to send,
 * what each email did and the full history. Recipients and reasons are the server's; a person only leaves customers out
 * or adds them, each with a reason.
 */
const tabs = ['content', 'recipients', 'history'] as const;
type Tab = (typeof tabs)[number];

export function CustomerNoticeDetailPage({
  tenant,
  noticeId,
  client = defaultClient,
  aiClient,
  aiPollMs,
  advisoryClient,
}: {
  tenant: Membership;
  noticeId: string;
  client?: NoticesClient;
  aiClient?: AiAssistClient;
  aiPollMs?: number;
  advisoryClient?: AdvisoryLinkClient;
}) {
  const { t, formatDateTime } = useI18n();
  const asked = useSearchParam('tab');
  const tab: Tab = tabs.find((x) => x === asked) ?? 'content';
  const [load, setLoad] = useState<Load<CustomerNoticeDetail>>({ kind: 'loading' });
  const [version, setVersion] = useState(0);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState<string | null>(null);
  const [noteFor, setNoteFor] = useState<'reject' | 'cancel' | null>(null);
  const [note, setNote] = useState('');
  const [confirmSend, setConfirmSend] = useState(false);
  const canWrite = writers(tenant);
  const canApprove = approvers(tenant);

  useEffect(() => {
    const controller = new AbortController();
    client.getNotice(tenant.tenantId, noticeId, controller.signal).then(
      (value) => setLoad({ kind: 'ready', value }),
      (err: unknown) => !controller.signal.aborted && setLoad({ kind: err instanceof ApiError && err.status === 404 ? 'missing' : 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, noticeId, version]);

  const act = (call: () => Promise<unknown>, message?: MessageKey) => {
    setBusy(true);
    setError(null);
    setDone(null);
    return call().then(
      () => {
        setBusy(false);
        setNoteFor(null);
        setNote('');
        setConfirmSend(false);
        if (message) setDone(t(message));
        setVersion((v) => v + 1);
        return true;
      },
      (err: unknown) => {
        setBusy(false);
        setConfirmSend(false);
        setError(problemText(err, t));
        setVersion((v) => v + 1);
        return false;
      },
    );
  };

  if (load.kind === 'loading') return <p className="hint">{t('products.loading')}</p>;
  if (load.kind === 'missing')
    return (
      <section className="panel">
        <h1>{t('notices.missing')}</h1>
        <Link href="/customer-notices">{t('notices.title')}</Link>
      </section>
    );
  if (load.kind === 'failed')
    return (
      <p className="notice" role="alert">
        {t('product.failed')}
      </p>
    );

  const d = load.value;
  const n = d.notice;
  const words = subjectWords(n.subject.kind, t);
  const when = (v: string | null) => (v ? formatDateTime(new Date(v)) : '—');
  const reach = deliverable(d);
  const contacts = reach.reduce((sum, c) => sum + c.contacts.length, 0);
  const included = d.recipients.customers.filter((c) => c.included);
  const missing = included.filter((c) => c.contacts.length === 0).length;
  const excluded = d.recipients.customers.length - included.length;
  const firstWithout = included.find((c) => c.contacts.length === 0);
  const revise = (input: { content?: NoticeContent; overrides?: NoticeOverrides; useTemplate?: boolean; note?: string; aiTaskId?: string }) =>
    act(() => client.reviseNotice(tenant.tenantId, n.id, { revision: n.revision, ...input }), 'notices.done.revised');

  const submitNote = (e: FormEvent) => {
    e.preventDefault();
    if (note.trim() === '') return;
    if (noteFor === 'reject') void act(() => client.rejectNotice(tenant.tenantId, n.id, n.revision, note.trim()), 'notices.done.rejected');
    if (noteFor === 'cancel') void act(() => client.cancelNotice(tenant.tenantId, n.id, note.trim()), 'notices.done.cancelled');
  };

  return (
    <>
      <header className="page-header">
        <nav aria-label={t('product.breadcrumb')} className="breadcrumb">
          <Link href="/customer-notices">{t('notices.title')}</Link>
        </nav>
        <h1>
          {t('notices.titleOf').replace('{vulnerability}', '')} <span className="mono-title">{n.subject.identifier}</span>
        </h1>
        <p className="lead">
          {words('notices.detailLead').replace('{product}', n.productName)}
          {d.current.kind === 'follow_up' && ` ${t('notices.followUpLead')}`}
        </p>
      </header>

      <section className="panel" aria-labelledby="notice-facts">
        <h2 id="notice-facts">{t('notices.facts')}</h2>
        <dl className="facts">
          <div>
            <dt>{t('notices.state')}</dt>
            <dd>
              <StateTag state={n.state} />
              <span className="hint block">{t(`notices.stateHint.${n.state}` as MessageKey)}</span>
            </dd>
          </div>
          <div>
            <dt>{t('notices.revision')}</dt>
            <dd>
              {t('notices.revisionN').replace('{n}', String(n.revision))}
              <span className="hint block">
                {d.current.authorName ?? t('notices.byMonitoring')} · {when(d.current.createdAt)}
                {d.current.templateText && ` · ${t('notices.templateText')}`}
              </span>
            </dd>
          </div>
          <div>
            <dt>{t('notices.origin')}</dt>
            <dd>
              {t(n.origin === 'proposed' ? 'notices.origin.proposed' : 'notices.origin.manual')}
              {n.priority && <span className="hint block">{t(`alerts.priority.${n.priority}` as MessageKey)}</span>}
            </dd>
          </div>
          <div>
            <dt>{t('notices.approval')}</dt>
            <dd>
              {n.approvedRevision !== null ? (
                <>
                  {t('notices.approvedBy')
                    .replace('{name}', d.approvedByName ?? '—')
                    .replace('{n}', String(n.approvedRevision))}
                  <span className="hint block">{when(n.approvedAt)}</span>
                </>
              ) : (
                t('notices.notApproved')
              )}
            </dd>
          </div>
          <div>
            <dt>{t('notices.campaign')}</dt>
            <dd>{n.campaignId ? <Link href={`/campaigns/${n.campaignId}`}>{t('notices.openCampaign')}</Link> : words('notices.noCampaign')}</dd>
          </div>
        </dl>
        <LinkedIdentifiers linked={d.linked} />
        {d.recipients.truncated && (
          <p className="notice" role="alert">
            {t('notices.truncated')}
          </p>
        )}
        {d.scopeChanged && editable(n.state) && (
          <div className="notice notice--action" role="status">
            <p>{t('notices.scopeChanged')}</p>
            {canWrite && (
              <button type="button" className="button-secondary" disabled={busy} onClick={() => void revise({ note: t('notices.refreshNote') })}>
                {t('notices.refresh')}
              </button>
            )}
          </div>
        )}
        {!d.emailAvailable && <p className="hint">{t('notices.noEmail')}</p>}
        <TechnicalDetails
          items={[
            { label: t('notices.hash'), value: <span className="mono break">{d.current.sha256}</span> },
            ...(n.approvedSha256 ? [{ label: t('notices.approvedHash'), value: <span className="mono break">{n.approvedSha256}</span> }] : []),
          ]}
        />
      </section>

      <section className="panel" aria-labelledby="notice-decision">
        <div>
          <h2 id="notice-decision">{t('notices.decision')}</h2>
          <p className="hint">{t('notices.decisionLead')}</p>
        </div>
        {reach.length === 0 && !d.scopeChanged && ['draft', 'rejected', 'stale', 'in_review'].includes(n.state) && (
          <div className="notice notice--action">
            <p>{words('notices.approveNobody')}</p>
            {firstWithout && canWrite && (
              <Link href={`/customers/${firstWithout.customerId}?tab=contact`} className="button-primary">
                {t('notices.addContact').replace('{name}', firstWithout.name)}
              </Link>
            )}
          </div>
        )}
        {(n.state === 'draft' || n.state === 'rejected' || n.state === 'stale') && canWrite && (
          <div className="actions-row">
            <button
              type="button"
              className={reach.length === 0 ? 'button-secondary' : 'button-primary'}
              disabled={busy || reach.length === 0}
              onClick={() => void act(() => client.submitNotice(tenant.tenantId, n.id, n.revision), 'notices.done.submitted')}
            >
              {t('notices.submit').replace('{n}', String(n.revision))}
            </button>
          </div>
        )}
        {n.state === 'in_review' && !canApprove && <p className="hint">{t('notices.waitingApproval')}</p>}
        {n.state === 'in_review' && canApprove && (
          <>
            <p>
              {t('notices.approveWhat')
                .replace('{n}', String(n.revision))
                .replace('{sha}', short(d.current.sha256))
                .replace('{contacts}', String(contacts))
                .replace('{customers}', String(reach.length))}
            </p>
            <div className="actions-row">
              <button
                type="button"
                className="button-primary"
                disabled={busy || reach.length === 0 || d.recipients.truncated || d.scopeChanged}
                onClick={() => void act(() => client.approveNotice(tenant.tenantId, n.id, n.revision, d.current.sha256), 'notices.done.approved')}
              >
                {t('notices.approve').replace('{n}', String(n.revision))}
              </button>
              <button type="button" className="button-quiet" disabled={busy} onClick={() => setNoteFor('reject')}>
                {t('notices.reject')}
              </button>
            </div>
          </>
        )}
        {n.state === 'approved' && (
          <>
            {!d.emailAvailable && <p className="hint">{t('notices.noEmail')}</p>}
            {d.emailAvailable && !d.maySend && <p className="hint">{t('notices.notSender')}</p>}
            {d.emailAvailable && d.maySend && canApprove && !confirmSend && (
              <div className="actions-row">
                <button type="button" className="button-primary" disabled={busy} onClick={() => setConfirmSend(true)}>
                  {t('notices.send')}
                </button>
              </div>
            )}
            {confirmSend && (
              <div className="confirm" role="group" aria-labelledby="send-confirm">
                <p id="send-confirm">
                  <strong>
                    {t('notices.sendConfirm')
                      .replace('{n}', String(n.revision))
                      .replace('{contacts}', String(contacts))
                      .replace('{customers}', String(reach.length))}
                  </strong>
                </p>
                <p className="hint">{t('notices.sendWarning')}</p>
                <div className="actions-row">
                  <button
                    type="button"
                    className="button-danger"
                    disabled={busy}
                    onClick={() => void act(() => client.sendNotice(tenant.tenantId, n.id, n.revision), 'notices.done.sent')}
                  >
                    {t('notices.sendNow')}
                  </button>
                  <button type="button" className="button-quiet" onClick={() => setConfirmSend(false)}>
                    {t('monitoring.cancel')}
                  </button>
                </div>
              </div>
            )}
          </>
        )}
        {(n.state === 'queued' || n.state === 'sending') && (
          <p className="hint">
            {t('notices.sendingNow')
              .replace('{n}', String(n.sentRevision ?? n.revision))
              .replace('{time}', when(n.sendRequestedAt))}
          </p>
        )}
        {canApprove && n.state !== 'cancelled' && !['sent', 'partial_failed', 'failed'].includes(n.state) && noteFor === null && (
          <div className="actions-row">
            <button type="button" className="button-quiet" disabled={busy} onClick={() => setNoteFor('cancel')}>
              {t(n.state === 'queued' || n.state === 'sending' ? 'notices.stopSending' : 'notices.setAside')}
            </button>
          </div>
        )}
        {noteFor && (
          <form className="form" onSubmit={submitNote}>
            <label className="field">
              <span>{t(noteFor === 'reject' ? 'notices.rejectNote' : 'notices.cancelNote')}</span>
              <textarea rows={3} maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} required />
            </label>
            <div className="actions-row">
              <button type="submit" className="button-primary" disabled={busy || note.trim() === ''}>
                {t(noteFor === 'reject' ? 'notices.rejectConfirm' : 'notices.cancelConfirm')}
              </button>
              <button type="button" className="button-quiet" onClick={() => setNoteFor(null)}>
                {t('monitoring.cancel')}
              </button>
            </div>
          </form>
        )}
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
        {done && (
          <p className="hint" role="status">
            {done}
          </p>
        )}
      </section>

      <Tabs
        label={n.subject.identifier}
        items={tabs.map((x) => ({
          href: x === 'content' ? `/customer-notices/${n.id}` : `/customer-notices/${n.id}?tab=${x}`,
          label: t(`notices.tab.${x}` as MessageKey),
          current: x === tab,
          count: x === 'recipients' ? included.length : undefined,
        }))}
      />

      {/* Stays in the page behind the other tabs, so a text being written survives a look at the recipients. */}
      <div className="tab-panel" hidden={tab !== 'content'}>
        <ContentPanel
          key={`${n.id}:${n.revision}`}
          tenant={tenant}
          noticeId={n.id}
          aiClient={aiClient}
          aiPollMs={aiPollMs}
          content={d.content}
          canWrite={canWrite && editable(n.state)}
          aiDraft={n.subject.kind === 'vulnerability'}
          outdated={d.outdated}
          busy={busy}
          onSave={(content, why, aiTaskId) => revise({ content, note: why || undefined, aiTaskId })}
          onTemplate={() => void revise({ useTemplate: true })}
        />

        <PreviewPanel tenant={tenant} client={client} detail={d} />

        {n.subject.kind === 'vulnerability' && (
          <PublicAdvisoryLink tenant={tenant} noticeId={n.id} approved={n.approvedRevision !== null} client={advisoryClient} />
        )}
      </div>

      {tab === 'recipients' && (
        <>
          <MetricsLine included={included.length} reach={reach.length} contacts={contacts} missing={missing} excluded={excluded} />
          <RecipientsPanel
            detail={d}
            canWrite={canWrite && editable(n.state)}
            busy={busy}
            onDecision={(overrides, why) => void revise({ overrides, note: why })}
          />

          <DeliveriesPanel
            detail={d}
            canRetry={canApprove && d.maySend}
            busy={busy}
            onRetry={(id, confirm) => void act(() => client.retryDelivery(tenant.tenantId, n.id, id, confirm), 'notices.done.retried')}
          />
        </>
      )}

      {tab === 'history' && (
        <>
          <section className="panel" aria-labelledby="notice-revisions">
            <h2 id="notice-revisions">{t('notices.revisions')}</h2>
            <div className="table-wrap">
              <table className="table table--stack">
                <thead>
                  <tr>
                    <th scope="col">{t('notices.revision')}</th>
                    <th scope="col">{t('notices.author')}</th>
                    <th scope="col">{t('notices.hash')}</th>
                    <th scope="col">{t('notices.when')}</th>
                  </tr>
                </thead>
                <tbody>
                  {[...d.revisions].reverse().map((r) => (
                    <tr key={r.number}>
                      <td data-label={t('notices.revision')}>
                        {t('notices.revisionN').replace('{n}', String(r.number))}
                        <span className="hint block">
                          {t(`notices.kind.${r.kind}` as MessageKey)}
                          {r.templateText && ` · ${t('notices.templateText')}`}
                        </span>
                        {r.note && <span className="hint block">{r.note}</span>}
                      </td>
                      <td data-label={t('notices.author')}>{r.authorName ?? t('notices.byMonitoring')}</td>
                      <td data-label={t('notices.hash')} className="mono">
                        {short(r.sha256)}
                      </td>
                      <td data-label={t('notices.when')}>{when(r.createdAt)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </section>

          <section className="panel" aria-labelledby="notice-history">
            <h2 id="notice-history">{t('notices.history')}</h2>
            <ol className="history">
              {d.events.map((e, i) => (
                <li key={`${e.at}-${i}`} className="history__item">
                  <div className="history__head">
                    <strong>{t(`notices.event.${e.kind}` as MessageKey)}</strong>
                    <time dateTime={e.at} className="hint">
                      {when(e.at)}
                    </time>
                  </div>
                  <p className="hint">
                    {t('notices.revisionN').replace('{n}', String(e.revision))}
                    {e.actorName && ` · ${e.actorName}`}
                    {e.sha256 && (
                      <>
                        {' · '}
                        <span className="mono">{short(e.sha256)}</span>
                      </>
                    )}
                  </p>
                  {eventNote(e.kind, e.note, t) && <p>{eventNote(e.kind, e.note, t)}</p>}
                </li>
              ))}
            </ol>
          </section>
        </>
      )}
    </>
  );
}

/** Notes people wrote are shown as written; the server's own markers (delivery ids, counts) stay out of the history. */
function eventNote(kind: string, note: string | null, t: (key: MessageKey) => string): string | null {
  if (!note) return null;
  if (kind === 'approval_invalidated') return t(note === 'scope_changed' ? 'notices.invalidated.scope' : 'notices.invalidated.revised');
  if (kind.startsWith('delivery_') || kind === 'retry_requested' || kind === 'finished' || kind === 'campaign_linked' || kind === 'ai_draft_used') return null;
  return note;
}

function MetricsLine(props: { included: number; reach: number; contacts: number; missing: number; excluded: number }) {
  const { t } = useI18n();
  return (
    <section className="panel" aria-labelledby="notice-reach">
      <h2 id="notice-reach" className="visually-hidden">
        {t('notices.reach')}
      </h2>
      <MetricStrip
        label={t('notices.reach')}
        items={[
          { key: 'included', label: t('notices.metric.included'), value: props.included },
          { key: 'reach', label: t('notices.metric.reach'), value: props.reach, of: props.included },
          { key: 'contacts', label: t('notices.metric.contacts'), value: props.contacts },
          { key: 'missing', label: t('notices.metric.noContact'), value: props.missing, attention: 'review' },
          { key: 'excluded', label: t('notices.metric.excluded'), value: props.excluded },
        ]}
      />
    </section>
  );
}

const includedTag: Record<string, string> = {
  affected: 'tag--affected',
  potentially_affected: 'tag--review',
  to_verify: 'tag--unknown',
  added_by_person: 'tag--info',
  resolved_by_evidence: 'tag--verified',
  excluded_by_person: 'tag--unknown',
};

function RecipientsPanel({
  detail,
  canWrite,
  busy,
  onDecision,
}: {
  detail: CustomerNoticeDetail;
  canWrite: boolean;
  busy: boolean;
  onDecision: (overrides: NoticeOverrides, why: string) => void;
}) {
  const { t } = useI18n();
  const [editing, setEditing] = useState<{ customer: NoticeRecipientCustomer; decision: 'exclude' | 'include' } | null>(null);
  const [reason, setReason] = useState('');
  const customers = detail.recipients.customers;
  const words = subjectWords(detail.notice.subject.kind, t);

  const decide = (e: FormEvent) => {
    e.preventDefault();
    if (!editing || reason.trim() === '') return;
    onDecision(withDecision(detail.overrides, editing.customer.customerId, editing.decision, reason.trim()), reason.trim());
    setEditing(null);
    setReason('');
  };

  return (
    <section className="panel" aria-labelledby="notice-recipients">
      <div>
        <h2 id="notice-recipients">
          {t('notices.recipients')}
          <span className="count">{customers.length}</span>
        </h2>
        <p className="hint">{words('notices.recipientsLead')}</p>
      </div>
      {customers.length === 0 ? (
        <p className="hint">{t('notices.noCustomers')}</p>
      ) : (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('notices.customer')}</th>
                <th scope="col">{t('notices.why')}</th>
                <th scope="col">{t('notices.installations')}</th>
                <th scope="col">{t('notices.contacts')}</th>
                {canWrite && <th scope="col">{t('notices.decide')}</th>}
              </tr>
            </thead>
            <tbody>
              {customers.map((c) => (
                <tr key={c.customerId}>
                  <td data-label={t('notices.customer')}>
                    <Link href={`/customers/${c.customerId}`}>{c.name}</Link>
                    <span className="hint block mono">{c.externalId}</span>
                  </td>
                  <td data-label={t('notices.why')}>
                    <span className={`tag tag--flush ${includedTag[c.reason] ?? 'tag--info'}`}>{words(`notices.reason.${c.reason}` as MessageKey)}</span>
                    <span className="hint block">{t(c.included ? 'notices.included' : 'notices.excluded')}</span>
                    {c.note && <span className="hint block">{c.note}</span>}
                  </td>
                  <td data-label={t('notices.installations')}>
                    <ul className="plain-list">
                      {c.installations.slice(0, 5).map((i) => (
                        <li key={i.installationId}>
                          <Link href={`/installations/${i.installationId}`} className="mono">
                            {i.externalId}
                          </Link>{' '}
                          <span className="hint">
                            {words(`notices.inclusion.${i.inclusion}` as MessageKey)}
                            {i.versions.length > 0 && ` · ${i.versions.join(', ')}`}
                          </span>
                        </li>
                      ))}
                    </ul>
                    {c.installations.length > 5 && <span className="hint">{t('notices.more').replace('{n}', String(c.installations.length - 5))}</span>}
                  </td>
                  <td data-label={t('notices.contacts')}>
                    {c.contacts.map((k) => (
                      <span key={k.contactId} className="block">
                        {k.name} <span className="hint mono">{k.hint}</span> <span className="hint">{k.language.toUpperCase()}</span>
                      </span>
                    ))}
                    {c.contactProblem && (
                      <span className={`tag tag--flush ${c.included ? 'tag--info' : 'tag--unknown'}`}>
                        {t(`notices.contactProblem.${c.contactProblem}` as MessageKey)}
                      </span>
                    )}
                    {c.included && c.contactProblem && (
                      <span className="hint block">
                        <Link href={`/customers/${c.customerId}?tab=contact`}>{t('notices.fixContacts')}</Link>
                      </span>
                    )}
                  </td>
                  {canWrite && (
                    <td data-label={t('notices.decide')}>
                      {c.reason === 'excluded_by_person' || c.reason === 'added_by_person' ? (
                        <button
                          type="button"
                          className="button-quiet"
                          disabled={busy}
                          onClick={() => onDecision(withDecision(detail.overrides, c.customerId, 'clear'), t('notices.undoNote'))}
                        >
                          {t('notices.undo')}
                        </button>
                      ) : (
                        <button
                          type="button"
                          className="button-quiet"
                          disabled={busy}
                          onClick={() => {
                            setEditing({ customer: c, decision: c.included ? 'exclude' : 'include' });
                            setReason('');
                          }}
                        >
                          {t(c.included ? 'notices.leaveOut' : 'notices.addAnyway')}
                        </button>
                      )}
                    </td>
                  )}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {editing && (
        <form className="form" onSubmit={decide}>
          <label className="field">
            <span>{t(editing.decision === 'exclude' ? 'notices.leaveOutWhy' : 'notices.addWhy').replace('{customer}', editing.customer.name)}</span>
            <textarea rows={2} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} required />
          </label>
          <div className="actions-row">
            <button type="submit" className="button-primary" disabled={busy || reason.trim() === ''}>
              {t('notices.saveDecision')}
            </button>
            <button type="button" className="button-quiet" onClick={() => setEditing(null)}>
              {t('monitoring.cancel')}
            </button>
          </div>
        </form>
      )}
    </section>
  );
}

function PreviewPanel({ tenant, client, detail }: { tenant: Membership; client: NoticesClient; detail: CustomerNoticeDetail }) {
  const { t } = useI18n();
  const customers = detail.recipients.customers.filter((c) => c.included);
  const [customerId, setCustomerId] = useState(customers[0]?.customerId ?? '');
  const [language, setLanguage] = useState<NoticeLanguage>(customers[0]?.contacts[0]?.language ?? 'en');
  const [text, setText] = useState<NoticeText | null>(null);
  const [failed, setFailed] = useState(false);
  const known = customers.some((c) => c.customerId === customerId);
  const selected = known ? customerId : (customers[0]?.customerId ?? '');

  useEffect(() => {
    if (selected === '') return;
    const controller = new AbortController();
    client.previewNotice(tenant.tenantId, detail.notice.id, selected, language, controller.signal).then(
      (value) => {
        setText(value);
        setFailed(false);
      },
      () => {
        if (!controller.signal.aborted) {
          setText(null);
          setFailed(true);
        }
      },
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, detail.notice.id, detail.notice.revision, selected, language]);

  return (
    <section className="panel" aria-labelledby="notice-preview">
      <div>
        <h2 id="notice-preview">{t('notices.preview')}</h2>
        <p className="hint">{t('notices.previewLead')}</p>
      </div>
      {customers.length === 0 ? (
        <p className="hint">{t('notices.noIncluded')}</p>
      ) : (
        <>
          <div className="form-row form-row--even">
            <label className="field">
              <span>{t('notices.customer')}</span>
              <select value={selected} onChange={(e) => setCustomerId(e.target.value)}>
                {customers.map((c) => (
                  <option key={c.customerId} value={c.customerId}>
                    {c.name}
                  </option>
                ))}
              </select>
            </label>
            <div className="field">
              <span>{t('notices.language')}</span>
              <div className="segmented" role="group" aria-label={t('notices.language')}>
                {noticeLanguages.map((l) => (
                  <button key={l} type="button" className="segmented__option" aria-pressed={language === l} onClick={() => setLanguage(l)}>
                    {t(`notices.lang.${l}` as MessageKey)}
                  </button>
                ))}
              </div>
            </div>
          </div>
          {failed && (
            <p className="notice" role="alert">
              {t('notices.previewFailed')}
            </p>
          )}
          {text && (
            <article className="mail-preview" aria-label={t('notices.preview')}>
              <p className="mail-preview__subject">{text.subject}</p>
              <pre className="mail-preview__body" tabIndex={0} role="group" aria-label={`${t('notices.preview')}: ${t('notices.body')}`}>
                {text.body}
              </pre>
            </article>
          )}
        </>
      )}
    </section>
  );
}

function ContentPanel({
  tenant,
  noticeId,
  aiClient,
  aiPollMs,
  content,
  canWrite,
  aiDraft,
  outdated,
  busy,
  onSave,
  onTemplate,
}: {
  tenant: Membership;
  noticeId: string;
  aiClient?: AiAssistClient;
  aiPollMs?: number;
  content: NoticeContent;
  canWrite: boolean;
  /** Drafts by a model are written about vulnerabilities only. */
  aiDraft: boolean;
  /** The known issue is described otherwise now: the text saved again, also as it is, says that somebody checked it. */
  outdated: boolean;
  busy: boolean;
  onSave: (content: NoticeContent, note: string, aiTaskId?: string) => Promise<boolean>;
  onTemplate: () => void;
}) {
  const { t } = useI18n();
  const [language, setLanguage] = useState<NoticeLanguage>('en');
  const [draft, setDraft] = useState(content);
  const [note, setNote] = useState('');
  const [aiTaskId, setAiTaskId] = useState<string | undefined>(undefined);
  const changed = JSON.stringify(draft) !== JSON.stringify(content);
  const set = (field: keyof NoticeText, value: string) => setDraft({ ...draft, [language]: { ...draft[language], [field]: value } });

  const save = (e: FormEvent) => {
    e.preventDefault();
    void onSave(draft, note.trim(), aiTaskId).then((ok) => ok && setNote(''));
  };

  const takeDraft = (detail: AiTaskDetail) => {
    const r = detail.result ?? {};
    if (typeof r.subject !== 'string' || typeof r.body !== 'string') return;
    setDraft({ ...draft, [language]: { subject: r.subject, body: withPlaceholders(r.body, language) } });
    setAiTaskId(detail.task.id);
  };

  return (
    <section className="panel" aria-labelledby="notice-content">
      <div>
        <h2 id="notice-content">{t('notices.content')}</h2>
        <p className="hint">{t('notices.contentLead')}</p>
      </div>
      {outdated && (
        <p className="notice" role="status">
          {t('issues.notice.outdated')}
        </p>
      )}
      <div className="segmented" role="group" aria-label={t('notices.language')}>
        {noticeLanguages.map((l) => (
          <button key={l} type="button" className="segmented__option" aria-pressed={language === l} onClick={() => setLanguage(l)}>
            {t(`notices.lang.${l}` as MessageKey)}
          </button>
        ))}
      </div>
      {canWrite ? (
        <form className="form" onSubmit={save}>
          <label className="field">
            <span>{t('notices.subject')}</span>
            <input value={draft[language].subject} onChange={(e) => set('subject', e.target.value)} maxLength={200} required />
          </label>
          <label className="field">
            <span>{t('notices.body')}</span>
            <textarea className="mono" rows={16} value={draft[language].body} onChange={(e) => set('body', e.target.value)} maxLength={20000} required />
          </label>
          <p className="hint">{t('notices.placeholders')}</p>
          {aiTaskId && changed && <p className="hint">{t('notices.ai.used')}</p>}
          <label className="field">
            <span>{t('notices.changeNote')}</span>
            <input value={note} onChange={(e) => setNote(e.target.value)} maxLength={500} />
          </label>
          <div className="actions-row">
            <button type="submit" className="button-secondary" disabled={busy || !(changed || outdated)}>
              {t(outdated && !changed ? 'issues.notice.checked' : 'notices.saveRevision')}
            </button>
            <button type="button" className="button-quiet" disabled={busy || changed} onClick={onTemplate}>
              {t('notices.useTemplate')}
            </button>
          </div>
        </form>
      ) : (
        <article className="mail-preview">
          <p className="mail-preview__subject">{content[language].subject}</p>
          <pre className="mail-preview__body" tabIndex={0} role="group" aria-label={t('notices.body')}>{content[language].body}</pre>
        </article>
      )}
      {canWrite && aiDraft && (
        <AiAssist
          key={language}
          tenant={tenant}
          feature="notice_draft"
          refs={{ noticeId }}
          language={language}
          title={t('notices.ai')}
          lead={t('notices.ai.lead')}
          runLabel={t('notices.ai.run')}
          client={aiClient}
          pollMs={aiPollMs}
        >
          {(detail) => (
            <>
              <article className="mail-preview">
                <p className="mail-preview__subject">{String(detail.result?.subject ?? '')}</p>
                <pre className="mail-preview__body" tabIndex={0} role="group" aria-label={`${t('notices.ai')}: ${t('notices.body')}`}>
                  {withPlaceholders(String(detail.result?.body ?? ''), language)}
                </pre>
              </article>
              {withPlaceholders(String(detail.result?.body ?? ''), language) !== String(detail.result?.body ?? '') && (
                <p className="hint">{t('notices.ai.completed')}</p>
              )}
              <AnswerList title={t('notices.ai.notes')} items={detail.result?.notes} />
              <div className="actions-row">
                <button type="button" className="button-secondary" disabled={busy} onClick={() => takeDraft(detail)}>
                  {t('notices.ai.use')}
                </button>
              </div>
            </>
          )}
        </AiAssist>
      )}
    </section>
  );
}

/**
 * The template's greeting and installations lines (Notices.Render), in the notice's language, for a draft that left the
 * placeholders out (docs/74 §4). Notice text, not interface text: it follows the edited language, not the reader's.
 */
const placeholderLines: Record<NoticeLanguage, { greeting: string; installations: string }> = {
  en: { greeting: 'Hello {{customer}},', installations: 'Your installations:\n{{installations}}' },
  pl: { greeting: 'Dzień dobry, {{customer}},', installations: 'Państwa instalacje:\n{{installations}}' },
};

const withPlaceholders = (body: string, language: NoticeLanguage) => {
  const lines = placeholderLines[language];
  let text = body.trim();
  if (!text.includes('{{customer}}')) text = `${lines.greeting}\n\n${text}`;
  if (!text.includes('{{installations}}')) text = `${text}\n\n${lines.installations}`;
  return text === body.trim() ? body : text;
};

function DeliveriesPanel({
  detail,
  canRetry,
  busy,
  onRetry,
}: {
  detail: CustomerNoticeDetail;
  canRetry: boolean;
  busy: boolean;
  onRetry: (deliveryId: string, confirmNotDelivered: boolean) => void;
}) {
  const { t, formatDateTime } = useI18n();
  const [confirmed, setConfirmed] = useState<Record<string, boolean>>({});
  const when = (v: string | null) => (v ? formatDateTime(new Date(v)) : '—');
  const last = detail.notice.sentRevision;

  return (
    <section className="panel" aria-labelledby="notice-deliveries">
      <div>
        <h2 id="notice-deliveries">{t('notices.deliveries')}</h2>
        <p className="hint">{t('notices.deliveriesLead')}</p>
      </div>
      {detail.deliveries.length === 0 ? (
        <p className="hint">{t('notices.noDeliveries')}</p>
      ) : (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('notices.contact')}</th>
                <th scope="col">{t('notices.deliveryStatus')}</th>
                <th scope="col">{t('notices.when')}</th>
                {canRetry && <th scope="col">{t('notices.decide')}</th>}
              </tr>
            </thead>
            <tbody>
              {detail.deliveries.map((x) => (
                <tr key={x.id}>
                  <td data-label={t('notices.contact')}>
                    {x.contactName} <span className="hint mono">{x.contactHint}</span>
                    <span className="hint block">
                      {x.customerName} · {x.language.toUpperCase()} · {t('notices.revisionN').replace('{n}', String(x.revision))}
                    </span>
                  </td>
                  <td data-label={t('notices.deliveryStatus')}>
                    <span className={`tag tag--flush ${deliveryTag[x.status]}`}>{t(`notices.delivery.${x.status}` as MessageKey)}</span>
                    {x.lastError && <span className="hint block">{x.lastError}</span>}
                    <span className="hint block">{t('notices.attempts').replace('{n}', String(x.attempts))}</span>
                  </td>
                  <td data-label={t('notices.when')}>{when(x.sentAt ?? x.createdAt)}</td>
                  {canRetry && (
                    <td data-label={t('notices.decide')}>
                      {x.revision === last && (x.status === 'failed' || x.status === 'unknown') && (
                        <>
                          {x.status === 'unknown' && (
                            <label className="check">
                              <input
                                type="checkbox"
                                checked={confirmed[x.id] ?? false}
                                onChange={(e) => setConfirmed({ ...confirmed, [x.id]: e.target.checked })}
                              />
                              {t('notices.confirmNotDelivered')}
                            </label>
                          )}
                          <button
                            type="button"
                            className="button-quiet"
                            disabled={busy || (x.status === 'unknown' && !confirmed[x.id])}
                            onClick={() => onRetry(x.id, x.status === 'unknown')}
                          >
                            {t('notices.retry')}
                          </button>
                        </>
                      )}
                    </td>
                  )}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}
