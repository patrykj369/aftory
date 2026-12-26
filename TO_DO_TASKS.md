# Backlog MVP — Aftory

Status: proponowany backlog v0.7. Zadania niżej są otwarte; ukończone przeniesiono do DONE_TASKS.md. P0 = MUST, P1 = SHOULD, P2 = poza MVP. Sekcja NEXT określa bieżącą kolejność implementacji; poza nią kolejność wynika z zależności, nie z kalendarza. ID pozostają niezmienne. Obowiązuje local-first: kontrole lokalnie, a jedyny workflow przygotowuje paczki wydania (ADR-037); dalsza automatyzacja dopiero po odrębnej zgodzie właściciela. Zob. ADR-013/018/037. `AC` = kryteria akceptacji zadania; pełne szczegóły w dokumentach.

## NEXT — najwyższy priorytet implementacyjny (decyzja właściciela 2026-12-18)

**Stan 2026-12-23: PSCP-090–098 ukończone, wiersze w DONE_TASKS.md.** Poniższe zasady zostają jako zapis decyzji. **Rozpocząć teraz od PSCP-090, następnie PSCP-091 i PSCP-092; bezpośrednio po nich PSCP-093–098 (AI & LLM Integration).** P0/MUST dla bieżącego rozszerzenia produktu — najwyższa kolejność prac programistycznych, przed pozostałymi zadaniami rozwojowymi (w tym M6, design/marketing i P1). Nie czekać na homelab ani zakończenie równoległych prac nietechnicznych; testy lokalne i osobny PR dla każdego zadania. Nie uchylać dotychczasowych warunków bezpieczeństwa, licencji, bramki wydania G3 ani istniejących P0. Jeżeli istnieje rzeczywista zależność blokująca, udokumentować ją i rozwiązać, nie omijać kontroli. ADR-027 i ADR-028 zatwierdzone co do kierunku i priorytetu; szczegóły w specyfikacjach i implementacyjnych PR. AI jest opcjonalnym wsparciem, z preferencją lokalnych LLM-ów, nigdy wymaganym silnikiem bezpieczeństwa. P0 oznacza dostarczenie opcjonalnych funkcji, nie obowiązek włączenia AI w pilocie.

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

## M5 — pierwsze wydanie i wejście na rynek

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-112 | P0 | Pierwsze publiczne wydanie i odzew rynku | 104, 058, 113, 072, 073 | Decyzja właściciela 2026-12-23 (docs/16 §6d), zastępuje pilotaże (PSCP-055, usunięte): paczka po bramce G3 (docs/50 §1) na GitHub Releases, strona i marketing (PSCP-076), potem obserwacja odzewu firm: zgłoszenia, pytania, prośby o licencję, bez śledzenia użytkowników. Wydanie i publikacja tylko po zgodzie właściciela |
| PSCP-114 | P1 | Usługa odnawiania licencji i płatność kartą | 113, 058 | ADR-035. Mała usługa właściciela poza Aftory: po opłaceniu wydaje klucz i wysyła go e-mailem, po kolejnej opłacie oddaje nowszy klucz po numerze licencji, po końcu abonamentu przestaje. Najpierw sprawdzić, czy operator płatności (np. Stripe) obsłuży właściciela w jego formie prawnej, i warunki sprzedaży przez internet. Wymaga hostingu, konta u operatora i wersji 1.0 umów; bez decyzji właściciela nie zaczynać |

## M6 — rozwój po MVP (decyzje właściciela 2026-12-10, docs/16 §6a)

Bez stałych cykli wydań: funkcje powstają po kolei, każda jako osobne zadanie z PR, dopóki właściciel nie ma własnego środowiska (homelab). Kolejność poniżej jest priorytetem dla M6, po bieżącej sekcji NEXT; uwagi z rynku (PSCP-112) są rozpatrywane bez uchylania bramek bezpieczeństwa. Na pozycji VEX (po PSCP-083) wchodzi PSCP-061 (niżej w P1, eksport tylko zatwierdzonych ocen).

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|


Wszystkie pozycje M6 z 2026-12-10 są w DONE_TASKS.md (ostatnia PSCP-089, 2026-12-15). Sekcja P1 funkcji jest zamknięta (PSCP-064 w DONE, 2026-12-16). 2026-12-17 właściciel wybrał PSCP-070/071 (design system w aplikacji, docs/63); etap 1 scalony (PR #66), etapy 2–4 w PR #67; oba wiersze są w DONE_TASKS.md.

## Planer luk dla całej firmy i próba alarmowa (decyzje właściciela 2026-12-25)

Właściciel uznał, że planer luk zniknął z widoku, menu wygląda biednie, a funkcjom brakuje czegoś, co robi wrażenie. Na karcie wybrał planer dla całej firmy i próbę alarmową.

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-149 | P1 | Uprawnienia ograniczone do produktów | 146 | Projekt i pytania do właściciela: [docs/104](docs/104_PRODUCT_PERMISSIONS.md). Członek widzi i zmienia tylko wybrane produkty, sprawdzane na serwerze i w bazie, także w wyszukiwarce, raportach i eksportach |

## Propozycje po porównaniu z konkurencją i mapie CRA (2026-12-23)

Uzasadnienie i kolejność: [docs/78](docs/78_COMPETITORS.md) §5, [docs/77](docs/77_CRA_SCOPE.md) §3–5. Właściciel polecił 2026-12-23 realizować je po kolei: PSCP-101, 099, 100, 102 i 103 (w DONE, PR #83, #85, #86, #87 i #88); PSCP-104 przed pierwszym publicznym wydaniem. Żadna funkcja nie wysyła niczego do organów ani klientów bez jawnej akcji osoby i nie deklaruje zgodności z CRA.

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-104 | P0 | Aftory jako produkt w rozumieniu CRA | — | Przygotowane i scalone 2026-12-24 (PR #99): [SECURITY.md](SECURITY.md), [docs/92](docs/92_RISK_ASSESSMENT.md), [docs/93](docs/93_REPORTING_PROCEDURE.md), [docs/94](docs/94_SECURITY_INFORMATION.md), skan i SBOM obrazów. Okres wsparcia: rok (właściciel, 2026-12-24). Zostają kroki właściciela: konto EU Login, adres i strona producenta (docs/93 §6). Przed pierwszym publicznym wydaniem: `SECURITY.md` z kontaktem i polityką, ocena ryzyka, okres wsparcia (decyzja właściciela), procedura zgłoszeń art. 14, informacje z zał. II |
| PSCP-135 | P1 | Poprawka bezpieczeństwa wydana bez nowych funkcji | 126, 104 | Wniosek z próby (docs/93 §6a). Workflow Release buduje tylko z `main`, więc po pierwszym wydaniu poprawka ciągnie za sobą wszystko, co scalono później. Propozycja: zezwolić też na gałęzie `release/x.y` zakładane od tagu, z tymi samymi kontrolami i szkicem. Zmiana ADR-037, decyzja właściciela; potrzebne po pierwszym wydaniu |

## Kolejne języki dla SDK (decyzja właściciela 2026-12-23)

Dziś dowód „co naprawdę działa” zbiera SDK dla .NET (docs/41), JVM (docs/58), Pythona (docs/86), Node.js (docs/87), C i C++ na Linuksie (docs/88) oraz PHP (docs/89); PSCP-105–109 są w DONE. Produkty w innych językach można zarejestrować, ale trzeba samemu zbudować pomiar przez API. Uzasadnienie wyboru: [docs/15](docs/15_POST_RELEASE_INTELLIGENCE.md) §2.2. Realizacja po zadaniach CRA powyżej, chyba że właściciel zmieni kolejność.

Wspólne AC (ADR-026), dla każdego zadania 106–110: najpierw spike w labie, co w danym runtime jest dowodem załadowanego kodu, a nie pliku na dysku; trzy buildy, w tym dwa z tą samą etykietą; start, heartbeat, podmiana bez restartu, restart, rollback, opt-out; manifest liczy SDK danego języka, a wysyła `aftory-emit` (docs/85 §3.4); metoda poza domyślną polityką dowodów; bez zmian w regułach zaufania; pomiar narzutu; SBOM, licencje i skan nowego pakietu w bramce. Bez publikacji w rejestrach pakietów przed PSCP-058. „Wspierane” dopiero po testach w danym środowisku.

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|

## P1 — po pełnym pionowym przepływie i decyzji

| ID | Zadanie | Zależności | AC |
|---|---|---|---|

## Design i marketing — osobny strumień (bez blokowania P0)

| ID | P | Zadanie | Zależności | AC |
|---|---|---|---|---|
| PSCP-072 | P1 | Zaprojektować niezależną stronę PL/EN i doprowadzić ją do gotowości publikacji | 070 | ADR-020, docs/10–12; uzasadniona architektura informacji, review oryginalności (kompozycja, sekcje, efekty, copy), brak generycznego AI slopu, akceptacja właściciela koncepcji przed implementacją, test tłumaczeń, dostępności i responsywności, prawdziwe CTA, zatwierdzona licencja, informacje o prywatności; bez kolejnych samodzielnych prototypów HTML; publikacja wyłącznie po zgodzie. Stan 2026-12-17: gotowa technicznie i treściowo (docs/66); czeka na pierwsze wydanie (repo już publiczne), domenę, pomiar GPU i zgodę właściciela (NOTICE uzupełnione 2026-12-23). 2026-12-24: audyt treści, stopka, blog, lista funkcji, prywatność, osobne adresy PL i EN (docs/66 §4) |
| PSCP-073 | P1 | Weryfikacja nazwy, znaku, domeny i praw do assetów | 001 | sprawdzenie odpowiednich rejestrów znaków i domen, zapis wyników; przed publicznym użyciem. Stan 2026-12-17: EUIPO, UPRP, USPTO, domeny i prawa do assetów sprawdzone (docs/64); WIPO i TMview sprawdził właściciel 2026-12-23, bez wyników. Zostaje decyzja o zgłoszeniu znaku i wybór domeny |

Dawne prototypy landing page zostały wycofane jako wzorce; nie tworzyć kolejnych. Studio maskotki jest jedynie demonstratorem assetów. Żadne z powyższych zadań nie jest ukończone. Nie tworzyć workflow poza ADR-037, GitHub Pages ani płatnych usług.

## Strategia i dokumentacja (odrębny strumień)

| ID | P | Zadanie | Zależności | AC |
|---|---|---|---|---|
| PSCP-164 | P1 | Przycisk „Zmierz wersję” na stronie instalacji: gotowy plik aftory-measure, polecenie z identyfikatorami, wysłanie wyniku; sprawdzenie narzędzia na prawdziwym Windowsie | 042 | Uwaga właściciela 2026-12-26: „skąd system będzie znał polecenie aftory-measure?”. Plik win-x64, win-x86 i linux-x64 jest w obrazie API i ma SHA-256 na ekranie; polecenie potrzebuje tylko numeru procesu; wynik idzie zwykłym ingestem z tokenem źródła, bez zmian w regułach dowodów. [docs/39](docs/39_OPERATOR_MEASUREMENT.md) |
| PSCP-161 | P1 | Szablony importu jako pliki Excel, jedna informacja w kolumnie; import czyta .xlsx i CSV z przecinkiem albo średnikiem | 013 | Uwaga właściciela 2026-12-26: w Excelu wszystko było w pierwszej kolumnie. Szablon ma osobne kolumny, listy wartości i opis po polsku i angielsku, wypełniony plik da się wgrać bez zmiany formatu, dotychczasowe CSV działają. [docs/22](docs/22_CSV_IMPORT.md) |
| PSCP-076 | P1 | Community-led/product-led marketing i aktualizacja copy PL/EN | 072,074,058 | docs/10/12/15; własne demo, changelog, treści techniczne, social Afi, transparentne statusy, bez kopiowania OpenBot ani obietnic niegotowych funkcji. Stan 2026-12-25: grafiki i teksty na siedem serwisów (brand/social), posty i strona podają licencję Community i słowa ze słownika (docs/98); publikacja po pierwszym wydaniu, artykuły czekają na akceptację właściciela |
| PSCP-077 | P1 | Benchmark TCO, konwersji Community i codziennej wartości | 054,058 | Rzeczywiste koszty, porównywalne zakresy ofert, częstotliwość użytkowania, brak niepotwierdzonych twierdzeń cenowych. Stan 2026-12-24: porównanie cenników i serwerów w [docs/95](docs/95_COST_COMPARISON.md) (PR #101); czas wdrożenia i przejścia na wersję płatną można zmierzyć dopiero po wydaniu (PSCP-112) |

## P2 — kierunki dalsze (nie są zadaniami implementacyjnymi MVP)

**Odroczone CI/CD repozytorium poza paczkami wydania (PSCP-126, ADR-037):** CI dla każdego PR, automatyczna publikacja i deployment, własne lub płatne runnery, wymagane status checks. Brak aktywnego zadania; powrót wyłącznie po decyzji właściciela i zatwierdzeniu budżetu (ADR-013).

Security Time Machine z pełną rekonstrukcją historycznej wiedzy; privacy-preserving evidence exchange; rozszerzony coverage intelligence; solver z ryzykiem i prawdopodobieństwem sukcesu; portal klienta z kontami i federacja; automatyzacja bez jawnej akcji wysyłki (poza propozycją PSCP-092; nie planować takiej funkcji bez osobnej decyzji); billing; szerszy ekosystem integracji; dodatkowe technologie runtime. Każdy kierunek wymaga odrębnej decyzji produktowej, specyfikacji, testów i ID przed realizacją. Roadmapa technologiczna i granice deklarowanego wsparcia: [docs/15 §2.1](docs/15_POST_RELEASE_INTELLIGENCE.md#21-zakres-wsparcia-technologicznego), ADR-026; doprecyzowanie dokumentacji w PSCP-079, bez uruchamiania implementacji P2.

SaaS jest odroczony do odrębnej decyzji właściciela po stabilizacji self-hosted, walidacji kosztów, bezpieczeństwa i popytu. Nie uruchamiać hostingu ani CI/CD w ramach tej rewizji.
