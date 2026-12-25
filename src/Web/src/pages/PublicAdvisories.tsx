// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type ChangeEvent, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as advisoryApi from '../api/publicAdvisories';
import {
  publishedFiles,
  remediations,
  type AdvisoryIssue,
  type AdvisoryOutcome,
  type AdvisoryRelease,
  type AdvisorySettings,
  type AdvisoryState,
  type AdvisoryText,
  type PublicAdvisory,
  type PublicAdvisoryDetail,
  type PublishedFile,
  type Remediation,
} from '../api/publicAdvisories';
import { CopyText } from '../components/CopyText';
import { ShortListSearch } from '../components/ListTools';
import { holds } from '../components/listOrder';
import { Tabs } from '../components/Tabs';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, navigate, useFilters, useSearchParam } from '../router';
import { hasAnyRole } from '../session/SessionProvider';

export type AdvisoriesClient = Pick<
  typeof advisoryApi,
  | 'listAdvisories'
  | 'getAdvisory'
  | 'editAdvisory'
  | 'discardAdvisory'
  | 'prepareAdvisory'
  | 'publishAdvisory'
  | 'downloadPrepared'
  | 'downloadPublished'
  | 'getAdvisorySettings'
  | 'saveAdvisorySettings'
>;

type Load<T> = { kind: 'loading' } | { kind: 'missing' } | { kind: 'failed' } | { kind: 'ready'; value: T };

const stateTag: Record<AdvisoryState, string> = {
  draft: 'tag tag--flush',
  prepared: 'tag tag--flush tag--review',
  published: 'tag tag--flush tag--verified',
};

/** Two builds can share a version label; then the build's identifier tells which one a person includes or leaves out. */
const buildName = (r: AdvisoryRelease, all: AdvisoryRelease[]) =>
  all.some((o) => o.version === r.version && o.releaseId !== r.releaseId) ? `${r.version} (${r.releaseExternalId})` : r.version;

const outcomeTag: Record<AdvisoryOutcome, string> = {
  affected: 'tag tag--flush tag--affected',
  fixed: 'tag tag--flush tag--verified',
  not_affected: 'tag tag--flush',
  unknown: 'tag tag--flush tag--unknown',
};

/** Fingerprints are compared by eye, so they are shown in groups of four as gpg does. */
const grouped = (fingerprint: string) => fingerprint.match(/.{1,4}/g)?.join(' ') ?? fingerprint;

function useErrorText() {
  const { t } = useI18n();
  return (err: unknown) =>
    err instanceof ApiError ? (err.errors ? Object.values(err.errors).flat().join(' ') : (err.detail ?? t('pubadv.failed'))) : t('pubadv.failed');
}

/** The organisation's public advisories (PSCP-100, docs/82). They start from an approved customer notice. */
export function PublicAdvisories({ tenant, client = advisoryApi }: { tenant: Membership; client?: AdvisoriesClient }) {
  const { t, formatDate } = useI18n();
  const [load, setLoad] = useState<Load<{ items: PublicAdvisory[]; settings: AdvisorySettings }>>({ kind: 'loading' });

  useEffect(() => {
    const controller = new AbortController();
    Promise.all([client.listAdvisories(tenant.tenantId, controller.signal), client.getAdvisorySettings(tenant.tenantId, controller.signal)]).then(
      ([items, settings]) => setLoad({ kind: 'ready', value: { items, settings } }),
      () => !controller.signal.aborted && setLoad({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  const [{ q = '' }, setFilters] = useFilters(['q'] as const);
  const items = load.kind === 'ready' ? load.value.items : [];
  const found = items.filter((a) => holds(q, a.title, a.trackingId, a.vulnerabilityId, a.productName));
  return (
    <>
      <header className="page-header">
        <h1>{t('pubadv.title')}</h1>
        <p className="lead">{t('pubadv.lead')}</p>
        <p>
          <Link href="/public-advisories/settings">{t('pubadv.toSettings')}</Link>
        </p>
      </header>
      <section className="panel" aria-labelledby="pubadv-list" aria-busy={load.kind === 'loading'}>
        <h2 id="pubadv-list">{t('pubadv.list')}</h2>
        {load.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {load.kind === 'ready' && !load.value.settings.configured && <p className="notice">{t('pubadv.issue.no_settings')}</p>}
        {load.kind === 'ready' && items.length === 0 && (
          <p className="hint">
            {t('pubadv.none')} <Link href="/customer-notices">{t('notices.title')}</Link>
          </p>
        )}
        <ShortListSearch label={t('pubadv.search')} value={q} rows={items.length} onChange={(value) => setFilters({ q: value })} />
        {items.length > 0 && found.length === 0 && <p className="hint">{t('list.none')}</p>}
        {found.length > 0 && (
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('pubadv.advisory')}</th>
                  <th scope="col">{t('pubadv.vulnerability')}</th>
                  <th scope="col">{t('pubadv.state')}</th>
                  <th scope="col">{t('pubadv.version')}</th>
                  <th scope="col">{t('pubadv.edited')}</th>
                </tr>
              </thead>
              <tbody>
                {found.map((a) => (
                  <tr key={a.id}>
                    <td data-label={t('pubadv.advisory')}>
                      <Link href={`/public-advisories/${a.id}`}>{a.title}</Link>
                      <span className="observation__sub mono">{a.trackingId}</span>
                    </td>
                    <td data-label={t('pubadv.vulnerability')}>
                      <span className="mono break">{a.vulnerabilityId}</span>
                      <span className="observation__sub">{a.productName}</span>
                    </td>
                    <td data-label={t('pubadv.state')}>
                      <span className={stateTag[a.state]}>{t(`pubadv.state.${a.state}`)}</span>
                    </td>
                    <td data-label={t('pubadv.version')}>{a.publishedVersion > 0 ? a.publishedVersion : t('pubadv.notPublished')}</td>
                    <td data-label={t('pubadv.edited')}>
                      <time dateTime={a.editedAt}>{formatDate(new Date(a.editedAt))}</time>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </>
  );
}

const advisoryTabs = ['text', 'publish', 'versions'] as const;

/** One public advisory: the text, the versions it speaks about, preparing, signing and what was published. */
export function PublicAdvisoryPage({ tenant, advisoryId, client = advisoryApi }: { tenant: Membership; advisoryId: string; client?: AdvisoriesClient }) {
  const { t } = useI18n();
  const asked = useSearchParam('tab');
  const [load, setLoad] = useState<Load<PublicAdvisoryDetail>>({ kind: 'loading' });
  const [done, setDone] = useState<MessageKey | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.getAdvisory(tenant.tenantId, advisoryId, controller.signal).then(
      (value) => setLoad({ kind: 'ready', value }),
      (err: unknown) => !controller.signal.aborted && setLoad({ kind: err instanceof ApiError && err.status === 404 ? 'missing' : 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, advisoryId]);

  if (load.kind === 'loading') return <p className="hint">{t('products.loading')}</p>;
  if (load.kind === 'missing')
    return (
      <section className="panel">
        <h1>{t('pubadv.missing')}</h1>
        <Link href="/public-advisories">{t('pubadv.title')}</Link>
      </section>
    );
  if (load.kind === 'failed')
    return (
      <p className="notice" role="alert">
        {t('product.failed')}
      </p>
    );

  const d = load.value;
  const changed = (value: PublicAdvisoryDetail, message: MessageKey) => {
    setLoad({ kind: 'ready', value });
    setDone(message);
    // The files to put on the website are what comes next.
    if (message === 'pubadv.done.published') navigate(`/public-advisories/${advisoryId}?tab=versions`);
  };
  const shared = { tenant, client, detail: d, onChanged: changed };
  // Somebody who only reads has nothing to do about publishing until a document waits.
  const mayPublish = d.prepared !== null || hasAnyRole(tenant, 'administrator', 'security-manager', 'operator');
  const tabs = advisoryTabs.filter((x) => x !== 'publish' || mayPublish);
  const tab = tabs.find((x) => x === asked) ?? 'text';
  return (
    <>
      <header className="page-header">
        <nav aria-label={t('product.breadcrumb')} className="breadcrumb">
          <Link href="/public-advisories">{t('pubadv.title')}</Link>
        </nav>
        <h1 className="mono-title">{d.advisory.trackingId}</h1>
        <p className="lead">{d.advisory.title}</p>
      </header>
      {done && (
        <p className="notice" role="status">
          {t(done)}
        </p>
      )}
      <Facts detail={d} />
      {/* Above the tabs: it stops the publication and is mended in the text. */}
      {mayPublish && d.issues.length > 0 && (
        <div className="notice">
          <p>{t('pubadv.issues')}</p>
          <ul>
            {d.issues.map((i) => (
              <li key={`${i.code}:${i.subject ?? ''}`}>{issueText(i, t)}</li>
            ))}
          </ul>
        </div>
      )}
      <Tabs
        label={d.advisory.trackingId}
        items={tabs.map((x) => ({
          href: x === 'text' ? `/public-advisories/${d.advisory.id}` : `/public-advisories/${d.advisory.id}?tab=${x}`,
          label: t(`pubadv.tab.${x}`),
          current: x === tab,
          count: x === 'versions' ? d.versions.length : undefined,
        }))}
      />
      {/* Both stay in the page behind the other tabs, so what is being written there is not lost. */}
      <div className="tab-panel" hidden={tab !== 'text'}>
        <TextPanel key={`text:${d.advisory.revision}`} {...shared} />
      </div>
      <div className="tab-panel" hidden={tab !== 'publish'}>
        <PublishPanel key={`publish:${d.advisory.revision}`} {...shared} />
      </div>
      {tab === 'versions' && <Versions tenant={tenant} client={client} detail={d} />}
    </>
  );
}

function Facts({ detail: d }: { detail: PublicAdvisoryDetail }) {
  const { t, formatDateTime } = useI18n();
  const { source } = d;
  return (
    <section className="panel" aria-labelledby="pubadv-facts">
      <h2 id="pubadv-facts">{t('pubadv.facts')}</h2>
      <dl className="facts">
        <div>
          <dt>{t('pubadv.state')}</dt>
          <dd>
            <span className={stateTag[d.advisory.state]}>{t(`pubadv.state.${d.advisory.state}`)}</span>
            {d.advisory.publishedVersion > 0 && (
              <span className="hint block">{t('pubadv.publishedVersion').replace('{n}', String(d.advisory.publishedVersion))}</span>
            )}
          </dd>
        </div>
        <div>
          <dt>{t('pubadv.vulnerability')}</dt>
          <dd>
            <span className="mono break">{d.advisory.vulnerabilityId}</span>
            <span className="hint block">
              <Link href={`/products/${d.advisory.productId}`}>{d.advisory.productName}</Link>
            </span>
          </dd>
        </div>
        <div>
          <dt>{t('pubadv.source')}</dt>
          <dd>
            <Link href={`/customer-notices/${d.advisory.noticeId}`}>
              {source.approvedRevision !== null ? t('pubadv.approvedRevision').replace('{n}', String(source.approvedRevision)) : t('pubadv.noApproval')}
            </Link>
            {source.approvedAt && (
              <span className="hint block">
                {source.approvedByName ?? '—'} · {formatDateTime(new Date(source.approvedAt))}
              </span>
            )}
          </dd>
        </div>
        <div>
          <dt>{t('pubadv.language')}</dt>
          <dd>{t(`pubadv.language.${d.advisory.language}`)}</dd>
        </div>
        {d.address && (
          <div className="facts__wide">
            <dt>{t('pubadv.address')}</dt>
            <dd>
              <span className="mono break">{d.address}</span>
            </dd>
          </div>
        )}
      </dl>
      {d.differsFromPublished && d.advisory.state !== 'prepared' && (
        <p className="notice" role="status">
          {t('pubadv.differs')}
        </p>
      )}
    </section>
  );
}

function TextPanel({
  tenant,
  client,
  detail: d,
  onChanged,
}: {
  tenant: Membership;
  client: AdvisoriesClient;
  detail: PublicAdvisoryDetail;
  onChanged: (value: PublicAdvisoryDetail, message: MessageKey) => void;
}) {
  const { t } = useI18n();
  const errorText = useErrorText();
  const canWrite = hasAnyRole(tenant, 'administrator', 'security-manager', 'operator');
  const [text, setText] = useState<AdvisoryText>({
    title: d.text.title,
    description: d.text.description,
    remediation: d.text.remediation,
    remediationText: d.text.remediationText,
    remediationUrl: d.text.remediationUrl,
    leftOutReleases: d.text.leftOutReleases,
    allowedWords: d.text.allowedWords,
  });
  const [words, setWords] = useState(d.text.allowedWords.join('\n'));
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const set = (patch: Partial<AdvisoryText>) => setText((v) => ({ ...v, ...patch }));

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    client
      .editAdvisory(tenant.tenantId, d.advisory.id, d.advisory.revision, {
        ...text,
        remediationUrl: text.remediationUrl?.trim() || null,
        allowedWords: words
          .split('\n')
          .map((w) => w.trim())
          .filter(Boolean),
      })
      .then(
        (value) => onChanged(value, 'pubadv.done.saved'),
        (err: unknown) => {
          setBusy(false);
          setError(errorText(err));
        },
      );
  };

  const toggle = (id: string, shown: boolean) => set({ leftOutReleases: shown ? text.leftOutReleases.filter((r) => r !== id) : [...text.leftOutReleases, id] });

  return (
    <section className="panel" aria-labelledby="pubadv-text">
      <h2 id="pubadv-text">{t('pubadv.text')}</h2>
      <p className="hint">{t('pubadv.textLead')}</p>
      <form className="form" onSubmit={submit}>
        <fieldset className="form form__set" disabled={!canWrite || busy}>
          <label className="field">
            <span>{t('pubadv.text.title')}</span>
            <input required maxLength={200} value={text.title} onChange={(e) => set({ title: e.target.value })} />
          </label>
          <label className="field">
            <span>{t('pubadv.text.description')}</span>
            <textarea required rows={8} maxLength={10000} value={text.description} onChange={(e) => set({ description: e.target.value })} />
          </label>
          <div className="form-row form-row--even">
            <label className="field">
              <span>{t('pubadv.text.remediation')}</span>
              <select value={text.remediation} onChange={(e) => set({ remediation: e.target.value as Remediation })}>
                {remediations.map((r) => (
                  <option key={r} value={r}>
                    {t(`pubadv.remediation.${r}`)}
                  </option>
                ))}
              </select>
            </label>
            <label className="field">
              <span>{t('pubadv.text.remediationUrl')}</span>
              <input
                type="url"
                maxLength={300}
                placeholder="https://"
                value={text.remediationUrl ?? ''}
                onChange={(e) => set({ remediationUrl: e.target.value })}
              />
            </label>
          </div>
          <label className="field">
            <span>{t('pubadv.text.remediationText')}</span>
            <textarea required rows={3} maxLength={4000} value={text.remediationText} onChange={(e) => set({ remediationText: e.target.value })} />
          </label>

          <h3>{t('pubadv.versions')}</h3>
          <p className="hint">{t('pubadv.versionsLead')}</p>
          {d.releases.length > 0 && (
            <div className="table-wrap">
              <table className="table table--stack">
                <thead>
                  <tr>
                    <th scope="col">{t('pubadv.version')}</th>
                    <th scope="col">{t('pubadv.outcome')}</th>
                    <th scope="col">{t('pubadv.basis')}</th>
                    <th scope="col">{t('pubadv.include')}</th>
                  </tr>
                </thead>
                <tbody>
                  {d.releases.map((r) => (
                    <tr key={r.releaseId}>
                      <td data-label={t('pubadv.version')}>
                        <Link href={`/releases/${r.releaseId}`}>{buildName(r, d.releases)}</Link>
                      </td>
                      <td data-label={t('pubadv.outcome')}>
                        <span className={outcomeTag[r.outcome]}>{t(`pubadv.outcome.${r.outcome}`)}</span>
                      </td>
                      <td data-label={t('pubadv.basis')}>{t(`pubadv.basis.${r.basis}`)}</td>
                      <td data-label={t('pubadv.include')}>
                        <label className="check">
                          <input
                            type="checkbox"
                            checked={!text.leftOutReleases.includes(r.releaseId)}
                            onChange={(e) => toggle(r.releaseId, e.target.checked)}
                          />
                          {t('pubadv.includeVersion').replace('{version}', buildName(r, d.releases))}
                        </label>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}

          <label className="field">
            <span>{t('pubadv.text.allowedWords')}</span>
            <textarea rows={2} value={words} onChange={(e) => setWords(e.target.value)} />
          </label>
          <p className="hint">{t('pubadv.text.allowedWordsHint')}</p>
          {canWrite && (
            <span className="actions-row">
              <button type="submit" className="button-secondary">
                {t('pubadv.save')}
              </button>
            </span>
          )}
        </fieldset>
        {d.prepared && canWrite && <p className="hint">{t('pubadv.saveDrops')}</p>}
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
      </form>
    </section>
  );
}

function issueText(issue: AdvisoryIssue, t: (key: MessageKey) => string) {
  const key =
    issue.code === 'customer_data' ? (`pubadv.issue.customer_data.${issue.kind ?? 'customer'}` as MessageKey) : (`pubadv.issue.${issue.code}` as const);
  return t(key).replace('{subject}', issue.subject ?? '');
}

function PublishPanel({
  tenant,
  client,
  detail: d,
  onChanged,
}: {
  tenant: Membership;
  client: AdvisoriesClient;
  detail: PublicAdvisoryDetail;
  onChanged: (value: PublicAdvisoryDetail, message: MessageKey) => void;
}) {
  const { t, formatDateTime } = useI18n();
  const errorText = useErrorText();
  const canWrite = hasAnyRole(tenant, 'administrator', 'security-manager', 'operator');
  const canPublish = hasAnyRole(tenant, 'administrator', 'security-manager');
  const [summary, setSummary] = useState('');
  const [signature, setSignature] = useState('');
  const [read, setRead] = useState(false);
  const [discarding, setDiscarding] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const { id, revision, publishedVersion } = d.advisory;
  const next = publishedVersion + 1;
  const p = d.prepared;

  const run = (work: Promise<unknown>, then: (value: unknown) => void) => {
    setBusy(true);
    setError(null);
    work.then(
      (value) => {
        setBusy(false);
        then(value);
      },
      (err: unknown) => {
        setBusy(false);
        setError(errorText(err));
      },
    );
  };

  const prepare = (e: FormEvent) => {
    e.preventDefault();
    run(client.prepareAdvisory(tenant.tenantId, id, revision, summary.trim() || null), (v) => onChanged(v as PublicAdvisoryDetail, 'pubadv.done.prepared'));
  };

  const publish = (e: FormEvent) => {
    e.preventDefault();
    if (!p) return;
    run(client.publishAdvisory(tenant.tenantId, id, { revision, sha256: p.sha256, signature }), (v) =>
      onChanged(v as PublicAdvisoryDetail, 'pubadv.done.published'),
    );
  };

  const loadSignature = async (e: ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (file) setSignature(file.size > 16384 ? '' : await file.text());
  };

  // Somebody who only reads has nothing to do here until a document waits.
  if (!canWrite && !p) return null;

  const command = `gpg --armor --detach-sign ${d.fileName}`;
  return (
    <section className="panel" aria-labelledby="pubadv-publish">
      <h2 id="pubadv-publish">{t('pubadv.publish.title')}</h2>
      <p className="hint">{t('pubadv.publish.lead')}</p>

      {!p && canWrite && (
        <form className="form" onSubmit={prepare}>
          <label className="field">
            <span>{t(publishedVersion > 0 ? 'pubadv.summary' : 'pubadv.summaryFirst')}</span>
            <input required={publishedVersion > 0} maxLength={300} value={summary} onChange={(e) => setSummary(e.target.value)} />
          </label>
          <span className="actions-row">
            <button type="submit" className="button-primary" disabled={busy || d.issues.length > 0}>
              {t('pubadv.prepare').replace('{n}', String(next))}
            </button>
          </span>
        </form>
      )}

      {p && (
        <>
          <dl className="facts">
            <div>
              <dt>{t('pubadv.version')}</dt>
              <dd>
                {p.version}
                <span className="hint block">{p.summary}</span>
              </dd>
            </div>
            <div>
              <dt>{t('pubadv.preparedAt')}</dt>
              <dd>
                {formatDateTime(new Date(p.preparedAt))}
                <span className="hint block">{p.preparedByName ?? '—'}</span>
              </dd>
            </div>
            <div>
              <dt>{t('pubadv.validUntil')}</dt>
              <dd>{formatDateTime(new Date(p.validUntil))}</dd>
            </div>
            <div className="facts__wide">
              <dt>SHA-256</dt>
              <dd className="mono break">{p.sha256}</dd>
            </div>
          </dl>
          <span className="actions-row">
            {(['html', 'json'] as const).map((kind) => (
              <button
                key={kind}
                type="button"
                className="button-secondary"
                disabled={busy}
                onClick={() => run(client.downloadPrepared(tenant.tenantId, id, kind), () => undefined)}
              >
                {t(kind === 'html' ? 'pubadv.readPage' : 'pubadv.getDocument')}
              </button>
            ))}
          </span>
          {canPublish ? (
            <form className="form" onSubmit={publish}>
              <h3>{t('pubadv.sign')}</h3>
              <p className="hint">{t('pubadv.signLead')}</p>
              <pre className="command">{command}</pre>
              <CopyText text={command} label={t('pubadv.copyCommand')} />
              <label className="field">
                <span>{t('pubadv.signatureFile')}</span>
                <input type="file" accept=".asc,.sig,text/plain" disabled={busy} onChange={(e) => void loadSignature(e)} />
              </label>
              <label className="field">
                <span>{t('pubadv.signature')}</span>
                <textarea
                  required
                  className="mono"
                  rows={5}
                  spellCheck={false}
                  value={signature}
                  placeholder="-----BEGIN PGP SIGNATURE-----"
                  onChange={(e) => setSignature(e.target.value)}
                />
              </label>
              <label className="check">
                <input type="checkbox" checked={read} onChange={(e) => setRead(e.target.checked)} />
                {t('pubadv.confirm')}
              </label>
              <span className="actions-row">
                <button type="submit" className="button-primary" disabled={busy || !read || !signature.trim()}>
                  {t('pubadv.publish').replace('{n}', String(p.version))}
                </button>
              </span>
            </form>
          ) : (
            <p className="hint">{t('pubadv.waiting')}</p>
          )}
        </>
      )}

      {publishedVersion === 0 && canWrite && (
        <span className="actions-row">
          {!discarding && (
            <button type="button" className="button-quiet" disabled={busy} onClick={() => setDiscarding(true)}>
              {t('pubadv.discard')}
            </button>
          )}
          {discarding && (
            <>
              <button
                type="button"
                className="button-secondary"
                disabled={busy}
                onClick={() => run(client.discardAdvisory(tenant.tenantId, id), () => navigate('/public-advisories'))}
              >
                {t('pubadv.discardYes')}
              </button>
              <button type="button" className="button-quiet" disabled={busy} onClick={() => setDiscarding(false)}>
                {t('intake.cancel')}
              </button>
            </>
          )}
        </span>
      )}
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
    </section>
  );
}

const fileNames: Record<PublishedFile, string> = { json: 'JSON', asc: 'ASC', html: 'HTML', sha256: 'SHA-256', sha512: 'SHA-512' };

function Versions({ tenant, client, detail: d }: { tenant: Membership; client: AdvisoriesClient; detail: PublicAdvisoryDetail }) {
  const { t, formatDateTime } = useI18n();
  const [failed, setFailed] = useState(false);
  const save = (version: number, kind: PublishedFile) => {
    setFailed(false);
    client.downloadPublished(tenant.tenantId, d.advisory.id, version, kind).catch(() => setFailed(true));
  };
  return (
    <section className="panel" aria-labelledby="pubadv-versions">
      <h2 id="pubadv-versions">{t('pubadv.publishedVersions')}</h2>
      <p className="hint">{t(d.versions.length > 0 ? 'pubadv.publishedLead' : 'pubadv.noVersions')}</p>
      {d.versions.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('pubadv.version')}</th>
                <th scope="col">{t('pubadv.publishedAt')}</th>
                <th scope="col">{t('pubadv.signedWith')}</th>
                <th scope="col">{t('pubadv.files')}</th>
              </tr>
            </thead>
            <tbody>
              {d.versions.map((v) => (
                <tr key={v.number}>
                  <td data-label={t('pubadv.version')}>
                    {v.number}
                    <span className="observation__sub">{v.summary}</span>
                  </td>
                  <td data-label={t('pubadv.publishedAt')}>
                    <time dateTime={v.publishedAt}>{formatDateTime(new Date(v.publishedAt))}</time>
                    <span className="observation__sub">
                      {v.publishedByName ?? '—'} · {t('pubadv.approvedRevision').replace('{n}', String(v.noticeRevision))}
                    </span>
                  </td>
                  <td data-label={t('pubadv.signedWith')}>
                    <span className="mono break">{grouped(v.signingKeyFingerprint)}</span>
                  </td>
                  <td data-label={t('pubadv.files')}>
                    <span className="actions-row">
                      {publishedFiles.map((kind) => (
                        <button
                          key={kind}
                          type="button"
                          className="button-quiet"
                          aria-label={t('pubadv.getFile').replace('{file}', fileNames[kind]).replace('{n}', String(v.number))}
                          onClick={() => save(v.number, kind)}
                        >
                          {fileNames[kind]}
                        </button>
                      ))}
                    </span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {failed && (
        <p className="notice" role="alert">
          {t('pubadv.failed')}
        </p>
      )}
    </section>
  );
}

/** Who publishes, where the files will be and the public half of the signing key. */
export function PublicAdvisorySettings({ tenant, client = advisoryApi }: { tenant: Membership; client?: AdvisoriesClient }) {
  const { t } = useI18n();
  const [load, setLoad] = useState<Load<AdvisorySettings>>({ kind: 'loading' });
  const [saved, setSaved] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    client.getAdvisorySettings(tenant.tenantId, controller.signal).then(
      (value) => setLoad({ kind: 'ready', value }),
      () => !controller.signal.aborted && setLoad({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  return (
    <>
      <header className="page-header">
        <nav aria-label={t('product.breadcrumb')} className="breadcrumb">
          <Link href="/public-advisories">{t('pubadv.title')}</Link>
        </nav>
        <h1>{t('pubadv.settings.title')}</h1>
        <p className="lead">{t('pubadv.settings.lead')}</p>
      </header>
      {load.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
      {load.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {load.kind === 'ready' && (
        <SettingsForm
          key={load.value.revision}
          tenant={tenant}
          client={client}
          settings={load.value}
          saved={saved}
          onSaved={(value) => {
            setLoad({ kind: 'ready', value });
            setSaved(true);
          }}
        />
      )}
    </>
  );
}

function SettingsForm({
  tenant,
  client,
  settings: s,
  saved,
  onSaved,
}: {
  tenant: Membership;
  client: AdvisoriesClient;
  settings: AdvisorySettings;
  saved: boolean;
  onSaved: (s: AdvisorySettings) => void;
}) {
  const { t, formatDate } = useI18n();
  const errorText = useErrorText();
  const mayChange = hasAnyRole(tenant, 'administrator');
  const [form, setForm] = useState({
    publisherName: s.publisherName ?? tenant.name,
    publisherNamespace: s.publisherNamespace ?? '',
    baseUrl: s.baseUrl ?? '',
    idPrefix: s.idPrefix ?? '',
    contactDetails: s.contactDetails ?? '',
    signingKey: s.signingKey ?? '',
  });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    client
      .saveAdvisorySettings(tenant.tenantId, { ...form, contactDetails: form.contactDetails.trim() || null, revision: s.revision })
      .then(onSaved, (err: unknown) => {
        setBusy(false);
        setError(errorText(err));
      });
  };

  const field = (
    key: 'publisherName' | 'publisherNamespace' | 'baseUrl' | 'idPrefix' | 'contactDetails',
    props: { type?: string; placeholder?: string; max: number; required?: boolean },
  ) => (
    <label className="field">
      <span>{t(`pubadv.settings.${key}`)}</span>
      <input
        type={props.type ?? 'text'}
        required={props.required ?? true}
        maxLength={props.max}
        placeholder={props.placeholder}
        value={form[key]}
        onChange={(e) => setForm((f) => ({ ...f, [key]: e.target.value }))}
      />
    </label>
  );

  return (
    <section className="panel" aria-labelledby="pubadv-settings">
      <h2 id="pubadv-settings">{t('pubadv.settings.publisher')}</h2>
      {!mayChange && <p className="hint">{t('pubadv.settings.readOnly')}</p>}
      <form className="form" onSubmit={submit}>
        <fieldset className="form form__set" disabled={!mayChange || busy}>
          <div className="form-row form-row--even">
            {field('publisherName', { max: 200 })}
            {field('publisherNamespace', { type: 'url', max: 300, placeholder: 'https://example.com' })}
            {field('baseUrl', { type: 'url', max: 300, placeholder: 'https://example.com/advisories/' })}
            {field('idPrefix', { max: 40, placeholder: 'EXAMPLE-SA' })}
          </div>
          {field('contactDetails', { max: 500, required: false, placeholder: 'security@example.com' })}
          <p className="hint">{t('pubadv.settings.publisherHint')}</p>
          <h3>{t('pubadv.settings.key')}</h3>
          <p className="hint">{t('pubadv.settings.keyHint')}</p>
          <label className="field">
            <span>{t('pubadv.settings.signingKey')}</span>
            <textarea
              required
              className="mono"
              rows={6}
              spellCheck={false}
              value={form.signingKey}
              placeholder="-----BEGIN PGP PUBLIC KEY BLOCK-----"
              onChange={(e) => setForm((f) => ({ ...f, signingKey: e.target.value }))}
            />
          </label>
          {mayChange && (
            <span className="actions-row">
              <button type="submit" className="button-primary">
                {t('pubadv.settings.save')}
              </button>
            </span>
          )}
        </fieldset>
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
        {saved && !error && (
          <p className="hint" role="status">
            {t('pubadv.settings.saved')}
          </p>
        )}
      </form>
      {s.signingKeyFingerprint && (
        <dl className="facts">
          <div className="facts__wide">
            <dt>{t('pubadv.settings.fingerprint')}</dt>
            <dd className="mono break">{grouped(s.signingKeyFingerprint)}</dd>
          </div>
          <div>
            <dt>{t('pubadv.settings.owner')}</dt>
            <dd className="break">{s.signingKeyUserIds.join(', ') || '—'}</dd>
          </div>
          <div>
            <dt>{t('pubadv.settings.expires')}</dt>
            <dd>{s.signingKeyExpiresAt ? formatDate(new Date(s.signingKeyExpiresAt)) : t('pubadv.settings.noExpiry')}</dd>
          </div>
        </dl>
      )}
      {s.signingKeyProblem && (
        <p className="notice" role="alert">
          {s.signingKeyProblem}
        </p>
      )}
    </section>
  );
}
