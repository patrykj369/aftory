// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import * as fleetApi from '../api/fleet';
import type { AdoptionGroup } from '../api/fleet';
import type { Membership } from '../api/identity';
import { supportTag } from '../components/ReleaseLifecycle';
import { useI18n } from '../i18n/I18nProvider';
import { Link } from '../router';

type Load = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; adoption: AdoptionGroup[] };

/** Which releases really run at customers, per product and channel (FR-025, PSCP-048, docs/44). */
export function Versions({ tenant, client = fleetApi }: { tenant: Membership; client?: Pick<typeof fleetApi, 'getFleet'> }) {
  const { t } = useI18n();
  const [load, setLoad] = useState<Load>({ kind: 'loading' });

  useEffect(() => {
    const controller = new AbortController();
    client.getFleet(tenant.tenantId, { limit: 1 }, controller.signal).then(
      (fleet) => setLoad({ kind: 'ready', adoption: fleet.adoption }),
      () => !controller.signal.aborted && setLoad({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  return (
    <>
      <header className="page-header">
        <h1>{t('nav.versions')}</h1>
        <p className="lead">{t('dash.adoptionLead')}</p>
      </header>
      {load.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
      {load.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {load.kind === 'ready' && <AdoptionPanel groups={load.adoption} />}
    </>
  );
}

/** Releases in use per product channel; nodes without current evidence stay in the bar as their own share. */
function AdoptionPanel({ groups: adoption }: { groups: AdoptionGroup[] }) {
  const { t, formatDate } = useI18n();
  const pct = (n: number, of: number) => (of === 0 ? 0 : Math.round((n / of) * 1000) / 10);
  return (
    <section className="panel" aria-labelledby="dash-adoption">
      <h2 id="dash-adoption">{t('dash.adoption')}</h2>
      {adoption.length === 0 && <p className="hint">{t('dash.empty')}</p>}
      {adoption.map((g) => {
        const unknown = g.nodesInScope - g.nodesKnown;
        return (
          <div key={`${g.product.id}:${g.channel ?? ''}`} className="adoption">
            <h3 className="subhead">
              <Link href={`/products/${g.product.id}`}>{g.product.name}</Link>
              <span className="hint"> · {g.channel ? t('dash.channel').replace('{name}', g.channel) : t('dash.noPolicy')}</span>
            </h3>
            <p className="hint">
              {t('dash.adoptionFacts')
                .replace('{installations}', String(g.installations))
                .replace('{known}', String(g.nodesKnown))
                .replace('{nodes}', String(g.nodesInScope))}
              {g.updateDeadline && ` ${t('dash.deadline').replace('{date}', formatDate(new Date(g.updateDeadline)))}.`}
            </p>
            <ul className="adoption__list">
              {g.releases.map((r) => (
                <li key={r.release.id}>
                  <span className="adoption__name">
                    <Link href={`/releases/${r.release.id}`} className="mono">
                      {r.release.releaseExternalId}
                    </Link>{' '}
                    <span className="hint">{r.release.versionLabel}</span>
                    {r.recommended && <span className="tag tag--flush tag--info">{t('dash.recommended')}</span>}
                    {r.supportState === 'eol' && <span className={supportTag.eol}>{t('support.state.eol')}</span>}
                  </span>
                  <span className="adoption__bar" aria-hidden="true">
                    <span style={{ width: `${pct(r.nodes, g.nodesInScope)}%` }} />
                  </span>
                  <span className="adoption__n">
                    {t('dash.nodesOf')
                      .replace('{count}', String(r.nodes))
                      .replace('{pct}', String(pct(r.nodes, g.nodesInScope)))}
                  </span>
                </li>
              ))}
              {unknown > 0 && (
                <li className="adoption__unknown">
                  <span className="adoption__name">{t('dash.unknownNodes')}</span>
                  <span className="adoption__bar adoption__bar--unknown" aria-hidden="true">
                    <span style={{ width: `${pct(unknown, g.nodesInScope)}%` }} />
                  </span>
                  <span className="adoption__n">
                    {t('dash.nodesOf')
                      .replace('{count}', String(unknown))
                      .replace('{pct}', String(pct(unknown, g.nodesInScope)))}
                  </span>
                </li>
              )}
            </ul>
          </div>
        );
      })}
    </section>
  );
}
