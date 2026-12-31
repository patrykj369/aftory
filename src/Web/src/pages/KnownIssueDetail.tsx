// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import * as campaignsApi from '../api/campaigns';
import { everyPage, largestPage } from '../api/everyPage';
import type { Membership } from '../api/identity';
import * as baseApi from '../api/installedBase';
import type { Installation } from '../api/installedBase';
import * as issuesApi from '../api/knownIssues';
import {
  issueGroups,
  referenceSystems,
  statementKinds,
  type KnownIssue,
  type KnownIssueContent,
  type KnownIssueDetail as Detail,
  type KnownIssueImpact,
  type KnownIssueInstallation,
  type ReferenceSystem,
  type StatementKind,
} from '../api/knownIssues';
import { AddForm } from '../components/AddForm';
import { rangeText } from '../components/ComponentRanges';
import { ConfirmButton } from '../components/ConfirmButton';
import { CustomerNoticeLink, type NoticeLinkClient } from '../components/CustomerNoticeLink';
import { defaultFormClient, IssueContentForm, type IssueFormClient } from '../components/IssueContentForm';
import { IssueReleases, type IssueReleasesClient } from '../components/IssueReleases';
import { groupLook, IssueResult, IssueSeverityMark, IssueStatusTag, outcomeTags } from '../components/KnownIssueParts';
import { Pick as PickOne } from '../components/PickField';
import { useShown } from '../components/ShowMore';
import { Tabs } from '../components/Tabs';
import { TechnicalDetails } from '../components/TechnicalDetails';
import { problemText, useLoaded } from '../components/useLoaded';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, useFilters, useSearchParam } from '../router';
import { hasAnyRole } from '../session/SessionProvider';
import { canEditRegistry } from './Products';

export type KnownIssueClient = Pick<
  typeof issuesApi,
  | 'getKnownIssue'
  | 'reviseKnownIssue'
  | 'approveKnownIssue'
  | 'withdrawKnownIssue'
  | 'getIssueImpact'
  | 'downloadIssueImpact'
  | 'getIssueHistory'
  | 'listIssueStatements'
  | 'addIssueStatement'
  | 'addIssueReference'
  | 'removeIssueReference'
> &
  IssueReleasesClient &
  IssueFormClient &
  Pick<typeof campaignsApi, 'listCampaigns'> & {
    /** Every installation of the product that is still in use. */
    listProductInstallations: (tenantId: string, productId: string, signal?: AbortSignal) => Promise<Installation[]>;
    listEveryCustomer: (tenantId: string, signal?: AbortSignal) => Promise<{ id: string; name: string }[]>;
  };

const defaultClient: KnownIssueClient = {
  ...issuesApi,
  ...defaultFormClient,
  listCampaigns: campaignsApi.listCampaigns,
  listProductInstallations: (tenantId, productId, signal) =>
    everyPage((c) => baseApi.listInstallations(tenantId, { productId, limit: largestPage }, c, signal)),
  listEveryCustomer: (tenantId, signal) => everyPage((c) => baseApi.listCustomers(tenantId, false, c, signal, undefined, largestPage)),
};

const tabs = ['installations', 'releases', 'description', 'customers', 'history'] as const;
type Tab = (typeof tabs)[number];

/** One fault of a product (docs/114 §9): who has it, in which releases, what customers were told and said. */
export function KnownIssuePage({
  tenant,
  issueId,
  client = defaultClient,
  noticeClient,
}: {
  tenant: Membership;
  issueId: string;
  client?: KnownIssueClient;
  noticeClient?: NoticeLinkClient;
}) {
  const { t } = useI18n();
  const asked = useSearchParam('tab');
  const canEdit = canEditRegistry(tenant);
  const canApprove = hasAnyRole(tenant, 'administrator', 'security-manager');
  const [loaded, reload] = useLoaded(
    useCallback((signal: AbortSignal) => client.getKnownIssue(tenant.tenantId, issueId, signal), [client, tenant.tenantId, issueId]),
  );
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState<MessageKey | null>(null);
  const [withdrawing, setWithdrawing] = useState(false);
  const [reason, setReason] = useState('');

  if (loaded.kind === 'loading') return <p className="hint">{t('products.loading')}</p>;
  if (loaded.kind === 'failed')
    return (
      <p className="notice" role="alert">
        {t(loaded.status === 404 ? 'issues.missing' : 'product.failed')} <Link href="/known-issues">{t('nav.knownIssues')}</Link>
      </p>
    );

  const detail = loaded.value;
  const issue = detail.issue;
  // Nobody is counted before approval, so a draft opens where its next decision is made.
  const tab: Tab = tabs.find((x) => x === asked) ?? (issue.status === 'draft' ? 'releases' : 'installations');

  const run = (request: Promise<unknown>, message: MessageKey) => {
    setBusy(true);
    setError(null);
    setDone(null);
    return request
      .then(
        () => {
          setDone(message);
          return true;
        },
        (err: unknown) => {
          setError(err instanceof ApiError && err.status === 412 ? t('issues.changedMeanwhile') : problemText(err, t('issues.actionFailed')));
          return false;
        },
      )
      .finally(() => {
        setBusy(false);
        reload();
      });
  };

  const withdraw = (e: FormEvent) => {
    e.preventDefault();
    void run(client.withdrawKnownIssue(tenant.tenantId, issue.id, reason.trim()), 'issues.status.withdrawn').then((ok) => ok && setWithdrawing(false));
  };

  return (
    <>
      <header className="page-header campaign-head">
        <div>
          <nav aria-label={t('product.breadcrumb')} className="breadcrumb">
            <Link href="/known-issues">{t('nav.knownIssues')}</Link>
          </nav>
          <h1>
            <span className="mono-title">{issue.externalId}</span> {issue.content.title}
          </h1>
          <p className="campaign-facts">
            <IssueStatusTag issue={issue} />
            <IssueSeverityMark content={issue.content} />
            <span>{t(`issues.category.${issue.content.category}` as MessageKey)}</span>
            <Link href={`/products/${issue.product.id}`}>{issue.product.name}</Link>
          </p>
        </div>
        <div className="actions-row">
          {canApprove && (issue.status !== 'approved' || issue.changesWaiting) && (
            <button
              type="button"
              className="button-primary"
              disabled={busy}
              onClick={() => void run(client.approveKnownIssue(tenant.tenantId, issue.id, issue.revision), 'issues.approved')}
            >
              {t(issue.status === 'withdrawn' ? 'issues.approveAgain' : issue.changesWaiting ? 'issues.approveChanges' : 'issues.approve')}
            </button>
          )}
          {canApprove && issue.status !== 'withdrawn' && !withdrawing && (
            <button type="button" className="button-quiet" onClick={() => setWithdrawing(true)}>
              {t('issues.withdraw')}
            </button>
          )}
        </div>
      </header>

      {issue.status === 'draft' && <p className="notice">{t('issues.draftNotice')}</p>}
      {issue.status === 'approved' && issue.changesWaiting && <p className="notice">{t('issues.changesNotice')}</p>}
      {issue.status === 'withdrawn' && <p className="notice">{t('issues.withdrawnNotice').replace('{reason}', issue.withdrawnReason ?? '')}</p>}
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      {done && !error && (
        <p className="hint" role="status">
          {t(done)}
        </p>
      )}
      {withdrawing && (
        <section className="panel" aria-labelledby="issue-withdraw">
          <h2 id="issue-withdraw">{t('issues.withdraw')}</h2>
          <p className="hint">{t('issues.withdrawLead')}</p>
          <form className="form" onSubmit={withdraw}>
            <label className="field">
              <span>{t('issues.withdrawReason')}</span>
              <input value={reason} onChange={(e) => setReason(e.target.value)} maxLength={1000} required autoFocus />
            </label>
            <div className="actions-row">
              <button type="submit" className="button-danger" disabled={busy || !reason.trim()}>
                {t('issues.withdraw')}
              </button>
              <button type="button" className="button-quiet" onClick={() => setWithdrawing(false)}>
                {t('issues.cancel')}
              </button>
            </div>
          </form>
        </section>
      )}

      <Tabs
        label={issue.externalId}
        items={tabs.map((x) => ({ href: `/known-issues/${issue.id}?tab=${x}`, label: t(`issues.tab.${x}` as MessageKey), current: x === tab }))}
      />

      {tab === 'installations' &&
        (issue.status === 'approved' ? (
          <>
            <Impact tenant={tenant} issue={issue} client={client} />
            <IssueCampaign tenant={tenant} issue={issue} canEdit={canEdit} client={client} />
            <CustomerNoticeLink
              tenant={tenant}
              productId={issue.product.id}
              subject={{ kind: 'known_issue', id: issue.id, identifier: issue.externalId, title: issue.content.title }}
              {...(noticeClient ? { client: noticeClient } : {})}
            />
          </>
        ) : (
          <section className="panel">
            <p className="hint">{t(issue.status === 'withdrawn' ? 'issues.notCountedWithdrawn' : 'issues.notCounted')}</p>
          </section>
        ))}

      {tab === 'releases' && (
        <section className="panel" aria-labelledby="issue-releases">
          <div>
            <h2 id="issue-releases">{t('issues.tab.releases')}</h2>
            <p className="hint">{t('issues.releasesLead')}</p>
          </div>
          <IssueReleases tenant={tenant} issue={issue} canEdit={canEdit} canApprove={canApprove} client={client} onChanged={reload} />
        </section>
      )}

      {tab === 'description' && <Description tenant={tenant} detail={detail} canEdit={canEdit} busy={busy} run={run} client={client} />}
      {tab === 'customers' && <Statements tenant={tenant} issue={issue} canEdit={canEdit} client={client} />}
      {tab === 'history' && <History tenant={tenant} issue={issue} client={client} />}
    </>
  );
}

type Run = (request: Promise<unknown>, message: MessageKey) => Promise<boolean>;

/** Four groups that add up to every installation of the product, each row with its reason (docs/114 §5). */
function Impact({ tenant, issue, client }: { tenant: Membership; issue: KnownIssue; client: KnownIssueClient }) {
  const { t, formatDate, formatDateTime } = useI18n();
  const [filters, setFilters] = useFilters(['group', 'customerId'] as const);
  const { group, customerId } = filters;
  const load = useCallback(
    (signal: AbortSignal) => client.getIssueImpact(tenant.tenantId, issue.id, { group, customerId }, null, signal),
    // Another approved description or decision gives other results.
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [client, tenant.tenantId, issue.id, issue.approvedRevision, issue.updatedAt, group, customerId],
  );
  const [loaded] = useLoaded(load);
  const [next, setNext] = useState<{ of: unknown; items: KnownIssueInstallation[]; cursor: string | null } | null>(null);
  const [customers] = useLoaded(useCallback((signal: AbortSignal) => client.listEveryCustomer(tenant.tenantId, signal), [client, tenant.tenantId]));
  const [exportFailed, setExportFailed] = useState(false);
  const [last, setLast] = useState<KnownIssueImpact | null>(null);
  const first = loaded.kind === 'ready' ? loaded.value : null;
  if (first && first !== last) setLast(first);

  // The counts stay on the screen while another group is read.
  const counts = (first ?? last)?.counts;
  const further = next?.of === first ? next : null;
  const items = first ? [...first.items, ...(further?.items ?? [])] : [];
  const cursor = further ? further.cursor : (first?.nextCursor ?? null);
  const more = () => {
    client.getIssueImpact(tenant.tenantId, issue.id, { group, customerId }, cursor).then(
      (p) => setNext({ of: first, items: [...(further?.items ?? []), ...p.items], cursor: p.nextCursor }),
      () => undefined,
    );
  };
  const total = (of: Record<string, number>) => Object.values(of).reduce((a, b) => a + b, 0);

  return (
    <section className="panel" aria-labelledby="issue-impact" aria-busy={loaded.kind === 'loading'}>
      <div>
        <div className="panel-head">
          <h2 id="issue-impact">{t('issues.tab.installations')}</h2>
          {counts && total(counts.installations) > 0 && (
            <button
              type="button"
              className="button-secondary"
              onClick={() => {
                setExportFailed(false);
                client.downloadIssueImpact(tenant.tenantId, issue.id, { group, customerId }).catch(() => setExportFailed(true));
              }}
            >
              {t('issues.export')}
            </button>
          )}
        </div>
        <p className="hint">{t('issues.impactLead')}</p>
      </div>
      {exportFailed && (
        <p className="notice" role="alert">
          {t('issues.exportFailed')}
        </p>
      )}
      {loaded.kind === 'loading' && !counts && <p className="hint">{t('products.loading')}</p>}
      {loaded.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {counts && total(counts.installations) === 0 && !customerId && <p className="hint">{t('issues.noInstallations')}</p>}
      {counts && (total(counts.installations) > 0 || customerId) && (
        <>
          <div className="count-filters" role="group" aria-label={t('issues.result')}>
            {issueGroups.map((g) => {
              const n = counts.installations[g] ?? 0;
              return (
                <button
                  key={g}
                  type="button"
                  className={`count-filter count-filter--${groupLook[g]}${n === 0 ? ' is-zero' : ''}`}
                  aria-pressed={group === g}
                  onClick={() => setFilters({ group: group === g ? '' : g })}
                >
                  <span className="count-filter__n">{n}</span>
                  {t(`issues.group.${g}` as MessageKey)}
                </button>
              );
            })}
          </div>
          <p className="hint">
            {t('issues.customersLine').replace(
              '{list}',
              issueGroups.map((g) => `${t(`issues.group.${g}` as MessageKey).toLowerCase()} ${counts.customers[g] ?? 0}`).join(', '),
            )}{' '}
            {t('issues.customersHint')}{' '}
            {t('issues.serversLine').replace(
              '{list}',
              issueGroups.map((g) => `${t(`issues.group.${g}` as MessageKey).toLowerCase()} ${counts.nodes[g] ?? 0}`).join(', '),
            )}
          </p>
          {customers.kind === 'ready' && (customers.value.length > 1 || customerId) && (
            <label className="field field--narrow">
              <span>{t('base.customer')}</span>
              <PickOne
                value={customerId ?? ''}
                all={t('issues.allCustomers')}
                options={customers.value.map((c) => ({ value: c.id, label: c.name }))}
                onChange={(value) => setFilters({ customerId: value })}
              />
            </label>
          )}
          {(first ?? last)?.truncated && <p className="notice">{t('issues.truncated')}</p>}
          {first && items.length === 0 && <p className="hint">{t('issues.noRows')}</p>}
        </>
      )}
      {items.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('base.installation')}</th>
                <th scope="col">{t('issues.result')}</th>
                <th scope="col">{t('issues.versions')}</th>
                <th scope="col">{t('issues.evidence')}</th>
              </tr>
            </thead>
            <tbody>
              {items.map((i) => (
                <tr key={i.installationId}>
                  <td data-label={t('base.installation')}>
                    <Link href={`/installations/${i.installationId}`} className="mono">
                      {i.installationExternalId}
                    </Link>
                    <span className="hint observation__sub">
                      {i.customer.name} · {t(`environment.${i.environment}` as MessageKey)}
                    </span>
                  </td>
                  <td data-label={t('issues.result')}>
                    <IssueResult state={i} />
                  </td>
                  <td data-label={t('issues.versions')}>
                    {i.releases.length === 0
                      ? '—'
                      : i.releases.map((r) => (
                          <Link key={r.id} href={`/releases/${r.id}`} className="mono block">
                            {r.versionLabel}
                          </Link>
                        ))}
                  </td>
                  <td data-label={t('issues.evidence')}>
                    {i.observedAt ? <time dateTime={i.observedAt}>{formatDate(new Date(i.observedAt))}</time> : '—'}
                    {i.validUntil && (
                      <span className="hint observation__sub">{t('issues.validUntil').replace('{date}', formatDate(new Date(i.validUntil)))}</span>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {cursor && (
        <div className="show-more">
          <button type="button" className="button-secondary" onClick={more}>
            {t('dash.more')}
          </button>
        </div>
      )}
      {first && (
        <TechnicalDetails
          items={[
            { label: t('details.evaluatedAt'), value: formatDateTime(new Date(first.evaluatedAt)) },
            { label: t('details.policy'), value: first.policyRevision },
            { label: t('issues.descriptionVersion'), value: first.issueRevision },
            { label: t('details.algorithm'), value: <span className="mono">{first.algorithm}</span> },
          ]}
        />
      )}
    </section>
  );
}

/** The campaign that carries the fix out, or the way to start one. */
function IssueCampaign({ tenant, issue, canEdit, client }: { tenant: Membership; issue: KnownIssue; canEdit: boolean; client: KnownIssueClient }) {
  const { t } = useI18n();
  const [loaded] = useLoaded(
    useCallback(
      (signal: AbortSignal) =>
        client
          .listCampaigns(tenant.tenantId, signal)
          .then((l) => l.items.map((c) => c.campaign).filter((c) => c.subject.kind === 'known_issue' && c.subject.id === issue.id)),
      [client, tenant.tenantId, issue.id],
    ),
  );
  if (loaded.kind !== 'ready') return null;
  const running = loaded.value.some((c) => c.status === 'open' || c.status === 'reopened');
  if (loaded.value.length === 0 && !canEdit) return null;
  return (
    <section className="panel" aria-labelledby="issue-campaign">
      <h2 id="issue-campaign">{t('issues.campaign')}</h2>
      {loaded.value.length > 0 && (
        <ul className="plain-list">
          {loaded.value.map((c) => (
            <li key={c.id}>
              <Link href={`/campaigns/${c.id}`}>{c.title}</Link> <span className="hint">{t(`campaign.status.${c.status}` as MessageKey)}</span>
            </li>
          ))}
        </ul>
      )}
      {!running && (
        <p>
          {canEdit && (
            <Link
              className="button-secondary"
              href={`/campaigns?${new URLSearchParams({ knownIssueId: issue.id, issue: issue.externalId, productId: issue.product.id }).toString()}`}
            >
              {t('issues.startCampaign')}
            </Link>
          )}{' '}
          <Link href={`/patch-strategies?${new URLSearchParams({ knownIssueId: issue.id, issue: issue.externalId, productId: issue.product.id }).toString()}`}>
            {t('strategy.compareLink')}
          </Link>
        </p>
      )}
    </section>
  );
}

function Description({
  tenant,
  detail,
  canEdit,
  busy,
  run,
  client,
}: {
  tenant: Membership;
  detail: Detail;
  canEdit: boolean;
  busy: boolean;
  run: Run;
  client: KnownIssueClient;
}) {
  const { t } = useI18n();
  const [editing, setEditing] = useState(false);
  const { issue, waiting, related, relatedElsewhere } = detail;
  const [showWaiting, setShowWaiting] = useState(true);
  const shown = waiting && showWaiting ? waiting : issue.content;
  return (
    <>
      <section className="panel" aria-labelledby="issue-description">
        <div className="panel-head">
          <h2 id="issue-description">{t('issues.tab.description')}</h2>
          {canEdit && !editing && issue.status !== 'withdrawn' && (
            <button type="button" className="button-secondary" onClick={() => setEditing(true)}>
              {t('issues.edit')}
            </button>
          )}
        </div>
        {waiting && !editing && issue.approvedRevision !== null && (
          <div className="segmented" role="group" aria-label={t('issues.tab.description')}>
            {([true, false] as const).map((w) => (
              <button key={String(w)} type="button" className="segmented__option" aria-pressed={showWaiting === w} onClick={() => setShowWaiting(w)}>
                {t(w ? 'issues.changesWaiting' : 'issues.status.approved')}
              </button>
            ))}
          </div>
        )}
        {editing ? (
          <IssueContentForm
            tenant={tenant}
            issueId={issue.id}
            content={waiting ?? issue.content}
            related={related}
            submitLabel={t('issues.saveChanges')}
            busy={busy}
            client={client}
            onCancel={() => setEditing(false)}
            onSubmit={(content) =>
              void run(client.reviseKnownIssue(tenant.tenantId, issue.id, issue.revision, content), 'issues.saved').then((ok) => ok && setEditing(false))
            }
          />
        ) : (
          <Content content={shown} />
        )}
        {!editing && (related.length > 0 || relatedElsewhere > 0) && (
          <div>
            <h3>{t('issues.related')}</h3>
            <ul className="plain-list">
              {related.map((r) => (
                <li key={r.id}>
                  <Link href={`/known-issues/${r.id}`}>
                    <span className="mono">{r.externalId}</span> {r.title}
                  </Link>{' '}
                  <span className="hint">
                    {r.product.name}, {t(`issues.status.${r.status}` as MessageKey).toLowerCase()}
                    {r.waiting && `, ${t('issues.relatedWaiting')}`}
                  </span>
                </li>
              ))}
              {relatedElsewhere > 0 && <li className="hint">{t('issues.relatedElsewhere').replace('{count}', String(relatedElsewhere))}</li>}
            </ul>
          </div>
        )}
      </section>
      <References tenant={tenant} detail={detail} canEdit={canEdit} busy={busy} run={run} client={client} />
    </>
  );
}

function Content({ content: c }: { content: KnownIssueContent }) {
  const { t } = useI18n();
  return (
    <dl className="facts facts--wide">
      <div>
        <dt>{t('issues.symptoms')}</dt>
        <dd className="fault-text">{c.symptoms}</dd>
      </div>
      <div>
        <dt>{t('issues.workaround')}</dt>
        <dd className="fault-text">{c.workaroundText ?? t(`issues.workaround.${c.workaround}` as MessageKey)}</dd>
      </div>
      {(c.conditions.length > 0 || c.conditionNote) && (
        <div>
          <dt>{t('issues.conditions')}</dt>
          <dd>
            {c.conditions.map((x) => (
              <span key={`${x.key}:${x.from ?? ''}:${x.below ?? ''}`} className="block">
                {rangeText(x, t)}
              </span>
            ))}
            {c.conditionNote && <span className="block">{c.conditionNote}</span>}
          </dd>
        </div>
      )}
      {c.componentPurls.length > 0 && (
        <div>
          <dt>{t('issues.component')}</dt>
          <dd>
            {c.componentPurls.map((p) => (
              <span key={p} className="mono block">
                {p}
              </span>
            ))}
          </dd>
        </div>
      )}
      <div>
        <dt>{t('issues.impact')}</dt>
        <dd className="fault-text">{c.businessImpact ?? '—'}</dd>
        <dd className="hint">{t('issues.impactHint')}</dd>
      </div>
    </dl>
  );
}

function References({
  tenant,
  detail: { issue, references },
  canEdit,
  busy,
  run,
  client,
}: {
  tenant: Membership;
  detail: Detail;
  canEdit: boolean;
  busy: boolean;
  run: Run;
  client: KnownIssueClient;
}) {
  const { t } = useI18n();
  const [system, setSystem] = useState<ReferenceSystem>('jira');
  const [key, setKey] = useState('');
  const [url, setUrl] = useState('');
  const submit = (e: FormEvent) => {
    e.preventDefault();
    void run(client.addIssueReference(tenant.tenantId, issue.id, { system, key: key.trim(), url: url.trim() }), 'issues.done').then((ok) => {
      if (!ok) return;
      setKey('');
      setUrl('');
    });
  };
  return (
    <section className="panel" aria-labelledby="issue-references">
      <div>
        <h2 id="issue-references">{t('issues.references')}</h2>
        <p className="hint">{t('issues.referencesHint')}</p>
      </div>
      {references.length === 0 && <p className="hint">{t('issues.referenceNone')}</p>}
      {references.length > 0 && (
        <ul className="campaign-excluded">
          {references.map((r) => (
            <li key={r.id}>
              <span>
                <a href={r.url} target="_blank" rel="noreferrer noopener" className="mono">
                  {r.key}
                </a>{' '}
                <span className="hint">{t(`issues.reference.${r.system}` as MessageKey)}</span>
              </span>
              {canEdit && (
                <ConfirmButton
                  label={t('issues.referenceRemove')}
                  name={`${t('issues.referenceRemove')}: ${r.key}`}
                  question={t('issues.referenceRemoveQuestion').replace('{key}', r.key)}
                  disabled={busy}
                  onConfirm={() => void run(client.removeIssueReference(tenant.tenantId, issue.id, r.id), 'issues.done')}
                />
              )}
            </li>
          ))}
        </ul>
      )}
      {canEdit && (
        <AddForm label={t('issues.referenceAdd')}>
          <form className="form-inline" onSubmit={submit}>
            <label className="field field--narrow">
              <span>{t('issues.reference.system')}</span>
              <select value={system} onChange={(e) => setSystem(e.target.value as ReferenceSystem)}>
                {referenceSystems.map((s) => (
                  <option key={s} value={s}>
                    {t(`issues.reference.${s}` as MessageKey)}
                  </option>
                ))}
              </select>
            </label>
            <label className="field field--narrow">
              <span>{t('issues.reference.key')}</span>
              <input value={key} onChange={(e) => setKey(e.target.value)} maxLength={100} required />
            </label>
            <label className="field">
              <span>{t('issues.reference.url')}</span>
              <input type="url" value={url} onChange={(e) => setUrl(e.target.value)} maxLength={1000} pattern="https://.*" placeholder="https://" required />
            </label>
            <button type="submit" className="button-secondary" disabled={busy}>
              {t('issues.referenceAdd')}
            </button>
          </form>
        </AddForm>
      )}
    </section>
  );
}

/** What customers say; kept apart from what evidence says (docs/114 §7). */
function Statements({ tenant, issue, canEdit, client }: { tenant: Membership; issue: KnownIssue; canEdit: boolean; client: KnownIssueClient }) {
  const { t, formatDate } = useI18n();
  const [loaded, reload] = useLoaded(
    useCallback((signal: AbortSignal) => client.listIssueStatements(tenant.tenantId, issue.id, signal), [client, tenant.tenantId, issue.id]),
  );
  const items = loaded.kind === 'ready' ? loaded.value.items : [];
  const { shown, more } = useShown(items, issue.id);
  if (loaded.kind === 'loading') return <p className="hint">{t('products.loading')}</p>;
  if (loaded.kind === 'failed')
    return (
      <p className="notice" role="alert">
        {t('product.failed')}
      </p>
    );
  const s = loaded.value;
  return (
    <section className="panel" aria-labelledby="issue-statements">
      <div>
        <h2 id="issue-statements">{t('issues.tab.customers')}</h2>
        <p className="hint">{t('issues.statementsLead')}</p>
      </div>
      {s.toReview.length > 0 && (
        <div className="notice notice--action">
          <p>
            {t('issues.toReview')} {s.toReview.map((r) => `${r.customerName}, ${r.installationExternalId}`).join('; ')}.
          </p>
          <Link href={`/known-issues/${issue.id}?tab=releases`} className="button-secondary">
            {t('issues.toReviewOpen')}
          </Link>
        </div>
      )}
      {items.length === 0 && <p className="hint">{t('issues.statementsNone')}</p>}
      {items.length > 0 && (
        <>
          <p>
            {t('issues.statementsNow')
              .replace('{confirmed}', String(s.confirmed))
              .replace('{still}', String(s.stillOccurs))
              .replace('{reported}', String(s.reported))}
          </p>
          <ol className="history">
            {shown.map((x) => (
              <li key={x.id} className="history__item">
                <div className="history__head">
                  <strong>{t(`issues.statement.${x.kind}` as MessageKey)}</strong>
                  <time dateTime={x.statedAt} className="hint">
                    {formatDate(new Date(x.statedAt))}
                  </time>
                </div>
                <p>
                  {x.customerName},{' '}
                  <Link href={`/installations/${x.installationId}`} className="mono">
                    {x.installationExternalId}
                  </Link>
                </p>
                {x.note && <p>{x.note}</p>}
                <p className="hint">
                  {x.source}, {t('issues.statementBy').replace('{name}', x.recordedByName ?? t('issues.someone'))}
                </p>
              </li>
            ))}
          </ol>
          {more}
        </>
      )}
      {canEdit && issue.status !== 'approved' && <p className="hint">{t('issues.statementAfterApproval')}</p>}
      {canEdit && issue.status === 'approved' && <NewStatement tenant={tenant} issue={issue} client={client} onAdded={reload} />}
    </section>
  );
}

function NewStatement({ tenant, issue, client, onAdded }: { tenant: Membership; issue: KnownIssue; client: KnownIssueClient; onAdded: () => void }) {
  const { t } = useI18n();
  const [wanted, setWanted] = useState(false);
  return (
    <details className="add-form" onToggle={(e) => setWanted(e.currentTarget.open || wanted)}>
      <summary className="add-form__summary">
        <span className="add-form__icon" aria-hidden="true" />
        {t('issues.statementAdd')}
      </summary>
      {/* Installations are read only when somebody means to write something down. */}
      {wanted && (
        <div className="add-form__body">
          <StatementForm tenant={tenant} issue={issue} client={client} onAdded={onAdded} />
        </div>
      )}
    </details>
  );
}

function StatementForm({ tenant, issue, client, onAdded }: { tenant: Membership; issue: KnownIssue; client: KnownIssueClient; onAdded: () => void }) {
  const { t } = useI18n();
  const today = new Date().toLocaleDateString('sv');
  const [installationId, setInstallationId] = useState('');
  const [kind, setKind] = useState<StatementKind>('occurrence_reported');
  const [day, setDay] = useState(today);
  const [source, setSource] = useState('');
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [installations] = useLoaded(
    useCallback(
      (signal: AbortSignal) => client.listProductInstallations(tenant.tenantId, issue.product.id, signal),
      [client, tenant.tenantId, issue.product.id],
    ),
  );

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    client
      .addIssueStatement(tenant.tenantId, issue.id, {
        installationId,
        kind,
        statedAt: day === today ? new Date().toISOString() : new Date(`${day}T12:00:00`).toISOString(),
        source: source.trim(),
        note: note.trim() || null,
      })
      .then(
        () => {
          setNote('');
          setSource('');
          setInstallationId('');
          onAdded();
        },
        (err: unknown) => setError(problemText(err, t('issues.actionFailed'))),
      )
      .finally(() => setBusy(false));
  };

  return (
    <form className="form" onSubmit={submit}>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('base.installation')}</span>
          <PickOne
            value={installationId}
            required
            all={t('issues.chooseInstallation')}
            options={installations.kind === 'ready' ? installations.value.map((i) => ({ value: i.id, label: `${i.externalId} (${i.customerName})` })) : []}
            onChange={setInstallationId}
          />
        </label>
        <label className="field">
          <span>{t('issues.statementKind')}</span>
          <select value={kind} onChange={(e) => setKind(e.target.value as StatementKind)}>
            {statementKinds.map((k) => (
              <option key={k} value={k}>
                {t(`issues.statement.${k}` as MessageKey)}
              </option>
            ))}
          </select>
        </label>
      </div>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('issues.statementAt')}</span>
          <input type="date" value={day} max={today} onChange={(e) => setDay(e.target.value)} required />
        </label>
        <label className="field">
          <span>{t('issues.statementSource')}</span>
          <input value={source} onChange={(e) => setSource(e.target.value)} maxLength={200} required />
          <span className="hint">{t('issues.statementSourceHint')}</span>
        </label>
      </div>
      <label className="field">
        <span>{t('issues.statementNote')}</span>
        <textarea value={note} onChange={(e) => setNote(e.target.value)} rows={2} maxLength={1000} />
      </label>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <div>
        <button type="submit" className="button-primary" disabled={busy || !installationId}>
          {t('issues.statementSave')}
        </button>
      </div>
    </form>
  );
}

function History({ tenant, issue, client }: { tenant: Membership; issue: KnownIssue; client: KnownIssueClient }) {
  const { t, formatDateTime } = useI18n();
  const [loaded] = useLoaded(
    useCallback((signal: AbortSignal) => client.getIssueHistory(tenant.tenantId, issue.id, signal), [client, tenant.tenantId, issue.id]),
  );
  const decisions = loaded.kind === 'ready' ? loaded.value.assessments : [];
  const { shown, more } = useShown(decisions, issue.id);
  if (loaded.kind === 'loading') return <p className="hint">{t('products.loading')}</p>;
  if (loaded.kind === 'failed')
    return (
      <p className="notice" role="alert">
        {t('product.failed')}
      </p>
    );
  const line = (key: MessageKey, at: string, name: string | null) =>
    t(key)
      .replace('{time}', formatDateTime(new Date(at)))
      .replace('{name}', name ?? t('issues.someone'));
  return (
    <>
      <section className="panel" aria-labelledby="issue-history-content">
        <h2 id="issue-history-content">{t('issues.historyContent')}</h2>
        {loaded.value.revisions.map((r) => (
          <details key={r.number} className="details">
            <summary>
              {t('issues.revision').replace('{n}', String(r.number))}{' '}
              <span className="hint">
                {line('issues.savedBy', r.createdAt, r.createdBy)}
                {r.approvedAt && `, ${line('issues.approvedBy', r.approvedAt, r.approvedBy)}`}
              </span>
            </summary>
            <p>
              <strong>{r.content.title}</strong> <IssueSeverityMark content={r.content} />
            </p>
            <Content content={r.content} />
          </details>
        ))}
      </section>
      <section className="panel" aria-labelledby="issue-history-releases">
        <h2 id="issue-history-releases">{t('issues.historyReleases')}</h2>
        {decisions.length === 0 && <p className="hint">{t('issues.noHistory')}</p>}
        {decisions.length > 0 && (
          <ol className="history">
            {shown.map(({ assessment: a, versionLabel, createdBy, approvedBy, reviewRequiredBy }) => (
              <li key={a.id} className="history__item">
                <div className="history__head">
                  <Link href={`/releases/${a.releaseId}`} className="mono">
                    {versionLabel}
                  </Link>
                  <span className={outcomeTags[a.outcome]}>{t(`issues.outcome.${a.outcome}` as MessageKey)}</span>
                </div>
                <p>{a.reason}</p>
                <p className="hint">
                  {line('issues.savedBy', a.createdAt, createdBy)}
                  {a.approvedAt && `, ${line('issues.approvedBy', a.approvedAt, approvedBy)}`}
                  {a.reviewReason &&
                    `, ${t('issues.sentBack')
                      .replace('{name}', reviewRequiredBy ?? t('issues.someone'))
                      .replace('{reason}', a.reviewReason)}`}
                </p>
              </li>
            ))}
          </ol>
        )}
        {more}
      </section>
    </>
  );
}
