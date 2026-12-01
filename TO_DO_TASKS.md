# Backlog MVP — Aftory

Status: proponowany backlog v0.7. Wszystkie zadania niżej są otwarte. P0 = MUST, P1 = SHOULD, P2 = poza MVP. Kolejność wynika z zależności, nie z kalendarza. ID pozostają niezmienne. Na początkowym etapie obowiązuje local-first: GitHub bez CI/CD projektu, wszystkie kontrole lokalnie; wdrożenie automatyzacji dopiero po odrębnej zgodzie właściciela. Zob. ADR-013/018. `AC` = kryteria akceptacji zadania; pełne szczegóły w dokumentach.

## M0 — fundament i laboratorium

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-001 | P0 | Zatwierdzić scope, ADR, identyfikację marki i model pilota | — | Zapis decyzji; otwarte kwestie z docs/09 przypisane; uzupełnione dane właściciela w NOTICE.md; niezmieniony tekst PolyForm w LICENSE.md; odrębne warunki komercyjne i przegląd licencji zależności przed udostępnieniem |
| PSCP-002 | P0 | Spike: publiczna aplikacja .NET, 3 buildy, realny SBOM/SCA, 3–5 instalacji | 001 | Powtarzalny lab, bezpieczne dane, manifest runtime; T-INT-01 w części lab |
| PSCP-003 | P0 | Scaffold .NET/React/DB, Compose, repo i lokalne skrypty kontroli | 001 | Lokalny smoke, build/test/lint/SCA/secret scan/SBOM, bez sekretów; brak workflow GitHub Actions, runnerów i CI/CD projektu; NFR-10/11 |
| PSCP-004 | P0 | Kontrakty OpenAPI, JSON Schema, CSV i model migracji | 001,002,003 | Wersjonowane kontrakty i fixtures, walidacja; FR-070 |
| PSCP-005 | P0 | Tożsamość, OIDC, członkostwo, RBAC, tenant isolation | 003,004 | FR-001–003; T-SEC-01/02/07 na pierwszych zasobach |
| PSCP-006 | P0 | Audyt, storage, outbox, worker i idempotencja | 003–005 | FR-004/070/074; testy restartu, retry, błędów i izolacji |

## M1 — rejestry i pionowy przepływ danych

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-010 | P0 | Product Registry, wydania i manifesty | 004–006 | FR-010/011; T-REG-01 |
| PSCP-011 | P0 | Import CycloneDX, rewizje i raw storage | 010 | FR-012/013; T-REG-02 |
| PSCP-012 | P0 | Customers, installations, nodes, topology | 005,010 | FR-020–022/024; zakres i historia |
| PSCP-013 | P0 | CSV preview/commit oraz mapowanie zewnętrzne | 012,006 | FR-023; T-REG-03 |
| PSCP-014 | P0 | Finding registry i import plikowy | 011,006 | FR-030; T-SCA-01, idempotencja |
| PSCP-015 | P0 | Oceny wydań, approval i rewizje | 014,005 | FR-031/032; T-SCA-01/02 |

## M2 — Evidence i Exposure (rdzeń)

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-020 | P0 | Źródła, mapowanie tożsamości i polityki dowodów | 005,012 | FR-040; scope i revocation |
| PSCP-021 | P0 | Ingest zdarzeń z walidacją, kwarantanną i idempotencją | 004,006,020 | FR-041/070; T-EV-04/T-SEC-02 |
| PSCP-022 | P0 | Manifest runtime, rozpoznanie release i jakość dowodu | 010,021 | FR-042/043; T-EV-01–03 |
| PSCP-023 | P0 | Silnik węzła, konflikty, TTL i invalidacja | 015,022 | FR-044–046; T-EV-04/07–09 |
| PSCP-024 | P0 | Agregacja instalacji i atomowe luki | 012,023 | FR-033/050; T-EV-05/06 |
| PSCP-025 | P0 | Widok wpływu, szczegóły dowodów, filtry i explainability | 024 | FR-034/045; wyniki sumują się do scope |

## M3 — Planner i kampanie

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-030 | P0 | Kampania i zakres, target release, zadania | 015,024 | FR-060/061; nowe instalacje sygnalizowane |
| PSCP-031 | P0 | Katalog akcji i ograniczeń, edycja kosztów | 024,030 | FR-051; walidacja akcji i scope |
| PSCP-032 | P0 | Solver dokładny/heurystyczny i wyjaśnienie | 031 | FR-052/053; T-PL-01–03, porównanie z brute-force |
| PSCP-033 | P0 | UI planera, snapshot i zatwierdzanie zadań | 032,030 | FR-054/055; T-PL-04, brak duplikacji |
| PSCP-034 | P0 | Komunikacja, wyjątki, closure i reopening | 030,023,024 | FR-062–064; T-CAM-01/T-EV-08/09 |
| PSCP-035 | P0 | Raport CSV/JSON/HTML i overview | 025,033,034 | FR-065; T-CAM-02/T-SEC-04/05; ślad dowodowy |

## M4 — rzeczywiste integracje

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-040 | P0 | Adapter Dependency-Track i mapowanie projektu do release | 011,014,020 | FR-071; rzeczywisty sync w labie, T-INT-01 |
| PSCP-041 | P0 | Referencyjny kontrakt zdarzeń CI/CD (Azure DevOps) i lokalny emitter | 002,010,011,021 | FR-072; manifest/SBOM/deployment jako odrębne wejścia; test lokalny; rzeczywisty zewnętrzny pipeline tylko po autoryzacji i bez nieuzgodnionych kosztów |
| PSCP-042 | P0 | Pomiar runtime Windows/.NET bez stałego agenta | 002,020–023 | FR-073; realny pomiar procesu, hash i test braku restartu |
| PSCP-043 | P0 | Status integracji, retry, kwarantanna, bezpieczny onboarding | 006,040–042 | FR-074; test awarii źródła, T-SEC-06/08 |
| PSCP-044 | P0 | E2E całego workflow na labie | 035,043,045,049 | T-INT-01; scenariusze aktualizacji, częściowego wdrożenia i rollbacku |

## M4b — Collector i Continuous Fleet Intelligence

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-045 | P0 | Aftory Collector SDK: kontrakt, tożsamość, opt-in, pakiet .NET | 004,020–022,042 | FR-076–079; T-SDK-01–03; lab IIS/worker, bez obowiązkowego agenta i zdalnych poleceń |
| PSCP-046 | P0 | Release lifecycle: support/EOL, kanały, target, terminy, rewizje | 010,015 | FR-025/027; T-FLEET-01 |
| PSCP-047 | P0 | Ciągła ocena wersji, świeżości i rozbieżności węzłów | 023,024,045,046 | FR-026/028; T-FLEET-02/03; mixed rollout, rollback, unknown |
| PSCP-048 | P0 | Fleet dashboard, adopcja wydań, zaległości i drill-down | 025,047 | FR-025–028; rozdzielenie polityki aktualizacji i CVE, pełny zakres |
| PSCP-049 | P0 | Raporty cykliczne, snapshoty, harmonogram, eksport | 035,047,048 | FR-029; T-FLEET-03; zakres, czas, unknown, historia, izolacja |

## M5 — wydanie pilotażowe i walidacja

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-050 | P0 | Threat model, testy izolacji, importów i sesji | 044 | T-SEC-01–08; brak krytycznych luk; przegląd wszystkich ścieżek |
| PSCP-051 | P0 | Testy skali, monitoring, retencja, backup/restore | 044 | T-NFR-01–03; rzeczywiste pomiary i runbook |
| PSCP-052 | P0 | Zamknięte środowisko pilota, instrukcje i onboarding | 050,051,001,056 | Bramka techniczna G3; zgody, procedury danych, demo i test smoke; ręczna weryfikacja uprawnienia licencyjnego dla pilota biznesowego |
| PSCP-053 | P0 | Wywiady problemowe i rekrutacja (R&D, równolegle) | 001 | Zapis wyników G1/G2, bez fikcyjnych kontaktów, decyzja GO/PIVOT/STOP |
| PSCP-054 | P0 | Porównanie konkurencji i benchmark na tym samym scenariuszu | 002,053 (porównanie można rozpocząć wcześniej); 044 dla PSCP | Wyniki G4, dowody wersji konkurenta i czas/rygor pomiaru |
| PSCP-055 | P0 | Pilotaże i decyzja o komercjalizacji | 052–054 | G5, pomiar wartości, feedback, decyzja o dalszej inwestycji; nie oznaczać GO przy braku danych |

| PSCP-056 | P0 | Produkcyjna dystrybucja self-hosted (Compose, konfiguracja, backup, aktualizacja) | 044,050,051 | T-HOST-01; bez obowiązkowej usługi cloud, powtarzalny onboarding, runbook, rollback/migracje |
| PSCP-057 | P0 | CRA: analiza zakresu i mapa wymagań, dowodów, luk i odpowiedzialności | 001; równolegle | Oficjalne źródła, ocena prawna także samego Aftory, roadmapa do 11.12.2027, brak deklaracji certyfikacji |
| PSCP-058 | P0 | Model Community i umowy komercyjne, prawa SDK, warunki dystrybucji | 001,057 | docs/14, ADR-024; oddzielna licencja/zgoda, limit i definicje, prawny review, bez modyfikacji PolyForm i bez billing |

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

Security Time Machine z pełną rekonstrukcją historycznej wiedzy; privacy-preserving evidence exchange; rozszerzony coverage intelligence; solver z ryzykiem i prawdopodobieństwem sukcesu; portal klienta i federacja; automatyzacja wysyłki po autoryzacji; billing; szerszy ekosystem integracji; dodatkowe technologie runtime. Każdy kierunek wymaga odrębnej decyzji produktowej, specyfikacji, testów i ID przed realizacją.

SaaS jest odroczony do odrębnej decyzji właściciela po stabilizacji self-hosted, walidacji kosztów, bezpieczeństwa i popytu. Nie uruchamiać hostingu ani CI/CD w ramach tej rewizji.
