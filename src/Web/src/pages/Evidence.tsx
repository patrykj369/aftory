// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as impactApi from '../api/impact';
import type { EvidenceDetail } from '../api/impact';
import { explained, flaggedBy, qualityClass } from '../components/observation';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';

type Load = { kind: 'loading' } | { kind: 'missing' } | { kind: 'failed' } | { kind: 'ready'; value: EvidenceDetail };

/** One observation behind a result: what was sent, by which source, and what Aftory made of it (FR-045). Read-only. */
export function Evidence({
  tenant,
  evidenceId,
  client = impactApi,
}: {
  tenant: Membership;
  evidenceId: string;
  client?: Pick<typeof impactApi, 'getEvidence'>;
}) {
  const { t, formatExact } = useI18n();
  const [load, setLoad] = useState<Load>({ kind: 'loading' });

  useEffect(() => {
    const controller = new AbortController();
    client.getEvidence(tenant.tenantId, evidenceId, controller.signal).then(
      (value) => setLoad({ kind: 'ready', value }),
      (e: unknown) => !controller.signal.aborted && setLoad({ kind: e instanceof ApiError && e.status === 404 ? 'missing' : 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, evidenceId]);

  if (load.kind === 'loading') return <p className="hint">{t('products.loading')}</p>;
  if (load.kind !== 'ready') {
    return (
      <p className="notice" role="alert">
        {t(load.kind === 'missing' ? 'evidence.missing' : 'product.failed')}
      </p>
    );
  }

  const { observation: o, source } = load.value;
  const time = (value: string | null) => (value ? <time dateTime={value}>{formatExact(new Date(value))}</time> : '—');
  return (
    <>
      <header className="page-header">
        <p className="hint">{t('evidence.title')}</p>
        <h1 className="mono-title break">{o.eventId}</h1>
        <p className="lead">{t('evidence.lead')}</p>
      </header>
      <section className="panel" aria-labelledby="evidence-what">
        <h2 id="evidence-what">{t('evidence.what')}</h2>
        <dl className="facts">
          <div>
            <dt>{t('observations.event')}</dt>
            <dd>{t(`kind.${o.kind}` as MessageKey)}</dd>
          </div>
          <div>
            <dt>{t('observations.node')}</dt>
            <dd>
              {o.installationId ? (
                <Link href={`/installations/${o.installationId}`} className="mono">
                  {o.installationExternalId} / {o.nodeExternalId}
                </Link>
              ) : (
                <span className="mono">
                  {o.installationExternalId} / {o.nodeExternalId}
                </span>
              )}
            </dd>
          </div>
          <div>
            <dt>{t('evidence.observedAt')}</dt>
            <dd>{time(o.observedAt)}</dd>
          </div>
          <div>
            <dt>{t('observations.received')}</dt>
            <dd>{time(o.receivedAt)}</dd>
          </div>
          <div>
            <dt>{t('evidence.processStartedAt')}</dt>
            <dd>{time(o.processStartedAt)}</dd>
          </div>
          <div>
            <dt>{t('evidence.method')}</dt>
            <dd className="mono break">{o.method ?? '—'}</dd>
          </div>
          <div>
            <dt>{t('evidence.claimed')}</dt>
            <dd className="mono">{o.claimedReleaseExternalId ?? '—'}</dd>
          </div>
        </dl>
      </section>

      <section className="panel" aria-labelledby="evidence-judged">
        <h2 id="evidence-judged">{t('evidence.judged')}</h2>
        <div className="tag-row">
          <span className={o.validation === 'accepted' ? 'tag tag--flush' : 'tag tag--review tag--flush'}>
            {t(`observations.state.${o.validation}` as MessageKey)}
          </span>
          {o.recognition && <span className={qualityClass[o.recognition.quality]}>{t(`quality.${o.recognition.quality}` as MessageKey)}</span>}
        </div>
        {o.recognition?.releaseExternalId && (
          <p>
            {t('recognition.release')
              .replace('{release}', o.recognition.releaseExternalId)
              .replace('{label}', o.recognition.releaseVersionLabel ?? '')}
          </p>
        )}
        {(o.validationReasons.length > 0 || explained(o).length > 0) && (
          <ul className="observation__reasons">
            {o.validationReasons.map((r) => (
              <li key={r}>{t(`observations.reason.${r}` as MessageKey)}</li>
            ))}
            {explained(o).map((r) => (
              <li key={r}>
                {t(`recognition.reason.${r}` as MessageKey)}
                {flaggedBy.has(r) && o.recognition && o.recognition.flaggedArtifacts.length > 0 && (
                  <>
                    {' '}
                    <span className="mono">{o.recognition.flaggedArtifacts.join(', ')}</span>
                  </>
                )}
              </li>
            ))}
          </ul>
        )}
        <p className="hint exposure__basis">
          {t('evidence.basis')
            .replace('{trust}', String(o.sourceTrustRevision))
            .replace('{policy}', String(o.policyRevision))
            .replace('{algorithm}', o.recognition?.algorithm ?? '—')}
        </p>
      </section>

      <section className="panel" aria-labelledby="evidence-source">
        <h2 id="evidence-source">{t('evidence.source')}</h2>
        <p>
          <strong>{source.name}</strong> · {t(`sources.type.${source.type}` as MessageKey)} · {t(`sources.state.${source.status}` as MessageKey)}
        </p>
        {source.status !== 'active' && <p className="notice">{t('evidence.sourceNotActive')}</p>}
      </section>
    </>
  );
}
