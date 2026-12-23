# 42. Cykl życia wydań: wsparcie, EOL, kanały, terminy (PSCP-046)

[← Collector SDK](41_COLLECTOR_SDK.md) · [Ocena floty →](43_FLEET_EVALUATION.md) · [Model domeny §8](05_DOMAIN_MODEL.md) · [Architektura](06_ARCHITECTURE_INTEGRATIONS.md) · [Silnik węzła](28_NODE_ENGINE.md) · [Testy](08_TEST_VALIDATION.md)

Status: zaimplementowane w PSCP-046, do akceptacji w PR. Spełnia:

- **FR-025:** polityka cyklu życia per produkt i kanał: status wsparcia i koniec wsparcia (EOL) per wydanie, zalecane i dozwolone wydania, termin aktualizacji, daty i rewizje. Stan nie wynika z porównania tekstu wersji, brak polityki daje unknown, każda zmiana jest audytowana.
- **FR-027:** wykrywanie EOL i zaległych aktualizacji według zatwierdzonej polityki i terminów, z uwzględnieniem kanału, wyjątków, zakresu i czasu. Nieznane wydanie zostaje unknown. Koniec wsparcia nigdy nie jest podatnością.
- **T-FLEET-01:** jawny unknown (brak polityki, nieznany kanał, wydanie spoza kanału, wydanie niepotwierdzone), właściwa rewizja dla danego czasu, brak utożsamiania EOL z CVE.

Ciągła ocena floty, rozbieżności węzłów i świeżość to PSCP-047, a dashboard floty to PSCP-048. To zadanie daje politykę i ocenę, na których one się oprą.

## Polityka

Jedna rewizja obejmuje wszystkie kanały produktu, więc jeden nagłówek `If-Match` chroni całą politykę przed nadpisaniem.

| Pole | Znaczenie |
|---|---|
| `channels[].name`, `isDefault` | Kanał, np. `stable`, `lts`. Dokładnie jeden jest domyślny; instalacja bez kanału podlega jemu |
| `channels[].releases[]` | Wydania objęte kanałem: `releaseId` z rejestru i `supportUntil` (puste: koniec wsparcia nieogłoszony). Wydanie spoza listy nie ma w tym kanale żadnego stanu |
| `recommendedReleaseId` | Wydanie docelowe kanału; musi być w kanale i wspierane w chwili wejścia rewizji w życie |
| `allowedReleaseIds` | Wydania, na których można zostać, dopóki są wspierane |
| `updateDeadline` | Do kiedy instalacje mają przejść na wydanie zalecane albo dozwolone; wymaga wydania zalecanego |
| `exceptions[]` | Wyjątek z datą: instalacja, wydanie, `until`, powód. Dotyczy tylko stanu aktualizacji, nigdy wsparcia |
| `effectiveFrom` | Od kiedy rewizja obowiązuje (domyślnie od teraz); nie w przeszłości i nie przed najnowszą rewizją |

Obowiązuje najnowsza rewizja, której `effectiveFrom` już minęło. Rewizję można więc zaplanować: do tej daty liczy się poprzednia, a historia pokazuje obie.

## Ocena

Wydania są wskazywane identyfikatorem z rejestru (PSCP-010), a etykieta wersji jest tylko wyświetlana. Werdykt zawiera stan wsparcia, stan aktualizacji, przyczyny, użytą rewizję, kanał i daty, które o nim zdecydowały. Nie ma w nim pola o podatności.

| Sytuacja | Wsparcie | Aktualizacja | Przyczyna |
|---|---|---|---|
| Produkt bez polityki | unknown | unknown | `no_policy` |
| Kanał instalacji nie istnieje w polityce | unknown | unknown | `channel_not_in_policy` |
| Węzeł bez aktualnej zweryfikowanej obserwacji | unknown | unknown | `release_unknown` |
| Wydanie spoza listy kanału | unknown | unknown | `release_not_in_policy` |
| Wydanie zalecane | wg dat | current | `recommended_release` |
| Wydanie dozwolone i wspierane | wg dat | allowed | `allowed_release` |
| Inne wydanie, aktywny wyjątek dla tej instalacji | wg dat | excepted | `exception_active` |
| Inne wydanie, przed terminem albo bez terminu | wg dat | update_due | `before_deadline` / `no_deadline` |
| Inne wydanie, po terminie | wg dat | overdue | `deadline_passed` (oraz `exception_expired`, gdy wyjątek wygasł) |
| Kanał bez wydania zalecanego, wydanie niedozwolone | wg dat | unknown | `no_recommended_release` |

Wsparcie „wg dat”: `supported` przed `supportUntil` (z przyczyną `support_ends_within_90_days` w ostatnich 90 dniach), `eol` od tej chwili, `supported` z `no_support_end_announced`, gdy daty nie ma. Dozwolone wydanie po końcu wsparcia przestaje być dozwolone.

Ocena dzieje się przy każdym odczycie dla czasu `at` (domyślnie teraz), więc minięty termin albo koniec wsparcia widać bez żadnego zadania w tle. `at` pozwala też sprawdzić stan w przeszłości albo po wejściu zaplanowanej rewizji.

**Instalacja.** Każdy węzeł w zakresie jest oceniany osobno. Wydanie bierze się tylko z węzła w stanie `verified_observation` (docs/28); każdy inny stan dowodu (brak, przeterminowany, konflikt, do przeglądu) zostawia węzeł jako unknown. Podsumowanie instalacji to najgorszy stan: znany problem (EOL, zaległość) nie chowa się za węzłem unknown, a unknown nie chowa się za węzłami w porządku. Instalacja bez węzłów w zakresie ma stan unknown.

## API

| Metoda | Ścieżka | Kto |
|---|---|---|
| GET | `/api/v1/products/{id}/lifecycle-policy?at=` | Każdy członek. Rewizja obowiązująca, najnowsza i wszystkie; ETag = najnowsza rewizja („0” bez polityki) |
| PUT | `/api/v1/products/{id}/lifecycle-policy` | Administrator, Security Manager. `If-Match` wymagane (428), nieaktualne daje 412. Błędy walidacji wskazują pole, np. `channels[0].recommendedReleaseId` |
| GET | `/api/v1/products/{id}/lifecycle?at=` | Każdy członek. Najnowsze 200 wydań w każdym kanale rewizji obowiązującej |
| GET | `/api/v1/installations/{id}/lifecycle?at=` | Każdy członek. Węzły z wydaniem i werdyktem oraz podsumowanie |
| PATCH | `/api/v1/installations/{id}` z `channel` | Administrator, Security Manager, Operator. Pusty tekst przywraca kanał domyślny; zmiana w historii instalacji |

Zapis rewizji: audyt `release_lifecycle_policy.revised` (rewizja, poprzednia rewizja, kanały przed i po, liczba wyjątków, `effectiveFrom`) i zdarzenie outbox `lifecycle_policy.changed` dla PSCP-047. Kontrakt: `contracts/openapi/aftory-api.v1.yaml` (draft.26).

## Decyzje

- **Zapis to zatwierdzenie.** FR-027 mówi o „zatwierdzonej” polityce. Nie ma stanu szkicu: politykę zapisuje tylko Administrator albo Security Manager i ten zapis ją zatwierdza (`approvedBy`). Security Manager może zatwierdzić własną zmianę, bo bezpieczeństwem często zajmuje się jedna osoba. Operator ustawia kanał instalacji, ale nie zmienia polityki.
- **Rewizje są historią.** Tabela `release_lifecycle_policies` odrzuca UPDATE, DELETE i TRUNCATE wyzwalaczem bazy, także przy bezpośrednim SQL. `effectiveFrom` nie może leżeć w przeszłości, więc nowa rewizja nigdy nie zmienia tego, co obowiązywało wcześniej, a ocena „na dzień” zawsze daje ten sam wynik.
- **Kanał instalacji nie musi istnieć w polityce.** Kanał można ustawić przed polityką albo po usunięciu kanału z polityki; wtedy werdykt to jawny `channel_not_in_policy`, a nie cichy powrót do kanału domyślnego.
- **Wyjątek nie zmienia wsparcia.** Instalacja z wyjątkiem na wydaniu po EOL ma `eol` i `excepted`. Wyjątek zawsze ma datę końca.
- **EOL to nie CVE.** Werdykt nie ma pola o podatności, ocena nie tworzy znalezisk ani ocen podatności, a ekran mówi to wprost. O tym, czy wydanie jest dotknięte, decydują wyłącznie oceny (docs/24).

## Interfejs

Strona produktu ma panel „Wsparcie i aktualizacje”: rewizja obowiązująca, zaplanowana rewizja, tabela wydań i kanałów ze stanami i przyczynami słowami, historia rewizji oraz edytor (kanały, wydania z końcem wsparcia, dozwolone, zalecane, termin, wyjątki, data wejścia w życie, notatka). Strona instalacji pokazuje ocenę węzłów, podsumowanie i pole kanału. Koniec wsparcia i zaległa aktualizacja mają najmocniejsze wyróżnienie, unknown najsłabsze.

## Testy

- **Jednostkowe** (`UnitTests/LifecycleRulesTests`, 17): brak polityki, nieznany kanał, wydanie spoza kanału, brak kanału domyślnego, daty wsparcia i 90 dni, zalecane, dozwolone, dozwolone po EOL, termin przed i po, brak wydania zalecanego, wyjątek (inna instalacja, inne wydanie, wygasły), wybór rewizji w czasie, podsumowanie, brak pól podatności i wersji, nazwy kanałów.
- **Integracyjne** (`IntegrationTests/LifecycleTests`, 8, T-FLEET-01): brak polityki daje unknown; role (Operator i Viewer 403), 428, 412; EOL i termin w kanałach; czas `at` po terminie i po końcu wsparcia; brak znalezisk i pól podatności; rewizja zaplanowana i właściwa rewizja przed i po; audyt; walidacja z nazwą pola i odrzucanie nieznanych pól; instalacja oceniana z prawdziwej obserwacji runtime (węzeł z dowodem EOL i zaległy, węzeł bez dowodu unknown, podsumowanie najgorsze); wyjątek i jego wygaśnięcie; kanał nieistniejący i powrót do domyślnego; niezmienność rewizji przy bezpośrednim SQL; izolacja tenantów.
- **Web** (`components/ReleaseLifecycle.test.tsx`, 7): brak polityki, stany i przyczyny w tabeli, zaplanowana rewizja, uprawnienia edytora, zapis z `If-Match`, błędy pól, konflikt 412, ocena instalacji i zmiana kanału.

## Ograniczenia

- Wydania w ocenie produktu: najnowsze 200 na produkt. Wyjątki: do 500 na rewizję, wydania: do 500 na kanał, kanały: do 20.
- Mieszane wersje w czasie rolloutu, świeżość i stan całej floty liczy PSCP-047; tu instalacja to tylko zestaw ocen węzłów.
- Import CSV instalacji nie ustawia jeszcze kanału; robi się to w API albo na stronie instalacji.
- Koniec wsparcia z tej polityki pokazuje lista gotowości wydania i paczka dokumentacji technicznej: [docs/83](83_TECHNICAL_FILE.md).
