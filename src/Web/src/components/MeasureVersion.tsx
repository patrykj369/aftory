// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// "Measure the version" of one server (PSCP-164, docs/39): the file to download, the command with the identifiers already
// in it, and the result sent back. A person carries the file to the server and runs it; Aftory never reaches that server.
import { useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as measurementApi from '../api/measurement';
import { measurementToolHref, type MeasurementPlatform, type MeasurementReceipt, type MeasurementTool } from '../api/measurement';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { closedTo } from '../navigation';
import { Link } from '../router';
import { hasAnyRole } from '../session/SessionProvider';
import { CopyText } from './CopyText';
import { TechnicalDetails } from './TechnicalDetails';

export type MeasurementClient = Pick<typeof measurementApi, 'listMeasurementTools' | 'sendMeasurement'>;

const platforms: MeasurementPlatform[] = ['win-x64', 'win-x86', 'linux-x64'];
const fileNames: Record<MeasurementPlatform, string> = { 'win-x64': 'aftory-measure.exe', 'win-x86': 'aftory-measure-x86.exe', 'linux-x64': 'aftory-measure' };
const iisProcesses = '& "$env:windir\\System32\\inetsrv\\appcmd.exe" list wp';

function measureCommand(platform: MeasurementPlatform, installation: string, node: string, pid: string) {
  const rest = `--installation ${installation} --node ${node} --pid ${pid} --out measurement.json`;
  return platform === 'linux-x64' ? `chmod +x aftory-measure\nsudo ./aftory-measure ${rest}` : `cd C:\\Aftory\n.\\${fileNames[platform]} ${rest}`;
}

export function MeasureVersion({
  tenant,
  installationExternalId,
  nodeExternalId,
  client = measurementApi,
  onSent,
  onClose,
}: {
  tenant: Membership;
  installationExternalId: string;
  nodeExternalId: string;
  client?: MeasurementClient;
  onSent: () => void;
  onClose: () => void;
}) {
  const { t } = useI18n();
  const [tools, setTools] = useState<MeasurementTool[] | null>(null);
  const [platform, setPlatform] = useState<MeasurementPlatform>('win-x64');
  const [pid, setPid] = useState('');

  useEffect(() => {
    const controller = new AbortController();
    client.listMeasurementTools(controller.signal).then(setTools, () => !controller.signal.aborted && setTools([]));
    return () => controller.abort();
  }, [client]);

  const tool = tools?.find((x) => x.platform === platform);
  const windows = platform !== 'linux-x64';
  const command = measureCommand(platform, installationExternalId, nodeExternalId, pid || t('measureServer.pidPlaceholder'));
  return (
    <section className="measure" aria-labelledby="measure-server-title">
      <div>
        <h3 id="measure-server-title">
          {t('measureServer.title')} <span className="mono">{nodeExternalId}</span>
        </h3>
        <p className="hint">{t('measureServer.lead')}</p>
      </div>
      <ol className="measure__steps">
        <li>
          <h4>{t('measureServer.download')}</h4>
          <div className="form-inline">
            <label className="field">
              <span>{t('measureServer.platform')}</span>
              <select value={platform} onChange={(e) => setPlatform(e.target.value as MeasurementPlatform)}>
                {platforms.map((p) => (
                  <option key={p} value={p}>
                    {t(`measureServer.platform.${p}` as MessageKey)}
                  </option>
                ))}
              </select>
            </label>
            {tool && (
              <a className="button-secondary" href={measurementToolHref(platform)} download={tool.fileName}>
                {t('measureServer.downloadFile')
                  .replace('{file}', tool.fileName)
                  .replace('{size}', String(Math.round(tool.size / 1_000_000)))}
              </a>
            )}
          </div>
          {tools !== null && !tool && <p className="notice">{t('measureServer.noFile')}</p>}
          <p className="hint">{t(windows ? 'measureServer.copyWindows' : 'measureServer.copyLinux')}</p>
          {tool && <TechnicalDetails items={[{ label: 'SHA-256', value: <span className="mono">{tool.sha256}</span> }]} />}
        </li>
        <li>
          <h4>{t('measureServer.run')}</h4>
          <label className="field measure__pid">
            <span>{t('measureServer.pid')}</span>
            <input className="mono" inputMode="numeric" value={pid} maxLength={10} onChange={(e) => setPid(e.target.value.replace(/\D/g, ''))} />
          </label>
          {windows ? (
            <p className="hint">
              {t('measureServer.pidIis')} <code>{iisProcesses}</code>
            </p>
          ) : (
            <p className="hint">
              {t('measureServer.pidLinux')} <code>pgrep -af dotnet</code>
            </p>
          )}
          <pre className="command" aria-label={t('measureServer.command')}>
            {command}
          </pre>
          <CopyText text={command} label={t('measureServer.copy')} />
          <p className="hint">{t(windows ? 'measureServer.runWindows' : 'measureServer.runLinux')}</p>
        </li>
        <li>
          <h4>{t('measureServer.send')}</h4>
          <SendResult tenant={tenant} installation={installationExternalId} node={nodeExternalId} client={client} onSent={onSent} />
        </li>
      </ol>
      <div>
        <button type="button" className="button-quiet" onClick={onClose}>
          {t('measureServer.close')}
        </button>
      </div>
    </section>
  );
}

type Outcome = { kind: 'sent'; receipt: MeasurementReceipt } | { kind: 'refused'; text: string };

function SendResult({
  tenant,
  installation,
  node,
  client,
  onSent,
}: {
  tenant: Membership;
  installation: string;
  node: string;
  client: MeasurementClient;
  onSent: () => void;
}) {
  const { t } = useI18n();
  const [file, setFile] = useState<File | null>(null);
  const [token, setToken] = useState('');
  const [busy, setBusy] = useState(false);
  const [outcome, setOutcome] = useState<Outcome | null>(null);

  /** Catches the file of another server before anything is sent. What the measurement is worth is decided by the server. */
  const problemOf = (text: string): string | null => {
    let event: { kind?: unknown; installationExternalId?: unknown; nodeExternalId?: unknown } | null;
    try {
      event = JSON.parse(text) as typeof event;
    } catch {
      event = null;
    }
    if (event?.kind !== 'runtime') return t('measureServer.notMeasurement');
    if (event.installationExternalId !== installation || event.nodeExternalId !== node)
      return t('measureServer.otherServer').replace('{server}', `${String(event.installationExternalId)} / ${String(event.nodeExternalId)}`);
    return null;
  };

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    if (!file) return;
    setBusy(true);
    setOutcome(null);
    try {
      const text = await file.text();
      const problem = problemOf(text);
      if (problem) {
        setOutcome({ kind: 'refused', text: problem });
        return;
      }
      const receipt = await client.sendMeasurement(token.trim(), text);
      setToken('');
      setOutcome({ kind: 'sent', receipt });
      onSent();
    } catch (err) {
      const status = err instanceof ApiError ? err.status : 0;
      const key: MessageKey =
        status === 401
          ? 'measureServer.badToken'
          : status === 403
            ? 'measureServer.sourceRefused'
            : status === 400
              ? 'measureServer.notMeasurement'
              : status === 409
                ? 'measureServer.conflict'
                : 'products.actionFailed';
      setOutcome({ kind: 'refused', text: t(key) });
    } finally {
      setBusy(false);
    }
  };

  const seesSources = hasAnyRole(tenant, 'administrator', 'security-manager');
  const accepted = outcome?.kind === 'sent' && outcome.receipt.validation === 'accepted';
  return (
    <form className="form" onSubmit={(e) => void submit(e)}>
      <p className="hint">
        {t('measureServer.sendLead')} {seesSources && !closedTo(tenant, '/integrations') && <Link href="/integrations">{t('measureServer.sources')}</Link>}
      </p>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('measureServer.file')}</span>
          <input type="file" accept="application/json,.json" required onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
        </label>
        <label className="field">
          <span>{t('measureServer.token')}</span>
          <input type="password" autoComplete="off" className="mono" value={token} onChange={(e) => setToken(e.target.value)} required />
        </label>
      </div>
      <div>
        <button type="submit" className="button-primary" disabled={busy}>
          {t('measureServer.submit')}
        </button>
      </div>
      {outcome?.kind === 'refused' && (
        <p className="notice" role="alert">
          {outcome.text}
        </p>
      )}
      {outcome?.kind === 'sent' && (
        <div className={accepted ? 'hint' : 'notice'} role="status">
          <p>{t(accepted ? 'measureServer.accepted' : 'measureServer.quarantined')}</p>
          {outcome.receipt.validationReasons.length > 0 && (
            <ul className="change-list">
              {outcome.receipt.validationReasons.map((r) => (
                <li key={r}>{t(`observations.reason.${r}` as MessageKey)}</li>
              ))}
            </ul>
          )}
          <div className="actions-row">
            <button type="button" className="button-secondary" onClick={onSent}>
              {t('measureServer.refresh')}
            </button>
            {seesSources && <Link href={`/evidence/${outcome.receipt.evidenceId}`}>{t('offline.openEvidence')}</Link>}
          </div>
        </div>
      )}
    </form>
  );
}
