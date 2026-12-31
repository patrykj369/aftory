// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useState } from 'react';
import { ApiError } from '../api/client';
import { everyPage, largestPage } from '../api/everyPage';
import type { Membership } from '../api/identity';
import * as issuesApi from '../api/knownIssues';
import type { KnownIssueContentInput } from '../api/knownIssues';
import * as productsApi from '../api/products';
import { defaultFormClient, IssueContentForm, type IssueFormClient } from '../components/IssueContentForm';
import { draftsOf, IssueReleases, type IssueReleasesClient } from '../components/IssueReleases';
import { Pick as PickOne } from '../components/PickField';
import { StepPanel } from '../components/StepPanel';
import { problemText, useLoaded } from '../components/useLoaded';
import { useI18n } from '../i18n/I18nProvider';
import { Link, navigate, useSearchParam } from '../router';
import { hasAnyRole } from '../session/SessionProvider';
import { canEditRegistry } from './Products';

export type AddKnownIssueClient = Pick<typeof issuesApi, 'getKnownIssue' | 'createKnownIssue' | 'approveKnownIssue'> &
  IssueReleasesClient &
  IssueFormClient &
  Pick<typeof productsApi, 'listProducts'>;

const defaultClient: AddKnownIssueClient = { ...issuesApi, ...defaultFormClient, listProducts: productsApi.listProducts };

const address = '/known-issues/new';

/** A known issue in three steps (docs/114 §9): what happens, which releases, approval. Each is saved; the address brings one back. */
export function AddKnownIssue({ tenant, client = defaultClient }: { tenant: Membership; client?: AddKnownIssueClient }) {
  const { t } = useI18n();
  const issueId = useSearchParam('issueId');
  const approving = useSearchParam('step') === 'approval';
  const canApprove = hasAnyRole(tenant, 'administrator', 'security-manager');
  const [loaded, reload] = useLoaded(
    useCallback(
      (signal: AbortSignal) => (issueId ? client.getKnownIssue(tenant.tenantId, issueId, signal).then((d) => d.issue) : Promise.resolve(null)),
      [client, tenant.tenantId, issueId],
    ),
  );
  const issue = loaded.kind === 'ready' ? loaded.value : null;
  const step = !issueId ? 1 : approving ? 3 : 2;
  const stateOf = (n: number) => (n < step ? 'done' : n === step ? 'current' : 'next') as 'done' | 'current' | 'next';
  const head = (
    <header className="page-header">
      <nav aria-label={t('product.breadcrumb')} className="breadcrumb">
        <Link href="/known-issues">{t('nav.knownIssues')}</Link>
      </nav>
      <h1>{t('issues.add')}</h1>
      <p className="lead">{t('issues.addLead')}</p>
    </header>
  );

  if (!canEditRegistry(tenant))
    return (
      <>
        {head}
        <p className="notice">{t('issues.add.noRole')}</p>
      </>
    );
  const lost = loaded.kind === 'failed' && (
    <p className="notice" role="alert">
      {t(loaded.status === 404 ? 'issues.missing' : 'product.failed')} <Link href={address}>{t('add.startOver')}</Link>
    </p>
  );

  return (
    <>
      {head}
      <StepPanel
        number={1}
        all={3}
        id="issue-add-description"
        title={t('issues.add.description')}
        lead={t('issues.add.descriptionLead')}
        state={stateOf(1)}
        saved={
          issue && (
            <>
              <Link href={`/known-issues/${issue.id}?tab=description`}>
                <span className="mono">{issue.externalId}</span> {issue.content.title}
              </Link>{' '}
              · {issue.product.name}
            </>
          )
        }
      >
        <DescriptionStep tenant={tenant} client={client} />
      </StepPanel>
      <StepPanel number={2} all={3} id="issue-add-releases" title={t('issues.add.releases')} lead={t('issues.add.releasesLead')} state={stateOf(2)}>
        {lost ||
          (issue && (
            <>
              <IssueReleases tenant={tenant} issue={issue} canEdit canApprove={false} client={client} />
              <div>
                <button type="button" className="button-primary" onClick={() => navigate(`${address}?issueId=${issue.id}&step=approval`)}>
                  {t('issues.add.goOn')}
                </button>
              </div>
            </>
          ))}
      </StepPanel>
      <StepPanel number={3} all={3} id="issue-add-approval" title={t('issues.add.approval')} lead={t('issues.add.approvalLead')} state={stateOf(3)}>
        {lost || (issue && <ApprovalStep tenant={tenant} issue={issue} canApprove={canApprove} client={client} onRefused={reload} />)}
      </StepPanel>
    </>
  );
}

function DescriptionStep({ tenant, client }: { tenant: Membership; client: AddKnownIssueClient }) {
  const { t } = useI18n();
  const [productId, setProductId] = useState(useSearchParam('productId') ?? '');
  const [number, setNumber] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [products] = useLoaded(
    useCallback(
      (signal: AbortSignal) => everyPage((c) => client.listProducts(tenant.tenantId, false, c, signal, undefined, largestPage)),
      [client, tenant.tenantId],
    ),
  );

  const save = (content: KnownIssueContentInput) => {
    // These two stand outside the form of the description, so they are checked here.
    if (!productId || !number.trim()) {
      setError(t('issues.add.productAndNumber'));
      return;
    }
    setBusy(true);
    setError(null);
    client.createKnownIssue(tenant.tenantId, { productId, externalId: number.trim(), content }).then(
      (created) => navigate(`${address}?issueId=${created.id}`, { replace: true }),
      (err: unknown) => {
        setBusy(false);
        setError(err instanceof ApiError && err.status === 409 ? t('issues.duplicate') : problemText(err, t('issues.actionFailed')));
      },
    );
  };

  return (
    <>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('base.product')}</span>
          <PickOne
            value={productId}
            required
            all={t('base.chooseProduct')}
            options={products.kind === 'ready' ? products.value.map((p) => ({ value: p.id, label: p.name })) : []}
            onChange={setProductId}
          />
        </label>
        <label className="field">
          <span>{t('issues.number')}</span>
          <input
            className="mono"
            value={number}
            onChange={(e) => setNumber(e.target.value)}
            maxLength={60}
            placeholder="KI-2041"
            autoComplete="off"
            spellCheck={false}
            required
          />
          <span className="hint">{t('issues.numberHint')}</span>
        </label>
      </div>
      <IssueContentForm tenant={tenant} submitLabel={t('add.saveAndGoOn')} busy={busy} onSubmit={save} client={client} />
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
    </>
  );
}

function ApprovalStep({
  tenant,
  issue,
  canApprove,
  client,
  onRefused,
}: {
  tenant: Membership;
  issue: issuesApi.KnownIssue;
  canApprove: boolean;
  client: AddKnownIssueClient;
  onRefused: () => void;
}) {
  const { t } = useI18n();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const approve = async () => {
    setBusy(true);
    setError(null);
    try {
      if (issue.status !== 'approved' || issue.changesWaiting) await client.approveKnownIssue(tenant.tenantId, issue.id, issue.revision);
      const releases = await client.listIssueReleases(tenant.tenantId, issue.id);
      const drafts = draftsOf(releases.items);
      // The server takes at most 200 at once.
      for (let n = 0; n < drafts.length; n += 200) await client.approveIssueAssessments(tenant.tenantId, issue.id, drafts.slice(n, n + 200));
      navigate(`/known-issues/${issue.id}`);
    } catch (err) {
      setError(problemText(err, t('issues.actionFailed')));
      setBusy(false);
      onRefused();
    }
  };

  return (
    <>
      {!canApprove && <p>{t('issues.add.askApproval')}</p>}
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <div className="actions-row">
        {canApprove && (
          <button type="button" className="button-primary" disabled={busy} onClick={() => void approve()}>
            {t('issues.add.approveAll')}
          </button>
        )}
        <Link href={`/known-issues/${issue.id}`} className="button-secondary">
          {t('issues.add.see')}
        </Link>
        <Link href={`${address}?issueId=${issue.id}`}>{t('issues.add.backToReleases')}</Link>
      </div>
    </>
  );
}
