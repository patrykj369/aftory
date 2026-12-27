// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as vulnerabilitiesApi from '../api/vulnerabilities';
import type { IdentityConfirmation, LinkedVulnerability, VulnerabilityIdentity } from '../api/vulnerabilities';
import { useI18n } from '../i18n/I18nProvider';
import { hasAnyRole, isLimited } from '../session/SessionProvider';
import { LinkedIdentifiers } from './LinkedIdentifiers';

export type IdentityClient = Pick<typeof vulnerabilitiesApi, 'getVulnerabilityIdentity' | 'confirmVulnerabilityIdentity' | 'revokeVulnerabilityIdentity'>;

const minReason = 10;

/**
 * Whether other identifiers are the same vulnerability (PSCP-121). Aftory only suggests what a source links; a person with
 * the right role confirms it with a reason, and can take it back. Shown only when there is another identifier to talk about.
 */
export function IdentityPanel({
  tenant,
  vulnerabilityId,
  linked,
  onChanged,
  client = vulnerabilitiesApi,
}: {
  tenant: Membership;
  vulnerabilityId: string;
  linked: LinkedVulnerability[] | undefined;
  onChanged: () => void;
  client?: IdentityClient;
}) {
  const { t, formatDate } = useI18n();
  const [identity, setIdentity] = useState<VulnerabilityIdentity | null>(null);
  const [asking, setAsking] = useState<{ confirm: string } | { revoke: IdentityConfirmation } | null>(null);
  const known = (linked?.length ?? 0) > 0;

  useEffect(() => {
    if (!known) return;
    const controller = new AbortController();
    client.getVulnerabilityIdentity(tenant.tenantId, vulnerabilityId, controller.signal).then(setIdentity, () => undefined);
    return () => controller.abort();
  }, [client, tenant.tenantId, vulnerabilityId, known]);

  if (!known) return null;
  const canDecide = hasAnyRole(tenant, 'administrator', 'security-manager') && !isLimited(tenant);
  const done = (next: VulnerabilityIdentity) => {
    setIdentity({ ...next, vulnerabilityId });
    setAsking(null);
    onChanged();
  };
  const inForce = identity?.confirmations.filter((c) => !c.revokedAt) ?? [];
  const revoked = identity?.confirmations.filter((c) => c.revokedAt) ?? [];
  const differing = asking && 'confirm' in asking ? (identity?.candidates.find((c) => c.vulnerabilityId === asking.confirm)?.differingReleases ?? 0) : 0;
  return (
    <div className="identity">
      <LinkedIdentifiers linked={linked} />
      {identity && identity.identifiers.length > 1 && identity.primaryId !== vulnerabilityId && (
        <p className="hint">{t('identity.primary').replace('{id}', identity.primaryId)}</p>
      )}
      {canDecide && identity && !asking && (
        <div className="actions-row">
          {identity.candidates.map((c) => (
            <button key={c.vulnerabilityId} type="button" className="button-secondary" onClick={() => setAsking({ confirm: c.vulnerabilityId })}>
              {t('identity.confirm').replace('{id}', c.vulnerabilityId)}
            </button>
          ))}
          {inForce.map((c) => (
            <button key={c.id} type="button" className="button-quiet" onClick={() => setAsking({ revoke: c })}>
              {t('identity.revoke').replace('{id}', c.vulnerabilityId)}
            </button>
          ))}
        </div>
      )}
      {asking && (
        <Reason
          key={'confirm' in asking ? asking.confirm : asking.revoke.id}
          title={
            'confirm' in asking
              ? t('identity.confirmTitle').replace('{id}', asking.confirm)
              : t('identity.revokeTitle').replace('{id}', asking.revoke.vulnerabilityId)
          }
          effect={
            'revoke' in asking
              ? t('identity.revokeEffect')
              : differing > 0
                ? t('identity.confirmDiffer').replace('{count}', String(differing))
                : t('identity.confirmEffect')
          }
          submit={t('confirm' in asking ? 'identity.confirmDo' : 'identity.revokeDo')}
          onCancel={() => setAsking(null)}
          onSubmit={async (reason) =>
            done(
              'confirm' in asking
                ? await client.confirmVulnerabilityIdentity(tenant.tenantId, vulnerabilityId, asking.confirm, reason)
                : await client
                    .revokeVulnerabilityIdentity(tenant.tenantId, asking.revoke.id, reason)
                    .then(() => client.getVulnerabilityIdentity(tenant.tenantId, vulnerabilityId)),
            )
          }
        />
      )}
      {identity && identity.confirmations.length > 0 && (
        <details>
          <summary>{t('identity.history')}</summary>
          <ul className="identity__history">
            {[...inForce, ...revoked].map((c) => (
              <li key={c.id}>
                <span className="mono">{c.vulnerabilityId}</span> = <span className="mono">{c.primaryId}</span>
                <span className="hint block">
                  {t('identity.confirmedBy')
                    .replace('{who}', c.confirmedBy ?? t('identity.someone'))
                    .replace('{when}', formatDate(new Date(c.confirmedAt)))}{' '}
                  {c.reason}
                </span>
                {c.revokedAt && (
                  <span className="hint block">
                    {t('identity.revokedBy')
                      .replace('{who}', c.revokedBy ?? t('identity.someone'))
                      .replace('{when}', formatDate(new Date(c.revokedAt)))}{' '}
                    {c.revocationReason}
                  </span>
                )}
              </li>
            ))}
          </ul>
        </details>
      )}
    </div>
  );
}

function Reason({
  title,
  effect,
  submit,
  onSubmit,
  onCancel,
}: {
  title: string;
  effect: string;
  submit: string;
  onSubmit: (reason: string) => Promise<void>;
  onCancel: () => void;
}) {
  const { t } = useI18n();
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const send = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await onSubmit(reason.trim());
    } catch (err) {
      const detail = err instanceof ApiError ? (Object.values(err.errors ?? {})[0]?.[0] ?? err.detail) : null;
      setError(detail ?? t('products.actionFailed'));
      setBusy(false);
    }
  };
  return (
    <form className="pending" onSubmit={(e) => void send(e)}>
      <p>
        <strong>{title}</strong>
        <span className="block">{effect}</span>
      </p>
      <label className="field">
        <span>{t('identity.reason')}</span>
        <textarea rows={2} minLength={minReason} maxLength={2000} value={reason} onChange={(e) => setReason(e.target.value)} required />
      </label>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <div className="actions-row">
        <button type="submit" className="button-primary" disabled={busy || reason.trim().length < minReason}>
          {submit}
        </button>
        <button type="button" className="button-quiet" onClick={onCancel}>
          {t('identity.cancel')}
        </button>
      </div>
    </form>
  );
}
