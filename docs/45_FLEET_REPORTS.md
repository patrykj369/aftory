# 45. Raporty o instalacjach: harmonogram, migawki, historia, eksport (PSCP-049)

[← Instalacje](44_FLEET_DASHBOARD.md) · [Ocena floty](43_FLEET_EVALUATION.md) · [Raport kampanii](36_CAMPAIGN_REPORTS.md) · [Model domeny §8](05_DOMAIN_MODEL.md) · [Testy](08_TEST_VALIDATION.md) · [E2E na labie →](46_LAB_E2E.md)

Status: zaimplementowane w PSCP-049, do akceptacji w PR. Spełnia:

- **FR-029:** harmonogram raportów floty, adopcji, wsparcia, zaległości i luk. Raport jest migawką per tenant, z zakresem produktu i klienta, czasem, polityką, mianownikiem i stanami unknown/stale. Działa w lokalnym workerze, ma historię i eksport. Nic nie jest wysyłane i nie jest potrzebna żadna usługa zewnętrzna.
- **T-FLEET-03:** upływ ważności i awaria workera dają stale/unknown, a migawka ma mianownik i czas. Spóźniony worker robi jedną migawkę za pominięty termin z rzeczywistym czasem oceny. Izolacja tenantów obejmuje historię, eksport i zakres.
- **T-SEC-04/05** jak w raporcie kampanii (docs/36): eksport dla każdej roli, także viewera (od PSCP-050, [docs/47](47_THREAT_MODEL.md) §6), każde pobranie w audycie, CSV chroniony przed formułami, HTML bez skryptów i z CSP `sandbox`.

## Migawka

`POST /api/v1/fleet-reports` albo termin harmonogramu liczy flotę tak samo jak dashboard (docs/44), dla całego zakresu, i zapisuje jeden dokument JSON (`schemaVersion: 1`) razem z jego SHA-256. Tabela `fleet_reports` jest tylko do dopisywania (wyzwalacze odrzucają UPDATE, DELETE i TRUNCATE). Dokument jest tekstem, a nie `jsonb`, żeby bajty i skrót się nie zmieniały.

Dokument zawiera:

- **pochodzenie:** `manual` albo `schedule` z nazwą, rytmem, strefą i terminem (`scheduledFor`), czas utworzenia i autora;
- **zakres:** produkt i klient albo cała organizacja;
- **podstawę:** czas oceny, algorytm `fleet-v1`, rewizję polityki dowodów, rewizję polityki cyklu życia każdego produktu, `truncated` i limit 5000 instalacji;
- **stałe zdanie** o tym, czego raport nie twierdzi: stan aktualizacji i koniec wsparcia to nie podatności, raport nie mówi, że coś jest bezpieczne, a stany nieznane i przeterminowane nie są liczone jako aktualne;
- **sumy** po całym zakresie, w tym zera: instalacje, węzły, węzły z aktualnym dowodem oraz cztery grupy stanów;
- **niepewność:** instalacje bez aktualnego dowodu na każdym węźle, nieznane węzły, nieznany stan aktualizacji i wsparcia, przyczyny luk z liczbą instalacji;
- **adopcję wydań** per produkt i kanał, z węzłami nieznanymi;
- **zaległości** w kolejności pilności, **luki dowodowe** i **wszystkie instalacje** z przyczynami, terminem, końcem wsparcia i wydaniem docelowym.

Liczby nagłówkowe (instalacje, bez aktualnego dowodu, po terminie, do aktualizacji, EOL, nieznany stan, rozbieżne) są też w kolumnach tabeli, więc historia jest listą bez otwierania dokumentów.

## Harmonogram

| Pole | Znaczenie |
|---|---|
| `name` | Nazwa, do 100 znaków |
| `productId`, `customerId` | Zakres; puste oznacza wszystkie |
| `cadence` | `daily`, `weekly` (z `dayOfWeek` 1–7, poniedziałek = 1) albo `monthly` (z `dayOfMonth` 1–28) |
| `timeOfDay`, `timeZone` | Godzina lokalna `HH:mm` w strefie IANA, np. `Europe/Warsaw` |
| `active` | Wyłączony harmonogram nie ma następnego terminu |

Zmiana to nowa rewizja i wymaga `If-Match` (428 bez nagłówka, 412 przy nieaktualnej rewizji). Audyt zapisuje definicję przed i po. Harmonogramu nie da się usunąć, tylko wyłączyć, więc raporty zachowują pochodzenie. Organizacja może mieć do 50 harmonogramów.

**Czas.** Godzina jest lokalna, więc zmiana czasu nie przesuwa raportu. Godzina, której nie ma (np. 02:30 przy przejściu na czas letni), wypada w pierwszej istniejącej minucie po niej. Godzina, która występuje dwa razy, wypada przy jej pierwszym wystąpieniu, a drugi raz nie jest uruchamiany.

**Worker.** Co `Worker:ReportSchedulerMinutes` (domyślnie 1) worker szuka harmonogramów, których termin minął. Dla każdego kolejkuje zadanie z kluczem `harmonogram + termin` i przesuwa termin na następny po teraz. Zadanie robi migawkę, chyba że ten termin ma już raport (unikalny indeks). Dzięki temu dwa workery albo kolejny przebieg nigdy nie zrobią dwóch raportów za jeden termin. Po przerwie workera powstaje jedna spóźniona migawka. W historii widać jej termin i rzeczywisty czas, a stan floty jest z chwili oceny, nie z pominiętego terminu. Seria z przeszłości nie jest dorabiana, bo byłaby dzisiejszym stanem z cudzą datą.

## API

| Metoda | Ścieżka | Kto |
|---|---|---|
| GET | `/api/v1/fleet-report-schedules` | Każdy członek |
| POST | `/api/v1/fleet-report-schedules` | Administrator, Security Manager, operator |
| PUT | `/api/v1/fleet-report-schedules/{id}` z `If-Match` | Administrator, Security Manager, operator |
| GET | `/api/v1/fleet-reports?scheduleId=&limit=` | Każdy członek: historia z liczbami nagłówkowymi |
| POST | `/api/v1/fleet-reports` z `productId`, `customerId` | Administrator, Security Manager, operator |
| GET | `/api/v1/fleet-reports/{id}` | Każdy członek |
| GET | `/api/v1/fleet-reports/{id}/export?format=json\|csv\|html` | Wszystkie role (od PSCP-050) |

Eksport działa jak w docs/36: JSON to zapisany dokument bajt w bajt, CSV ma jeden wiersz na instalację, HTML to strona do druku. Przed wydaniem pliku serwer sprawdza skrót, a niezgodność daje 500 i wpis w audycie. Nagłówek `X-Aftory-Report-Sha256` pozwala sprawdzić kopię. Audyt: `fleet_report_schedule.created`, `fleet_report_schedule.changed`, `fleet_report.created`, `fleet_report.exported`. Kontrakt: draft.29.

## Strona HTML (PSCP-157)

Uwaga właściciela z 2026-12-26: raport ma wyglądać profesjonalnie, jak dokument firmy. Wygląd jest w jednym miejscu (`Reports/ReportPage.cs`), więc raport kampanii i pakiet dowodowy w HTML mają ten sam.

| Część | Co zawiera |
|---|---|
| Okładka | Logo, tytuł, zakres, czas oceny, czas utworzenia, pochodzenie |
| Podsumowanie | Zdanie o zakresie i o tym, czego nie wiadomo, pięć liczb z mianownikiem, stałe zdanie o granicach raportu |
| Stan instalacji | Cztery grupy stanów z liczbą, udziałem i paskiem; zera zostają na liście |
| Wersje w użyciu, Do aktualizacji, Czego nie wiadomo, Wszystkie instalacje | Tabele; kolory stanów jak w aplikacji ([docs/63](63_DESIGN_SYSTEM_UI.md) §13), zawsze ze słowem |
| Podstawa raportu | Zakres, wersje polityk, algorytm, identyfikator i SHA-256 |

- **Zakres bez instalacji** daje krótką stronę, która mówi, że raport niczego nie potwierdza. Puste sekcje nie są drukowane, bo „nic nie wymaga aktualizacji” brzmiałoby jak dobry wynik. To samo zdanie pada tylko wtedy, gdy żaden stan aktualizacji nie jest nieznany.
- **Powody, które powtarzają stan** innymi słowami, są pominięte jak w aplikacji, a terminy w tabelach są z dokładnością do dnia. JSON i CSV mają wszystko.
- **Druk:** A4 poziomo, nagłówki tabel powtórzone na każdej stronie, numery stron (w przeglądarkach, które je obsługują). **Telefon:** wiersz tabeli zamienia się w blok opisanych pól.
- Strona dalej nie ma skryptów ani zewnętrznych zasobów; logo jest wbudowane.

## Interfejs

Strona „Raporty o instalacjach” (`/fleet/reports`, zakładka „Raporty” przy instalacjach; do PSCP-139 „Raporty floty”) ma trzy części: raport teraz z wyborem zakresu, harmonogramy (opis rytmu słowami, następny termin, ostatni raport, edycja, wyłączenie) i historię (czas, pochodzenie, zakres, liczby nagłówkowe, „N z M” węzłów, oznaczenie spóźnienia, skrót, pobieranie HTML/CSV/JSON). Viewer widzi harmonogramy i historię i pobiera raporty, ale ich nie tworzy (od PSCP-050).

## Decyzje

- **Bez wysyłki.** FR-029 wyklucza obowiązkową wysyłkę i usługi zewnętrzne. Raport leży w platformie i jest pobierany na żądanie. Wysyłka e-mailem mogłaby dojść później jako opcja, po osobnej decyzji.
- **Bez uzupełniania wstecz.** Migawka opisuje stan z chwili oceny. Dorobienie raportów za dni, w których worker nie działał, pokazałoby dzisiejszy stan z wcześniejszą datą.
- **Strona do druku po polsku albo angielsku** (`lang=pl|en`, domyślnie `en`), jak w raporcie kampanii (ADR-036, PSCP-118). JSON, skrót i CSV są jednakowe dla każdego odbiorcy.
- **Retencja** nie jest tu ustawiana. Migawki są historią i zostają. Kompaktowanie (docs/48 §4) ich nie dotyka; kopie zapasowe: docs/48 §3.

## Testy

- **Jednostkowe** (`UnitTests/ReportCadenceRulesTests`, 12): godzina lokalna dziś i jutro, dzień tygodnia i miesiąca, zmiana czasu (godzina pominięta i powtórzona, bez podwójnego uruchomienia), walidacja każdego pola.
- **Strona HTML** (`UnitTests/FleetReportRenderingTests`): treść po polsku i angielsku, zakres pusty, znany i częściowo nieznany, kodowanie wartości, brak zasobów zewnętrznych, udziały i polska odmiana liczb.
- **Integracyjne** (`IntegrationTests/FleetTests`, 5 nowych, na Postgresie i prawdziwych zdarzeniach runtime):
  - migawka z mianownikiem, niepewnością, przyczynami luk, adopcją, zaległościami i rewizją polityki;
  - eksport JSON zgodny ze skrótem, CSV z ochroną przed formułą, HTML z CSP `sandbox`, 400 dla nieznanego formatu;
  - późniejsza zmiana daje nową migawkę, a stara jest niezmieniona bajt w bajt; historia;
  - uprawnienia viewera (403), izolacja tenantów (pusta historia, 404 eksportu, 400 dla cudzego produktu), audyt utworzenia i każdego eksportu;
  - harmonogram: walidacja, termin sprzed trzech dni daje jedną spóźnioną migawkę, drugi przebieg nic nie dodaje, następny termin w przyszłości, `If-Match` (428, 412), wyłączenie;
  - niezmienność `fleet_reports` przy bezpośrednim SQL (3 przypadki).
- **Web** (`pages/FleetReports.test.tsx`, 3): harmonogramy i historia z oznaczeniem spóźnienia, viewer czyta i pobiera, bez tworzenia, tworzenie harmonogramu z błędem pola z serwera, wyłączenie z rewizją, raport teraz i pobieranie.

## Ograniczenia

- Każda migawka ocenia do 5000 instalacji. Zmierzone w PSCP-051 (docs/48 §6): migawka 500 instalacji z pełną historią 1,5 s.
- Historia w API to najnowsze 200 migawek na zapytanie.
- Strefę czasową wpisuje się jako identyfikator IANA. Formularz podpowiada strefę przeglądarki.
