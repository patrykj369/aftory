# Backlog MVP — Aftory

Status: proponowany backlog v0.7. Zadania niżej są otwarte; ukończone przeniesiono do DONE_TASKS.md. P0 = MUST, P1 = SHOULD, P2 = poza MVP. Sekcja NEXT określa bieżącą kolejność implementacji; poza nią kolejność wynika z zależności, nie z kalendarza. ID pozostają niezmienne. Na początkowym etapie obowiązuje local-first: GitHub bez CI/CD projektu, wszystkie kontrole lokalnie; wdrożenie automatyzacji dopiero po odrębnej zgodzie właściciela. Zob. ADR-013/018. `AC` = kryteria akceptacji zadania; pełne szczegóły w dokumentach.

## NEXT — najwyższy priorytet implementacyjny (decyzja właściciela 2026-12-18)

**Rozpocząć teraz od PSCP-090, następnie PSCP-091 i PSCP-092; bezpośrednio po nich PSCP-093–098 (AI & LLM Integration).** P0/MUST dla bieżącego rozszerzenia produktu — najwyższa kolejność prac programistycznych, przed pozostałymi zadaniami rozwojowymi (w tym M6, design/marketing i P1). Nie czekać na homelab, pilot ani zakończenie równoległych prac nietechnicznych; testy lokalne i osobny PR dla każdego zadania. Nie uchylać dotychczasowych warunków bezpieczeństwa, licencji, formalnych bramek pilota ani istniejących P0. Jeżeli istnieje rzeczywista zależność blokująca, udokumentować ją i rozwiązać, nie omijać kontroli. ADR-027 i ADR-028 zatwierdzone co do kierunku i priorytetu; szczegóły w specyfikacjach i implementacyjnych PR. AI jest opcjonalnym wsparciem, z preferencją lokalnych LLM-ów, nigdy wymaganym silnikiem bezpieczeństwa. P0 oznacza dostarczenie opcjonalnych funkcji, nie obowiązek włączenia AI w pilocie.

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-090 | P0 | Continuous Vulnerability Intelligence: 24/7 monitoring i korelacja advisory/SCA z SBOM, wydaniami i instalacjami | 011,014,015,024,040,059,083,088 | FR-080–082; źródła D-Track oraz natywne kontrolowane feeds, rewizje i aliasy, lokalne techniczne dopasowanie, unknown, świeżość i retry, opcjonalne odświeżanie KEV/EPSS, testy T-VI-01–03/07; [docs/64](docs/64_CONTINUOUS_VULNERABILITY_RESPONSE.md). Stan 2026-12-19: OSV (kanał + kopia lokalna), korelacja, przegląd kandydatów, ekran i T-VI-01/02/03/07 zrobione ([docs/68](docs/68_ADVISORY_MONITORING.md), PR do akceptacji); zostają adaptery NVD/MSRC i opcjonalne odświeżanie KEV/EPSS albo decyzja właściciela, że wychodzą poza zadanie. |
| PSCP-091 | P0 | Alerty bezpieczeństwa 24/7, routing, kanały i eskalacja | 090,086,006 | FR-083–084; nowe/zmienione dopasowania, CVSS/KEV/polityka, in-app + Teams/Slack/webhook + e-mail i SMS przez bramki organizacji, fallback i ack, brak wycieku i duplikatów, T-VI-04/07; docs/64. Stan 2026-12-20: zaimplementowane w PR (docs/69), do akceptacji. |
| PSCP-092 | P0 | Propozycje kampanii komunikacyjnych, kontakty bezpieczeństwa, obowiązkowa akceptacja i wysyłka | 091,030,033,034,064 | FR-085–087; draft per produkt/podatność, zakres i odbiorcy z przyczyną, edycja i rewizja, zatwierdzenie człowieka + jawna akcja wysyłki konkretnego snapshotu, historia i statusy dostaw bez zmian dowodu, T-VI-05–07; docs/64. |
| PSCP-093 | P0 | AI Integration Gateway: niezależna od dostawcy warstwa wsparcia, kontrakty i bezpieczna ścieżka bez AI | 090–092,006,059 | FR-088–089; typowane wywołania, kontrola tenanta i kontekstu, kolejka o niskim priorytecie, fake adapter, disabled/failure fallback bez zmiany dowodów, T-AI-01–04; [docs/67](docs/67_AI_LLM_INTEGRATION.md). |
| PSCP-094 | P0 | Adaptery LLM: local-first (Ollama i kompatybilny API), opcjonalni dostawcy zewnętrzni BYOK | 093 | FR-090–091; realny test lokalnego modelu na CPU, kontrakty OpenAI/Azure OpenAI/Anthropic/Gemini na atrapach, status zwalidowanego wsparcia, limity, brak płatnych kont i niejawnego cloud fallbacku; T-AI-02/03/05/06/10; docs/67. |
| PSCP-095 | P0 | Ustawienia AI organizacji, polityka prywatności, bezpieczeństwo i audyt | 093,094,005,006,050,051,059 | FR-092–094; Disabled domyślnie, Local only, External allowed opt-in, per funkcja/tenant, operator allowlist, szyfrowane poświadczenia, RBAC, redakcja, limity/circuit breaker, retencja, audyt, prompt injection/SSRF/izolacja; T-AI-01–06/09; bramka przed funkcjami AI na danych organizacji; docs/67. |
| PSCP-096 | P0 | Vulnerability & Advisory Assistant: interpretacja ustaleń i szkice komunikatów klientom | 090–092,095 | FR-095–096; źródła, fakty, zakres/unknown, PL/EN, projekt do przeglądu, nie zmienia korelacji/ocen ani odbiorców, wymagana kontrola człowieka i osobna akcja wysyłki, szablon bez AI; T-AI-07–10; docs/67. |
| PSCP-097 | P0 | Kontekstowy asystent Aftory i ograniczony RAG na autoryzowanych danych | 095,096,025,047 | FR-097–098; bezpośrednio odczyt danych z istniejących usług, deterministyczne agregacje, źródła/as-of, RBAC i tenant isolation, odmowa przy braku danych, analiza dopuszczonych raportów, brak dowolnego SQL/narzędzi i obowiązkowej bazy wektorowej; T-AI-01/04/07/09/10; docs/67. |
| PSCP-098 | P0 | AI Reporting & Remediation Advisor: podsumowania i sugestie z kontrolą człowieka | 095–097,032,035,049,084 | FR-099–100; narracja z deterministycznych snapshotów, techniczne/zarządcze raporty i szkice CRA bez deklaracji zgodności, propozycje działań bez automatycznych napraw, identyczny raport podstawowy bez AI, przekrojowe testy E2E i pomiar jakości/kosztu; T-AI-07–10; docs/67. |

**Kolejność:** PSCP-090 → PSCP-091 → PSCP-092 → PSCP-093 → PSCP-094 → PSCP-095 → PSCP-096 → PSCP-097 → PSCP-098. Po pełnym spełnieniu kryteriów i akceptacji każdego PR przenieść wyłącznie ukończone zadanie do DONE_TASKS.md. Żadna płatna usługa nie jest automatycznie aktywowana. Automatyczny szkic kampanii nie jest zgodą na wysyłkę. Przed funkcjami AI na danych organizacji wymagane jest zamknięcie i akceptacja PSCP-095; cloud/BYOK tylko jawny opt-in. Nie uzależniać monitoringu, alertów, reguł dowodów ani zamknięcia kampanii od dostępności lub treści odpowiedzi LLM.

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

Bez stałych cykli wydań: funkcje powstają po kolei, każda jako osobne zadanie z PR, dopóki właściciel nie ma własnego środowiska (homelab) do pilota. Kolejność poniżej jest priorytetem dla M6, po bieżącej sekcji NEXT; uwagi z pilota (PSCP-055) są rozpatrywane bez uchylania bramek bezpieczeństwa. Na pozycji VEX (po PSCP-083) wchodzi PSCP-061 (niżej w P1, eksport tylko zatwierdzonych ocen).

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|


Wszystkie pozycje M6 z 2026-12-10 są w DONE_TASKS.md (ostatnia PSCP-089, 2026-12-15). Sekcja P1 funkcji jest zamknięta (PSCP-064 w DONE, 2026-12-16). 2026-12-17 właściciel wybrał PSCP-070/071 (design system w aplikacji, docs/63); etap 1 scalony (PR #66), etapy 2–4 w PR #67; oba wiersze są w DONE_TASKS.md.

## P1 — po pełnym pionowym przepływie i decyzji

| ID | Zadanie | Zależności | AC |
|---|---|---|---|

## Design i marketing — osobny strumień (bez blokowania P0)

| ID | P | Zadanie | Zależności | AC |
|---|---|---|---|---|
| PSCP-072 | P1 | Zaprojektować niezależną stronę PL/EN i doprowadzić ją do gotowości publikacji | 070 | ADR-020, docs/10–12; uzasadniona architektura informacji, review oryginalności (kompozycja, sekcje, efekty, copy), brak generycznego AI slopu, akceptacja właściciela koncepcji przed implementacją, test tłumaczeń, dostępności i responsywności, prawdziwe CTA, zatwierdzona licencja, informacje o prywatności; bez kolejnych samodzielnych prototypów HTML; publikacja wyłącznie po zgodzie. Stan 2026-12-17: gotowa technicznie i treściowo (docs/66); czeka na pierwsze wydanie (repo już publiczne), domenę, NOTICE, pomiar GPU i zgodę właściciela |
| PSCP-073 | P1 | Weryfikacja nazwy, znaku, domeny i praw do assetów | 001 | sprawdzenie odpowiednich rejestrów znaków i domen, zapis wyników; przed publicznym użyciem. Stan 2026-12-17: EUIPO, UPRP, USPTO, domeny i prawa do assetów sprawdzone (docs/64); zostaje ręczne sprawdzenie WIPO i TMview (weryfikacja anty-bot) i decyzja o zgłoszeniu |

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

Security Time Machine z pełną rekonstrukcją historycznej wiedzy; privacy-preserving evidence exchange; rozszerzony coverage intelligence; solver z ryzykiem i prawdopodobieństwem sukcesu; portal klienta i federacja; automatyzacja bez jawnej akcji wysyłki (poza propozycją PSCP-092; nie planować takiej funkcji bez osobnej decyzji); billing; szerszy ekosystem integracji; dodatkowe technologie runtime. Każdy kierunek wymaga odrębnej decyzji produktowej, specyfikacji, testów i ID przed realizacją. Roadmapa technologiczna i granice deklarowanego wsparcia: [docs/15 §2.1](docs/15_POST_RELEASE_INTELLIGENCE.md#21-zakres-wsparcia-technologicznego), ADR-026; doprecyzowanie dokumentacji w PSCP-079, bez uruchamiania implementacji P2.

SaaS jest odroczony do odrębnej decyzji właściciela po stabilizacji self-hosted, walidacji kosztów, bezpieczeństwa i popytu. Nie uruchamiać hostingu ani CI/CD w ramach tej rewizji.
