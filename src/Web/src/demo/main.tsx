// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Entry of the browser demo (PSCP-127, docs/96). It replaces the page's fetch for the API with the recording, keeps the
// address after the # and stores nothing in the browser. No request leaves the page after the recording is loaded.
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { locales, type Locale } from '../i18n/core';
import { keepAddressInHash } from '../router';
import '../viewer/fonts.css';
import '../styles.css';
import './demo.css';
import { Demo, refuse } from './Demo';
import recordingUrl from './recording.json?url';
import { createServer, movedTo } from './server';
import { demoTexts } from './texts';
import { startThemeInPage } from '../theme';

const website: Record<Locale, string> = { en: '../product.html', pl: '../pl/produkt.html' };

const address = new URLSearchParams(window.location.search);
startThemeInPage(address.get('theme'));
const asked = address.get('lang');
let locale: Locale = locales.find((l) => l === asked) ?? (navigator.language.toLowerCase().startsWith('pl') ? 'pl' : 'en');
document.documentElement.lang = locale;
document.title = demoTexts[locale].title;

const element = document.getElementById('root');
if (!element) throw new Error('Missing #root element');
const root = createRoot(element);
const network = window.fetch.bind(window);

async function start() {
  const text = demoTexts[locale];
  root.render(
    <p className="boot" role="status">
      {text.loading}
    </p>,
  );
  try {
    const response = await network(recordingUrl);
    if (!response.ok) throw new Error(`Recording: ${response.status}`);
    const server = createServer(movedTo(Date.now(), await response.text()), () => locale);
    window.fetch = async (input, init) => {
      const url = new URL(input instanceof Request ? input.url : input, window.location.href);
      if (!url.pathname.startsWith('/api/v1/')) return new Response(null, { status: 404 });
      init?.signal?.throwIfAborted();
      const body: unknown = typeof init?.body === 'string' && init.body.startsWith('{') ? JSON.parse(init.body) : {};
      const address = url.pathname.slice('/api/v1/'.length) + url.search;
      const answer = server.answer(init?.method ?? 'GET', address, body);
      if (answer.refused) refuse(answer.refused);
      else if (answer.status === 404) console.warn(`The recording has no answer for ${init?.method ?? 'GET'} ${address}`);
      if (typeof answer.body === 'string') return new Response(answer.body, { status: answer.status });
      return answer.status === 204 ? new Response(null, { status: 204 }) : Response.json(answer.body ?? {}, { status: answer.status });
    };
  } catch {
    root.render(
      <div className="boot" role="alert">
        <p>{text.failed}</p>
        <button type="button" className="button-secondary" onClick={() => void start()}>
          {text.retry}
        </button>
      </div>,
    );
    return;
  }
  root.render(
    <StrictMode>
      <Demo
        initialLocale={locale}
        website={website}
        onLocale={(next) => {
          locale = next;
          window.history.replaceState(null, '', `?lang=${next}${window.location.hash}`);
        }}
      />
    </StrictMode>,
  );
}

keepAddressInHash();
void start();
