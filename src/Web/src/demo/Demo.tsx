// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The browser demo (PSCP-127, docs/96): the real interface over a recording, under a bar that says so on every screen.
import { useEffect, useState, type MouseEvent, type ReactNode } from 'react';
import { App } from '../App';
import { GuideMemoryContext, type GuideMemory } from '../guide/GuideProvider';
import { I18nCore, locales, useI18n, type Locale } from '../i18n/core';
import { messages } from '../i18n/messages';
import { SessionProvider } from '../session/SessionProvider';
import type { Refusal } from './server';
import { demoTexts } from './texts';

type Notice = Refusal | 'link';

/** Tells the bar what the demo refused; main.tsx connects it to the recorded server. */
export const refusals = new EventTarget();
export const refuse = (what: Notice) => refusals.dispatchEvent(new CustomEvent('refused', { detail: what }));

const noticeMs = 8000;

function Bar({ website }: { website: Record<Locale, string> }) {
  const { locale, setLocale } = useI18n();
  const text = demoTexts[locale];
  useEffect(() => {
    document.title = text.title;
  }, [text]);
  return (
    <aside className="demo-bar" aria-label={text.label}>
      <p>
        <strong>{text.label}</strong>
        <span className="demo-bar__long">{text.about}</span>
        <span className="demo-bar__short">{text.aboutShort}</span>
      </p>
      <div className="demo-bar__side">
        <div className="lang" role="group" aria-label={text.language}>
          {locales.map((l) => (
            <button key={l} type="button" className="lang-option" aria-pressed={locale === l} onClick={() => setLocale(l)}>
              {l.toUpperCase()}
            </button>
          ))}
        </div>
        <a href={website[locale]}>{text.leave}</a>
      </div>
    </aside>
  );
}

function RefusalNotice() {
  const { locale } = useI18n();
  const text = demoTexts[locale];
  const [shown, setShown] = useState<{ what: Notice; n: number } | null>(null);
  useEffect(() => {
    const show = (e: Event) => setShown((now) => ({ what: (e as CustomEvent<Notice>).detail, n: (now?.n ?? 0) + 1 }));
    refusals.addEventListener('refused', show);
    return () => refusals.removeEventListener('refused', show);
  }, []);
  useEffect(() => {
    if (!shown) return;
    const timer = setTimeout(() => setShown(null), noticeMs);
    return () => clearTimeout(timer);
  }, [shown]);
  return (
    <div className="demo-notice" role="status">
      {shown && (
        <p key={shown.n}>
          <span>{text[shown.what]}</span>
          <button type="button" className="button-quiet" onClick={() => setShown(null)}>
            {text.close}
          </button>
        </p>
      )}
    </div>
  );
}

/** Links of the invented company (halvorn.example) lead nowhere, so they say that instead of opening an error page. */
function stopInventedLinks(e: MouseEvent) {
  const link = (e.target as Element).closest?.('a[href]');
  if (!(link instanceof HTMLAnchorElement)) return;
  const invented = link.protocol === 'mailto:' || link.hostname.endsWith('.example') || link.hostname.endsWith('.test');
  if (!invented && !link.pathname.startsWith('/api/')) return;
  e.preventDefault();
  refuse(invented ? 'link' : 'file');
}

/** Keeps the guide's place while the language changes, in the page alone. Visitors came to look around, so nothing invites them. */
function pageMemory(): GuideMemory {
  const held = new Map<string, string>();
  return {
    read: (kind, key) => held.get(key) ?? (kind === 'kept' ? '{"done":[],"welcomed":true}' : null),
    write: (_, key, value) => void held.set(key, value),
  };
}

/** Starts the screens again in the other language: what the invented people typed changes with it. */
function Screens({ leave }: { leave: (locale: Locale) => void }) {
  const { locale } = useI18n();
  return (
    <SessionProvider key={locale} redirect={() => leave(locale)}>
      <App />
    </SessionProvider>
  );
}

export function Demo({
  initialLocale,
  onLocale,
  website,
  leave = (url) => window.location.assign(url),
}: {
  initialLocale: Locale;
  onLocale: (locale: Locale) => void;
  website: Record<Locale, string>;
  leave?: (url: string) => void;
}): ReactNode {
  const [memory] = useState(pageMemory);
  return (
    <I18nCore catalog={messages} initialLocale={initialLocale} onLocale={onLocale}>
      <div className="demo" onClickCapture={stopInventedLinks}>
        <Bar website={website} />
        <GuideMemoryContext.Provider value={memory}>
          <Screens leave={(locale) => leave(website[locale])} />
        </GuideMemoryContext.Provider>
        <RefusalNotice />
      </div>
    </I18nCore>
  );
}
