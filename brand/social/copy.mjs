// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Everything the kit says, in Polish and English. Titles and facts follow the
// website (web/site/src/i18n.ts); edit here and run kit.mjs again.
// In a title, a [bracketed] part gets the blue highlight of the site's hero.

export const ui = {
  pl: {
    example: 'Dane przykładowe', cta: 'Zobacz na GitHubie', release: 'Wydanie', base: 'Baza instalacji', day: 'Dzień', evidence: 'Dowody',
    st: { unknown: 'nieznane', pending: 'oczekuje', fixed: 'potwierdzone', affected: 'podatne', stale: 'nieaktualne' },
    node: { unknown: 'nieznany', fixed: 'potwierdzony', affected: 'podatny', stale: 'nieaktualny' },
    nodes: ['Chmura', 'Serwer klienta', 'Stacja robocza'], published: 'Opublikowana poprawka', verified: 'Potwierdzona poprawka',
    record: { title: 'Rekord dowodu', valid: 'ważny 30 dni', rows: [['Źródło', 'manifest runtime'], ['Metoda', 'odczyt procesu'], ['Zakres', 'Klient C · app-01'], ['Zaobserwowano', '2026-11-05 12:04'], ['Build', '4.2.1+431'], ['Wynik', 'potwierdzona']] },
    build: { digest: 'Skrót artefaktu', sbom: 'SBOM', differs: 'Inny skrót, osobny build' },
    camp: { id: 'Kampania C-0142', title: 'Weryfikacja poprawki 4.2.1', done: '3 z 4 potwierdzone', close: 'Zamknij jako zweryfikowaną', lock: 'Zablokowane: 1 węzeł nieznany', why: ['manifest runtime', 'manifest runtime', 'manifest runtime', 'tylko „zaktualizowaliśmy”'] },
    fleet: [['Klient A', '4.2.1', 'fixed'], ['Klient B', '4.2.0', 'affected'], ['Klient C', '4.2.1', 'stale']],
  },
  en: {
    example: 'Example data', cta: 'See it on GitHub', release: 'Release', base: 'Installed base', day: 'Day', evidence: 'Evidence',
    st: { unknown: 'unknown', pending: 'pending', fixed: 'verified', affected: 'affected', stale: 'stale' },
    node: { unknown: 'unknown', fixed: 'verified', affected: 'affected', stale: 'stale' },
    nodes: ['Cloud', 'Customer server', 'Workstation'], published: 'Published fix', verified: 'Verified fix',
    record: { title: 'Evidence record', valid: 'valid 30 days', rows: [['Source', 'runtime manifest'], ['Method', 'read of the process'], ['Scope', 'Customer C · app-01'], ['Observed', '2026-11-05 12:04'], ['Build', '4.2.1+431'], ['Result', 'verified']] },
    build: { digest: 'Artifact digest', sbom: 'SBOM', differs: 'Different digest, separate build' },
    camp: { id: 'Campaign C-0142', title: 'Verify fix 4.2.1', done: '3 of 4 confirmed', close: 'Close as verified', lock: 'Blocked: 1 node unknown', why: ['runtime manifest', 'runtime manifest', 'runtime manifest', 'only “we updated”'] },
    fleet: [['Customer A', '4.2.1', 'fixed'], ['Customer B', '4.2.0', 'affected'], ['Customer C', '4.2.1', 'stale']],
  },
};

export const cover = {
  pl: { title: ['Poprawka wydana.', 'Teraz to [udowodnij.]'], line: 'Śledzenie poprawek bezpieczeństwa u klientów' },
  en: { title: ['Fix shipped.', 'Now [prove it.]'], line: 'Tracking security fixes at your customers' },
};

// scene: which render; face: Afi's official face; view: what the panels show
export const posts = [
  {
    id: 'poprawka-wydana', scene: 'racks', face: 'idle',
    pl: { title: 'Poprawka wydana.|Teraz to [udowodnij.]', body: 'Aftory pokazuje, które instalacje u klientów mają już poprawkę bezpieczeństwa, a których nikt jeszcze nie potwierdził.' },
    en: { title: 'Fix shipped.|Now [prove it.]', body: 'Aftory shows which customer installations already run a security fix and which ones nobody can confirm yet.' },
  },
  {
    id: 'opublikowana-potwierdzona', layout: 'compare', face: 'sus',
    pl: { body: 'Ticket mówi „naprawione” przy trzech instalacjach. Sprawdzenie działającej aplikacji jest tylko z jednej.' },
    en: { body: 'The ticket says fixed on all three installations. A check of the running app exists for only one.' },
  },
  {
    id: 'kazdy-serwer-osobno', scene: 'nodes', view: 'nodes', example: true,
    pl: { title: 'Każdy serwer liczy się osobno.', body: 'Jeśli jeden serwer jest potwierdzony, a drugi nic nie przysłał, ten drugi zostaje nieznany.' },
    en: { title: 'Each server is counted on its own.', body: 'If one server is confirmed and another sent nothing, the other one stays unknown.' },
  },
  {
    id: 'dwa-buildy', scene: 'builds', view: 'builds', example: true,
    pl: { title: 'Dwa buildy 4.2.1 to dwa różne wydania.', body: 'Aftory zapisuje każdy build z jego skrótem sha256 i SBOM-em, więc nie zostaną pomylone.' },
    en: { title: 'Two builds of 4.2.1 are two releases.', body: 'Aftory records every build with its sha256 digest and SBOM, so they don’t get mixed up.' },
  },
  {
    id: 'skad-ten-stan', scene: 'console', view: 'record', face: 'focus', example: true,
    pl: { title: 'Przy każdym stanie widać, skąd się wziął.', body: 'Dowód ma źródło, metodę, czas, zakres i datę ważności. Nic nie jest nadpisywane.' },
    en: { title: 'Every state shows where it came from.', body: 'Evidence has a source, a method, a time, a scope and an expiry date. Nothing is overwritten.' },
  },
  {
    id: 'kampania-czeka', scene: 'campaign', view: 'campaign', example: true,
    pl: { title: 'Kampania czeka, dopóki czegoś brakuje.', body: 'Nie zamkniesz jej jako zweryfikowanej, jeśli choć jeden węzeł jest nieznany.' },
    en: { title: 'A campaign stays open while something is missing.', body: 'You can’t close it as verified while any node is still unknown.' },
  },
  {
    id: 'wszystkie-instalacje', scene: 'fleet', view: 'fleet', face: 'idle', example: true,
    pl: { title: 'Wszystkie instalacje na jednej liście.', body: 'Chmura, serwery u klientów, stacje robocze. Każda z wersją i ostatnim sprawdzeniem.' },
    en: { title: 'All your installations in one list.', body: 'Cloud, customer servers, workstations. Each with its version and last check.' },
  },
  {
    id: 'czego-nie-robi', layout: 'rules', face: 'wink',
    pl: { title: 'Czego Aftory nie robi.', rules: [['Tylko odczyt', 'Nie uruchamia żadnych poleceń na Twoich serwerach ani u klientów.'], ['Bez haseł klientów', 'Nie przechowuje haseł ani kluczy do cudzych systemów.'], ['Nie łata sam', 'Pokazuje, co trzeba zrobić. Aktualizację robi Twój zespół.']] },
    en: { title: 'What Aftory doesn’t do.', rules: [['Read-only', 'It runs no commands on your servers or at your customers.'], ['No customer passwords', 'It doesn’t store passwords or keys to anyone else’s systems.'], ['No automatic patching', 'It shows what needs doing. Your team does the update.']] },
  },
  {
    id: 'za-darmo-niekomercyjnie', scene: 'zero', face: 'happy',
    pl: { title: 'Za darmo do każdego niekomercyjnego celu.', body: 'Nauka, testy, projekty prywatne, szkoły, fundacje. Użycie w firmie wymaga osobnej licencji.' },
    en: { title: 'Free for any noncommercial purpose.', body: 'Learning, testing, hobby projects, schools, charities. Use in a company needs a separate license.' },
  },
];

// one carousel: the site's forty-day story. rows: cloud, customer server, workstation
export const carousel = {
  id: 'czterdziesci-dni',
  slides: [
    { scene: 'racks', face: 'idle', pl: { title: 'Jedna poprawka, czterdzieści dni.', body: 'Jedno wydanie trafia do trzech instalacji. Przesuń i zobacz, co wiadomo o każdej z nich.' }, en: { title: 'One fix, forty days.', body: 'One release goes to three installations. Swipe to see what is known about each of them.' } },
    { day: 0, face: 'idle', rows: [['4.2.0', 'unknown'], ['4.2.0', 'unknown'], ['4.2.0', 'unknown']], pl: { title: 'Klient pobiera instalator.', body: 'Nic nie zostało jeszcze zainstalowane.' }, en: { title: 'The customer downloads the installer.', body: 'Nothing has been installed yet.' } },
    { day: 2, face: 'focus', rows: [['4.2.1', 'pending'], ['4.2.1', 'pending'], ['4.2.1', 'pending']], pl: { title: 'Pipeline zgłasza wdrożenie.', body: 'Aftory czeka na sprawdzenie działającej aplikacji.' }, en: { title: 'The pipeline reports a deployment.', body: 'Aftory waits for a check of the running app.' } },
    { day: 5, face: 'happy', rows: [['4.2.1', 'fixed'], ['4.2.1', 'fixed'], ['4.2.1', 'fixed']], pl: { title: 'Przychodzi sprawdzenie z działającej aplikacji.', body: 'Dopiero teraz wszystkie trzy są potwierdzone.' }, en: { title: 'A check of the running app comes in.', body: 'Only now are all three verified.' } },
    { day: 9, face: 'shock', rows: [['4.2.1', 'fixed'], ['4.2.0', 'affected'], ['4.2.1', 'fixed']], pl: { title: 'Klient wraca do starej wersji.', body: 'Serwer znowu jest podatny.' }, en: { title: 'The customer goes back to the old version.', body: 'The server is affected again.' } },
    { day: 40, face: 'sleep', rows: [['4.2.1', 'fixed'], ['4.2.0', 'affected'], ['4.2.1', 'stale']], pl: { title: 'Potwierdzenie traci ważność.', body: 'Stacja robocza od 30 dni nic nie przysłała.' }, en: { title: 'The confirmation expires.', body: 'The workstation has sent nothing for 30 days.' } },
    { layout: 'compare', face: 'sus', pl: { body: 'Ticket od dawna mówi „naprawione”. Po czterdziestu dniach potwierdzona jest jedna instalacja z trzech.' }, en: { body: 'The ticket has said fixed for weeks. After forty days, one installation out of three is confirmed.' } },
  ],
};

export const ads = [
  {
    id: 'udowodnij', scene: 'racks', face: 'idle',
    pl: { title: 'Poprawka wydana.|Teraz to [udowodnij.]', body: 'Zobacz, które instalacje u klientów naprawdę ją mają.' },
    en: { title: 'Fix shipped.|Now [prove it.]', body: 'See which customer installations really run it.' },
  },
  {
    id: 'zamkniety-ticket', scene: 'console', view: 'day', day: 40, rows: [['4.2.1', 'fixed'], ['4.2.0', 'affected'], ['4.2.1', 'stale']], face: 'sus', example: true,
    pl: { title: 'Zamknięty ticket nie mówi, jaka wersja działa u klienta.', body: 'Aftory sprawdza to w działających instalacjach.' },
    en: { title: 'A closed ticket doesn’t say which version runs at the customer.', body: 'Aftory checks it in running installations.' },
  },
  {
    id: 'na-swoim-serwerze', scene: 'module', view: 'module', face: 'wink', example: true,
    pl: { title: 'Instalujesz u siebie.|Dane zostają u Ciebie.', body: 'Aftory działa na Twoim serwerze z Linuksem i Dockerem.' },
    en: { title: 'You install it yourself.|The data stays with you.', body: 'Aftory runs on your own server with Linux and Docker.' },
  },
];

export const highlights = [
  { id: 'produkt', icon: 'package', pl: 'Produkt', en: 'Product' },
  { id: 'jak-to-dziala', icon: 'route', pl: 'Jak to działa', en: 'How it works' },
  { id: 'instalacja', icon: 'terminal', pl: 'Instalacja', en: 'Install' },
  { id: 'licencja', icon: 'scale', pl: 'Licencja', en: 'License' },
  { id: 'pytania', icon: 'circle-question-mark', pl: 'Pytania', en: 'FAQ' },
];
