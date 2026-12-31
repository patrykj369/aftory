// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useEffect, useState } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as productsApi from '../api/products';
import type { Product, Release } from '../api/products';
import { ReleaseIssuesPanel } from '../components/KnownIssuePanels';
import { Tabs } from '../components/Tabs';
import { TechnicalDetails } from '../components/TechnicalDetails';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, useSearchParam } from '../router';
import { AssessmentsPanel, type AssessmentsClient } from '../components/AssessmentsPanel';
import { FindingsPanel, type FindingsClient } from '../components/FindingsPanel';
import { TechnicalFileLink } from '../components/TechnicalFileLink';
import { VexPanel } from '../components/VexPanel';
import { hasAnyRole } from '../session/SessionProvider';
import { SbomPanel, type SbomClient } from '../components/SbomPanel';
import { canEditRegistry } from './Products';

type Api = Pick<typeof productsApi, 'getRelease' | 'getProduct'>;

type State = { kind: 'loading' } | { kind: 'missing' } | { kind: 'failed' } | { kind: 'ready'; release: Release; product: Product | null };

/** One immutable release: identity, digest and every artifact with its MVID (FR-011). */
const tabs = ['vulnerabilities', 'issues', 'sbom', 'vex', 'files'] as const;
type Tab = (typeof tabs)[number];

export function ReleaseDetail({
  tenant,
  releaseId,
  client = productsApi,
  sbomClient,
  findingsClient,
  assessmentsClient,
}: {
  tenant: Membership;
  releaseId: string;
  client?: Api;
  sbomClient?: SbomClient;
  findingsClient?: FindingsClient;
  assessmentsClient?: AssessmentsClient;
}) {
  const { t, formatDateTime } = useI18n();
  const asked = useSearchParam('tab');
  const assess = useSearchParam('assess');
  const alertId = useSearchParam('alert');
  const tab: Tab = tabs.find((x) => x === asked) ?? 'vulnerabilities';
  const [state, setState] = useState<State>({ kind: 'loading' });
  const [imports, setImports] = useState(0);
  const imported = useCallback(() => setImports((n) => n + 1), []);

  useEffect(() => {
    const controller = new AbortController();
    client.getRelease(tenant.tenantId, releaseId, controller.signal).then(
      async (release) => {
        const product = await client.getProduct(tenant.tenantId, release.productId, controller.signal).catch(() => null);
        setState({ kind: 'ready', release, product });
      },
      (e: unknown) =>
        !controller.signal.aborted &&
        setState({
          kind: e instanceof ApiError && e.status === 404 ? 'missing' : 'failed',
        }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, releaseId]);

  if (state.kind === 'loading') return <p className="hint">{t('products.loading')}</p>;
  if (state.kind === 'missing' || state.kind === 'failed') {
    return (
      <section className="panel">
        <p className={state.kind === 'failed' ? 'notice' : undefined} role={state.kind === 'failed' ? 'alert' : undefined}>
          {t(state.kind === 'missing' ? 'release.missing' : 'product.failed')}
        </p>
        <Link href="/products">{t('product.back')}</Link>
      </section>
    );
  }

  const { release: r, product } = state;
  return (
    <>
      <header className="page-header">
        <nav aria-label={t('product.breadcrumb')} className="breadcrumb">
          <Link href="/products">{t('products.title')}</Link>
          {product && (
            <>
              <span aria-hidden="true"> / </span>
              <Link href={`/products/${product.id}`}>{product.name}</Link>
            </>
          )}
        </nav>
        <h1 className="mono-title">{r.releaseExternalId}</h1>
        <dl className="facts">
          <div>
            <dt>{t('release.label')}</dt>
            <dd>{r.versionLabel}</dd>
          </div>
          <div>
            <dt>{t('release.registered')}</dt>
            <dd>
              <time dateTime={r.registeredAt}>{formatDateTime(new Date(r.registeredAt))}</time>
            </dd>
          </div>
          <div>
            <dt>{t('release.published')}</dt>
            <dd>{r.publishedAt ? <time dateTime={r.publishedAt}>{formatDateTime(new Date(r.publishedAt))}</time> : '—'}</dd>
          </div>
        </dl>
      </header>

      <Tabs
        label={r.releaseExternalId}
        items={tabs.map((x) => ({
          href: x === 'vulnerabilities' ? `/releases/${r.id}` : `/releases/${r.id}?tab=${x}`,
          label: t(`release.tab.${x}` as MessageKey),
          current: x === tab,
        }))}
      />

      {tab === 'vulnerabilities' && (
        <>
          <AssessmentsPanel
            key={assess}
            tenant={tenant}
            asked={assess}
            alertId={alertId}
            releaseId={r.id}
            canEdit={canEditRegistry(tenant)}
            canApprove={hasAnyRole(tenant, 'security-manager')}
            refresh={imports}
            client={assessmentsClient}
          />

          <FindingsPanel tenant={tenant} releaseId={r.id} canImport={canEditRegistry(tenant)} onImported={imported} client={findingsClient} />
        </>
      )}

      {tab === 'issues' && <ReleaseIssuesPanel tenant={tenant} releaseId={r.id} />}

      {tab === 'sbom' && <SbomPanel tenant={tenant} releaseId={r.id} canImport={canEditRegistry(tenant)} onImported={imported} client={sbomClient} />}

      {tab === 'vex' && <VexPanel tenant={tenant} releaseId={r.id} canImport={canEditRegistry(tenant)} onImported={imported} />}

      {tab === 'files' && (
        <>
          <TechnicalFileLink tenant={tenant} releaseId={r.id} />

          <section className="panel" aria-labelledby="artifacts-title">
            <h2 id="artifacts-title">
              {t('release.artifacts')}
              <span className="count">{r.artifactCount}</span>
            </h2>
            <div className="table-wrap">
              <table className="table table--stack">
                <thead>
                  <tr>
                    <th scope="col">{t('release.file')}</th>
                    <th scope="col">MVID</th>
                    <th scope="col">SHA-256</th>
                  </tr>
                </thead>
                <tbody>
                  {(r.artifacts ?? []).map((a) => (
                    <tr key={a.name}>
                      <td className="mono" data-label={t('release.file')}>
                        {a.name}
                      </td>
                      <td className="mono" data-label="MVID">
                        {a.mvid ?? '—'}
                      </td>
                      <td className="mono break" data-label="SHA-256">
                        {a.digest}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <p className="hint">{t('release.labelNote')}</p>
            <TechnicalDetails
              items={[
                { label: t('release.digest'), value: <span className="mono break">{r.manifestDigest}</span> },
                ...(r.identity ? [{ label: t('release.identityNote'), value: r.identity }] : []),
              ]}
            />
          </section>
        </>
      )}
    </>
  );
}
