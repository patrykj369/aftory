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
| PSCP-126 | P0 | Pipeline paczek dla klientów na GitHub Releases | 056, 104 | Polecenie właściciela 2026-12-24, ADR-037. Na żądanie: bramka, instalacja i aktualizacja (T-HOST-01), paczki ze skanem obrazów, pierwszy dzień klienta na tej samej paczce (T-HOST-02), podpis pochodzenia i szkic wydania; publikuje właściciel. Bez numeru wersji przebieg próbny. Bez kosztów. Zostaje po scaleniu: pierwszy szkic z prawdziwą wersją, bo tego kroku nie da się sprawdzić z PR ([docs/49 §7](docs/49_SELF_HOSTED.md)) |
| PSCP-112 | P0 | Pierwsze publiczne wydanie i odzew rynku | 104, 058, 113, 072, 073 | Decyzja właściciela 2026-12-23 (docs/16 §6d), zastępuje pilotaże (PSCP-055, usunięte): paczka po bramce G3 (docs/50 §1) na GitHub Releases, strona i marketing (PSCP-076), potem obserwacja odzewu firm: zgłoszenia, pytania, prośby o licencję, bez śledzenia użytkowników. Wydanie i publikacja tylko po zgodzie właściciela |
| PSCP-119 | P0 | Lista podatności całej organizacji | 117 | Ekran Podatności zaczyna się od tego, co zgłoszono dla wydań i czego nikt nie ocenił, z filtrami i kolejnością według KEV, EPSS i wagi; liczone na wydania, stan instalacji nadal tylko z silnika dowodów (docs/30, FR-030, FR-031, FR-034) |
| PSCP-120 | P0 | Ta sama podatność pod numerem CVE i GHSA | 119 | Lista podatności, widok wpływu, alert i oceny wydania pokazują numer powiązany aliasem i to, czy jest już oceniony; decyzję można przenieść do szkicu, który wymaga zatwierdzenia. Rekordy, stany i liczniki pozostają osobne (docs/30, FR-030, FR-031) |
| PSCP-122 | P0 | Sprawa CRA i komunikat do klientów oczami klienta | 120 | Ekran sprawy pozwala wskazać wydanie z poprawką i proponuje następny krok; materiał do zgłoszenia mówi, które wydania nie mają jeszcze decyzji; komunikat rozpoczęty przez osobę zawiera opis, wagę i źródło z dopasowanego biuletynu (docs/54, 70, 76, FR-087, FR-099) |
| PSCP-123 | P1 | Drobne braki w drodze do komunikatu publicznego | 122 | Polska wiadomość do klienta bez angielskich kodów; w komunikacie publicznym widać, który z dwóch buildów o tej samej nazwie się pomija; błędny adres lub strona bez uprawnień mówi to wprost zamiast pokazywać Przegląd; nowa reguła alertów nie zaczyna się od nieustawionego e-maila (docs/69, 70, 82, FR-085) |
| PSCP-124 | P1 | Dziennik audytu słowami | 123 | Akcja i obiekt po polsku albo angielsku, nazwa obiektu z linkiem, kod i identyfikatory w szczegółach; nazwy tylko z organizacji czytającego; test pilnuje, że każda akcja serwera ma opis; tabele dziennika, członków, produktów i wydań czytelne na telefonie (docs/18, FR-004, FR-085) |
| PSCP-125 | P1 | Dostępność ekranów według WCAG 2.2 AA | 124 | Reguły axe-core A i AA na wszystkich stronach, także z otwartymi formularzami; link w zdaniu widoczny nie tylko kolorem; napis na przycisku pod kursorem ≥ 4,5:1 z testem; opis tego, czego nie sprawdzono (docs/63 §7) |
| PSCP-121 | P1 | Potwierdzona tożsamość podatności | 120 | Propozycja, czeka na decyzję właściciela i ADR: osoba potwierdza, że dwa numery to jedna podatność; od tej chwili oceny, alerty i kampanie liczą je razem, z historią i możliwością cofnięcia. Bez potwierdzenia nic się nie łączy (FR-030) |
| PSCP-114 | P1 | Usługa odnawiania licencji i płatność kartą | 113, 058 | ADR-035. Mała usługa właściciela poza Aftory: po opłaceniu wydaje klucz i wysyła go e-mailem, po kolejnej opłacie oddaje nowszy klucz po numerze licencji, po końcu abonamentu przestaje. Najpierw sprawdzić, czy operator płatności (np. Stripe) obsłuży właściciela w jego formie prawnej, i warunki sprzedaży przez internet. Wymaga hostingu, konta u operatora i wersji 1.0 umów; bez decyzji właściciela nie zaczynać |

| PSCP-058 | P0 | Model Community i umowy komercyjne, prawa SDK, warunki dystrybucji | — | docs/14, ADR-024; oddzielna licencja/zgoda, limit i definicje, bez modyfikacji PolyForm i bez billing. Stan 2026-12-23: analiza przepisów i projekty Community, umowy i warunków wkładów w docs/79 (PR #82), bez przeglądu prawnika (docs/16 §6d); 2026-12-24 doszły wersje angielskie i przepisy o zakupie przez internet (docs/79 §3c, PR #102); zostaje akceptacja treści przez właściciela i publikacja wersji 1.0 |

## M6 — rozwój po MVP (decyzje właściciela 2026-12-10, docs/16 §6a)

Bez stałych cykli wydań: funkcje powstają po kolei, każda jako osobne zadanie z PR, dopóki właściciel nie ma własnego środowiska (homelab). Kolejność poniżej jest priorytetem dla M6, po bieżącej sekcji NEXT; uwagi z rynku (PSCP-112) są rozpatrywane bez uchylania bramek bezpieczeństwa. Na pozycji VEX (po PSCP-083) wchodzi PSCP-061 (niżej w P1, eksport tylko zatwierdzonych ocen).

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|


Wszystkie pozycje M6 z 2026-12-10 są w DONE_TASKS.md (ostatnia PSCP-089, 2026-12-15). Sekcja P1 funkcji jest zamknięta (PSCP-064 w DONE, 2026-12-16). 2026-12-17 właściciel wybrał PSCP-070/071 (design system w aplikacji, docs/63); etap 1 scalony (PR #66), etapy 2–4 w PR #67; oba wiersze są w DONE_TASKS.md.

## Propozycje po porównaniu z konkurencją i mapie CRA (2026-12-23)

Uzasadnienie i kolejność: [docs/78](docs/78_COMPETITORS.md) §5, [docs/77](docs/77_CRA_SCOPE.md) §3–5. Właściciel polecił 2026-12-23 realizować je po kolei: PSCP-101, 099, 100, 102 i 103 (w DONE, PR #83, #85, #86, #87 i #88); PSCP-104 przed pierwszym publicznym wydaniem. Żadna funkcja nie wysyła niczego do organów ani klientów bez jawnej akcji osoby i nie deklaruje zgodności z CRA.

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-104 | P0 | Aftory jako produkt w rozumieniu CRA | — | Przygotowane i scalone 2026-12-24 (PR #99): [SECURITY.md](SECURITY.md), [docs/92](docs/92_RISK_ASSESSMENT.md), [docs/93](docs/93_REPORTING_PROCEDURE.md), [docs/94](docs/94_SECURITY_INFORMATION.md), skan i SBOM obrazów. Zostają kroki właściciela: okres wsparcia, konto EU Login, adres i strona producenta (docs/93 §6). Przed pierwszym publicznym wydaniem: `SECURITY.md` z kontaktem i polityką, ocena ryzyka, okres wsparcia (decyzja właściciela), procedura zgłoszeń art. 14, informacje z zał. II |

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
| PSCP-072 | P1 | Zaprojektować niezależną stronę PL/EN i doprowadzić ją do gotowości publikacji | 070 | ADR-020, docs/10–12; uzasadniona architektura informacji, review oryginalności (kompozycja, sekcje, efekty, copy), brak generycznego AI slopu, akceptacja właściciela koncepcji przed implementacją, test tłumaczeń, dostępności i responsywności, prawdziwe CTA, zatwierdzona licencja, informacje o prywatności; bez kolejnych samodzielnych prototypów HTML; publikacja wyłącznie po zgodzie. Stan 2026-12-17: gotowa technicznie i treściowo (docs/66); czeka na pierwsze wydanie (repo już publiczne), domenę, pomiar GPU i zgodę właściciela (NOTICE uzupełnione 2026-12-23) |
| PSCP-073 | P1 | Weryfikacja nazwy, znaku, domeny i praw do assetów | 001 | sprawdzenie odpowiednich rejestrów znaków i domen, zapis wyników; przed publicznym użyciem. Stan 2026-12-17: EUIPO, UPRP, USPTO, domeny i prawa do assetów sprawdzone (docs/64); WIPO i TMview sprawdził właściciel 2026-12-23, bez wyników. Zostaje decyzja o zgłoszeniu znaku i wybór domeny |

Dawne prototypy landing page zostały wycofane jako wzorce; nie tworzyć kolejnych. Studio maskotki jest jedynie demonstratorem assetów. Żadne z powyższych zadań nie jest ukończone. Nie tworzyć workflow poza ADR-037, GitHub Pages ani płatnych usług.

## Strategia i dokumentacja (odrębny strumień)

| ID | P | Zadanie | Zależności | AC |
|---|---|---|---|---|
| PSCP-076 | P1 | Community-led/product-led marketing i aktualizacja copy PL/EN | 072,074,058 | docs/10/12/15; własne demo, changelog, treści techniczne, social Afi, transparentne statusy, bez kopiowania OpenBot ani obietnic niegotowych funkcji |
| PSCP-077 | P1 | Benchmark TCO, konwersji Community i codziennej wartości | 054,058 | Rzeczywiste koszty, porównywalne zakresy ofert, częstotliwość użytkowania, brak niepotwierdzonych twierdzeń cenowych. Stan 2026-12-24: porównanie cenników i serwerów w [docs/95](docs/95_COST_COMPARISON.md) (PR #101); czas wdrożenia i przejścia na wersję płatną można zmierzyć dopiero po wydaniu (PSCP-112) |

## P2 — kierunki dalsze (nie są zadaniami implementacyjnymi MVP)

**Odroczone CI/CD repozytorium poza paczkami wydania (PSCP-126, ADR-037):** CI dla każdego PR, automatyczna publikacja i deployment, własne lub płatne runnery, wymagane status checks. Brak aktywnego zadania; powrót wyłącznie po decyzji właściciela i zatwierdzeniu budżetu (ADR-013).

Security Time Machine z pełną rekonstrukcją historycznej wiedzy; privacy-preserving evidence exchange; rozszerzony coverage intelligence; solver z ryzykiem i prawdopodobieństwem sukcesu; portal klienta z kontami i federacja; automatyzacja bez jawnej akcji wysyłki (poza propozycją PSCP-092; nie planować takiej funkcji bez osobnej decyzji); billing; szerszy ekosystem integracji; dodatkowe technologie runtime. Każdy kierunek wymaga odrębnej decyzji produktowej, specyfikacji, testów i ID przed realizacją. Roadmapa technologiczna i granice deklarowanego wsparcia: [docs/15 §2.1](docs/15_POST_RELEASE_INTELLIGENCE.md#21-zakres-wsparcia-technologicznego), ADR-026; doprecyzowanie dokumentacji w PSCP-079, bez uruchamiania implementacji P2.

SaaS jest odroczony do odrębnej decyzji właściciela po stabilizacji self-hosted, walidacji kosztów, bezpieczeństwa i popytu. Nie uruchamiać hostingu ani CI/CD w ramach tej rewizji.
