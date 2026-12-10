# Backlog MVP — Aftory

Status: proponowany backlog v0.7. Zadania niżej są otwarte; ukończone przeniesiono do DONE_TASKS.md. P0 = MUST, P1 = SHOULD, P2 = poza MVP. Kolejność wynika z zależności, nie z kalendarza. ID pozostają niezmienne. Na początkowym etapie obowiązuje local-first: GitHub bez CI/CD projektu, wszystkie kontrole lokalnie; wdrożenie automatyzacji dopiero po odrębnej zgodzie właściciela. Zob. ADR-013/018. `AC` = kryteria akceptacji zadania; pełne szczegóły w dokumentach.

## M0 — fundament i laboratorium

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-001 | P0 | Zatwierdzić scope, ADR, identyfikację marki i model pilota (2026-12-01: zakres i ADR-001–012 zaakceptowane, PR #5; brakuje danych do NOTICE.md) | — | Zapis decyzji; otwarte kwestie z docs/09 przypisane; uzupełnione dane właściciela w NOTICE.md; niezmieniony tekst PolyForm w LICENSE.md; odrębne warunki komercyjne i przegląd licencji zależności przed udostępnieniem |

## M1 — rejestry i pionowy przepływ danych

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|

## M2 — Evidence i Exposure (rdzeń)

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|

## M3 — Planner i kampanie

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|

## M4 — rzeczywiste integracje

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|

## M4b — Collector i Continuous Fleet Intelligence

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|

## M5 — wydanie pilotażowe i walidacja

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-053 | P0 | Wywiady problemowe i rekrutacja (R&D, równolegle) | 001 | Zapis wyników G1/G2, bez fikcyjnych kontaktów, decyzja GO/PIVOT/STOP |
| PSCP-054 | P0 | Porównanie konkurencji i benchmark na tym samym scenariuszu | 002,053 (porównanie można rozpocząć wcześniej); 044 dla PSCP | Wyniki G4, dowody wersji konkurenta i czas/rygor pomiaru |
| PSCP-055 | P0 | Pilotaże i decyzja o komercjalizacji | 052–054 | G5, pomiar wartości, feedback, decyzja o dalszej inwestycji; nie oznaczać GO przy braku danych |

| PSCP-057 | P0 | CRA: analiza zakresu i mapa wymagań, dowodów, luk i odpowiedzialności | 001; równolegle | Oficjalne źródła, ocena prawna także samego Aftory, roadmapa do 11.12.2027, brak deklaracji certyfikacji |
| PSCP-058 | P0 | Model Community i umowy komercyjne, prawa SDK, warunki dystrybucji | 001,057 | docs/14, ADR-024; oddzielna licencja/zgoda, limit i definicje, prawny review, bez modyfikacji PolyForm i bez billing |

## M6 — rozwój po MVP (decyzje właściciela 2026-12-10, docs/16 §6a)

Bez stałych cykli wydań: funkcje powstają po kolei, każda jako osobne zadanie z PR, dopóki właściciel nie ma własnego środowiska (homelab) do pilota. Kolejność poniżej jest priorytetem; uwagi z pilota (PSCP-055) mają pierwszeństwo. Na pozycji VEX (po PSCP-083) wchodzi PSCP-061 (niżej w P1, eksport tylko zatwierdzonych ocen).

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-080 | P1 | mapowanie grup z IdP na role | 005 | Konfiguracja per organizacja, roszczenie OIDC → rola; brak mapowania nie daje dostępu; testy odmowy i audyt zmian; docs/17 |
| PSCP-081 | P1 | changelog w aplikacji i wersja z paczki | 056 | Notatki wydania z paczki, bez sprawdzania wersji przez internet; informacja dla administratora po aktualizacji |
| PSCP-082 | P1 | drugi worker i strojenie PostgreSQL | 051, 065 | Pomiar dwóch workerów (`SKIP LOCKED`), czas od zdarzenia do oceny przy przeciążeniu z docs/48 §6; zalecenia do runbooka |
| PSCP-083 | P1 | import KEV i EPSS z pliku, kolejność podatności i kampanii | 014, 030 | Plik dostarcza administrator, Aftory nie łączy się na zewnątrz; wpływ tylko na sortowanie i priorytet, nigdy na stan bezpieczeństwa ani dowód; data i źródło pliku widoczne |
| PSCP-084 | P1 | pakiet dowodów dla klienta (HTML, CSV, PDF) | 035, 049 | Raport per klient: co było podatne, co zweryfikowano, kiedy i jakim dowodem, z mianownikiem i unknown; PDF bez płatnych bibliotek (licencja zależności sprawdzona w PR); viewer może eksportować (docs/47) |
| PSCP-085 | P1 | zegar zgłoszeń CRA dla aktywnie wykorzystywanych podatności (24 h, 72 h, 14 dni) | 057, 083 | Ślad: kiedy producent się dowiedział, co i kiedy zrobił; bez wysyłki do ENISA i bez deklaracji zgodności |
| PSCP-086 | P1 | powiadomienia webhook (alarmy, wygasające dowody, nowe raporty) | 051 | Opcjonalne, włącza administrator; z serwera klienta, bez usługi dostawcy; podpis HMAC, ponowienia, bez danych wrażliwych w treści; FR-029 bez zmian (brak obowiązkowej wysyłki) |
| PSCP-087 | P1 | Tokeny API użytkowników (tylko odczyt na start) | 005, 050 | Zakres, wygasanie, odwołanie, audyt każdego użycia; trasa w macierzy docs/47 |
| PSCP-088 | P1 | Raporty skanerów: Trivy, Grype, OSV-Scanner, SARIF | 014 | Adaptery na format ustaleń z docs/23, fixtures z prawdziwych narzędzi; wchodzi, gdy używa go firma pilotażowa |
| PSCP-089 | P1 | Collector SDK dla Javy (JVM): spike metody tożsamości, potem SDK | 045 | Wybór właściciela 2026-12-10; tożsamość z SHA-256 JAR-ów faktycznie załadowanych; lab jak PSCP-002; „wspierane” dopiero po testach (ADR-026) |

## P1 — po pełnym pionowym przepływie i decyzji

| ID | Zadanie | Zależności | AC |
|---|---|---|---|
| PSCP-060 | SPDX i dodatkowe formaty SBOM | 011 | FR-014; testy walidacji i mapowania |
| PSCP-061 | VEX import/eksport | 015 | FR-035; jawny status approval |
| PSCP-062 | Podpisane raporty offline, rejestracja/rotacja kluczy | 020–023 | FR-047; replay, revocation, metodologia pomiaru |
| PSCP-063 | Adapter Jira i dokumentacja kontraktu zewnętrznego GitHub Actions | 043 | FR-066/075; status ticketu nie zamyka podatności; brak workflow projektu; przykłady wykonywalne dopiero po odrębnej zgodzie |
| PSCP-064 | Synchronizacja CRM/ITSM i discovery wydań | 043 | Idempotentne mapowanie, bez zgadywania tożsamości |

## Design i marketing — osobny strumień (bez blokowania P0)

| ID | P | Zadanie | Zależności | AC |
|---|---|---|---|---|
| PSCP-070 | P1 | Dopracować i zweryfikować design system Aftory i Afi Peak | 001 | ADR-016/017/020 i docs/10–13; zachowanie zaakceptowanej sylwetki, znaku i palety; test czytelności w 32 px, klawiatury i reduced motion; własne assety; bez nowych usług |
| PSCP-071 | P1 | Przenieść tokeny i komponenty do frontend MVP | 070 | zgodność docs/04 i docs/11; niezależna koncepcja UI oparta na procesach; ekran Overview + tabele + panel szczegółów + statusy; bez dublowania procesów; review jakości i oryginalności |
| PSCP-072 | P1 | Zaprojektować niezależną stronę PL/EN i doprowadzić ją do gotowości publikacji | 070 | ADR-020, docs/10–12; uzasadniona architektura informacji, review oryginalności (kompozycja, sekcje, efekty, copy), brak generycznego AI slopu, akceptacja właściciela koncepcji przed implementacją, test tłumaczeń, dostępności i responsywności, prawdziwe CTA, zatwierdzona licencja, informacje o prywatności; bez kolejnych samodzielnych prototypów HTML; publikacja wyłącznie po zgodzie |
| PSCP-074 | P1 | Wspólny komponent Afi i szablony treści social | 070 | docs/13; jedna geometria, 8 emocji, opcjonalna animacja, statyczny fallback, eksport SVG; co najmniej 3 przykładowe materiały PL/EN, bez automatycznej publikacji i płatnych usług |
| PSCP-073 | P1 | Weryfikacja nazwy, znaku, domeny i praw do assetów | 001 | sprawdzenie odpowiednich rejestrów znaków i domen, zapis wyników; przed publicznym użyciem |

Dawne prototypy landing page zostały wycofane jako wzorce; nie tworzyć kolejnych. Studio maskotki jest jedynie demonstratorem assetów. Żadne z powyższych zadań nie jest ukończone. Nie tworzyć workflow CI/CD, GitHub Pages ani płatnych usług.

## Strategia i dokumentacja (odrębny strumień)

| ID | P | Zadanie | Zależności | AC |
|---|---|---|---|---|
| PSCP-076 | P1 | Community-led/product-led marketing i aktualizacja copy PL/EN | 072,074,058 | docs/10/12/15; własne demo, changelog, treści techniczne, social Afi, transparentne statusy, bez kopiowania OpenBot ani obietnic niegotowych funkcji |
| PSCP-077 | P1 | Benchmark TCO, konwersji Community i codziennej wartości | 053,054,058 | Rzeczywiste koszty, porównywalne zakresy ofert, częstotliwość użytkowania, brak niepotwierdzonych twierdzeń cenowych |
| PSCP-078 | P1 | Roadmapa funkcji wspierających CRA do 11.12.2027 | 057,044 | Priorytety według zweryfikowanej mapy luk, testy, raportowanie i ślad dowodowy; bez deklaracji zgodności |
| PSCP-079 | P0 | Uzgodnić i zrewidować dokumentację kierunku Post-Release Intelligence | 001 (decyzje właściciela; dokumentacja równolegle) | ADR-021–025, docs/15, aktualizacja FR i backlogu; PR i akceptacja właściciela; nie oznaczać implementacji jako wykonanej |

## P2 — kierunki dalsze (nie są zadaniami implementacyjnymi MVP)

**Odroczone CI/CD repozytorium:** GitHub Actions, automatyczny build/test/release/deploy, runnerzy, wymagane status checks. Brak aktywnego zadania implementacyjnego; powrót wyłącznie po decyzji właściciela i zatwierdzeniu budżetu (ADR-013).

Security Time Machine z pełną rekonstrukcją historycznej wiedzy; privacy-preserving evidence exchange; rozszerzony coverage intelligence; solver z ryzykiem i prawdopodobieństwem sukcesu; portal klienta i federacja; automatyzacja wysyłki po autoryzacji; billing; szerszy ekosystem integracji; dodatkowe technologie runtime. Każdy kierunek wymaga odrębnej decyzji produktowej, specyfikacji, testów i ID przed realizacją. Roadmapa technologiczna i granice deklarowanego wsparcia: [docs/15 §2.1](docs/15_POST_RELEASE_INTELLIGENCE.md#21-zakres-wsparcia-technologicznego), ADR-026; doprecyzowanie dokumentacji w PSCP-079, bez uruchamiania implementacji P2.

SaaS jest odroczony do odrębnej decyzji właściciela po stabilizacji self-hosted, walidacji kosztów, bezpieczeństwa i popytu. Nie uruchamiać hostingu ani CI/CD w ramach tej rewizji.
