// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import type { Membership } from '../api/identity';
import * as productsApi from '../api/products';
import type { ReleaseDiscovery } from '../api/products';
import { useI18n } from '../i18n/I18nProvider';
import { Link } from '../router';
import { shortDigest } from './ProductDetail';

export type DiscoveryClient = Pick<typeof productsApi, 'discoverReleases'>;

type Load = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: ReleaseDiscovery };

const windows = [7, 30, 90];

/**
 * Builds seen running at customers that match no registered release (PSCP-064). Aftory never registers a release from
 * what it saw; the panel says what runs, where, and how close it is to a known release, so a person can register it.
 */
export function ReleaseDiscoveryPanel({ tenant, productId, client = productsApi }: { tenant: Membership; productId: string; client?: DiscoveryClient }) {
  const { t, formatDateTime } = useI18n();
  const [days, setDays] = useState(30);
  const [load, setLoad] = useState<Load>({ kind: 'loading' });

  useEffect(() => {
    const controller = new AbortController();
    client.discoverReleases(tenant.tenantId, productId, days, controller.signal).then(
      (value) => setLoad({ kind: 'ready', value }),
      () => !controller.signal.aborted && setLoad({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, productId, days]);

  return (
    <section className="panel" aria-labelledby="discovery-title" aria-busy={load.kind === 'loading'}>
      <div>
        <h2 id="discovery-title">
          {t('discovery.title')}
          {load.kind === 'ready' && <span className="count">{load.value.items.length}</span>}
        </h2>
        <p className="hint">{t('discovery.lead')}</p>
      </div>
      <label className="field field--narrow">
        <span>{t('discovery.window')}</span>
        <select value={days} onChange={(e) => setDays(Number(e.target.value))}>
          {windows.map((d) => (
            <option key={d} value={d}>
              {t('discovery.days').replace('{n}', String(d))}
            </option>
          ))}
        </select>
      </label>
      {load.kind === 'failed' && <p className="hint">{t('discovery.failed')}</p>}
      {load.kind === 'ready' && load.value.items.length === 0 && <p className="hint">{t('discovery.none')}</p>}
      {load.kind === 'ready' && load.value.truncated && <p className="hint">{t('discovery.truncated').replace('{n}', String(load.value.scanned))}</p>}
      {load.kind === 'ready' && load.value.items.length > 0 && (
        <ul className="discovery-list">
          {load.value.items.map((b) => (
            <li key={b.fingerprint} className="discovery-build">
              <div className="campaign-task__head">
                <strong className="mono">{shortDigest(b.fingerprint)}</strong>
                {b.registeredAs ? (
                  <span className="status status-ok">{t('discovery.registeredAs').replace('{release}', b.registeredAs)}</span>
                ) : (
                  <span className="status status-review">{t('discovery.unregistered')}</span>
                )}
              </div>
              <p className="hint">
                {t('discovery.seen')
                  .replace('{nodes}', String(b.nodes))
                  .replace('{current}', String(b.currentOnNodes))
                  .replace('{observations}', String(b.observations))
                  .replace('{first}', formatDateTime(new Date(b.firstSeenAt)))
                  .replace('{last}', formatDateTime(new Date(b.lastSeenAt)))}
              </p>
              <p>
                <span className="hint">{t('discovery.installations')} </span>
                {b.installations.join(', ')}
              </p>
              {b.claimedReleaseExternalIds.length > 0 && (
                <p>
                  <span className="hint">{t('discovery.claimed')} </span>
                  <span className="mono">{b.claimedReleaseExternalIds.join(', ')}</span>
                </p>
              )}
              {b.closest && (
                <p>
                  <span className="hint">
                    {t('discovery.closest')
                      .replace('{release}', b.closest.releaseExternalId)
                      .replace('{matching}', String(b.closest.matching))
                      .replace('{total}', String(b.closest.total))}{' '}
                  </span>
                  {b.closest.differing.length > 0 && <span className="mono">{b.closest.differing.join(', ')}</span>}
                </p>
              )}
              <details>
                <summary>{t('discovery.artifacts').replace('{n}', String(b.artifacts.length))}</summary>
                <ul className="change-list">
                  {b.artifacts.map((a) => (
                    <li key={a.name}>
                      <span className="mono">{a.name}</span>
                      <span className="hint block mono">{a.mvid ? `MVID ${a.mvid}` : a.digest ? `SHA-256 ${shortDigest(a.digest)}` : '—'}</span>
                    </li>
                  ))}
                </ul>
              </details>
              <p className="hint">
                {t(b.registeredAs ? 'discovery.nextMeasurement' : 'discovery.howToRegister')}{' '}
                <Link href={`/evidence/${b.latestObservationId}`}>{t('discovery.openObservation')}</Link>
              </p>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}
