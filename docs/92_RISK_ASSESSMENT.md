<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 92. Ocena ryzyka Aftory jako produktu (PSCP-104)

[← Klucz licencji](91_LICENSE_KEY.md) · [CRA: zakres i luki](77_CRA_SCOPE.md) · [Threat model](47_THREAT_MODEL.md) · [Polityka bezpieczeństwa](../SECURITY.md) · [Procedura zgłoszeń →](93_REPORTING_PROCEDURE.md)

Status: PSCP-104, scalone 2026-12-24. Stan na 2026-12-24, przed pierwszym wydaniem.

**Czym ten dokument jest.** Ocena ryzyka w układzie art. 13 ust. 2–4 rozporządzenia (UE) 2024/2847: przeznaczenie i przewidywalne użycie, warunki pracy, zagrożenia, oraz które wymagania załącznika I dotyczą Aftory i jak są zrealizowane. Przygotował go Claude na podstawie tekstu aktu i kodu. Nie sprawdzał go prawnik, a zgodności z CRA nie stwierdza. Pełne obowiązki producenta obowiązują od 11.12.2027, ale art. 14 już dziś ([docs/77](77_CRA_SCOPE.md) §1).

Szczegółowe zagrożenia, kontrole i testy opisuje [docs/47](47_THREAT_MODEL.md). Tu jest to, czego tam nie ma: ryzyko po stronie użytkownika produktu, mapa załącznika I i ryzyka, które zostają.

## 1. Produkt, przeznaczenie i użytkownicy

| Element | Opis |
|---|---|
| Produkt | Aplikacja Aftory (API, worker, web, PostgreSQL) w kontenerach, SDK kolektora i narzędzia pomiaru, portal klienta |
| Przeznaczenie | Rejestr wydań i instalacji u klientów, sprawdzanie, co naprawdę działa, prowadzenie poprawek bezpieczeństwa do końca |
| Dla kogo | Firmy i osoby wydające oprogramowanie instalowane u klientów. Obsługuje je administrator z podstawową znajomością Linuksa i Dockera |
| Gdzie działa | Na serwerze użytkownika, w jego sieci wewnętrznej, za jego dostawcą tożsamości. Aftory nie prowadzi własnej usługi |
| Czego nie robi | Nie wykrywa ataków, nie wykonuje poleceń u klientów, nie instaluje poprawek, nie skanuje cudzych systemów |
| Przewidywany czas użycia | Wiele lat: historia dowodów ma sens przez cały okres wsparcia produktów użytkownika. Dlatego krótszego okresu wsparcia niż 5 lat nie da się uzasadnić samym krótkim użyciem. Dziś okres wynosi rok (właściciel, 2026-12-24); przed 11.12.2027, gdy zacznie się stosować art. 13, trzeba go wydłużyć |

## 2. Przewidywalne użycie inne niż zalecane

| Sytuacja | Skutek | Co ją ogranicza | Co zostaje |
|---|---|---|---|
| Aftory wystawione do internetu | Ekran logowania i API dostępne dla każdego | OIDC, brak haseł w Aftory, CSRF, HSTS, limity na wejściach; portal klienta jest osobnym programem, więc nie ma powodu niczego wystawiać | Każda przyszła podatność jest wtedy osiągalna z zewnątrz. Zalecenie w [docs/94](94_SECURITY_INFORMATION.md) |
| Tryb `http` bez własnego proxy TLS | Sesja i dane jawne w sieci | Domyślny jest `https`; cookie `Secure` nie działa po http | Błąd operatora jest możliwy |
| `.env` w tej samej kopii co baza | Kto ma kopię, odczyta klucze integracji | Instrukcja każe trzymać osobno; kopia bazy ma klucze tylko zaszyfrowane | Zależy od operatora |
| Kopia bez szyfrowania poza serwerem | Wyciek całej bazy, w tym listy niezałatanych klientów | Szyfrowanie GPG jednym ustawieniem | Domyślnie wyłączone, bo wymaga klucza operatora |
| Brak aktualizacji | Znane podatności w Aftory zostają otwarte | Notatki wydania, komunikaty bezpieczeństwa na GitHubie | Aftory samo nie mówi, że jest nowsza wersja (§5, R1) |
| Wynik „naprawione” wzięty za gwarancję | Fałszywe poczucie bezpieczeństwa | Reguły dowodów, stan `unknown` i `stale` zamiast „dobrze”, opis zakresu przy wyniku | Człowiek może przeczytać tylko nagłówek |
| SDK w produkcie użytkownika | Błąd SDK trafia do cudzej aplikacji | SDK tylko wysyła, nie otwiera portu, nie rzuca wyjątków do aplikacji, można je wyłączyć ([docs/85](85_COLLECTOR_SPEC.md)) | Producent aplikacji odpowiada za składniki, które dołącza |

## 3. Najważniejsze szkody

Prawdopodobieństwo przy instalacji zgodnej z instrukcją, waga według skutku dla użytkownika. To ocena ekspercka, nie pomiar.

| Szkoda | Waga | Prawdopodobieństwo | Dlaczego |
|---|---|---|---|
| Wyciek listy niezałatanych instalacji | wysoka | niskie | Mapa celów dla atakującego. Dostęp tylko przez OIDC, role, RLS i filtr organizacji |
| Dane jednej organizacji widoczne w innej | wysoka | niskie | Dwie niezależne bariery i test każdej ścieżki ([docs/47](47_THREAT_MODEL.md) §4) |
| Fałszywe „naprawione” | wysoka | niskie | Klient zostaje z podatnością. Reguły dowodów, historia tylko do dopisywania, brak dowodu nigdy nie znaczy „dobrze” |
| Przejęcie Aftory jako droga do klientów | wysoka | bardzo niskie | Aftory nie ma żadnego kanału poleceń. Przejęty serwer oddaje dane, nie dostęp do instalacji |
| Podmieniona paczka wydania | wysoka | niskie | Sumy SHA-256 pochodzą z tego samego miejsca co paczka (§5, R2) |
| Podatność w obrazie bazowym lub bibliotece | średnia do wysokiej | średnie | Najczęstszy realny przypadek. Skan bibliotek w bramce, skan obrazów przy wydaniu (§5, R3) |
| Niedostępność Aftory | niska | średnie | Jeden serwer. Oprogramowanie klientów działa dalej, bo SDK nie zależy od Aftory |

## 4. Załącznik I, część I: co dotyczy Aftory i jak jest zrealizowane

| Wymaganie | Dotyczy | Realizacja | Ocena |
|---|---|---|---|
| (1) Poziom bezpieczeństwa odpowiedni do ryzyka | tak | Ten dokument i docs/47, przegląd przy każdej zmianie ścieżek, ról i integracji | jest |
| (2)(a) Bez znanych możliwych do wykorzystania podatności | tak | `scripts/check.sh`: skan pakietów NuGet, npm i Cargo; `scripts/image-scan.sh`: obrazy z paczki, wydanie zatrzymuje podatność High lub Critical, dla której jest poprawka | jest od PSCP-104 |
| (2)(b) Bezpieczna konfiguracja domyślna i powrót do stanu początkowego | tak | HTTPS i losowe sekrety z instalatora; AI, webhooki, formularz, portal, pobieranie danych o podatnościach i kanały alarmów wyłączone. Powrót: usunięcie wolumenów i `.env` (docs/94) | jest |
| (2)(c) Aktualizacje bezpieczeństwa | tak, bez automatycznych | `aftoryctl upgrade` z kopią i samoczynnym cofnięciem. Automatycznej aktualizacji nie ma celowo: serwer firmy, migracje bazy, często bez internetu. Powiadomienie o nowej wersji: brak | częściowo, R1 |
| (2)(d) Ochrona przed nieuprawnionym dostępem i jego zgłaszanie | tak | OIDC, role na serwerze, tokeny jako hash, zakresy źródeł; odmowy w audycie | jest |
| (2)(e) Poufność | tak | TLS 1.2 i 1.3 do przeglądarki; sekrety integracji i adresy kontaktów szyfrowane w bazie; migawki klienta szyfrowane od końca do końca. Dysk i ruch między kontenerami na jednym serwerze szyfruje operator | jest, z warunkiem dla operatora |
| (2)(f) Integralność | tak | Historia tylko do dopisywania w bazie, SHA-256 dokumentów, `aftoryctl verify`, podpisy raportów offline, sumy paczki | częściowo, R2 |
| (2)(g) Minimalizacja danych | tak | SDK nie wysyła argumentów, ścieżek ani zmiennych środowiska; adres IP przy zgłoszeniu nie jest zapisywany; brak telemetrii | jest |
| (2)(h) Dostępność podstawowych funkcji | tak | Limity rozmiaru i liczby żądań, zadania w tle, restart usług, kopia i odtworzenie sprawdzane testem | jest, bez wysokiej dostępności |
| (2)(i) Bez szkody dla innych usług | tak | Limity i odstępy przy pobieraniu z OSV, NVD, MSRC i KEV; SDK wysyła rzadko, z losowym przesunięciem | jest |
| (2)(j) Mała powierzchnia ataku | tak | Jeden wystawiony port, baza bez portu, SDK bez listenera, brak uruchamiania poleceń i ładowania kodu | jest |
| (2)(k) Ograniczenie skutków incydentu | tak | Kontenery bez uprawnień, system plików tylko do odczytu, osobne role bazy bez DDL, RLS, portal klienta oddzielony od Aftory | jest |
| (2)(l) Zapis istotnych działań | tak | Audyt z aktorem i obiektem, logi JSON bez sekretów. Audytu nie można wyłączyć, bo jest częścią przeznaczenia; poziom logów ustawia operator | jest |
| (2)(m) Trwałe usunięcie danych i bezpieczne przeniesienie | tak | `aftoryctl purge-tenant`, usunięcie całej instalacji według docs/94; eksport przez HTTPS; kopie z opcją GPG | jest |

Wszystkie wymagania części I dotyczą Aftory. Odstępstwem od domyślnego brzmienia jest tylko brak automatycznych aktualizacji w (2)(c), z uzasadnieniem w tabeli.

## 5. Załącznik I, część II: obsługa podatności

| Wymaganie | Realizacja | Ocena |
|---|---|---|
| (1) SBOM i znajomość składników | CycloneDX bibliotek z bramki, a od PSCP-104 także każdego obrazu, w katalogu `sbom/` paczki | jest |
| (2) Poprawki bez zwłoki, oddzielnie od nowych funkcji | Wydanie poprawkowe `x.y.Z` zawiera tylko poprawki. Zasada, jeszcze nie użyta | do sprawdzenia przy pierwszej poprawce |
| (3) Regularne testy i przeglądy | Bramka przed każdym scaleniem, G3 przed wydaniem ([docs/50](50_RELEASE_GATE_DEMO.md) §1). Zewnętrznego testu penetracyjnego nie było | jest, R4 |
| (4) Ujawnianie naprawionych podatności | Komunikaty bezpieczeństwa w repozytorium i notatki wydania | przygotowane |
| (5) Polityka ujawniania | [SECURITY.md](../SECURITY.md) | jest |
| (6) Adres kontaktowy | jak wyżej, czyta go człowiek | jest |
| (7) Bezpieczna dystrybucja aktualizacji | Paczka z sumami SHA-256 przez HTTPS i podpisem pochodzenia ([docs/49 §7](49_SELF_HOSTED.md)) | jest od pierwszego wydania, reszta w R2 |
| (8) Poprawki bezpłatne, z informacją co zrobić | Także dla Community i użytku niekomercyjnego. Klucz licencji nigdy nie blokuje aktualizacji ([docs/91](91_LICENSE_KEY.md)) | jest |

### Ryzyka, które zostają

| Id | Ryzyko | Co dalej | Kto decyduje |
|---|---|---|---|
| R1 | Aftory nie mówi, że jest nowsza wersja. Użytkownik bez obserwowania repozytorium nie dowie się o poprawce | Do pierwszego wydania: instrukcja, jak obserwować komunikaty (docs/94), i e-mail do firm z licencją. Możliwa później funkcja: opcjonalne sprawdzanie wersji, bez wysyłania danych | właściciel |
| R2 | Pochodzenie paczki podpisuje GitHub (ADR-037), więc podmienione pliki wykryje `gh attestation verify`. Kto przejmie konto właściciela, zbuduje jednak i podpisze własną paczkę | MFA na koncie GitHub; opcjonalnie drugi podpis kluczem właściciela, trzymanym poza GitHubem | właściciel, przed pierwszym wydaniem |
| R3 | Podatność w obrazie bazowym wyjdzie po wydaniu | Skan opublikowanych obrazów co tydzień i po głośnej podatności (docs/93 §1) | opiekun |
| R4 | Brak niezależnego testu bezpieczeństwa | Test zewnętrzny, gdy będą na to środki. Do tego czasu mówimy o tym otwarcie | właściciel |
| R5 | Jedna osoba opiekuje się produktem. Choroba lub urlop zatrzymują obsługę zgłoszeń, a termin 24 h biegnie dalej | Zastępca z dostępem do skrzynki i procedury (docs/93 §2) | właściciel |

## 6. Kiedy ocenę trzeba powtórzyć

- przed każdym wydaniem `x.Y.0` i zawsze, gdy dochodzi nowe wejście z zewnątrz, nowy ruch wychodzący albo nowy rodzaj danych,
- po każdej potwierdzonej podatności w Aftory i po każdym incydencie,
- co najmniej raz w roku w okresie wsparcia oraz przed 11.12.2027.

| Data | Zakres | Wynik |
|---|---|---|
| 2026-12-24 | Pierwsza ocena, kod po PSCP-113 | Pięć ryzyk do prowadzenia (R1–R5). Dodany skan obrazów i ich SBOM |

## 7. Źródła (sprawdzone 2026-12-23)

- Rozporządzenie (UE) 2024/2847: [tekst urzędowy](https://eur-lex.europa.eu/eli/reg/2024/2847/oj), czytane w serwisach powielających: [art. 13](https://www.springlex.eu/en/packages/cra/cra-regulation/article-13/), [załącznik I](https://streamlex.eu/annexes/cra-en-annex-i/), [załącznik II](https://www.springlex.eu/en/packages/cra/cra-regulation/annex-2/).
