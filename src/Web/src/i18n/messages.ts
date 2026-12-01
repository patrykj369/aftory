// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// English-first UI with Polish as the second language (ADR-012). Every user-visible string lives here.

export const locales = ['en', 'pl'] as const;
export type Locale = (typeof locales)[number];

const en = {
  'app.skip': 'Skip to content',
  'nav.label': 'Main navigation',
  'nav.overview': 'Overview',
  'nav.products': 'Products',
  'nav.installations': 'Installations',
  'nav.vulnerabilities': 'Vulnerabilities',
  'nav.evidence': 'Evidence',
  'nav.planner': 'Gap Planner',
  'nav.campaigns': 'Campaigns',
  'nav.integrations': 'Integrations',
  'nav.administration': 'Administration',
  'nav.unavailable': 'Not available yet',
  'topbar.environment': 'Local environment',
  'topbar.language': 'Language',
  'overview.title': 'Overview',
  'overview.lead': 'Releases, installations and the evidence of what actually runs, in one place.',
  'status.title': 'Platform status',
  'status.api': 'API',
  'status.version': 'Version',
  'status.checkedAt': 'Checked at',
  'status.checking': 'Checking…',
  'status.connected': 'Connected',
  'status.unavailable': 'Unavailable',
  'status.unavailableHint': 'The API did not answer. Check that the api container is running.',
  'status.retry': 'Check again',
  'empty.title': 'No data yet',
  'empty.body':
    'Products, installations and evidence will appear here once they are registered. An empty view means nothing has been imported, not that nothing is affected.',
} as const;

export type MessageKey = keyof typeof en;

const pl: Record<MessageKey, string> = {
  'app.skip': 'Przejdź do treści',
  'nav.label': 'Nawigacja główna',
  'nav.overview': 'Przegląd',
  'nav.products': 'Produkty',
  'nav.installations': 'Instalacje',
  'nav.vulnerabilities': 'Podatności',
  'nav.evidence': 'Dowody',
  'nav.planner': 'Planer luk',
  'nav.campaigns': 'Kampanie',
  'nav.integrations': 'Integracje',
  'nav.administration': 'Administracja',
  'nav.unavailable': 'Jeszcze niedostępne',
  'topbar.environment': 'Środowisko lokalne',
  'topbar.language': 'Język',
  'overview.title': 'Przegląd',
  'overview.lead': 'Wydania, instalacje i dowody tego, co naprawdę działa, w jednym miejscu.',
  'status.title': 'Stan platformy',
  'status.api': 'API',
  'status.version': 'Wersja',
  'status.checkedAt': 'Sprawdzono',
  'status.checking': 'Sprawdzanie…',
  'status.connected': 'Połączono',
  'status.unavailable': 'Niedostępne',
  'status.unavailableHint': 'API nie odpowiada. Sprawdź, czy kontener api działa.',
  'status.retry': 'Sprawdź ponownie',
  'empty.title': 'Brak danych',
  'empty.body':
    'Produkty, instalacje i dowody pojawią się tutaj po ich zarejestrowaniu. Pusty widok oznacza brak importu, a nie brak wpływu.',
};

export const messages: Record<Locale, Record<MessageKey, string>> = { en, pl };
