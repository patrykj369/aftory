// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// "Connect" (PSCP-165, docs/107): download aftory-connect, hand it a setup code, and watch the first build and the first
// measurement arrive. The program runs on the person's own computer; Aftory never reaches it.
import { useEffect, useState, type ReactNode } from 'react';
import { ApiError } from '../api/client';
import * as connectApi from '../api/connect';
import {
  codeDays,
  codeWorksFrom,
  connectToolHref,
  endTrial,
  findTrial,
  prepareTrial,
  setupCode,
  type ConnectPlatform,
  type PrepareClient,
  type Trial,
} from '../api/connect';
import type { Membership } from '../api/identity';
import * as baseApi from '../api/installedBase';
import type { MeasurementTool } from '../api/measurement';
import * as productsApi from '../api/products';
import type { Product, Release } from '../api/products';
import * as sbomApi from '../api/sbom';
import type { SbomImport } from '../api/sbom';
import * as sourcesApi from '../api/sources';
import type { Observation } from '../api/sources';
import { CopyText } from '../components/CopyText';
import { TechnicalDetails } from '../components/TechnicalDetails';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { hasAnyRole } from '../session/SessionProvider';

export type ConnectClient = PrepareClient &
  Pick<typeof connectApi, 'listConnectTools'> &
  Pick<typeof baseApi, 'decommissionInstallation'> &
  Pick<typeof productsApi, 'getProduct' | 'listReleases'> &
  Pick<typeof sbomApi, 'listSbomImports'> &
  Pick<typeof sourcesApi, 'revokeSource' | 'listObservations' | 'getEvidencePolicy' | 'reviseEvidencePolicy' | 'recheckObservation'>;

const defaultClient: ConnectClient = { ...baseApi, ...sourcesApi, ...productsApi, ...sbomApi, listConnectTools: connectApi.listConnectTools };

const platforms: ConnectPlatform[] = ['win-x64', 'linux-x64'];
const REFRESH_MS = 3000;

/** Sources and their tokens belong to an administrator (docs/47); the screen is closed to people limited to some products. */
export const canConnect = (tenant: Membership) => hasAnyRole(tenant, 'administrator') && !tenant.products;

const connectCommand = (platform: ConnectPlatform, directory: string) =>
  platform === 'win-x64'
    ? `cd "${directory}"\n& "$HOME\\Downloads\\aftory-connect.exe"`
    : `cd "${directory}"\nchmod +x ~/Downloads/aftory-connect\n~/Downloads/aftory-connect`;

export function ConnectProduct({
  tenant,
  productId,
  client = defaultClient,
  address = window.location.origin,
}: {
  tenant: Membership;
  productId: string;
  client?: ConnectClient;
  address?: string;
}) {
  const { t } = useI18n();
  const [product, setProduct] = useState<Product | 'failed' | null>(null);
  const [trial, setTrial] = useState<Trial | null>(null);
  const [ended, setEnded] = useState(false);
  const allowed = canConnect(tenant);

  useEffect(() => {
    if (!allowed) return;
    const controller = new AbortController();
    (async () => {
      const found = await client.getProduct(tenant.tenantId, productId, controller.signal);
      const earlier = found.archived ? null : await findTrial(tenant.tenantId, found, client, controller.signal);
      if (controller.signal.aborted) return;
      setTrial(earlier);
      setProduct(found);
    })().catch(() => !controller.signal.aborted && setProduct('failed'));
    return () => controller.abort();
  }, [allowed, client, tenant.tenantId, productId]);

  if (!allowed) return <p className="notice">{t('connect.adminOnly')}</p>;
  if (product === null) return <p className="hint">{t('products.loading')}</p>;
  if (product === 'failed')
    return (
      <p className="notice" role="alert">
        {t('product.failed')}
      </p>
    );

  return (
    <>
      <header className="page-header">
        <nav aria-label={t('product.breadcrumb')} className="breadcrumb">
          <Link href="/products">{t('products.title')}</Link> <span aria-hidden="true">/</span> <Link href={`/products/${product.id}`}>{product.name}</Link>
        </nav>
        <h1>{t('connect.title')}</h1>
        <p className="lead">{t('connect.lead')}</p>
      </header>
      {product.archived ? (
        <p className="notice">{t('connect.archived')}</p>
      ) : (
        <>
          <Steps
            tenant={tenant}
            product={product}
            trial={trial}
            client={client}
            address={address}
            onReady={(next) => {
              setTrial(next);
              setEnded(false);
            }}
          />
          {ended && (
            <p className="notice" role="status">
              {t('connect.ended')}
            </p>
          )}
          {trial && (
            <Progress
              key={trial.runtime.id}
              tenant={tenant}
              product={product}
              trial={trial}
              client={client}
              onEnded={() => {
                setTrial(null);
                setEnded(true);
              }}
            />
          )}
        </>
      )}
    </>
  );
}

function Steps({
  tenant,
  product,
  trial,
  client,
  address,
  onReady,
}: {
  tenant: Membership;
  product: Product;
  trial: Trial | null;
  client: ConnectClient;
  address: string;
  onReady: (trial: Trial) => void;
}) {
  const { t, locale } = useI18n();
  const [tools, setTools] = useState<MeasurementTool[] | null>(null);
  const [platform, setPlatform] = useState<ConnectPlatform>('win-x64');
  const [code, setCode] = useState<{ text: string; trial: string } | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.listConnectTools(controller.signal).then(setTools, () => !controller.signal.aborted && setTools([]));
    return () => controller.abort();
  }, [client]);

  const prepare = async () => {
    setBusy(true);
    setError(null);
    try {
      const made = await prepareTrial(tenant.tenantId, product, { customer: t('connect.customer'), reason: t('connect.reason') }, client);
      setCode({ text: setupCode(address, product, made.trial, made.tokens, locale), trial: made.trial.runtime.id });
      onReady(made.trial);
    } catch (err) {
      setError((err instanceof ApiError && err.detail) || t('products.actionFailed'));
    } finally {
      setBusy(false);
    }
  };

  const tool = tools?.find((x) => x.platform === platform);
  const command = connectCommand(platform, t('connect.projectPath'));
  // A code of a trial that has ended since is of no use to anybody.
  const shown = code && trial?.runtime.id === code.trial ? code.text : null;
  const secure = codeWorksFrom(address);
  return (
    <section className="panel measure connect-steps" aria-labelledby="connect-steps-title">
      <h2 id="connect-steps-title" className="visually-hidden">
        {t('connect.title')}
      </h2>
      <ol className="measure__steps">
        <li>
          <h3>{t('connect.download')}</h3>
          <div className="form-inline">
            <label className="field">
              <span>{t('connect.platform')}</span>
              <select value={platform} onChange={(e) => setPlatform(e.target.value as ConnectPlatform)}>
                {platforms.map((p) => (
                  <option key={p} value={p}>
                    {t(`connect.platform.${p}` as MessageKey)}
                  </option>
                ))}
              </select>
            </label>
            {tool && (
              <a className="button-secondary" href={connectToolHref(platform)} download={tool.fileName}>
                {t('measureServer.downloadFile')
                  .replace('{file}', tool.fileName)
                  .replace('{size}', String(Math.round(tool.size / 1_000_000)))}
              </a>
            )}
          </div>
          {tools !== null && !tool && <p className="notice">{t('connect.noFile')}</p>}
          {tool && platform === 'win-x64' && <p className="hint">{t('connect.unsigned')}</p>}
          {tool && <TechnicalDetails items={[{ label: 'SHA-256', value: <span className="mono">{tool.sha256}</span> }]} />}
        </li>
        <li>
          <h3>{t('connect.prepare')}</h3>
          {!secure ? (
            <p className="notice">{t('connect.notSecure')}</p>
          ) : (
            <>
              {shown ? (
                <>
                  <p className="notice" role="status">
                    {t('connect.once')}
                  </p>
                  <pre className="command connect__code" tabIndex={0} role="group" aria-label={t('connect.code')}>
                    {shown}
                  </pre>
                  <CopyText text={shown} label={t('connect.copyCode')} />
                </>
              ) : (
                <>
                  <p className="hint">{trial ? t('connect.againLead') : t('connect.prepareLead').replace('{days}', String(codeDays))}</p>
                  <div>
                    <button type="button" className={trial ? 'button-secondary' : 'button-primary'} disabled={busy} onClick={() => void prepare()}>
                      {t(trial ? 'connect.again' : 'connect.prepareButton')}
                    </button>
                  </div>
                </>
              )}
              {error && (
                <p className="notice" role="alert">
                  {error}
                </p>
              )}
            </>
          )}
        </li>
        <li>
          <h3>{t('connect.run')}</h3>
          <p className="hint">{t('connect.runLead')}</p>
          <pre className="command" aria-label={t('connect.command')}>
            {command}
          </pre>
          <CopyText text={command} label={t('connect.copyCommand')} />
          <p className="hint">{t('connect.preview')}</p>
        </li>
      </ol>
    </section>
  );
}

interface Seen {
  release: { id: string; name: string } | null;
  sbom: SbomImport | null;
  observation: Observation | null;
}

/** Everything here is read from the records themselves, so a reload or another administrator sees the same. */
async function look(tenantId: string, product: Product, trial: Trial, client: ConnectClient, signal: AbortSignal): Promise<Seen> {
  const [observations, releases] = await Promise.all([
    client.listObservations(tenantId, trial.runtime.id, null, signal),
    client.listReleases(tenantId, product.id, null, signal),
  ]);
  const observation = observations[0] ?? null;
  const recognised = observation?.validation === 'accepted' ? observation.recognition : null;
  // A build registered before this trial says nothing about it, unless it is the one that was measured.
  const newest = releases.items.find((r: Release) => r.registeredAt >= trial.build.createdAt);
  const release =
    recognised?.releaseId && recognised.releaseExternalId
      ? { id: recognised.releaseId, name: recognised.releaseExternalId }
      : newest
        ? { id: newest.id, name: newest.releaseExternalId }
        : null;
  const sbom = release ? ((await client.listSbomImports(tenantId, release.id, signal))[0] ?? null) : null;
  return { release, sbom, observation };
}

function Progress({
  tenant,
  product,
  trial,
  client,
  onEnded,
}: {
  tenant: Membership;
  product: Product;
  trial: Trial;
  client: ConnectClient;
  onEnded: () => void;
}) {
  const { t } = useI18n();
  const [seen, setSeen] = useState<Seen | null>(null);
  const [round, setRound] = useState(0);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const { observation = null, release = null, sbom = null } = seen ?? {};
  const read = sbom?.status === 'accepted' || sbom?.status === 'unchanged';
  const waits = observation?.validation === 'quarantined';
  const measured = observation?.validation === 'accepted' && observation.recognition?.status === 'recognised';
  const finished = measured && sbom !== null && sbom.status !== 'queued';

  useEffect(() => {
    const controller = new AbortController();
    let timer: number | undefined;
    // The next question is asked only after the last one was answered, and none once everything is known.
    const ask = async () => {
      const next = await look(tenant.tenantId, product, trial, client, controller.signal).catch(() => null);
      if (controller.signal.aborted) return;
      if (next) setSeen(next);
      timer = window.setTimeout(() => void ask(), REFRESH_MS);
    };
    if (!finished) void ask();
    return () => {
      controller.abort();
      window.clearTimeout(timer);
    };
  }, [client, tenant.tenantId, product, trial, finished, round]);

  const act = async (work: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    try {
      await work();
    } catch (err) {
      setError((err instanceof ApiError && err.detail) || t('products.actionFailed'));
    } finally {
      setBusy(false);
    }
  };

  const allow = (o: Observation, method: string) =>
    act(async () => {
      const { current } = await client.getEvidencePolicy(tenant.tenantId);
      if (!current.runtimeMethods.includes(method)) {
        const { runtimeValidityHours, futureToleranceSeconds, conflictWindowMinutes, runtimeMethods, note, signedOfflineReports } = current;
        await client.reviseEvidencePolicy(tenant.tenantId, current.revision, {
          runtimeValidityHours,
          futureToleranceSeconds,
          conflictWindowMinutes,
          runtimeMethods: [...runtimeMethods, method],
          note,
          signedOfflineReports,
        });
      }
      await client.recheckObservation(tenant.tenantId, o.id);
      setRound((n) => n + 1);
    });

  const end = () =>
    act(async () => {
      await endTrial(tenant.tenantId, trial, { reason: t('connect.endReason'), evidence: t('connect.endEvidence') }, client);
      onEnded();
    });

  const forbidden =
    waits && observation.validationReasons.length === 1 && observation.validationReasons[0] === 'method_not_in_policy' ? observation.method : null;
  return (
    <section className="panel" aria-labelledby="connect-progress-title">
      <div>
        <h2 id="connect-progress-title">{t('connect.progress')}</h2>
        {!finished && <p className="hint">{t('connect.progressLead')}</p>}
      </div>
      {measured && (
        <p className="connect__done" role="status">
          {t('connect.done').replace('{release}', release?.name ?? '')}
        </p>
      )}
      <ul className="first-steps" aria-live="polite">
        <Row done={release !== null} label={t('connect.release')}>
          {release ? (
            <Link href={`/releases/${release.id}`} className="mono">
              {release.name}
            </Link>
          ) : (
            t('connect.releaseWait')
          )}
        </Row>
        <Row done={read} label={t('connect.libraries')}>
          {!read && t(sbom?.status === 'rejected' ? 'connect.librariesFailed' : 'connect.librariesWait')}
        </Row>
        <Row done={measured} label={t('connect.measured')}>
          {!observation && t('connect.measuredWait')}
          {observation?.validation === 'accepted' && !measured && t('connect.notRecognised')}
          {measured && <Link href={`/installations/${trial.installation.id}`}>{t('connect.openInstallation')}</Link>}
          {waits && !forbidden && (
            <>
              {t('connect.quarantined')} {observation.validationReasons.map((r) => t(`observations.reason.${r}` as MessageKey)).join(' ')}
            </>
          )}
          {waits && forbidden && t('connect.allowLead').replace('{method}', forbidden)}
        </Row>
      </ul>
      {waits && forbidden && (
        <div>
          <button type="button" className="button-primary" disabled={busy} onClick={() => void allow(observation, forbidden)}>
            {t('connect.allow')}
          </button>
        </div>
      )}
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      {measured && (
        <div>
          <h3>{t('connect.next')}</h3>
          <ul className="change-list">
            <li>{t('connect.nextPipeline')}</li>
            <li>
              <Link href="/installations/new">{t('connect.nextCustomers')}</Link>
            </li>
            <li>
              <Link href="/integrations">{t('connect.nextSource')}</Link>
            </li>
          </ul>
        </div>
      )}
      <div className="actions-row actions-row--middle">
        <button type="button" className="button-secondary" disabled={busy} onClick={() => void end()}>
          {t('connect.end')}
        </button>
        <span className="hint">{t('connect.endLead')}</span>
      </div>
    </section>
  );
}

function Row({ done, label, children }: { done: boolean; label: string; children: ReactNode }) {
  const { t } = useI18n();
  return (
    <li className="first-steps__item">
      <span className={done ? 'status status-ok' : 'status status-review'}>{t(done ? 'steps.done' : 'steps.open')}</span>
      <span>
        {label}
        <span className="hint block">{children}</span>
      </span>
    </li>
  );
}
