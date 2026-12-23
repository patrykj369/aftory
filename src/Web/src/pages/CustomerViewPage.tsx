// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import { ApiError } from '../api/client';
import * as viewApi from '../api/customerView';
import type { CustomerView } from '../api/customerView';
import { CustomerViewContent } from '../components/CustomerViewContent';
import { Wordmark } from '../components/Brand';
import { useI18n } from '../i18n/I18nProvider';
import { locales } from '../i18n/messages';
import { Gate } from './SignIn';

export type CustomerViewClient = Pick<typeof viewApi, 'getCustomerView' | 'downloadViewFile'>;

const KEY = 'aftory.customerView';
const CODE = /^#(aft_cus_[A-Za-z0-9_-]{43})$/;

/**
 * The code arrives behind the # of the address, which is never sent to servers. It is kept for this tab and taken out of
 * the address bar, so that a shared screen or a copied address does not hand it on.
 */
function takeCode(): string | null {
  const fromHash = CODE.exec(window.location.hash)?.[1];
  if (window.location.hash) window.history.replaceState(null, '', window.location.pathname);
  try {
    if (fromHash) window.sessionStorage.setItem(KEY, fromHash);
    return fromHash ?? window.sessionStorage.getItem(KEY);
  } catch {
    // Without storage the page works until it is reloaded.
    return fromHash ?? null;
  }
}

type State = { kind: 'loading' } | { kind: 'ready'; view: CustomerView; code: string } | { kind: 'refused'; reason: 'unknown' | 'ended' | 'busy' | 'failed' };

/** What a customer reads with its link (PSCP-103, docs/84), without an account. */
export function CustomerViewPage({ client = viewApi }: { client?: CustomerViewClient }) {
  const { t, locale, setLocale, formatDate, formatDateTime } = useI18n();
  const [code, setCode] = useState(takeCode);
  const [state, setState] = useState<State>(code ? { kind: 'loading' } : { kind: 'refused', reason: 'unknown' });

  // Opening another link in the same tab changes only the part behind the #, which does not load the page again.
  useEffect(() => {
    const onHash = () => {
      if (!CODE.test(window.location.hash)) return;
      setState({ kind: 'loading' });
      setCode(takeCode());
    };
    window.addEventListener('hashchange', onHash);
    return () => window.removeEventListener('hashchange', onHash);
  }, []);

  useEffect(() => {
    if (!code) return;
    const controller = new AbortController();
    client.getCustomerView(code, controller.signal).then(
      (view) => setState({ kind: 'ready', view, code }),
      (err: unknown) => {
        if (controller.signal.aborted) return;
        const status = err instanceof ApiError ? err.status : 0;
        setState({ kind: 'refused', reason: status === 404 ? 'unknown' : status === 410 ? 'ended' : status === 429 ? 'busy' : 'failed' });
      },
    );
    return () => controller.abort();
  }, [client, code]);

  if (state.kind === 'loading')
    return (
      <p className="boot" role="status">
        {t('session.loading')}
      </p>
    );
  if (state.kind === 'refused')
    return (
      <Gate title={t('cview.title')}>
        <p className="notice" role="alert">
          {t(`cview.refused.${state.reason}`)}
        </p>
      </Gate>
    );

  const { view } = state;
  return (
    <div className="gate">
      <div className="gate__top">
        <Wordmark />
        <div className="lang" role="group" aria-label={t('topbar.language')}>
          {locales.map((l) => (
            <button key={l} type="button" className="lang-option" aria-pressed={locale === l} onClick={() => setLocale(l)}>
              {l.toUpperCase()}
            </button>
          ))}
        </div>
      </div>
      <main id="main" className="cview">
        <header className="page-header">
          <h1>{view.customer}</h1>
          <p className="lead">{t('cview.lead').replace('{organisation}', view.organisation)}</p>
          <p className="hint">
            {t('cview.asOf').replace('{time}', formatDateTime(new Date(view.asOf)))}
            {view.linkExpiresAt && ` ${t('cview.linkUntil').replace('{date}', formatDate(new Date(view.linkExpiresAt)))}`}
          </p>
        </header>
        <CustomerViewContent view={view} onDownload={(release, file) => client.downloadViewFile(state.code, release, file)} />
        <p className="hint">{t('cview.disclaimer').replaceAll('{organisation}', view.organisation)}</p>
      </main>
    </div>
  );
}
