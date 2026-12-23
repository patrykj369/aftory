// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type FormEvent } from 'react';
import type { SnapshotDocument, ViewFile, ViewRelease } from '../api/customerView';
import { saveBlob } from '../api/download';
import { CustomerViewContent } from '../components/CustomerViewContent';
import { Gate, GateTop } from '../components/Gate';
import { useI18n } from '../i18n/core';
import { fromBase64, normaliseCode, openSnapshot, SealError } from './seal';

const KEY = 'aftory.customerView';
const LINK = /^#([0-9a-f]{32})\.([A-Za-z0-9_-]{43})$/;
const DAY = 24 * 60 * 60 * 1000;

/** Aftory sends every hour or so; after this long the reader should know that it stopped. */
const STALE_AFTER = 2 * DAY;

interface LinkParts {
  slot: string;
  secret: string;
}

const parse = (hash: string): LinkParts | null => {
  const [, slot, secret] = LINK.exec(hash) ?? [];
  return slot && secret ? { slot, secret } : null;
};

/**
 * The link's slot and key arrive behind the #, which browsers never send to a server. They are kept for this tab and taken
 * out of the address bar, so that a shared screen or a copied address does not hand them on.
 */
function takeLink(): LinkParts | null {
  const { hash, pathname } = window.location;
  if (hash) window.history.replaceState(null, '', pathname);
  try {
    if (parse(hash)) window.sessionStorage.setItem(KEY, hash);
    return parse(hash) ?? (hash ? null : parse(window.sessionStorage.getItem(KEY) ?? ''));
  } catch {
    // Without storage the page works until it is reloaded.
    return parse(hash);
  }
}

type Refusal = 'unknown' | 'ended' | 'busy' | 'failed' | 'damaged' | 'outdated' | 'browser';
type State = { kind: 'loading' } | { kind: 'ready'; document: SnapshotDocument } | { kind: 'refused'; reason: Refusal };

const byStatus: Record<number, Refusal> = { 404: 'unknown', 410: 'ended', 429: 'busy' };

async function load({ slot, secret }: LinkParts, signal: AbortSignal): Promise<State> {
  try {
    const response = await fetch(`snapshots/${slot}`, { signal, credentials: 'omit', cache: 'no-store', referrerPolicy: 'no-referrer' });
    if (!response.ok) return { kind: 'refused', reason: byStatus[response.status] ?? 'failed' };
    return { kind: 'ready', document: await openSnapshot(secret, await response.text()) };
  } catch (err) {
    const problem = err instanceof SealError ? err.problem : 'failed';
    return { kind: 'refused', reason: problem === 'wrong_key' ? 'damaged' : problem };
  }
}

/** The page on the customer portal: reads the link, fetches the encrypted snapshot and opens it here in the browser. */
export function PortalPage() {
  const { t } = useI18n();
  const [link, setLink] = useState(takeLink);
  const [state, setState] = useState<State>(link ? { kind: 'loading' } : { kind: 'refused', reason: 'unknown' });

  // Opening another link in the same tab changes only the part behind the #, which does not load the page again.
  useEffect(() => {
    const onHash = () => {
      if (!window.location.hash) return;
      const next = takeLink();
      setState(next ? { kind: 'loading' } : { kind: 'refused', reason: 'unknown' });
      setLink(next);
    };
    window.addEventListener('hashchange', onHash);
    return () => window.removeEventListener('hashchange', onHash);
  }, []);

  useEffect(() => {
    if (!link) return;
    const controller = new AbortController();
    void load(link, controller.signal).then((next) => !controller.signal.aborted && setState(next));
    return () => controller.abort();
  }, [link]);

  if (state.kind === 'loading')
    return (
      <p className="boot" role="status">
        {t('cview.loading')}
      </p>
    );
  if (state.kind === 'refused')
    return (
      <Gate title="Aftory">
        <p className="notice" role="alert">
          {t(`cview.refused.${state.reason}`)}
        </p>
      </Gate>
    );
  return <Reader document={state.document} />;
}

/** The page as a file: the snapshot is inside, and its code was passed on another way. */
export function FilePage({ sealed }: { sealed: string }) {
  const { t } = useI18n();
  const [typed, setTyped] = useState('');
  const [busy, setBusy] = useState(false);
  const [problem, setProblem] = useState<SealError['problem'] | null>(null);
  const [document, setDocument] = useState<SnapshotDocument | null>(null);

  if (document) return <Reader document={document} file />;

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setProblem(null);
    openSnapshot(normaliseCode(typed), sealed)
      .then(setDocument, (err: unknown) => setProblem(err instanceof SealError ? err.problem : 'wrong_key'))
      .finally(() => setBusy(false));
  };
  return (
    <Gate title={t('cview.unlock')}>
      <p className="lead">{t('cview.unlockLead')}</p>
      <form className="form gate__form" onSubmit={submit}>
        <label className="field">
          <span>{t('cview.code')}</span>
          <input
            className="mono"
            value={typed}
            onChange={(e) => setTyped(e.target.value)}
            placeholder="XXXX-XXXX-XXXX-XXXX-XXXX-XXXX"
            autoComplete="off"
            autoCapitalize="characters"
            spellCheck={false}
            required
          />
        </label>
        {problem && (
          <p className="notice" role="alert">
            {t(problem === 'wrong_key' ? 'cview.wrongCode' : `cview.refused.${problem}`)}
          </p>
        )}
        <div>
          <button type="submit" className="button-primary" disabled={busy || typed.trim() === ''}>
            {t('cview.open')}
          </button>
        </div>
      </form>
    </Gate>
  );
}

function Reader({ document: { view, files, leftOut }, file = false }: { document: SnapshotDocument; file?: boolean }) {
  const { t, formatDate, formatDateTime } = useI18n();
  const [openedAt] = useState(() => Date.now());
  const asOf = new Date(view.asOf);
  const age = openedAt - asOf.getTime();

  const download = (release: ViewRelease, type: ViewFile) => {
    const found = files.find((f) => f.releaseId === release.id && f.type === type);
    if (found) saveBlob(new Blob([fromBase64(found.content)], { type: found.mediaType }), found.fileName);
  };
  return (
    <div className="gate">
      <GateTop />
      <main id="main" className="cview">
        <header className="page-header">
          <h1>{view.customer}</h1>
          <p className="lead">{t('cview.lead').replace('{organisation}', view.organisation)}</p>
          {!file && (
            <p className="hint">
              {t('cview.asOf').replace('{time}', formatDateTime(asOf))}
              {view.linkExpiresAt && ` ${t('cview.linkUntil').replace('{date}', formatDate(new Date(view.linkExpiresAt)))}`}
            </p>
          )}
        </header>
        {file && <p className="notice">{t('cview.fileState').replace('{time}', formatDateTime(asOf)).replace('{organisation}', view.organisation)}</p>}
        {!file && age > STALE_AFTER && (
          <p className="notice" role="status">
            {t('cview.stale')
              .replace('{n}', String(Math.floor(age / DAY)))
              .replace('{organisation}', view.organisation)}
          </p>
        )}
        <CustomerViewContent view={view} onDownload={download} leftOut={leftOut} />
        <p className="hint">{t('cview.disclaimer').replaceAll('{organisation}', view.organisation)}</p>
      </main>
    </div>
  );
}
