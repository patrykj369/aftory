// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import type { MessageKey } from './messages';

export const locales = ['en', 'pl'] as const;
export type Locale = (typeof locales)[number];

const STORAGE_KEY = 'aftory.locale';

interface I18nValue {
  locale: Locale;
  setLocale: (locale: Locale) => void;
  t: (key: MessageKey) => string;
  formatDateTime: (value: Date) => string;
  /** Day only, for due dates. */
  formatDate: (value: Date) => string;
}

const I18nContext = createContext<I18nValue | null>(null);

function readStoredLocale(): Locale | null {
  try {
    const stored = window.localStorage.getItem(STORAGE_KEY);
    return locales.includes(stored as Locale) ? (stored as Locale) : null;
  } catch {
    return null;
  }
}

function detectLocale(): Locale {
  return readStoredLocale() ?? (navigator.language.toLowerCase().startsWith('pl') ? 'pl' : 'en');
}

/**
 * Language of the page, over any set of strings: the application gives all of them (I18nProvider), the customer's own page
 * only its few (viewer/main.tsx). A key that the set lacks is a mistake of the build, caught by the viewer's tests.
 */
export function I18nCore({
  catalog,
  children,
  initialLocale,
  onLocale,
}: {
  catalog: Record<Locale, Partial<Record<MessageKey, string>>>;
  children: ReactNode;
  initialLocale?: Locale;
  /** Takes the choice instead of the browser's storage: the browser demo (PSCP-127) stores nothing. */
  onLocale?: (locale: Locale) => void;
}) {
  const [locale, setLocaleState] = useState<Locale>(() => initialLocale ?? detectLocale());

  useEffect(() => {
    document.documentElement.lang = locale;
  }, [locale]);

  const setLocale = useCallback((next: Locale) => {
    setLocaleState(next);
    if (onLocale) {
      onLocale(next);
      return;
    }
    try {
      window.localStorage.setItem(STORAGE_KEY, next);
    } catch {
      // Storage can be blocked; the choice still applies to this session.
    }
  }, [onLocale]);

  const value = useMemo<I18nValue>(() => {
    const dayFormat = new Intl.DateTimeFormat(locale === 'pl' ? 'pl-PL' : 'en-GB', { dateStyle: 'medium' });
    const dateFormat = new Intl.DateTimeFormat(locale === 'pl' ? 'pl-PL' : 'en-GB', {
      dateStyle: 'medium',
      timeStyle: 'medium',
    });
    return {
      locale,
      setLocale,
      t: (key) => catalog[locale][key] ?? key,
      formatDateTime: (d) => dateFormat.format(d),
      formatDate: (d) => dayFormat.format(d),
    };
  }, [catalog, locale, setLocale]);

  return <I18nContext.Provider value={value}>{children}</I18nContext.Provider>;
}

export function useI18n(): I18nValue {
  const ctx = useContext(I18nContext);
  if (!ctx) throw new Error('useI18n must be used inside I18nProvider');
  return ctx;
}
