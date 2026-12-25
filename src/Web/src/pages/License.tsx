// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as licenseApi from '../api/license';
import type { License } from '../api/license';
import { lastDay } from '../components/LicenseNotice';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';

export type LicenseClient = Pick<typeof licenseApi, 'getLicense' | 'setLicenseKey' | 'updateLicense'>;

type Load = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: License };

const refusals = ['license_invalid', 'license_expired', 'license_older', 'license_unchecked', 'license_active'];

const problem = (err: unknown): MessageKey =>
  err instanceof ApiError && err.code && refusals.includes(err.code) ? (`license.problem.${err.code}` as MessageKey) : 'members.actionFailed';

/**
 * Instance page for administrators (PSCP-113, docs/91): what the licence covers, the key, its renewal and the declaration of
 * non-commercial use.
 */
export function LicensePage({ tenant, client = licenseApi }: { tenant: Membership; client?: LicenseClient }) {
  const { t } = useI18n();
  const [load, setLoad] = useState<Load>({ kind: 'loading' });

  useEffect(() => {
    const controller = new AbortController();
    client.getLicense(tenant.tenantId, controller.signal).then(
      (value) => setLoad({ kind: 'ready', value }),
      () => !controller.signal.aborted && setLoad({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  const onChange = (value: License) => setLoad({ kind: 'ready', value });

  return (
    <>
      <header className="page-header">
        <h1>{t('license.title')}</h1>
        <p className="lead">{t('license.lead')}</p>
      </header>
      {load.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
      {load.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('license.failed')}
        </p>
      )}
      {load.kind === 'ready' && (
        <>
          <Standing license={load.value} />
          {load.value.status !== 'not_checked' && (
            <>
              <KeyForm tenant={tenant} license={load.value} client={client} onChange={onChange} />
              <Renewal tenant={tenant} license={load.value} client={client} onChange={onChange} />
              <NonCommercial tenant={tenant} license={load.value} client={client} onChange={onChange} />
            </>
          )}
        </>
      )}
    </>
  );
}

interface PartProps {
  tenant: Membership;
  license: License;
  client: LicenseClient;
  onChange: (value: License) => void;
}

function Standing({ license }: { license: License }) {
  const { t, formatDate, formatDateTime } = useI18n();
  const { key, limit } = license;
  return (
    <section className="panel" aria-labelledby="license-standing">
      <h2 id="license-standing">{t('license.standing')}</h2>
      <p className={license.status === 'over_limit' || license.status === 'blocked' ? 'notice' : undefined}>
        {t(`license.status.${license.status}` as MessageKey)
          .replace('{limit}', String(limit))
          .replace('{date}', license.blocksAt ? formatDate(new Date(license.blocksAt)) : '')}
      </p>
      <dl className="facts">
        <div>
          <dt>{t('license.active')}</dt>
          <dd>
            {limit === null
              ? license.activeInstallations
              : t('license.ofLimit').replace('{active}', String(license.activeInstallations)).replace('{limit}', String(limit))}
          </dd>
        </div>
        {key && (
          <>
            <div>
              <dt>{t('license.company')}</dt>
              <dd>{key.company}</dd>
            </div>
            <div>
              <dt>{t('license.number')}</dt>
              <dd className="mono">{key.number}</dd>
            </div>
            <div>
              <dt>{t('license.covers')}</dt>
              <dd>{key.installations}</dd>
            </div>
            <div>
              <dt>{t(key.expired ? 'license.endedOn' : 'license.validUntil')}</dt>
              <dd>
                <time dateTime={key.validUntil}>{formatDate(lastDay(key.validUntil))}</time>
              </dd>
            </div>
            <div>
              <dt>{t(key.source === 'renewed' ? 'license.renewedAt' : 'license.pastedAt')}</dt>
              <dd>
                <time dateTime={key.addedAt}>{formatDateTime(new Date(key.addedAt))}</time>
              </dd>
            </div>
          </>
        )}
      </dl>
      <p className="hint">
        {t('license.counting')}
        {license.status === 'within_limit' && (!key || key.expired) && ` ${t('license.free')}`}
      </p>
    </section>
  );
}

function KeyForm({ tenant, license, client, onChange }: PartProps) {
  const { t } = useI18n();
  const [text, setText] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<MessageKey | null>(null);
  /** The server recognised a key of another licence and waits for a yes. */
  const [other, setOther] = useState(false);
  const [saved, setSaved] = useState(false);

  const send = async (replaceOther: boolean) => {
    setBusy(true);
    setError(null);
    setSaved(false);
    try {
      onChange(await client.setLicenseKey(tenant.tenantId, text, replaceOther));
      setText('');
      setOther(false);
      setSaved(true);
    } catch (err) {
      setOther(err instanceof ApiError && err.code === 'license_other');
      if (!(err instanceof ApiError && err.code === 'license_other')) setError(problem(err));
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="panel" aria-labelledby="license-key">
      <h2 id="license-key">{t('license.key')}</h2>
      <p className="hint">{t('license.keyHint')}</p>
      <form
        className="form"
        onSubmit={(e: FormEvent) => {
          e.preventDefault();
          void send(false);
        }}
      >
        <label className="field">
          <span>{t(license.key ? 'license.newKey' : 'license.key')}</span>
          <textarea
            className="mono"
            rows={4}
            value={text}
            spellCheck={false}
            autoComplete="off"
            maxLength={6000}
            required
            onChange={(e) => {
              setText(e.target.value);
              setOther(false);
              setError(null);
            }}
          />
        </label>
        {other && (
          <div className="notice" role="alert">
            <p>{t('license.other').replace('{company}', license.key?.company ?? '')}</p>
            <button type="button" className="button-secondary" disabled={busy} onClick={() => void send(true)}>
              {t('license.replace')}
            </button>
          </div>
        )}
        {error && (
          <p className="notice" role="alert">
            {t(error)}
          </p>
        )}
        {saved && (
          <p className="notice" role="status">
            {t('license.saved')}
          </p>
        )}
        <div>
          <button type="submit" className="button-primary" disabled={busy || other}>
            {t('license.save')}
          </button>
        </div>
      </form>
    </section>
  );
}

function Renewal({ tenant, license, client, onChange }: PartProps) {
  const { t, formatDateTime } = useI18n();
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);
  const { available, on, triedAt, outcome } = license.renewal;

  const change = (renewalOn: boolean) => {
    setBusy(true);
    setFailed(false);
    client
      .updateLicense(tenant.tenantId, { renewalOn })
      .then(onChange, () => setFailed(true))
      .finally(() => setBusy(false));
  };

  return (
    <section className="panel" aria-labelledby="license-renewal">
      <h2 id="license-renewal">{t('license.renewal')}</h2>
      {available ? (
        <>
          <p className="hint">{t('license.renewalHint')}</p>
          <label className="check">
            <input type="checkbox" checked={on} disabled={busy} onChange={(e) => change(e.target.checked)} />
            <span>{t('license.renewalOn')}</span>
          </label>
          {on && triedAt && outcome && (
            <p className={outcome === 'refused' || outcome === 'unavailable' ? 'notice' : 'hint'}>
              {t(`license.outcome.${outcome}` as MessageKey).replace('{when}', formatDateTime(new Date(triedAt)))}
            </p>
          )}
        </>
      ) : (
        <p className="hint">{t('license.renewalUnavailable')}</p>
      )}
      {failed && (
        <p className="notice" role="alert">
          {t('members.actionFailed')}
        </p>
      )}
    </section>
  );
}

function NonCommercial({ tenant, license, client, onChange }: PartProps) {
  const { t, formatDate } = useI18n();
  const [agreed, setAgreed] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<MessageKey | null>(null);
  const declaredAt = license.nonCommercialAt;

  // With a licence in force there is nothing to declare.
  if (license.key && !license.key.expired) return null;

  const change = (nonCommercial: boolean) => {
    setBusy(true);
    setError(null);
    client
      .updateLicense(tenant.tenantId, { nonCommercial })
      .then(
        (value) => {
          setAgreed(false);
          onChange(value);
        },
        (err: unknown) => setError(problem(err)),
      )
      .finally(() => setBusy(false));
  };

  return (
    <section className="panel" aria-labelledby="license-noncommercial">
      <h2 id="license-noncommercial">{t('license.nonCommercial')}</h2>
      <p className="hint">
        {t('license.nonCommercialHint')}{' '}
        <a href="https://polyformproject.org/licenses/noncommercial/1.0.0" target="_blank" rel="noreferrer">
          PolyForm Noncommercial 1.0.0
        </a>
      </p>
      {declaredAt ? (
        <>
          <p>{t('license.declared').replace('{date}', formatDate(new Date(declaredAt)))}</p>
          <div>
            <button type="button" className="button-secondary" disabled={busy} onClick={() => change(false)}>
              {t('license.withdraw')}
            </button>
          </div>
        </>
      ) : (
        <div className="form">
          <label className="check">
            <input type="checkbox" checked={agreed} disabled={busy} onChange={(e) => setAgreed(e.target.checked)} />
            <span>{t('license.declaration')}</span>
          </label>
          <div>
            <button type="button" className="button-secondary" disabled={busy || !agreed} onClick={() => change(true)}>
              {t('license.declare')}
            </button>
          </div>
        </div>
      )}
      {error && (
        <p className="notice" role="alert">
          {t(error)}
        </p>
      )}
    </section>
  );
}
