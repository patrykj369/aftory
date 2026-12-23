# Backlog MVP — Aftory

Status: proponowany backlog v0.7. Zadania niżej są otwarte; ukończone przeniesiono do DONE_TASKS.md. P0 = MUST, P1 = SHOULD, P2 = poza MVP. Sekcja NEXT określa bieżącą kolejność implementacji; poza nią kolejność wynika z zależności, nie z kalendarza. ID pozostają niezmienne. Na początkowym etapie obowiązuje local-first: GitHub bez CI/CD projektu, wszystkie kontrole lokalnie; wdrożenie automatyzacji dopiero po odrębnej zgodzie właściciela. Zob. ADR-013/018. `AC` = kryteria akceptacji zadania; pełne szczegóły w dokumentach.

## NEXT — najwyższy priorytet implementacyjny (decyzja właściciela 2026-12-18)

**Stan 2026-12-23: PSCP-090–098 ukończone, wiersze w DONE_TASKS.md.** Poniższe zasady zostają jako zapis decyzji. **Rozpocząć teraz od PSCP-090, następnie PSCP-091 i PSCP-092; bezpośrednio po nich PSCP-093–098 (AI & LLM Integration).** P0/MUST dla bieżącego rozszerzenia produktu — najwyższa kolejność prac programistycznych, przed pozostałymi zadaniami rozwojowymi (w tym M6, design/marketing i P1). Nie czekać na homelab, pilot ani zakończenie równoległych prac nietechnicznych; testy lokalne i osobny PR dla każdego zadania. Nie uchylać dotychczasowych warunków bezpieczeństwa, licencji, formalnych bramek pilota ani istniejących P0. Jeżeli istnieje rzeczywista zależność blokująca, udokumentować ją i rozwiązać, nie omijać kontroli. ADR-027 i ADR-028 zatwierdzone co do kierunku i priorytetu; szczegóły w specyfikacjach i implementacyjnych PR. AI jest opcjonalnym wsparciem, z preferencją lokalnych LLM-ów, nigdy wymaganym silnikiem bezpieczeństwa. P0 oznacza dostarczenie opcjonalnych funkcji, nie obowiązek włączenia AI w pilocie.

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|

**Kolejność:** PSCP-090 → PSCP-091 → PSCP-092 → PSCP-093 → PSCP-094 → PSCP-095 → PSCP-096 → PSCP-097 → PSCP-098. Po pełnym spełnieniu kryteriów i akceptacji każdego PR przenieść wyłącznie ukończone zadanie do DONE_TASKS.md. Żadna płatna usługa nie jest automatycznie aktywowana. Automatyczny szkic kampanii nie jest zgodą na wysyłkę. Przed funkcjami AI na danych organizacji wymagane jest zamknięcie i akceptacja PSCP-095; cloud/BYOK tylko jawny opt-in. Nie uzależniać monitoringu, alertów, reguł dowodów ani zamknięcia kampanii od dostępności lub treści odpowiedzi LLM.

## M0 — fundament i laboratorium

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|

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
| PSCP-054 | P0 | Porównanie konkurencji i benchmark na tym samym scenariuszu | 002; 044 dla PSCP | Wyniki G4, dowody wersji konkurenta i czas/rygor pomiaru. Stan 2026-12-23: porównanie z publicznych źródeł i lista rzeczy do dodania w docs/78 (PR #82); zostaje benchmark na uruchomionych produktach (Distr i Dependency-Track lokalnie, ArtefactFlow wymaga konta i zgody właściciela) |
| PSCP-055 | P0 | Pilotaże i decyzja o komercjalizacji | 052, 054 | G5, pomiar wartości, feedback, decyzja o dalszej inwestycji; nie oznaczać GO przy braku danych |

| PSCP-058 | P0 | Model Community i umowy komercyjne, prawa SDK, warunki dystrybucji | — | docs/14, ADR-024; oddzielna licencja/zgoda, limit i definicje, bez modyfikacji PolyForm i bez billing. Stan 2026-12-23: analiza przepisów i projekty Community, umowy i warunków wkładów w docs/79 (PR #82), bez przeglądu prawnika (docs/16 §6d); zostaje akceptacja treści przez właściciela, PSCP-104 i publikacja wersji 1.0 |

## M6 — rozwój po MVP (decyzje właściciela 2026-12-10, docs/16 §6a)

Bez stałych cykli wydań: funkcje powstają po kolei, każda jako osobne zadanie z PR, dopóki właściciel nie ma własnego środowiska (homelab) do pilota. Kolejność poniżej jest priorytetem dla M6, po bieżącej sekcji NEXT; uwagi z pilota (PSCP-055) są rozpatrywane bez uchylania bramek bezpieczeństwa. Na pozycji VEX (po PSCP-083) wchodzi PSCP-061 (niżej w P1, eksport tylko zatwierdzonych ocen).

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|


Wszystkie pozycje M6 z 2026-12-10 są w DONE_TASKS.md (ostatnia PSCP-089, 2026-12-15). Sekcja P1 funkcji jest zamknięta (PSCP-064 w DONE, 2026-12-16). 2026-12-17 właściciel wybrał PSCP-070/071 (design system w aplikacji, docs/63); etap 1 scalony (PR #66), etapy 2–4 w PR #67; oba wiersze są w DONE_TASKS.md.

## Propozycje po porównaniu z konkurencją i mapie CRA (2026-12-23)

Uzasadnienie i kolejność: [docs/78](docs/78_COMPETITORS.md) §4, [docs/77](docs/77_CRA_SCOPE.md) §3–5. Właściciel polecił 2026-12-23 realizować je po kolei: PSCP-101 (w DONE, PR #83), 099, 100, 102, 103; PSCP-104 przed pierwszym publicznym wydaniem. Żadna funkcja nie wysyła niczego do organów ani klientów bez jawnej akcji osoby i nie deklaruje zgodności z CRA.

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-099 | P1 | Przyjmowanie zgłoszeń podatności (CVD) | 014 | Skrzynka zgłoszeń z triage i terminem odpowiedzi, `security.txt` i wzór polityki do publikacji; formularz publiczny opcjonalny i domyślnie wyłączony (limity, bez konta, threat model); przyjęte zgłoszenie staje się ustaleniem do oceny. **Gotowe w PR** ([docs/81](docs/81_VULNERABILITY_REPORTS.md)) |
| PSCP-100 | P1 | Publiczne advisory w CSAF 2.0 | 092, 061 | Z zatwierdzonej wersji komunikatu, bez danych klientów, walidacja schematem, podpis, jawna publikacja przez osobę, HTML i JSON do pobrania |
| PSCP-102 | P1 | Dokumentacja techniczna i gotowość wydania | 011, 046, 061, 084 | Lista gotowości z brakami, miejsce na ocenę ryzyka i datę końca wsparcia, ZIP z manifestem SHA-256; mówi, czego nie zawiera |
| PSCP-103 | P1 | Widok dla klienta: jego instalacje, advisory, SBOM i VEX | 084, 100 | Tylko odczyt, zakres jednego klienta, wygasający dostęp i odwołanie, audyt, testy izolacji; wymaga decyzji, bo portal klienta był w P2 |
| PSCP-104 | P0 | Aftory jako produkt w rozumieniu CRA | — | Przed pierwszym publicznym wydaniem: `SECURITY.md` z kontaktem i polityką, ocena ryzyka, okres wsparcia (decyzja właściciela), procedura zgłoszeń art. 14, informacje z zał. II |

## Kolejne języki dla SDK (decyzja właściciela 2026-12-23)

Dziś dowód „co naprawdę działa” zbiera SDK dla .NET (docs/41) i JVM (docs/58). Produkty w innych językach można zarejestrować, ale trzeba samemu zbudować pomiar przez API. Uzasadnienie wyboru: [docs/15](docs/15_POST_RELEASE_INTELLIGENCE.md) §2.2. Realizacja po zadaniach CRA powyżej, chyba że właściciel zmieni kolejność.

Wspólne AC (ADR-026), dla każdego zadania 106–110: najpierw spike w labie, co w danym runtime jest dowodem załadowanego kodu, a nie pliku na dysku; trzy buildy, w tym dwa z tą samą etykietą; start, heartbeat, podmiana bez restartu, restart, rollback, opt-out; manifest przez `aftory-emit`; metoda poza domyślną polityką dowodów; bez zmian w regułach zaufania; pomiar narzutu; SBOM, licencje i skan nowego pakietu w bramce. Bez publikacji w rejestrach pakietów przed PSCP-058. „Wspierane” dopiero po testach w danym środowisku.

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-105 | P1 | Wspólna specyfikacja kolektora i zestaw testów zgodności | 044, 089 | Jeden opis zachowania (opt-in i opt-out, token, kolejka, ponowienia, limity, logi bez sekretów) i jeden zestaw scenariuszy, który musi przejść każdy SDK; .NET i JVM przechodzą go bez zmiany zachowania; rozstrzygnięte, jak zapisać wydanie złożone z tysięcy plików źródłowych w limicie zdarzenia 1 MiB |
| PSCP-106 | P1 | Collector SDK dla Pythona | 105 | Aplikacja webowa i worker; kilka procesów na węźle (np. Gunicorn); kod aplikacji i zależności z `site-packages`; sprawdzone, jak odróżnić plik zmieniony po imporcie |
| PSCP-107 | P1 | Collector SDK dla Node.js (JavaScript i TypeScript) | 105 | CommonJS i ESM, aplikacja zwykła i w bundlu, tryb cluster; TypeScript mierzony jako wynikowy JavaScript |
| PSCP-108 | P1 | Collector SDK dla C i C++ | 105 | Mała biblioteka z C ABI bez dużych zależności; tożsamość pliku wykonywalnego i załadowanych bibliotek współdzielonych; Linux i Windows opisane osobno; ograniczenie dla bibliotek linkowanych statycznie opisane wprost |
| PSCP-109 | P1 | Collector SDK dla PHP | 105 | PHP-FPM i CLI; żądania żyją krótko, więc spike rozstrzyga, kto wysyła heartbeat i co z OPcache jest dowodem; pakiet Composer |
| PSCP-110 | P2 | Collector SDK dla Go i Rust | 105, 108 | Jeden statyczny plik wykonywalny: metoda z PSCP-108 z cienkimi pakietami dla obu języków; skrót uruchomionego pliku, a nie tego, który leży teraz pod ścieżką |

## P1 — po pełnym pionowym przepływie i decyzji

| ID | Zadanie | Zależności | AC |
|---|---|---|---|

## Design i marketing — osobny strumień (bez blokowania P0)

| ID | P | Zadanie | Zależności | AC |
|---|---|---|---|---|
| PSCP-072 | P1 | Zaprojektować niezależną stronę PL/EN i doprowadzić ją do gotowości publikacji | 070 | ADR-020, docs/10–12; uzasadniona architektura informacji, review oryginalności (kompozycja, sekcje, efekty, copy), brak generycznego AI slopu, akceptacja właściciela koncepcji przed implementacją, test tłumaczeń, dostępności i responsywności, prawdziwe CTA, zatwierdzona licencja, informacje o prywatności; bez kolejnych samodzielnych prototypów HTML; publikacja wyłącznie po zgodzie. Stan 2026-12-17: gotowa technicznie i treściowo (docs/66); czeka na pierwsze wydanie (repo już publiczne), domenę, pomiar GPU i zgodę właściciela (NOTICE uzupełnione 2026-12-23) |
| PSCP-073 | P1 | Weryfikacja nazwy, znaku, domeny i praw do assetów | 001 | sprawdzenie odpowiednich rejestrów znaków i domen, zapis wyników; przed publicznym użyciem. Stan 2026-12-17: EUIPO, UPRP, USPTO, domeny i prawa do assetów sprawdzone (docs/64); zostaje ręczne sprawdzenie WIPO i TMview (weryfikacja anty-bot) i decyzja o zgłoszeniu |

Dawne prototypy landing page zostały wycofane jako wzorce; nie tworzyć kolejnych. Studio maskotki jest jedynie demonstratorem assetów. Żadne z powyższych zadań nie jest ukończone. Nie tworzyć workflow CI/CD, GitHub Pages ani płatnych usług.

## Strategia i dokumentacja (odrębny strumień)

| ID | P | Zadanie | Zależności | AC |
|---|---|---|---|---|
| PSCP-076 | P1 | Community-led/product-led marketing i aktualizacja copy PL/EN | 072,074,058 | docs/10/12/15; własne demo, changelog, treści techniczne, social Afi, transparentne statusy, bez kopiowania OpenBot ani obietnic niegotowych funkcji |
| PSCP-077 | P1 | Benchmark TCO, konwersji Community i codziennej wartości | 054,058 | Rzeczywiste koszty, porównywalne zakresy ofert, częstotliwość użytkowania, brak niepotwierdzonych twierdzeń cenowych |
| PSCP-078 | P1 | Roadmapa funkcji wspierających CRA do 11.12.2027 | 044 | Priorytety według mapy luk z docs/77, zadania PSCP-099–104, testy, raportowanie i ślad dowodowy; bez deklaracji zgodności |
| PSCP-079 | P0 | Uzgodnić i zrewidować dokumentację kierunku Post-Release Intelligence | 001 (decyzje właściciela; dokumentacja równolegle) | ADR-021–025, docs/15, aktualizacja FR i backlogu; PR i akceptacja właściciela; nie oznaczać implementacji jako wykonanej |

## P2 — kierunki dalsze (nie są zadaniami implementacyjnymi MVP)

**Odroczone CI/CD repozytorium:** GitHub Actions, automatyczny build/test/release/deploy, runnerzy, wymagane status checks. Brak aktywnego zadania implementacyjnego; powrót wyłącznie po decyzji właściciela i zatwierdzeniu budżetu (ADR-013).

Security Time Machine z pełną rekonstrukcją historycznej wiedzy; privacy-preserving evidence exchange; rozszerzony coverage intelligence; solver z ryzykiem i prawdopodobieństwem sukcesu; portal klienta i federacja; automatyzacja bez jawnej akcji wysyłki (poza propozycją PSCP-092; nie planować takiej funkcji bez osobnej decyzji); billing; szerszy ekosystem integracji; dodatkowe technologie runtime. Każdy kierunek wymaga odrębnej decyzji produktowej, specyfikacji, testów i ID przed realizacją. Roadmapa technologiczna i granice deklarowanego wsparcia: [docs/15 §2.1](docs/15_POST_RELEASE_INTELLIGENCE.md#21-zakres-wsparcia-technologicznego), ADR-026; doprecyzowanie dokumentacji w PSCP-079, bez uruchamiania implementacji P2.

SaaS jest odroczony do odrębnej decyzji właściciela po stabilizacji self-hosted, walidacji kosztów, bezpieczeństwa i popytu. Nie uruchamiać hostingu ani CI/CD w ramach tej rewizji.
