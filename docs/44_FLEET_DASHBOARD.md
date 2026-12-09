# 44. Dashboard floty: stan, adopcja wydań, zaległości i drill-down (PSCP-048)

[← Ocena floty](43_FLEET_EVALUATION.md) · [Raporty cykliczne →](45_FLEET_REPORTS.md) · [Cykl życia wydań](42_RELEASE_LIFECYCLE.md) · [Workflow WF-07](04_WORKFLOWS_UX.md) · [Testy](08_TEST_VALIDATION.md)

Status: zaimplementowane w PSCP-048, do akceptacji w PR. Spełnia:

- **WF-07** (codzienna kontrola floty): przegląd aktualnych, zaległych, EOL i unknown oraz rozbieżności węzłów i świeżości, osobno od ekspozycji na CVE. Drill-down prowadzi do instalacji (ocena węzłów, przyczyny, historia z docs/43) i do wydania (manifest).
- **FR-025–028** w widoku floty: stan aktualizacji i wsparcia według polityki (docs/42), świeżość i spójność (docs/43). Ekran tylko pokazuje stany policzone przez serwer.
- **Pełny zakres:** każda liczba ma jeden mianownik, czyli wszystkie instalacje w wybranym zakresie produktu i klienta. Filtr stanu zawęża tylko listę, nigdy sum, więc luka nie znika w filtrze (docs/04, „Wzorce interakcji”).

Raporty cykliczne i snapshoty to PSCP-049 ([docs/45](45_FLEET_REPORTS.md)).

## Co pokazuje ekran „Flota”

| Część | Treść |
|---|---|
| Zakres | Produkt i klient. Pusty wybór oznacza całą organizację |
| Stan floty | Liczba instalacji w zakresie, węzły z aktualnym dowodem „N z M” oraz cztery grupy liczników: aktualizacje (`current`, `allowed`, `excepted`, `update_due`, `overdue`, `unknown`), wsparcie (`supported`, `eol`, `unknown`), dowody (`fresh` … `missing`) i węzły (`consistent`, `rollout`, `divergent`, `incomplete`). Każdy licznik jest przełącznikiem filtra listy. Licznik równy zero jest nieaktywny |
| Zaległe aktualizacje | Instalacje, które muszą się zaktualizować: najpierw po terminie, potem z wydaniem po końcu wsparcia, potem do aktualizacji według terminu. Kolumny: powód, termin albo data końca wsparcia, wydanie docelowe z polityki |
| Adopcja wydań | Dla każdego produktu i kanału: wydania z liczbą węzłów i procentem, oznaczenie wydania zalecanego i EOL oraz osobny pasek „Nieznane” dla węzłów bez aktualnego zweryfikowanego dowodu |
| Instalacje | Lista z aktywnymi filtrami (usuwalnymi), stanami i „N z M węzłów”, stronicowana; nazwa prowadzi do strony instalacji |

Filtry są w adresie strony (`/fleet?update=overdue&productId=…`), więc widok można odświeżyć albo przesłać dalej bez utraty kontekstu.

Strona główna ma panel „Flota” obok panelu kampanii, a nie w nim: instalacje, po terminie, koniec wsparcia, nieznany stan aktualizacji, nieoczekiwana różnica, bez aktualnego dowodu. Każda liczba prowadzi do przefiltrowanej floty.

## Reguły

- **Adopcja liczy tylko dowody.** Wydanie węzła liczy się wyłącznie wtedy, gdy węzeł ma aktualną zweryfikowaną obserwację (docs/43). Pozostałe węzły zostają w mianowniku jako „nieznane”, więc adopcja nigdy nie wygląda na pełną z powodu luki.
- **Grupa adopcji to produkt i kanał**, w którym obowiązuje polityka: kanał instalacji albo domyślny kanał polityki. Bez polityki grupa nie ma kanału, a wsparcie wydań jest `unknown`.
- **Zaległość to tylko polityka.** Do zaległości należy instalacja z `overdue`, `update_due` albo `eol`. Stan `unknown` nie jest zaległością, tylko luką, i jest liczony w stanie floty. Kolejność: po terminie, EOL, do aktualizacji według najwcześniejszego terminu (brak terminu na końcu).
- **Termin i cel z polityki.** `updateDeadline` to najwcześniejszy termin wśród węzłów, które muszą się zaktualizować. `supportUntil` to najwcześniejszy koniec wsparcia wśród potwierdzonych wydań. `recommendedRelease` to wydanie zalecane kanału.
- **Bez CVE.** Odpowiedź nie ma pól o podatnościach ani znaleziskach. Ekran mówi to wprost i linkuje do widoku podatności. EOL i zaległość nie są podatnością (docs/42).

Logika jest w `Domain/InstalledBase/FleetRollup` (czyste funkcje nad wynikami `FleetRules`), a API tylko filtruje, stronicuje i dokleja nazwy.

## API

`GET /api/v1/fleet` (każdy członek, kontrakt draft.28):

| Parametr | Znaczenie |
|---|---|
| `productId`, `customerId` | Zakres. Wpływa na sumy, adopcję i listę |
| `freshness`, `consistency`, `support`, `update` | Filtr listy; nieznana wartość daje 400 |
| `backlog=true` | Lista tylko z zaległościami, od najpilniejszej |
| `limit` (1–200, domyślnie 50), `cursor` | Strona listy; `nextCursor` w odpowiedzi |

Odpowiedź: `installations`, `truncated`, `nodesInScope`, `nodesFresh`, cztery słowniki liczników, `adoption[]`, `matching` (liczba instalacji po filtrach), `items[]`, `nextCursor`, `algorithm`, `evidencePolicyRevision`, `evaluatedAt`. Wiersz ma dodatkowo `updateDeadline`, `supportUntil` i `recommendedRelease`.

Stan liczy się na odczycie dla wszystkich instalacji w zakresie, maksymalnie 5000 (`truncated`, gdy jest ich więcej). Kursor to przesunięcie w tej samej deterministycznej kolejności (identyfikator instalacji albo pilność).

## Decyzje

- **Liczniki są filtrami, a sumy się nie zmieniają.** Kliknięcie „Po terminie: 3” pokazuje te 3 instalacje, a stan floty dalej mówi o wszystkich. Dzięki temu nie da się przypadkiem pokazać „100% aktualnych” w zawężonym widoku.
- **Zaległości osobno od listy.** Panel zaległości ma własną kolejność według pilności i pokazuje najpilniejsze 10; resztę daje filtr listy.
- **Kanał domyślny jest nazwany.** Wiersz i grupa adopcji pokazują kanał, w którym obowiązuje polityka, a nie puste pole, bo od niego zależy termin i wydanie zalecane.
- **Bez startu kampanii z dashboardu.** Zdanie WF-07 o rozpoczęciu kampanii z listy luk dotyczy luk dowodowych i kampanii podatności (planer i kampanie, docs/31–34). Dashboard floty celowo nie dotyczy podatności, więc nie ma tu przycisku kampanii.

## Testy

- **Jednostkowe** (`UnitTests/FleetRollupTests`, 5): adopcja tylko z potwierdzonych węzłów i luka w mianowniku; grupy per kanał z nazwą kanału domyślnego; adopcja bez polityki; zaległości (po terminie, do aktualizacji, bez terminu, EOL, ale nie unknown) i kolejność pilności; koniec wsparcia i wydanie zalecane.
- **Integracyjne** (`IntegrationTests/FleetTests.The_dashboard_…`, na prawdziwych zdarzeniach runtime i polityce): sumy i węzły po całym zakresie; adopcja z kanałem domyślnym, wydaniem zalecanym, terminem i nieznanym węzłem; zaległości z terminem i celem bez instalacji unknown; filtr stanu zawęża tylko listę; stronicowanie; 400 dla złych parametrów; brak pól o podatnościach. Izolację tenantów sprawdza test sum z docs/43.
- **Web** (`pages/Fleet.test.tsx`, 3; `pages/Overview.test.tsx`, 1 nowy): mianownik, zaległości bez luk, adopcja z paskiem nieznanych, drill-down; filtr z licznika, zapis w adresie i usunięcie; odczyt filtrów z adresu; panel floty na stronie głównej oddzielony od podatności i linki do filtrów.

## Ograniczenia

- Każdy odczyt ocenia cały zakres (do 5000 instalacji, partiami po 100). Zmierzone w PSCP-051 (docs/48 §6): 1500 węzłów z pełną historią 1,3 s sam odczyt, p95 11 s przy 10 równoległych użytkownikach na 4 rdzeniach; przyspieszenie to PSCP-065. Przy przekroczeniu limitu ekran prosi o zawężenie zakresu.
- Listy produktów i klientów w wyborze zakresu to ich pierwsza strona API.
- Migawki i ich historia są w docs/45; tu jest stan bieżący, a historia instalacji jest na jej stronie.
