// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import type * as baseApi from '../api/installedBase';
import type { Gap, InstallationExposure, InstallationState, NodeVulnerabilityState } from '../api/installedBase';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { LibraryUseLine } from './LibraryUse';

type Api = Pick<typeof baseApi, 'getInstallationExposure'>;

const tones: Record<string, string> = {
  fixed: 'verified',
  not_affected: 'verified',
  affected: 'affected',
  partial: 'review',
  conflict: 'review',
  stale: 'review',
  pending: 'review',
  unknown: 'unknown',
};

/** Tag classes by state (docs/11 "Status"): each tone has its own icon and outline, so the state never rests on colour. */
export const stateTag = (state: InstallationState | NodeVulnerabilityState) => (tones[state] ? `tag tag--${tones[state]}` : 'tag');

/**
 * The state of one vulnerability for this installation and its nodes, and every gap that keeps it from being decided
 * (FR-033, FR-050). Everything shown is computed by the backend; the page only puts it into words.
 */
export function ExposurePanel({ tenant, installationId, client }: { tenant: Membership; installationId: string; client: Api }) {
  const { t, formatDateTime } = useI18n();
  const [vulnerability, setVulnerability] = useState('');
  const [state, setState] = useState<
    { kind: 'idle' } | { kind: 'loading' } | { kind: 'unknown' } | { kind: 'failed' } | { kind: 'ready'; value: InstallationExposure }
  >({ kind: 'idle' });

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    const id = vulnerability.trim();
    if (!id) return;
    setState({ kind: 'loading' });
    try {
      setState({ kind: 'ready', value: await client.getInstallationExposure(tenant.tenantId, installationId, id) });
    } catch (err) {
      setState({ kind: err instanceof ApiError && err.status === 400 ? 'unknown' : 'failed' });
    }
  };

  return (
    <section className="panel" aria-labelledby="exposure-title">
      <h2 id="exposure-title">{t('exposure.title')}</h2>
      <p className="hint">{t('exposure.lead')}</p>
      <form className="form-inline" onSubmit={(e) => void submit(e)}>
        <label className="field">
          <span>{t('exposure.vulnerability')}</span>
          <input
            className="mono"
            value={vulnerability}
            onChange={(e) => setVulnerability(e.target.value)}
            placeholder="CVE-2026-12345"
            maxLength={100}
            spellCheck={false}
            autoComplete="off"
          />
        </label>
        <button type="submit" className="button-secondary" disabled={state.kind === 'loading' || vulnerability.trim() === ''}>
          {t('exposure.check')}
        </button>
      </form>
      {state.kind === 'unknown' && (
        <p className="notice" role="alert">
          {t('exposure.unknownVulnerability')}
        </p>
      )}
      {state.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {state.kind === 'ready' && <ExposureResult exposure={state.value} formatDateTime={formatDateTime} />}
    </section>
  );
}

function ExposureResult({ exposure, formatDateTime }: { exposure: InstallationExposure; formatDateTime: (d: Date) => string }) {
  const { t } = useI18n();
  const nodeGaps = new Map<string, Gap[]>();
  const scopeGaps: Gap[] = [];
  for (const g of exposure.gaps) {
    if (g.nodeId === null) scopeGaps.push(g);
    else nodeGaps.set(g.nodeId, [...(nodeGaps.get(g.nodeId) ?? []), g]);
  }
  return (
    <div className="exposure" aria-live="polite">
      <div className="exposure__verdict">
        <span className="mono">{exposure.vulnerabilityId}</span>
        <span className={stateTag(exposure.state)}>{t(`exposure.state.${exposure.state}` as MessageKey)}</span>
        <Link href={`/vulnerabilities?vulnerabilityId=${encodeURIComponent(exposure.vulnerabilityId)}`} className="exposure__all">
          {t('exposure.allInstallations')}
        </Link>
      </div>
      <p>{t(`exposure.reason.${exposure.reason}` as MessageKey)}</p>
      {exposure.validUntil && (
        <p className="hint">{t('nodeEvidence.validUntil').replace('{time}', formatDateTime(new Date(exposure.validUntil)))}</p>
      )}

      {exposure.libraryUse && (
        <div className="library-use" role="group" aria-label={t('use.titleHere')}>
          <strong>{t('use.titleHere')}</strong>
          {(exposure.libraries ?? []).length > 0 && <span className="hint mono"> {(exposure.libraries ?? []).join(', ')}</span>}
          <div>
            <LibraryUseLine use={exposure.libraryUse} flush />
          </div>
        </div>
      )}

      <h3>
        {t('exposure.gaps')}
        <span className="count">{exposure.gaps.length}</span>
      </h3>
      <p className="hint">{t('exposure.gapsLead')}</p>
      {exposure.gaps.length === 0 && <p className="hint">{t('exposure.noGaps')}</p>}
      {scopeGaps.length > 0 && (
        <ul className="gap-list">
          {scopeGaps.map((g) => (
            <GapItem key={g.id} gap={g} />
          ))}
        </ul>
      )}

      <ul className="exposure-nodes">
        {exposure.nodes
          .filter((n) => n.state !== 'out_of_scope')
          .map((n) => (
            <li key={n.nodeId}>
              <div className="exposure-nodes__head">
                <span className="mono">{n.externalId}</span>
                <span className={stateTag(n.state)}>{t(`exposure.state.${n.state}` as MessageKey)}</span>
                {n.release && (
                  <span className="observation__sub mono">
                    {n.release.externalId} · {n.release.versionLabel}
                  </span>
                )}
              </div>
              {n.libraryUse && exposure.nodes.length > 1 && (
                <div className="library-use--node">
                  <span className="hint">{t('use.column')}:</span> <LibraryUseLine use={n.libraryUse} />
                </div>
              )}
              {n.inputObservationIds.length > 0 && (
                <span className="hint exposure-inputs">
                  {t('exposure.inputs')}{' '}
                  {n.inputObservationIds.map((id, k) => (
                    <span key={id}>
                      {k > 0 && ', '}
                      <Link href={`/evidence/${id}`}>{t('exposure.input').replace('{n}', String(k + 1))}</Link>
                    </span>
                  ))}
                </span>
              )}
              {(nodeGaps.get(n.nodeId) ?? []).length > 0 && (
                <ul className="gap-list">
                  {(nodeGaps.get(n.nodeId) ?? []).map((g) => (
                    <GapItem key={g.id} gap={g} />
                  ))}
                </ul>
              )}
            </li>
          ))}
      </ul>
      <p className="hint exposure__basis">
        {t('exposure.basis')
          .replace('{inputs}', String(exposure.inputObservationIds.length))
          .replace('{policy}', String(exposure.policyRevision))
          .replace('{time}', formatDateTime(new Date(exposure.evaluatedAt)))}
      </p>
    </div>
  );
}

function GapItem({ gap }: { gap: Gap }) {
  const { t } = useI18n();
  return (
    <li>
      {t(`gap.reason.${gap.reason}` as MessageKey)}
      {gap.release && <span className="mono"> {gap.release.externalId}</span>}{' '}
      <span className="hint">
        {t('gap.next')} {t(`gap.resolution.${gap.resolution}` as MessageKey)}
      </span>
    </li>
  );
}
