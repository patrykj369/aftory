// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { Fragment, useEffect, useRef, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as productsApi from '../api/products';
import type { Product, Release } from '../api/products';
import * as technicalApi from '../api/technicalFile';
import {
  alwaysNeeded,
  documentKinds,
  recordedCodes,
  type DocumentForm,
  type DocumentInput,
  type DocumentKind,
  type DocumentScope,
  type DocumentVersion,
  type PackageLanguage,
  type ReadinessItem,
  type ReadinessState,
  type TechnicalDocument,
  type TechnicalFileOverview,
} from '../api/technicalFile';
import { AddForm } from '../components/AddForm';
import { MetricStrip } from '../components/Metric';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { hasAnyRole } from '../session/SessionProvider';

export type TechnicalFileClient = Pick<typeof technicalApi, 'getTechnicalFile' | 'addDocument' | 'downloadDocument' | 'createPackage' | 'downloadPackage'>;

type Load =
  | { kind: 'loading' }
  | { kind: 'missing' }
  | { kind: 'failed' }
  | { kind: 'ready'; value: TechnicalFileOverview; release: Release; product: Product | null };

const stateTag: Record<ReadinessState, string> = {
  ready: 'tag tag--flush tag--verified',
  attention: 'tag tag--flush tag--review',
  missing: 'tag tag--flush tag--unknown',
  not_applicable: 'tag tag--flush',
};

function useErrorText() {
  const { t } = useI18n();
  return (err: unknown) =>
    err instanceof ApiError
      ? err.status === 413
        ? t('techfile.tooLarge')
        : err.errors
          ? Object.values(err.errors).flat().join(' ')
          : (err.detail ?? t('techfile.failed'))
      : t('techfile.failed');
}

function useSize() {
  const { locale } = useI18n();
  return (bytes: number) => {
    const [value, unit] = bytes >= 1024 * 1024 ? [bytes / (1024 * 1024), 'MB'] : [bytes / 1024, 'KB'];
    return `${value.toLocaleString(locale, { maximumFractionDigits: 1, minimumFractionDigits: 0 })} ${unit}`;
  };
}

/** Technical documentation of one release (PSCP-102, docs/83): the readiness list, the documents and the packages. */
export function TechnicalFilePage({
  tenant,
  releaseId,
  client = technicalApi,
  products = productsApi,
}: {
  tenant: Membership;
  releaseId: string;
  client?: TechnicalFileClient;
  products?: Pick<typeof productsApi, 'getRelease' | 'getProduct'>;
}) {
  const { t } = useI18n();
  const [load, setLoad] = useState<Load>({ kind: 'loading' });
  const [done, setDone] = useState<MessageKey | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    Promise.all([
      client.getTechnicalFile(tenant.tenantId, releaseId, controller.signal),
      products.getRelease(tenant.tenantId, releaseId, controller.signal),
    ]).then(
      async ([value, release]) => {
        const product = await products.getProduct(tenant.tenantId, release.productId, controller.signal).catch(() => null);
        if (!controller.signal.aborted) setLoad({ kind: 'ready', value, release, product });
      },
      (err: unknown) => !controller.signal.aborted && setLoad({ kind: err instanceof ApiError && err.status === 404 ? 'missing' : 'failed' }),
    );
    return () => controller.abort();
  }, [client, products, tenant.tenantId, releaseId]);

  if (load.kind === 'loading') return <p className="hint">{t('products.loading')}</p>;
  if (load.kind !== 'ready')
    return (
      <section className="panel">
        <p className={load.kind === 'failed' ? 'notice' : undefined} role={load.kind === 'failed' ? 'alert' : undefined}>
          {t(load.kind === 'missing' ? 'release.missing' : 'product.failed')}
        </p>
        <Link href="/products">{t('product.back')}</Link>
      </section>
    );

  const { value, release, product } = load;
  const changed = (next: TechnicalFileOverview, message: MessageKey) => {
    setLoad({ ...load, value: next });
    setDone(message);
  };
  return (
    <>
      <header className="page-header">
        <nav aria-label={t('product.breadcrumb')} className="breadcrumb">
          <Link href="/products">{t('products.title')}</Link>
          <span aria-hidden="true"> / </span>
          {product && (
            <>
              <Link href={`/products/${product.id}`}>{product.name}</Link>
              <span aria-hidden="true"> / </span>
            </>
          )}
          <Link href={`/releases/${release.id}`}>{release.versionLabel}</Link>
        </nav>
        <h1>{t('techfile.title')}</h1>
        <p className="lead">{t('techfile.lead')}</p>
      </header>
      {done && (
        <p className="notice" role="status">
          {t(done)}
        </p>
      )}
      <Checklist tenant={tenant} overview={value} release={release} />
      <Documents tenant={tenant} client={client} overview={value} onChanged={changed} />
      <Packages
        tenant={tenant}
        client={client}
        overview={value}
        onCreated={(created) => changed({ ...value, packages: [created, ...value.packages] }, 'techfile.done.package')}
      />
    </>
  );
}

function Checklist({ tenant, overview, release }: { tenant: Membership; overview: TechnicalFileOverview; release: Release }) {
  const { t, formatDateTime } = useI18n();
  const { items } = overview;
  const count = (state: ReadinessState) => items.filter((i) => i.state === state).length;
  const recorded = items.filter((i) => (recordedCodes as readonly string[]).includes(i.code));
  const groups: [MessageKey, ReadinessItem[]][] = [
    ['techfile.group.recorded', recorded],
    ['techfile.group.documents', items.filter((i) => !recorded.includes(i))],
  ];
  return (
    <section className="panel" aria-labelledby="techfile-list">
      <h2 id="techfile-list">{t('techfile.list')}</h2>
      <p className="hint">{t('techfile.listLead')}</p>
      <MetricStrip
        label={t('techfile.list')}
        items={[
          { key: 'missing', label: t('techfile.state.missing'), value: count('missing'), of: items.length, attention: 'review' },
          { key: 'attention', label: t('techfile.state.attention'), value: count('attention'), of: items.length, attention: 'review' },
          { key: 'ready', label: t('techfile.state.ready'), value: count('ready'), of: items.length },
          { key: 'not_applicable', label: t('techfile.state.not_applicable'), value: count('not_applicable'), of: items.length },
        ]}
      />
      <p className="hint">
        <time dateTime={overview.evaluatedAt}>{t('techfile.asOf').replace('{time}', formatDateTime(new Date(overview.evaluatedAt)))}</time>
      </p>
      {groups.map(([title, rows]) => (
        <Fragment key={title}>
          <h3>{t(title)}</h3>
          <div className="table-wrap">
            <table className="table table--stack techfile-list">
              <thead>
                <tr>
                  <th scope="col">{t('techfile.point')}</th>
                  <th scope="col">{t('techfile.state')}</th>
                  <th scope="col">{t('techfile.known')}</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((i) => (
                  <tr key={i.code}>
                    <td data-label={t('techfile.point')}>
                      {t(`techfile.item.${i.code}`)}
                      <span className="hint block">
                        {t('techfile.basis').replace('{place}', placeOf(i.reference, t('techfile.annex'), t('techfile.part')))}
                      </span>
                    </td>
                    <td data-label={t('techfile.state')}>
                      <span className={stateTag[i.state]}>{t(`techfile.state.${i.state}`)}</span>
                    </td>
                    <td data-label={t('techfile.known')}>
                      <Reason item={i} />
                      <Where tenant={tenant} item={i} release={release} />
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </Fragment>
      ))}
    </section>
  );
}

const placeOf = (reference: string, annex: string, part: string) => reference.replaceAll('annex', annex).replaceAll('part', part);

function Reason({ item: i }: { item: ReadinessItem }) {
  const { t, formatDate } = useI18n();
  return (
    <>
      {t(`techfile.reason.${i.reason}`)
        .replace('{count}', String(i.count ?? 0))
        .replace('{exploited}', String(i.exploited ?? 0))
        .replace('{date}', i.date ? formatDate(new Date(i.date)) : '—')}
    </>
  );
}

/** The one place where a gap is closed. Only for points that need something and only where the person can do it. */
function Where({ tenant, item: i, release }: { tenant: Membership; item: ReadinessItem; release: Release }) {
  const { t } = useI18n();
  if (i.state !== 'missing' && i.state !== 'attention') return null;
  const target: [string, MessageKey] | null =
    i.code === 'support_period'
      ? [`/products/${release.productId}`, 'techfile.where.support']
      : i.code === 'vulnerability_contact'
        ? hasAnyRole(tenant, 'administrator', 'security-manager')
          ? ['/vulnerability-reports/settings', 'techfile.where.contact']
          : null
        : (recordedCodes as readonly string[]).includes(i.code) && i.code !== 'release_identity'
          ? [`/releases/${release.id}`, 'techfile.where.release']
          : null;
  return (
    target && (
      <Link href={target[0]} className="techfile-where">
        {t(target[1])}
      </Link>
    )
  );
}

function Documents({
  tenant,
  client,
  overview,
  onChanged,
}: {
  tenant: Membership;
  client: TechnicalFileClient;
  overview: TechnicalFileOverview;
  onChanged: (next: TechnicalFileOverview, message: MessageKey) => void;
}) {
  const { t, formatDate } = useI18n();
  const size = useSize();
  const [next, setNext] = useState<string | null>(null);
  const [failed, setFailed] = useState(false);
  const canWrite = hasAnyRole(tenant, 'administrator', 'security-manager', 'operator');

  const save = async (input: DocumentInput) => {
    onChanged(await client.addDocument(tenant.tenantId, overview.releaseId, input), 'techfile.done.document');
    setNext(null);
  };
  const download = (version: DocumentVersion) => {
    setFailed(false);
    client.downloadDocument(tenant.tenantId, version).catch(() => setFailed(true));
  };
  const what = (v: DocumentVersion) => (
    <>
      {v.form === 'link' && v.url ? (
        <a href={v.url} target="_blank" rel="noopener noreferrer" className="break">
          {v.url}
        </a>
      ) : v.form === 'file' ? (
        <button type="button" className="link-button break" onClick={() => download(v)}>
          {v.fileName} ({size(v.fileSize ?? 0)})
        </button>
      ) : (
        t(`techfile.form.${v.form}`)
      )}
      {v.note && <span className="hint block techfile-note">{v.note}</span>}
    </>
  );
  const when = (v: DocumentVersion) => (
    <>
      <time dateTime={v.createdAt}>{formatDate(new Date(v.createdAt))}</time>
      {v.createdByName && <span className="hint block">{v.createdByName}</span>}
    </>
  );

  return (
    <section className="panel" aria-labelledby="techfile-documents">
      <h2 id="techfile-documents">{t('techfile.documents')}</h2>
      <p className="hint">{t('techfile.documentsLead')}</p>
      {canWrite && (
        <AddForm key={overview.documents.length} label={t('techfile.add')}>
          <DocumentFormFields tenant={tenant} overview={overview} onSave={save} />
        </AddForm>
      )}
      {overview.documents.length === 0 ? (
        <p className="hint">{t('techfile.noDocuments')}</p>
      ) : (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('techfile.document')}</th>
                <th scope="col">{t('techfile.content')}</th>
                <th scope="col">{t('techfile.version')}</th>
                <th scope="col">{t('techfile.added')}</th>
                {canWrite && (
                  <th scope="col">
                    <span className="visually-hidden">{t('techfile.newVersion')}</span>
                  </th>
                )}
              </tr>
            </thead>
            <tbody>
              {overview.documents.map((d) => (
                <Fragment key={d.id}>
                  <tr>
                    <td data-label={t('techfile.document')}>
                      {d.current.title}
                      <span className="hint block">
                        {t(`techfile.item.${d.kind}`)} · {t(`techfile.scope.${d.scope}`)}
                      </span>
                    </td>
                    <td data-label={t('techfile.content')}>{what(d.current)}</td>
                    <td data-label={t('techfile.version')}>
                      {d.current.version}
                      {d.current.documentDate && (
                        <span className="hint block">{t('techfile.dated').replace('{date}', formatDate(new Date(`${d.current.documentDate}T12:00:00`)))}</span>
                      )}
                    </td>
                    <td data-label={t('techfile.added')}>{when(d.current)}</td>
                    {canWrite && (
                      <td className="cell-actions">
                        <button
                          type="button"
                          className="button-quiet"
                          aria-expanded={next === d.id}
                          aria-label={`${t('techfile.newVersion')}: ${d.current.title}`}
                          onClick={() => setNext(next === d.id ? null : d.id)}
                        >
                          {t('techfile.newVersion')}
                        </button>
                      </td>
                    )}
                  </tr>
                  {(next === d.id || d.versions.length > 1) && (
                    <tr className="techfile-more">
                      <td colSpan={canWrite ? 5 : 4}>
                        {next === d.id && <DocumentFormFields tenant={tenant} overview={overview} previous={d} onSave={save} />}
                        {d.versions.length > 1 && (
                          <details>
                            <summary>{t('techfile.earlier').replace('{n}', String(d.versions.length - 1))}</summary>
                            <ul className="techfile-versions">
                              {d.versions.slice(1).map((v) => (
                                <li key={v.id}>
                                  <span className="hint">
                                    {t('techfile.versionOf')
                                      .replace('{n}', String(v.version))
                                      .replace('{date}', formatDate(new Date(v.createdAt)))}
                                  </span>{' '}
                                  {what(v)}
                                </li>
                              ))}
                            </ul>
                          </details>
                        )}
                      </td>
                    </tr>
                  )}
                </Fragment>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {failed && (
        <p className="notice" role="alert">
          {t('techfile.downloadFailed')}
        </p>
      )}
    </section>
  );
}

/** A new document, or the next version of <c>previous</c>, which keeps its kind and scope. */
function DocumentFormFields({
  tenant,
  overview,
  previous,
  onSave,
}: {
  tenant: Membership;
  overview: TechnicalFileOverview;
  previous?: TechnicalDocument;
  onSave: (input: DocumentInput) => Promise<void>;
}) {
  const { t } = useI18n();
  const errorText = useErrorText();
  const size = useSize();
  const mayDecide = hasAnyRole(tenant, 'administrator', 'security-manager');
  const firstMissing = documentKinds.find((k) => overview.items.some((i) => i.code === k && i.state === 'missing'));
  const [kind, setKind] = useState<DocumentKind>(previous?.kind ?? firstMissing ?? 'other');
  const [scope, setScope] = useState<DocumentScope>('product');
  const [form, setForm] = useState<DocumentForm>('file');
  const [title, setTitle] = useState(previous?.current.title ?? '');
  const [url, setUrl] = useState('');
  const [note, setNote] = useState('');
  const [date, setDate] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const file = useRef<HTMLInputElement>(null);

  const forms: DocumentForm[] = ['file', 'link'];
  if (mayDecide && !alwaysNeeded.includes(kind)) forms.push('not_applicable');
  if (mayDecide && previous && previous.current.form !== 'withdrawn') forms.push('withdrawn');
  const chosen = forms.includes(form) ? form : 'file';
  const reason = chosen === 'not_applicable' || chosen === 'withdrawn';

  const submit = (e: FormEvent) => {
    e.preventDefault();
    const picked = chosen === 'file' ? file.current?.files?.[0] : undefined;
    if (picked && picked.size > overview.maxFileBytes) {
      setError(t('techfile.tooLarge'));
      return;
    }
    setBusy(true);
    setError(null);
    onSave({
      ...(previous ? { documentId: previous.id } : { kind, scope }),
      form: chosen,
      title: title.trim(),
      note: note.trim(),
      date: reason ? undefined : date,
      url: chosen === 'link' ? url.trim() : undefined,
      file: picked,
    }).catch((err: unknown) => {
      setBusy(false);
      setError(errorText(err));
    });
  };

  return (
    <form className="form" onSubmit={submit}>
      <fieldset className="form form__set" disabled={busy}>
        {!previous && (
          <div className="form-row form-row--even">
            <label className="field">
              <span>{t('techfile.kind')}</span>
              <select value={kind} onChange={(e) => setKind(e.target.value as DocumentKind)}>
                {documentKinds.map((k) => (
                  <option key={k} value={k}>
                    {t(`techfile.item.${k}`)}
                  </option>
                ))}
              </select>
            </label>
            <label className="field">
              <span>{t('techfile.scope')}</span>
              <select value={scope} onChange={(e) => setScope(e.target.value as DocumentScope)}>
                <option value="product">{t('techfile.scope.product')}</option>
                <option value="release">{t('techfile.scope.release')}</option>
              </select>
            </label>
          </div>
        )}
        <div className="form-row form-row--even">
          <label className="field">
            <span>{t('techfile.form')}</span>
            <select value={chosen} onChange={(e) => setForm(e.target.value as DocumentForm)}>
              {forms.map((f) => (
                <option key={f} value={f}>
                  {t(`techfile.form.${f}`)}
                </option>
              ))}
            </select>
          </label>
          <label className="field">
            <span>{t('techfile.documentTitle')}</span>
            <input required maxLength={200} value={title} onChange={(e) => setTitle(e.target.value)} />
          </label>
        </div>
        {chosen === 'file' && (
          <label className="field">
            <span>{t('techfile.file')}</span>
            <input ref={file} type="file" required accept={overview.fileTypes.map((x) => `.${x}`).join(',')} />
            <small className="hint">
              {t('techfile.fileHint').replace('{size}', size(overview.maxFileBytes)).replace('{types}', overview.fileTypes.join(', '))}
            </small>
          </label>
        )}
        {chosen === 'link' && (
          <label className="field">
            <span>{t('techfile.url')}</span>
            <input type="url" required pattern="https://.*" maxLength={500} placeholder="https://" value={url} onChange={(e) => setUrl(e.target.value)} />
            <small className="hint">{t('techfile.urlHint')}</small>
          </label>
        )}
        {!reason && (
          <label className="field field--short">
            <span>{t('techfile.date')}</span>
            <input type="date" value={date} onChange={(e) => setDate(e.target.value)} />
          </label>
        )}
        <label className="field">
          <span>{t(reason ? 'techfile.reasonField' : 'techfile.note')}</span>
          <textarea rows={2} required={reason} maxLength={2000} value={note} onChange={(e) => setNote(e.target.value)} />
        </label>
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
        <div className="actions-row">
          <button type="submit" className="button-primary">
            {t(previous ? 'techfile.saveVersion' : 'techfile.save')}
          </button>
        </div>
      </fieldset>
    </form>
  );
}

function Packages({
  tenant,
  client,
  overview,
  onCreated,
}: {
  tenant: Membership;
  client: TechnicalFileClient;
  overview: TechnicalFileOverview;
  onCreated: (created: technicalApi.TechnicalPackage) => void;
}) {
  const { t, locale, formatDateTime } = useI18n();
  const errorText = useErrorText();
  const size = useSize();
  const [language, setLanguage] = useState<PackageLanguage>(locale === 'pl' ? 'pl' : 'en');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const canWrite = hasAnyRole(tenant, 'administrator', 'security-manager', 'operator');
  const missing = overview.items.filter((i) => i.state === 'missing').length;

  const run = <T,>(work: Promise<T>, then?: (value: T) => void) => {
    setBusy(true);
    setError(null);
    work.then(
      (value) => {
        setBusy(false);
        then?.(value);
      },
      (err: unknown) => {
        setBusy(false);
        setError(errorText(err));
      },
    );
  };

  return (
    <section className="panel" aria-labelledby="techfile-packages">
      <h2 id="techfile-packages">{t('techfile.packages')}</h2>
      <p className="hint">{t('techfile.packagesLead')}</p>
      {canWrite && (
        <>
          <div className="form-inline">
            <label className="field techfile-language">
              <span>{t('techfile.language')}</span>
              <select value={language} onChange={(e) => setLanguage(e.target.value as PackageLanguage)}>
                <option value="en">{t('pubadv.language.en')}</option>
                <option value="pl">{t('pubadv.language.pl')}</option>
              </select>
            </label>
            <button
              type="button"
              className="button-primary"
              disabled={busy}
              onClick={() => run(client.createPackage(tenant.tenantId, overview.releaseId, language), onCreated)}
            >
              {t('techfile.create')}
            </button>
          </div>
          {missing > 0 && <p className="hint">{t('techfile.createWithGaps').replace('{n}', String(missing))}</p>}
        </>
      )}
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      {overview.packages.length === 0 ? (
        <p className="hint">{t('techfile.noPackages')}</p>
      ) : (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('techfile.package')}</th>
                <th scope="col">{t('techfile.gapsThen')}</th>
                <th scope="col">{t('techfile.manifest')}</th>
                <th scope="col">
                  <span className="visually-hidden">{t('techfile.download')}</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {overview.packages.map((p) => (
                <tr key={p.id}>
                  <td data-label={t('techfile.package')}>
                    {t('techfile.packageNumber').replace('{n}', String(p.number))}
                    <span className="hint block">
                      <time dateTime={p.createdAt}>{formatDateTime(new Date(p.createdAt))}</time>
                      {p.createdByName && <> · {p.createdByName}</>}
                    </span>
                    <span className="hint block">
                      {t('techfile.packageFacts')
                        .replace('{files}', String(p.files))
                        .replace('{size}', size(p.size))
                        .replace('{language}', t(`pubadv.language.${p.language}`))}
                    </span>
                  </td>
                  <td data-label={t('techfile.gapsThen')}>
                    {t('techfile.gapsCount').replace('{missing}', String(p.missing)).replace('{attention}', String(p.attention))}
                  </td>
                  <td data-label={t('techfile.manifest')} className="mono break">
                    {p.manifestSha256}
                  </td>
                  <td className="cell-actions">
                    <button
                      type="button"
                      className="button-secondary"
                      disabled={busy}
                      aria-label={`${t('techfile.download')}: ${t('techfile.packageNumber').replace('{n}', String(p.number))}`}
                      onClick={() => run(client.downloadPackage(tenant.tenantId, p))}
                    >
                      {t('techfile.download')}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}
