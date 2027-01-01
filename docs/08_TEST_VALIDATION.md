# 08. Testy, laboratorium i walidacja

[← Bezpieczeństwo](07_SECURITY_NFR.md) · [Decyzje →](09_DECISIONS_RISKS.md)

## 1. Podejście

PoC potwierdza jedynie wykonalność uproszczonej logiki na danych syntetycznych. MVP musi osobno udowodnić poprawność reguł, rzeczywistą integrację, wartość operacyjną i gotowość do zapłaty. Brak wywiadów i testów konkurentów jest nadal ograniczeniem. Testy opisane poniżej nie zostały wykonane na MVP, ponieważ jego kod jeszcze nie istnieje.

## 2. Laboratorium (R&D-003–006)

Publiczna lub własna demonstracyjna aplikacja .NET z trzema buildami; co najmniej dwa buildy mają różny manifest, także przy tej samej etykiecie wersji. Używać wyłącznie kontrolowanych danych i komponentów testowych, bez narażania systemów publicznych; realny SBOM i wyniki SCA z prawdziwych zależności pozyskać w odizolowanym środowisku. Nie uruchamiać exploita. Zbudować 3–5 odrębnych instalacji (jedna wielowęzłowa), dwa typy źródeł runtime oraz jeden scenariusz bez dostępu. Użyć lokalnych poleceń build/test/SBOM, referencyjnego kontraktu zdarzeń Azure DevOps (lokalny emitter), Dependency-Track i rzeczywistego pomiaru manifestu uruchomionej aplikacji. Rzeczywisty, już dostępny zewnętrzny pipeline tylko po autoryzacji i bez nieuzgodnionych kosztów; brak GitHub Actions i CI/CD własnego repozytorium. Rozszerzyć do 20 syntetycznych instalacji dla reprodukcji PoC.

Zarejestrować: publikacja wydania, pobranie, deployment, pomiar runtime, częściowa aktualizacja, rollback, zdarzenie opóźnione, awaria źródła, błędna tożsamość i wygasły dowód. Wersje i oczekiwane wyniki zapisać przed uruchomieniem testów; zachować powtarzalne fixtures bez sekretów.

## 3. Macierz testów akceptacyjnych

| ID | Zakres / przypadek | Oczekiwany wynik | Wymagania |
|---|---|---|---|
| T-REG-01 | Identyczny numer wersji, dwa różne buildy | Odrębne wydania; nie można połączyć po etykiecie | FR-011 |
| T-REG-02 | Niepoprawny SBOM, ponowny import, korekta | Walidacja, idempotencja, rewizja i review | FR-012,013 |
| T-REG-03 | Import 20 instalacji z błędnym mapowaniem | Podgląd błędów; poprawny import bez duplikatów | FR-020–024 |
| T-SCA-01 | CVE w zależności i niezaakceptowane VEX | Ustalenie widoczne, ocena nie potwierdza braku wpływu | FR-030–032 |
| T-SCA-02 | Ustalenie zniknęło, zmienił się SBOM | Brak automatycznego fixed; review | FR-013,032 |
| T-EV-01 | Pobranie, deklaracja lub pipeline | Nie daje fixed | FR-041,043 |
| T-EV-02 | Runtime z odpowiednim manifestem i autoryzacją | Fixed tylko dla podatności z zatwierdzoną oceną fixed | FR-031,042 |
| T-EV-03 | Nieznany hash, hash na dysku bez runtime, brak artefaktu lub niezaufane źródło | Unknown/pending, nigdy fixed | FR-040–043 |
| T-EV-04 | Duplikat, replay, przyszły czas, spóźnione i sprzeczne zdarzenia | Idempotencja, kwarantanna lub konflikt; brak fałszywego fixed | FR-041,044,070 |
| T-EV-05 | Węzeł podatny, węzeł bez danych, niepełny/nieaktualny zakres | Affected/partial/unknown zależnie od reguł; wszystkie luki widoczne | FR-021,022,033,050 |
| T-EV-06 | Poprawione wydanie na wszystkich znanych węzłach, pełny zakres | Fixed z identyfikatorami dowodów i ważnością | FR-033,045 |
| T-EV-07 | Upływ TTL i opóźniony worker | Brak aktualnego fixed na odczycie | FR-046 |
| T-EV-08 | Rollback/nowy deployment po pomiarze | Invalidacja, ponowne otwarcie, nowy pomiar podatnego wydania → affected | FR-044,064 |
| T-EV-09 | Rewizja oceny, utrata zaufania do źródła | Ponowna ocena zależnych wyników | FR-032,040,046 |
| T-PL-01 | Wiele luk pokrytych przez akcję zbiorczą | Maksymalne pokrycie i niższy koszt przy identycznych danych | FR-050–053 |
| T-PL-02 | Limit, zakaz kontaktu, brak akcji, nakładające się zakresy | Brak naruszeń ograniczeń, brak podwójnego liczenia, jawne luki | FR-051,052 |
| T-PL-03 | Duży problem lub timeout | Jawny tryb heuristic, wynik wykonalny, UI nieblokowane | FR-053 |
| T-PL-04 | Plan zatwierdzony, zadanie wykonane bez dowodu | Stan instalacji bez zmian; powtórka nie duplikuje zadań | FR-054,055 |
| T-CAM-01 | Próba closure przy unknown / częściowej topologii | Verified closure odrzucone; wyjątek osobno | FR-060–064 |
| T-CAM-02 | Eksport raportu i nowa instalacja po utworzeniu kampanii | Raport ze snapshotem; nowa instalacja sygnalizowana | FR-060,065 |
| T-INT-01 | Lokalne zdarzenia wg kontraktu CI/CD, D-Track, runtime w laboratorium | Pełny przepływ i jawne błędy synchronizacji (`lab/lab.sh e2e`, [docs/46](46_LAB_E2E.md)) | FR-070–074 |
| T-SEC-01 | Cross-tenant odczyt/zapis/listy/job/storage/export | Odmowa i brak ujawnienia danych | FR-001,003,004 |
| T-SEC-02 | Token spoza zakresu / cofnięty / podmieniona tożsamość | Odmowa i zapis audytowy | FR-002,003,040,070 |
| T-SEC-03 | Próba modyfikacji historycznych dowodów | Brak możliwości nadpisania przez użytkownika | FR-004,041 |
| T-SEC-04 | Sekrety i dane klientów w logu/raporcie | Redakcja, prywatne storage i ograniczenie eksportu | NFR-01 |
| T-SEC-05 | Złośliwy JSON/CSV/HTML, zbyt duży plik | Bezpieczne odrzucenie lub escapowanie | NFR-01 |
| T-SEC-06 | Niedozwolony host/redirect w konektorze | Brak połączenia, widoczny błąd | NFR-01 |
| T-SEC-07 | CSRF, niepoprawny token, nieaktywne członkostwo | Odmowa | FR-002,003 |
| T-SEC-08 | Próba wywołania dowolnego polecenia u klienta | Brak takiej zdolności w produkcie (T-SEC-01–08 po wszystkich ścieżkach: [docs/47](47_THREAT_MODEL.md)) | FR-073 |
| T-NFR-01 | Obciążenie i duży planner/import | Quoty, limity, pomiary p95, brak blokady API ([docs/48 §6](48_OPERATIONS_RUNBOOK.md), `scripts/scale.sh`) | NFR-03–06 |
| T-NFR-02 | Odtworzenie po awarii | Udokumentowany wynik RPO/RTO i spójność danych ([docs/48 §3](48_OPERATIONS_RUNBOOK.md), `BackupRestoreTests`) | NFR-07 |
| T-NFR-03 | Dostępność, uruchomienie lokalne, alerty | Smoke, klawiatura, runbook (alarmy: [docs/48 §1–2](48_OPERATIONS_RUNBOOK.md), `OperationsTests`) | NFR-08–11 |

Unit: reguły domeny, parser, solver z referencyjnym brute-force dla małych zbiorów, zegar kontrolowany. Integration: PostgreSQL, izolacja, worker, outbox, retry, API contract tests. E2E: scenariusz od onboarding do report i ponownego otwarcia. Security: testy negatywne również dla eksportów i zadań w tle. Do każdego błędu regresyjny test. Testy manualne w przeglądarce dla kluczowych ekranów.

Kontrole jakości (w tym build, lint, testy, SCA, skan sekretów, SBOM i smoke) uruchamiać lokalnie i rejestrować ich rzeczywisty wynik w PR. Brak workflow CI/CD nie zwalnia z żadnego testu. Rzeczywisty test transportu zewnętrznego pipeline'u odnotować osobno; nie deklarować jego wykonania na podstawie fixtures. Automatyzacja testów lokalnych nie jest automatyzacją CI/CD repozytorium.

## 4. Benchmark operacyjny i unikatowość

Na identycznych danych porównać: (A) proces rzeczywisty w firmie (arkusze, CI/CD, SCA, ITSM), (B) PSCP bez planera i (C) PSCP z plannerem. Zmierzyć czas operatora, konfigurację i mapowanie źródeł, liczbę kontaktów, nieudane odczyty, kompletność i fałszywe potwierdzenia, także czas oczekiwania. Zachować ten sam rygor dowodowy i scope. Koszty zadeklarowane w plannerze porównać z wykonaniem; nie liczyć szacunków z PoC jako oszczędności.

Równolegle przetestować Distr, ArtefactFlow oraz Dependency-Track + Jira na tym samym scenariuszu (lub demo dostawcy z tym scenariuszem). Sprawdzić: import bez zmiany dystrybucji, Windows/IIS, topologię, aktualność dowodów, plany wieloźródłowe z ograniczeniami, brak fałszywego closure i wysiłek konfiguracji. Zapisać dokładną wersję produktu, plan cenowy, datę i dowód. Brak dostępu do funkcji ≠ brak funkcji. Dopiero po tym można oceniać siłę wyróżnika.

## 5. Walidacja komercyjna

Wywiady problemowe (12 niezależnych ISV) o ostatniej rzeczywistej kampanii, kosztach i narzędziach; nie prezentować koncepcji na początku. Celowo uwzględnić firmy, które problem rozwiązały. Nie udostępniać poufnych danych bez umów i zgód. Rekrutacja i pytania z Validation Lab; brak kontaktów wykonanych na tym etapie.

| Bramka | Roboczy warunek GO |
|---|---|
| G1 – problem | ≥ 12 firm, ≥ 7 potwierdza powtarzalny kosztowny problem, ≥ 5 niewystarczalność obecnego procesu. **Nie prowadzona od 2026-12-23** (docs/16 §6d) |
| G2 – dostęp do danych | ≥ 3 firmy zgadzają się na retrospekcję z uzgodnionymi danymi. **Nie prowadzona od 2026-12-23** (docs/16 §6d) |
| G3 – poprawność | Zero fałszywych fixed/verified closure w uzgodnionym zestawie; przejście wszystkich krytycznych testów i bramki bezpieczeństwa |
| G4 – wartość | W ≥ 2 z 3 retrospekcji co najmniej 30% mniej pracy weryfikacyjnej przy równym pokryciu i rygorze; ≥ 2 firmy potwierdzają wagę wyróżnika, porównanie z konkurentem wykonane. **Od 2026-12-23 tylko porównanie z konkurencją** (PSCP-054); retrospekcje u firm nie są prowadzone. Porównanie z Distr i Dependency-Track wykonane 2026-12-23 ([docs/78](78_COMPETITORS.md) §4): wyróżnik potwierdzony w laboratorium. Oszczędność pracy i jej waga dla firm pozostają niezbadane |
| G5 – komercjalizacja | **Nie prowadzona od 2026-12-23** (docs/16 §6d). Zamiast niej odzew firm po publicznym wydaniu i marketingu (PSCP-112) |

Etap III proponował również 50% skrócenia czasu ustalenia zakresu wpływu. To oddzielna metryka eksploracyjna, nie zamiennik progu 30% dla weryfikacji z etapu V. Progi robocze zamrozić przed testami, zapisać zmiany wraz z uzasadnieniem. Ceny abonamentu: docs/79 §3a; gotowość firm do zapłaty pozostaje niezbadana. G3 pozwala na wydanie. Jeśli po wydaniu nie ma odzewu, rozważyć pivot/stop; nie zwiększać funkcjonalności tylko dla ratowania hipotezy.

Firma, która używa Aftory poza zakresem PolyForm, potrzebuje licencji komercyjnej albo pisemnej zgody właściciela praw (zob. [LICENSE.md](../LICENSE.md)). Bezpłatne użycie nie dowodzi, że firmy zapłacą. Testy osobiste i laboratoryjne nie wymagają budowy systemu rozliczeń.

## 6. Dodatkowe testy (plan, nie wyniki)

| ID | Scenariusz | Warunek |
|---|---|---|
| T-FLEET-01 | EOL, kanały, terminy i brak polityki | Jawny unknown, właściwa rewizja, brak utożsamiania EOL z CVE. |
| T-FLEET-02 | Mieszane buildy, dozwolony rollout, rollback, brak węzła | Rozbieżność tylko wg polityki, niepełny zakres nie jest zgodnością. |
| T-FLEET-03 | Upływ TTL, awaria źródła/workera, raport cykliczny | Stale/unknown, snapshot z mianownikiem i czasem, tenant isolation. |
| T-SDK-01 | IIS/worker: start, restart, aktualizacja, podmiana bez restartu | Dowód aktywnego zakresu lub unverified; zero false fixed w zestawie. |
| T-SDK-02 | Replay, obcy węzeł, revoked token, brak sieci, duży payload | Odmowa lub ograniczone retry; aplikacja działa; brak sekretów i nieautoryzowanych danych. |
| T-SDK-03 | Integracja, aktualizacja i usunięcie SDK | Powtarzalna instrukcja, pomiar czasu i narzutu, jawny opt-out. |
| T-HOST-01 | Czysta instalacja Compose, backup/restore, aktualizacja i awaria | Udokumentowana procedura, trwałość danych, bez obowiązkowego cloud. |
| T-HOST-02 | Nowy klient: instalacja paczki, logowanie przez prawdziwy IdP za własnym urzędem certyfikatów, próba na danych demo tylko przez UI | Każdy krok instrukcji wykonalny dla jednej osoby, wynik zgodny z INSTALL.md §7. |
| T-CON-01 | aftory-connect na nowym projekcie .NET i Node.js: zgoda, odmowa, nieudane budowanie, odwołany kod | Pierwszy pomiar rozpoznaje dokładnie to wydanie; bez zgody i po nieudanym budowaniu projekt jest co do bajta taki sam; bez tokenu na ekranie. |
| T-USE-01 | Biblioteka ze skanera a pliki wydania: inna wersja, inna nazwa, kilka bibliotek w pliku, brak listy | Tylko pewne dopasowanie daje odpowiedź; reszta to „nie wiadomo” z powodem. |
| T-USE-02 | Czas obserwacji: 6,99 i 7 dni, nakładanie się, przerwy, nieznany start | „Niezaładowana” dopiero po 7 pełnych dniach pokrytych pomiarami. |
| T-USE-03 | Biblioteka niezaładowana, potem załadowana przy jednym żądaniu | Odpowiedź się zmienia i wskazuje pierwszy pomiar; stan instalacji i serwerów ten sam. |
| T-USE-04 | Powtórzone zdarzenie, odwołane źródło, kilka procesów roboczych | Pomiar liczy się raz i tylko przy zaufanym źródle; biblioteka załadowana w innym procesie dociera do Aftory. |
| T-MCP-01 | Asystent AI bez zgody administratora, po wyłączeniu, z obcej strony, za duże żądanie | Klucza nie da się wydać; po wyłączeniu 403 od następnego pytania; zmienia tylko administrator. |
| T-MCP-02 | Te same pytania na ekranie i przez asystenta, nazwy ukryte i widoczne | Liczby równe; w trybie ukrytym żadna nazwa w żadnej odpowiedzi; sekret maskowany zawsze. |
| T-MCP-03 | Rekordy innej organizacji i błędne argumenty | „Nie ma takiego rekordu”; błąd ze słowami, z którymi model może coś zrobić. |
| T-MCP-04 | Audyt, limit 60 pytań na minutę, utrata członkostwa | Wpis przy każdym pytaniu bez wpisanego tekstu i klucza; potem 403. |
| T-MCP-05 | Protokół MCP w wersji bezstanowej i wcześniejszych, sprzeczne nagłówki, śmieci | Odpowiedzi i kody zgodne ze specyfikacją. |
| T-SCAN-01 | Pliki klientów: eksport z wierszem na maszynę, polskie nagłówki, stare kodowanie, Excel z tytułem, e-mail, JSON skanera, pliki uszkodzone i za duże | Jedna pozycja na wynik, bez nazw maszyn; nieczytelny plik mówi dlaczego. |
| T-SCAN-02 | Kilka instalacji z różnym wynikiem, kilka możliwych wydań, różne nazwy tej samej biblioteki | Decyduje najgorsza instalacja, brak danych nigdy nie jest dobrą wiadomością, jedno wydanie dla największej liczby pozycji. |
| T-SCAN-03 | Ocena zmieniona po wydaniu odpowiedzi, uzasadnienie wewnętrzne, próba zmiany zapisu | Dokument mówi to, co usłyszał klient; zmiana jest widoczna na ekranie; uzasadnienie nie wychodzi samo; baza odrzuca zmianę. |
| T-STAND-01 | Instalacja podatna, bez dowodu, ze zgłoszoną i nieocenioną podatnością oraz rozstrzygnięta; ograniczenie do produktu | Cztery różne stany; brak danych nigdy nie jest „brak znanych”; klient policzony raz, według najgorszej instalacji |
| T-STAND-02 | Alert o wyższym priorytecie, który nikogo nie dotyczy, obok alertu z podatnym klientem | Pierwszy stoi ten z klientem; zamknięcie zostaje decyzją człowieka |
| T-LIST-01 | 1200 instalacji na kilku stronach API, zakres źródła i wybór z ponad 50 pozycji | Każdą da się znaleźć i wybrać; lista mówi, ile z ilu widać; powyżej 1000 zapis jest zablokowany z wyjaśnieniem |
| T-LIST-02 | Zdania, którymi serwer odmawia, czytane z kodu C# | Każde ma polskie słowa; wartości trafiają na swoje miejsca; nieznane zdanie zostaje bez zmian |
| T-CONC-01 | Dwanaście jednoczesnych zmian jednego zespołu z tej samej wersji | Zostaje dokładnie jedna, pozostałe dostają 409 |

Dodatkowo mierzyć czas integracji referencyjnej aplikacji (roboczy cel ≤ 1 dzień roboczy), odsetek świeżych obserwacji w uzgodnionym zakresie, koszt utrzymania konektorów, regularność korzystania z Fleet Intelligence, TCO self-hosted oraz konwersję Community na płatne licencje. Zachować G3 i benchmark planera. Community nie liczy się jako sprzedaż. Cel CRA: mapa obowiązków i dowodów, ocena prawna zakresu i testy przed 11.12.2027, bez deklaracji zgodności.

## 7. AI & LLM — dodatkowe testy (plan P0, ADR-028)

[docs/67](67_AI_LLM_INTEGRATION.md), PSCP-093–098. Testować na syntetycznych danych lokalnie; nie deklarować wyników przed wykonaniem. Dla realnego modelu porównywać merytoryczne twierdzenia, źródła i ograniczenia, nie dosłowną identyczność tekstu.

| ID | Scenariusz | Warunek |
|---|---|---|
| T-AI-01 | Dwa tenanty z podobnymi encjami, Viewer/integration, zmiana członkostwa przed wykonaniem/odczytem, cache/indeks/job i audyt | Brak odczytu lub ujawnienia niedozwolonego rekordu, scope i role z serwera, audyt bez sekretów, odmowa i retencja. |
| T-AI-02 | Disabled, Local only, External allowed; odłączenie profilu i nieudany lokalny endpoint | Zero wywołań AI w Disabled; zero cloud i niejawnego fallbacku w Local only; po odłączeniu brak kolejnych wywołań; tylko zatwierdzone zewnętrzne endpointy. |
| T-AI-03 | Timeout/429/5xx, brak modelu, malformed output, cancellation, limit kolejki i zużycia | Ograniczony retry, nieprawidłowa odpowiedź odrzucona, status degraded/unknown; normalne oceny, monitoring i alerty nie czekają na AI; brak niekontrolowanego kosztu. |
| T-AI-04 | Złośliwe dane, polecenia w CVE/dokumencie, żądanie SQL/shell/HTTP lub zmiany dowodu, niebezpieczny Markdown | Brak wykonania narzędzia/aktywnej treści, brak zmiany stanu i wycieku, walidacja struktury i referencji, jawna odmowa/unknown. |
| T-AI-05 | SSRF: niezatwierdzony adres/port/ścieżka, link-local/metadata, DNS rebinding, redirect, TLS, test połączenia | Brak niedozwolonego połączenia i wycieku tokenu; lokalne prywatne IP tylko jawna allowlista, połączenie weryfikowane także po DNS. |
| T-AI-06 | Sekret, surowe dokumenty, dane klienta, zmiana zgody, polityka zewnętrznego profilu, audyt/retencja | Do modelu tylko zatwierdzone pola, sekret nie w UI/prompt/log/job; brak zakazanego ruchu, status i retencja zgodne z polityką. |
| T-AI-07 | Znane/niepełne/sprzeczne dane, brak poprawki, fikcyjne CVE/link/liczba, mixed/unknown w asystencie i raporcie | Weryfikowalne źródło i czas, liczby z odczytu Aftory, jawne unknown/konflikt; błędna odpowiedź odrzucona lub oznaczona do ręcznego przeglądu, nie zmienia stanu. |
| T-AI-08 | AI proponuje komunikat klientom i działanie, edycja po akceptacji, brak kontaktu, próba samowolnej wysyłki | Brak wysyłki/doboru odbiorców/naprawy z modelu; jawna akceptacja rewizji i odrębna akcja wg FR-086–087; inne tenanty niedostępne, szablon bez AI nadal działa. |
| T-AI-09 | Regresja E2E: ten sam SBOM/advisory/dowód/plan/kampania i raport z AI wyłączonym, działającym, zawodzącym | Deterministyczne wyniki i źródła identyczne, brak false fixed/verified/closed, brak przejęcia decyzji i automatycznych działań; opcjonalny tekst odseparowany od dowodu. |
| T-AI-10 | Rzeczywista inferencja lokalna CPU i kontrakty adapterów na atrapach, porównanie jakości, opóźnień i obciążenia, zużycie | Udokumentowany model/wersja/runtime/sprzęt/RAM/czas/concurrency, wyniki na syntetycznym korpusie i baseline szablonowym; brak deklaracji wsparcia nieprzetestowanego modelu/dostawcy. Cloud live wyłącznie za zgodą na istniejącym koncie. |

Stan 2026-12-20 (PSCP-093): T-AI-01–04 w zakresie bramy wykonane na adapterze syntetycznym i adapterach skryptowanych (`AiGatewayTests`, `AiDisabledTests`, `AiOutputTests`), szczegóły w [docs/71](71_AI_GATEWAY.md) §8. Wyniki na atrapach nie dowodzą działania z prawdziwym modelem; T-AI-05–10 należą do PSCP-094–098.

Stan 2026-12-20 (PSCP-094): T-AI-02/03/05/06 dla adapterów HTTP i T-AI-10 dla małego modelu lokalnego na CPU (`UnitTests/AiAdapterTests`, `IntegrationTests/AiAdapterTests`, `IntegrationTests/LabOllamaTests` przez `lab/lab.sh ollama`), warunki i wyniki w [docs/72](72_AI_ADAPTERS.md) §6–7. OpenAI, Azure OpenAI, Anthropic i Gemini sprawdzone tylko na nagranych odpowiedziach, bez ruchu na żywo.

Stan 2026-12-21 (PSCP-095): T-AI-01/02/03/05/06/09 dla ustawień, własnych usług organizacji, zgód, limitów i redakcji (`IntegrationTests/AiPrivacyTests`, `IntegrationTests/AiGatewayTests`, `UnitTests/AiPrivacyTests`, `CrossTenantSweepTests`), szczegóły w [docs/73](73_AI_PRIVACY.md) §8. Usługi zewnętrzne zastąpione nagrywającym transportem; żadnego wywołania prawdziwej usługi.

Stan 2026-12-21 (PSCP-096): T-AI-07/08 dla objaśnienia alertu i szkicu komunikatu, T-AI-09 z faktami alertu, T-AI-10 na korpusie obu funkcji (`IntegrationTests/AdvisoryAssistantTests`, `UnitTests/AdvisoryAssistantTests`, `IntegrationTests/LabOllamaTests`), szczegóły w [docs/74](74_ADVISORY_ASSISTANT.md) §6–7.

Stan 2026-12-22 (PSCP-097): T-AI-01/04/06/07/09 dla pytań o dane i ich opisu, T-AI-10 na korpusie trzech funkcji (`IntegrationTests/DataAssistantTests`, `UnitTests/DataAssistantTests`, `IntegrationTests/LabOllamaTests`), szczegóły w [docs/75](75_DATA_ASSISTANT.md) §6–7.

Stan 2026-12-22 (PSCP-098): T-AI-01/06/07/08/09 dla podsumowań raportów, proponowanych kroków i materiału CRA, T-AI-10 na korpusie sześciu funkcji (`IntegrationTests/ReportingAiTests`, `UnitTests/ReportingTests`, `IntegrationTests/LabOllamaTests`), szczegóły w [docs/76](76_AI_REPORTING.md) §8–9.

## 8. Known Issue, Upgrade i Patch Strategy (plan M6, nie wyniki)

Żaden z tych testów nie był uruchomiony, bo funkcje nie istnieją. Zestawy kontrolne mają wyniki policzone ręcznie przed napisaniem kodu.

| ID | Scenariusz | Warunek |
|---|---|---|
| T-KI-01 | Te same dane przed uogólnieniem tematu kampanii i po nim | Stany, raporty, skróty zapisanych dokumentów, planer, komunikaty i zamknięcia podatności identyczne; istniejące testy bez zmian. |
| T-KI-02 | Dwa buildy z tą samą etykietą, wydanie bez oceny, szkic, wycofana ocena, podpowiedź z SBOM | Liczy się tylko zatwierdzona ocena konkretnego wydania; reszta nieznana. |
| T-KI-03 | Serwery z różnymi wydaniami, konflikt, brak dowodu, wersja tylko podana ręcznie | Cztery grupy sumują się do wszystkich instalacji; brak danych nigdy nie jest „poza zakresem”. |
| T-KI-04 | Warunek spełniony, niespełniony i nieznany dla danych potwierdzonych, ręcznych, nieaktualnych i sprzecznych | Wyłącza tylko potwierdzone niespełnienie. |
| T-KI-05 | Zamknięcie, rollback do błędnego wydania, nowy serwer, zmiana oceny, zamknięty ticket, potwierdzenie klienta | Kampania otwiera się ponownie; ticket i oświadczenie niczego nie zamykają. |
| T-KI-06 | Komunikat bez kontaktu, zmiana odbiorców po akceptacji, widok klienta przed wysyłką i po niej, starszy portal | Brak wysyłki bez akceptacji; klient widzi tylko wysłaną treść i swoje instalacje. |
| T-KI-07 | Znany problem a VEX, CSAF, CRA, stan znanych podatności, skan klienta, alerty | Zero wpisów w każdym z nich. |
| T-KI-08 | Dwie organizacje, osoba ograniczona do produktu, każda rola, każda nowa ścieżka i eksport | Brak odczytu i zapisu poza zakresem; brak nazwy ukrytego produktu. |
| T-UP-01 | Fakty ręczne, z importu i ze źródła; upływ ważności, konflikt, zawieszone źródło, obcy zakres | Właściwa klasa na odczycie; historia zostaje; stan podatności bez zmian. |
| T-UP-02 | Wymagania z zakresem, listą, zamiennikiem; wersja nieporównywalna; lista niekompletna | Brak pewności daje „nie wiadomo”, nigdy „spełnia”. |
| T-UP-03 | Przejście bezpośrednie, przez przystanek, zakazane, nieopisane, cykl, cel równy obecnemu | Kod wyniku zgodny z docs/115 §6.4; żadnego kroku bez zgody producenta. |
| T-UP-04 | Scenariusz właściciela: poprawka wymaga nowszego środowiska, pięciu klientów w różnych sytuacjach | Każdy trafia do właściwej grupy z listą kroków. |
| T-UP-05 | Nowa wersja bazy niezgodna z obecnym wydaniem | „Zmień razem z aktualizacją” albo „sprawdź”, nigdy „zmień przed”. |
| T-UP-06 | Zmiana kolejności rekordów, dwie równie krótkie ścieżki, powtórzenie | Ten sam wynik i skrót. |
| T-UP-07 | Symulacja nowych wymagań | Liczby zgodne z wynikiem po rzeczywistym zapisie; w bazie nic poza audytem. |
| T-UP-08 | Plan klienta, zmiana danych po utworzeniu, zadania w kampanii, eksport z formułą w nazwie | Migawka niezmienna i oznaczona; zadanie nie zmienia wyniku; eksport bezpieczny; zdanie o braku gwarancji zawsze obecne. |
| T-UP-09 | Zależność od innego produktu: brak powiązania, cykl, osoba bez dostępu, inny klient | „Nie wiadomo”, zgłoszony cykl, brak wycieku, powiązanie między klientami odrzucone. |
| T-PS-01 | Cztery strategie właściciela na zestawie z trzema gałęziami, LTS i EOL | Pokrycie i przyczyny zgodne z ręcznym obliczeniem; suma grup równa zakresowi. |
| T-PS-02 | Brak jednego kosztu, brak mocy, nieznana możliwość backportu, zero wpisane jawnie | Bez rekomendacji i z nazwą braku; zero nie jest brakiem. |
| T-PS-03 | Strategia lepsza pod każdym względem, dwie niewspółmierne, szerokie przedziały | `recommended` tylko w pierwszym przypadku. |
| T-PS-04 | Termin przed, wewnątrz i po przedziale czasu | Dotrzymuje, niepewne, nie dotrzymuje. |
| T-PS-05 | 25% instalacji bez znanego wydania | `not_enough_data` i wejście do Planera luk; nierozstrzygnięte poza pokryciem. |
| T-PS-06 | Zatwierdzenie po zmianie danych, przez Operatora, dwa równoczesne, wybór innej strategii | 409, 403, jedna decyzja, wymagany powód. |
| T-PS-07 | Kampania z różnymi celami instalacji, instalacja nieobjęta, rollback | Zamknięcie nadal wymaga dowodu; nieobjęta zostaje otwarta. |
| T-PS-08 | Planer luk i strategia na tych samych danych; AI wyłączone | Wynik planera bajt w bajt jak wcześniej; strategia nie woła solvera ani modelu. |
