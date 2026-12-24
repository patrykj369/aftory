// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The demo's own words (PSCP-127). They stay out of i18n/messages.ts, so the installed product does not carry them.
import type { Locale } from '../i18n/core';

const en = {
  title: 'Aftory demo',
  label: 'Demo',
  about: 'Halvorn Software and its customers are invented. Your changes disappear when you reload.',
  aboutShort: 'Invented company and data',
  language: 'Language',
  leave: 'Back to the website',
  loading: 'Loading the demo…',
  failed: 'The demo did not load. Check the connection and try again.',
  retry: 'Try again',
  action: 'The demo does not do this. In an installed Aftory it works.',
  file: 'The demo does not hold files. An installed Aftory saves them here.',
  link: 'This address belongs to the invented company, so there is nothing behind it.',
  close: 'Close',
};

export type DemoTexts = typeof en;

export const demoTexts: Record<Locale, DemoTexts> = {
  en,
  pl: {
    title: 'Demo Aftory',
    label: 'Demo',
    about: 'Firma Halvorn Software i jej klienci są zmyśleni. Twoje zmiany znikną po odświeżeniu.',
    aboutShort: 'Zmyślona firma i dane',
    language: 'Język',
    leave: 'Wróć na stronę',
    loading: 'Wczytuję demo…',
    failed: 'Demo się nie wczytało. Sprawdź połączenie i spróbuj ponownie.',
    retry: 'Spróbuj ponownie',
    action: 'Demo tego nie robi. W zainstalowanej Aftory to działa.',
    file: 'Demo nie zawiera plików. Zainstalowana Aftory zapisuje je w tym miejscu.',
    link: 'Ten adres należy do zmyślonej firmy, więc nic pod nim nie ma.',
    close: 'Zamknij',
  },
};
