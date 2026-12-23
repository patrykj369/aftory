// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useState } from 'react';
import type { CustomerView, Impact, ImpactRow, ViewFile, ViewRelease } from '../api/customerView';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';

const impactTag: Record<Impact, string> = {
  affected: 'tag tag--flush tag--affected',
  fixed: 'tag tag--flush tag--verified',
  not_affected: 'tag tag--flush tag--verified',
  not_confirmed: 'tag tag--flush tag--unknown',
};

/** What the reader should see first: an affected installation before an unclear one before a settled one. */
const order: Impact[] = ['affected', 'not_confirmed', 'fixed', 'not_affected'];

function ImpactSummary({ rows }: { rows: ImpactRow[] }) {
  const { t } = useI18n();
  if (rows.length === 0) return <span className="tag tag--flush">{t('cview.noInstallation')}</span>;
  return (
    <>
      {order
        .map((impact) => ({ impact, count: rows.filter((r) => r.impact === impact).length }))
        .filter((x) => x.count > 0)
        .map(({ impact, count }) => (
          <span key={impact} className={impactTag[impact]}>
            {t(`cview.impact.${impact}` as MessageKey)}
            {rows.length > 1 && `: ${count}`}
          </span>
        ))}
    </>
  );
}

function ImpactList({ rows }: { rows: ImpactRow[] }) {
  const { t, formatDate } = useI18n();
  if (rows.length === 0) return null;
  return (
    <div>
      <h4>{t('cview.now')}</h4>
      <ul className="plain-list cview__impacts">
        {rows.map((r) => (
          <li key={r.installationExternalId}>
            <span className="mono">{r.installationExternalId}</span>
            <span className={impactTag[r.impact]}>{t(`cview.impact.${r.impact}` as MessageKey)}</span>
            {r.impact !== 'not_confirmed' && r.validUntil && (
              <span className="hint">{t('cview.evidenceUntil').replace('{date}', formatDate(new Date(r.validUntil)))}</span>
            )}
          </li>
        ))}
      </ul>
    </div>
  );
}

/**
 * What one customer sees about itself (PSCP-103, docs/84 §3): the page behind a link and the preview in the app are this
 * same content. Without `onDownload` files are only named.
 */
export function CustomerViewContent({ view, onDownload }: { view: CustomerView; onDownload?: (release: ViewRelease, file: ViewFile) => Promise<void> }) {
  const { t, locale, formatDate } = useI18n();
  const [failed, setFailed] = useState(false);
  const messages = [
    ...view.notices.map((n) => ({
      key: `n:${n.vulnerability}:${n.product}`,
      at: n.sentAt,
      title: n[locale].subject,
      sub: t(n.followUp ? 'cview.updated' : 'cview.sent'),
      product: n.product,
      vulnerability: n.vulnerability,
      rows: n.installations,
      body: (
        <div>
          <h4>{t('cview.text')}</h4>
          <p className="cview__text">{n[locale].body}</p>
        </div>
      ),
    })),
    ...view.advisories.map((a) => ({
      key: `a:${a.trackingId}`,
      at: a.releasedAt,
      title: a.title,
      sub: t('cview.published'),
      product: a.product,
      vulnerability: a.vulnerability,
      rows: a.installations,
      body: (
        <p>
          <a href={a.url} target="_blank" rel="noreferrer" lang={a.language}>
            {t('cview.readAdvisory').replace('{id}', a.trackingId)}
          </a>
        </p>
      ),
    })),
  ].sort((x, y) => y.at.localeCompare(x.at));
  const documents = view.releases.filter((r) => r.sbomFormat !== null || r.vexStatements !== null);
  const hasVex = documents.some((r) => r.vexStatements !== null);

  const get = (release: ViewRelease, file: ViewFile) => {
    setFailed(false);
    onDownload?.(release, file).catch(() => setFailed(true));
  };
  const fileButton = (release: ViewRelease, file: ViewFile, label: string) =>
    onDownload ? (
      <button type="button" className="link-button" onClick={() => get(release, file)} aria-label={`${label}, ${release.product} ${release.version}`}>
        {label}
      </button>
    ) : (
      <span>{label}</span>
    );

  return (
    <>
      <section className="panel" aria-labelledby="cview-notices">
        <h2 id="cview-notices">
          {t('cview.notices')}
          <span className="count">{messages.length}</span>
        </h2>
        {messages.length === 0 && <p className="hint">{t('cview.noNotices').replace('{organisation}', view.organisation)}</p>}
        {messages.map((m) => (
          <details key={m.key} className="cview__notice">
            <summary>
              <span className="cview__notice-title">{m.title}</span>
              <span className="cview__notice-tags">
                <ImpactSummary rows={m.rows} />
              </span>
              <span className="hint">
                {m.product}, <span className="mono">{m.vulnerability}</span>, {m.sub} <time dateTime={m.at}>{formatDate(new Date(m.at))}</time>
              </span>
            </summary>
            <div className="cview__notice-body">
              <ImpactList rows={m.rows} />
              {m.body}
            </div>
          </details>
        ))}
        {messages.length > 0 && <p className="hint">{t('cview.impactHint')}</p>}
      </section>

      <section className="panel" aria-labelledby="cview-installations">
        <h2 id="cview-installations">
          {t('cview.installations')}
          <span className="count">{view.installationsTotal}</span>
        </h2>
        {view.installations.length === 0 && <p className="hint">{t('cview.noInstallations')}</p>}
        {view.installations.length > 0 && (
          <div className="table-wrap">
            <table className="table table--stack">
              <caption className="visually-hidden">{t('cview.installations')}</caption>
              <thead>
                <tr>
                  <th scope="col">{t('cview.installation')}</th>
                  <th scope="col">{t('cview.product')}</th>
                  <th scope="col">{t('cview.version')}</th>
                  <th scope="col">{t('cview.support')}</th>
                </tr>
              </thead>
              <tbody>
                {view.installations.map((i) => (
                  <tr key={i.externalId}>
                    <td data-label={t('cview.installation')}>
                      <span className="mono">{i.externalId}</span>
                      <span className="observation__sub">{t(`environment.${i.environment}` as MessageKey)}</span>
                    </td>
                    <td data-label={t('cview.product')}>{i.product}</td>
                    <td data-label={t('cview.version')}>
                      {i.versions.length > 0 ? i.versions.join(', ') : t('cview.versionUnknown')}
                      {i.versions.length > 0 && i.nodesNotConfirmed > 0 && (
                        <span className="observation__sub">
                          {t('cview.partlyConfirmed')
                            .replace('{n}', String(i.nodes - i.nodesNotConfirmed))
                            .replace('{of}', String(i.nodes))}
                        </span>
                      )}
                    </td>
                    <td data-label={t('cview.support')}>
                      {i.support === 'eol' ? (
                        <span className="tag tag--flush tag--review">{t('cview.support.eol')}</span>
                      ) : i.support === 'supported' ? (
                        i.supportUntil ? (
                          t('cview.supportUntil').replace('{date}', formatDate(new Date(i.supportUntil)))
                        ) : (
                          t('cview.support.supported')
                        )
                      ) : (
                        t('cview.support.unknown')
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {view.installationsTotal > view.installations.length && (
          <p className="hint">
            {t('cview.moreInstallations').replace('{n}', String(view.installations.length)).replace('{of}', String(view.installationsTotal))}
          </p>
        )}
        {view.installations.length > 0 && <p className="hint">{t('cview.versionHint').replace('{organisation}', view.organisation)}</p>}
      </section>

      {documents.length > 0 && (
        <section className="panel" aria-labelledby="cview-documents">
          <h2 id="cview-documents">{t('cview.documents')}</h2>
          {failed && (
            <p className="notice" role="alert">
              {t('cview.downloadFailed')}
            </p>
          )}
          <div className="table-wrap">
            <table className="table table--stack">
              <caption className="visually-hidden">{t('cview.documents')}</caption>
              <thead>
                <tr>
                  <th scope="col">{t('cview.version')}</th>
                  <th scope="col">{t('cview.sbom')}</th>
                  {hasVex && <th scope="col">{t('cview.vex')}</th>}
                </tr>
              </thead>
              <tbody>
                {documents.map((r) => (
                  <tr key={r.id}>
                    <td data-label={t('cview.version')}>
                      {r.product} {r.version}
                    </td>
                    <td data-label={t('cview.sbom')}>
                      {r.sbomFormat ? fileButton(r, 'sbom', r.sbomFormat.startsWith('spdx') ? 'SPDX' : 'CycloneDX') : t('cview.none')}
                    </td>
                    {hasVex && (
                      <td data-label={t('cview.vex')}>
                        {r.vexStatements ? (
                          <span className="cview__files">
                            {fileButton(r, 'openvex', 'OpenVEX')}
                            {fileButton(r, 'cyclonedx', 'CycloneDX')}
                          </span>
                        ) : (
                          t('cview.none')
                        )}
                      </td>
                    )}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {hasVex && <p className="hint">{t('cview.vexHint').replace('{organisation}', view.organisation)}</p>}
        </section>
      )}
    </>
  );
}
